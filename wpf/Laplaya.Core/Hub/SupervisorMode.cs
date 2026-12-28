using System;

namespace Laplaya.Core
{
    // supervisor slice 1 (spec casu-deck-supervisor,
    // dec 27 2026): when casu-supervisor.exe spawns the
    // shell it sets CASU_SUPERVISOR=1. The shell then
    // suppresses its own tray icon (the supervisor tray
    // is the one tray; cutover never shows two) and
    // leaves daemon autolaunch to the supervisor.
    // Absent/anything else = today's behavior exactly.
    public static class SupervisorMode
    {
        public const string EnvVar = "CASU_SUPERVISOR";

        public static bool IsSupervised(
            Func<string, string?> getenv) =>
            getenv(EnvVar) == "1";

        public static bool IsSupervised() =>
            IsSupervised(Environment.GetEnvironmentVariable);
    }
}
