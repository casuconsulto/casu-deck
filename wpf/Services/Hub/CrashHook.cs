using System;
using System.IO;
using System.Runtime.InteropServices;

namespace LaplayaWpf.Services
{
    // native crash evidence (oz dec 16 23:40 cst: shell
    // died, no tray, wpf log just stops -- no managed
    // exception line, no "casu-deck exiting"). a native
    // fault (access violation, stack overflow, fail-fast
    // in a hook/font/appbar call) bypasses every managed
    // handler, so install SetUnhandledExceptionFilter:
    // synchronously append the fault code/address to the
    // log and write a minidump beside the exe, then
    // return EXCEPTION_CONTINUE_SEARCH so WER still runs.
    // the dump is the diagnosis; the log line is what
    // __diagnostics can see without anyone describing a
    // screenshot. dumps are swept to the newest 3 on
    // startup (UpdateService.SweepStaging).
    public static class CrashHook
    {
        private delegate int UnhandledExceptionFilter(
            IntPtr exceptionInfo);

        [DllImport("kernel32.dll")]
        private static extern IntPtr SetUnhandledExceptionFilter(
            UnhandledExceptionFilter filter);

        [DllImport("dbghelp.dll", SetLastError = true)]
        private static extern bool MiniDumpWriteDump(
            IntPtr process, uint processId, IntPtr file,
            int dumpType, IntPtr exceptionParam,
            IntPtr userStreamParam, IntPtr callbackParam);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();

        // kept alive for the process lifetime: a collected
        // delegate would crash inside the crash handler.
        private static UnhandledExceptionFilter? _filter;
        private static string _logPath = "";
        private static string _dumpDir = "";
        // la.logia spool (cache/logia/
        // spool-shell.jsonl), set once config loads
        // and the cache dir is known. the fatal
        // entry appends here synchronously; the
        // daemon sink ingests it on next boot and
        // the crash banner surfaces it. before
        // config load the text line is the only
        // evidence (early-boot window, named).
        private static string _spoolPath = "";

        public static void SetSpoolPath(string spoolPath)
        {
            try { _spoolPath = spoolPath ?? ""; }
            catch { }
        }

        // EXCEPTION_POINTERS { ExceptionRecord*, Context* };
        // EXCEPTION_RECORD starts { ExceptionCode u32,
        // ExceptionFlags u32, NextRecord ptr,
        // ExceptionAddress ptr, ... }
        private const int ExceptionContinueSearch = 0;
        private const int MiniDumpWithThreadInfo = 0x00001000;

        public static void Install(string logPath, string dumpDir)
        {
            try
            {
                _logPath = logPath;
                _dumpDir = dumpDir;
                _filter = OnNativeCrash;
                SetUnhandledExceptionFilter(_filter);
            }
            catch { /* evidence hook must never block startup */ }
        }

        private static int OnNativeCrash(IntPtr exceptionInfo)
        {
            try
            {
                uint code = 0;
                IntPtr address = IntPtr.Zero;
                if (exceptionInfo != IntPtr.Zero)
                {
                    var record = Marshal.ReadIntPtr(exceptionInfo);
                    if (record != IntPtr.Zero)
                    {
                        code = (uint)Marshal.ReadInt32(record);
                        address = Marshal.ReadIntPtr(
                            record, IntPtr.Size * 2);
                    }
                }
                var stamp = DateTime.Now.ToString(
                    "yyyyMMdd-HHmmss");
                var dumpName = "casu-deck-crash-" +
                    GetCurrentProcessId() + "-" + stamp + ".dmp";
                var dumpPath = Path.Combine(_dumpDir, dumpName);
                bool dumped = false;
                try
                {
                    using var fs = new FileStream(dumpPath,
                        FileMode.Create, FileAccess.Write,
                        FileShare.None);
                    dumped = MiniDumpWriteDump(
                        GetCurrentProcess(),
                        GetCurrentProcessId(),
                        fs.SafeFileHandle.DangerousGetHandle(),
                        MiniDumpWithThreadInfo,
                        exceptionInfo, IntPtr.Zero, IntPtr.Zero);
                }
                catch { }
                // synchronous append: the queued Log writer
                // dies with the process before draining.
                // text line for humans + structured fatal
                // entry to the spool for the sink/banner
                // (legacy text tailing is retired, so the
                // text line alone never became an entry).
                var message =
                    Laplaya.Core.Hub.LogiaCrashEntry
                        .Message(code,
                            address.ToInt64(),
                            dumped ? dumpName : null);
                File.AppendAllText(_logPath,
                    "[" + DateTime.Now.ToString(
                        "yyyy-MM-dd HH:mm:ss") +
                    "] " + message + "\n");
                if (_spoolPath.Length > 0)
                    File.AppendAllText(_spoolPath,
                        Laplaya.Core.Hub.LogiaCrashEntry
                            .EntryJson(code,
                                address.ToInt64(),
                                dumped ? dumpName : null,
                                (int)GetCurrentProcessId(),
                                DateTime.UtcNow,
                                Guid.NewGuid()
                                    .ToString("N")) +
                        "\n");
            }
            catch { }
            return ExceptionContinueSearch;
        }
    }
}
