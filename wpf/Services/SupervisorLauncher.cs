using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace LaplayaWpf.Services
{
    // shell side of the supervisor cutover (dec 28
    // 2026): casu-supervisor.exe beside the shell owns
    // lifecycle when [hub] supervisor_enabled; the
    // shell tray stays always and the supervisor tray
    // is rescue-only. the shell only execs its verbs --
    // start it on the flip (hub_config_set / options),
    // queue intents with the running one
    // (restart-daemon instead of a shell spawn racing
    // its reconcile), route tray lifecycle (daemon
    // start/stop, quit casu-deck) through its verbs so
    // desired state has one writer. desired/intent
    // files are the supervisor's, never written here.
    public static class SupervisorLauncher
    {
        public const string ExeName =
            "casu-supervisor.exe";

        public static string ExePath(string exeDir) =>
            Path.Combine(exeDir, ExeName);

        public static bool Start(string exeDir, Log log)
        {
            try
            {
                var exe = ExePath(exeDir);
                if (!File.Exists(exe))
                {
                    log.Write(ExeName + " not found " +
                        "beside shell: " + exe);
                    return false;
                }
                // explicit flip = explicit start: a
                // desired=stopped left over from an
                // earlier supervised quit must not stop
                // the running deck this flip is adopting.
                // (a bare casu-deck.exe launch never does
                // this; quit stays quit there.)
                foreach (var component in
                         new[] { "shell", "daemon" })
                {
                    using var start = Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = exe,
                            Arguments =
                                "start " + component,
                            WorkingDirectory = exeDir,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WindowStyle =
                                ProcessWindowStyle.Hidden,
                        });
                    start?.WaitForExit(5000);
                }
                Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "run",
                    WorkingDirectory = exeDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle =
                        ProcessWindowStyle.Hidden,
                });
                log.Write("casu-supervisor starting " +
                    "(supervisor_enabled flip)");
                return true;
            }
            catch (Exception ex)
            {
                log.Error("starting casu-supervisor", ex);
                return false;
            }
        }

        public static Task<bool> IntentAsync(
            string exeDir, string kind, Log log) =>
            VerbAsync(exeDir, "intent " + kind, log);

        // run one supervisor verb ("quit",
        // "start daemon", "stop daemon",
        // "intent <kind>"): true only on exit 0.
        // missing exe / spawn failure / nonzero all
        // read false so callers can name their
        // fallback instead of racing desired state.
        public static async Task<bool> VerbAsync(
            string exeDir, string args, Log log)
        {
            try
            {
                var exe = ExePath(exeDir);
                if (!File.Exists(exe)) return false;
                using var proc = Process.Start(
                    new ProcessStartInfo
                    {
                        FileName = exe,
                        Arguments = args,
                        WorkingDirectory = exeDir,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle =
                            ProcessWindowStyle.Hidden,
                    });
                if (proc == null) return false;
                await proc.WaitForExitAsync()
                    .ConfigureAwait(false);
                return proc.ExitCode == 0;
            }
            catch (Exception ex)
            {
                log.Error("supervisor verb " + args, ex);
                return false;
            }
        }
    }
}
