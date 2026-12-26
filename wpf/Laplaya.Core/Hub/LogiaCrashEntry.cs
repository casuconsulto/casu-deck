using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Laplaya.Core.Hub
{
    // la.logia native-crash trap entry (kill test
    // leg 4): the shell crash hook appends this
    // entry json synchronously to the spool before
    // the process dies; the daemon sink ingests the
    // spool on next boot and the crash banner
    // surfaces it with the dump name. pure
    // formatting in core so the entry -> banner leg
    // is test-pinned without a native fault; the
    // hook itself (SetUnhandledExceptionFilter +
    // minidump) is device-only.
    public static class LogiaCrashEntry
    {
        public const string Kind = "shell.native-crash";

        public static string Message(uint code,
            long address, string? dumpName) =>
            "native crash: exception 0x" +
            code.ToString("X8") + " at 0x" +
            address.ToString("X") +
            (string.IsNullOrEmpty(dumpName)
                ? " minidump failed"
                : " minidump=" + dumpName);

        // one spool line, same envelope the shell
        // structured producer writes (Log.cs):
        // sink assigns seq/ts_ingest, dedupe by hash.
        public static string EntryJson(uint code,
            long address, string? dumpName, int pid,
            DateTime utcNow, string hash)
        {
            var entry = new Dictionary<string, object?>
            {
                ["v"] = 1,
                ["ts"] = utcNow.ToString(
                    "yyyy-MM-ddTHH:mm:ss.fffZ"),
                ["source"] =
                    new Dictionary<string, object?>
                    {
                        ["component"] = "shell",
                        ["module"] = null,
                        ["generation"] = null,
                        ["boot_id"] = "",
                        ["pid"] = pid,
                    },
                ["level"] = "fatal",
                ["kind"] = Kind,
                ["message"] = Message(code, address,
                    dumpName),
                ["fields"] =
                    new Dictionary<string, object?>
                    {
                        ["exception_code"] = "0x" +
                            code.ToString("X8"),
                        ["address"] = "0x" +
                            address.ToString("X"),
                        ["minidump"] =
                            string.IsNullOrEmpty(dumpName)
                                ? null
                                : dumpName,
                    },
                ["correlation_id"] = null,
                ["hash"] = hash,
            };
            return JsonSerializer.Serialize(entry);
        }
    }
}
