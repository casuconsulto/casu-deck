using System;
using System.Threading;

namespace Laplaya.Core
{
    // supervisor slice 1 (spec casu-deck-supervisor,
    // dec 27 2026) + cutover adoption (dec 28 2026):
    // a supervised shell suppresses its own tray icon
    // (the supervisor tray is the one tray) and leaves
    // daemon autolaunch to the supervisor. two ways in:
    // spawned by the supervisor with CASU_SUPERVISOR=1,
    // or adopted in-process when the supervisor starts
    // under an already-running shell (adopt-supervised
    // intent: tray disposed, heartbeat supervised=true,
    // no shell restart). absent both = today's
    // behavior exactly.
    public static class SupervisorMode
    {
        public const string EnvVar = "CASU_SUPERVISOR";

        private static int _adopted;

        // pure env check (spawned supervised).
        public static bool IsSupervised(
            Func<string, string?> getenv) =>
            getenv(EnvVar) == "1";

        public static bool IsSupervised() =>
            IsSupervised(Environment.GetEnvironmentVariable) ||
            Adopted;

        // adoption handoff: the supervisor owns
        // lifecycle from here. one-way for the life of
        // the process; returning to the shell tray is
        // disable + quit supervisor + relaunch.
        public static void MarkAdopted() =>
            Volatile.Write(ref _adopted, 1);

        public static bool Adopted =>
            Volatile.Read(ref _adopted) == 1;

    }
}
