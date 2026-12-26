using System;
using System.Text.Json.Nodes;

namespace Laplaya.Core
{
    // update-in-place decision (docs/hot-swap.md tier 3+4,
    // oz dec 17 2026 15:42 cst: "it still ain't updating
    // in place"). When the holder process split is live,
    // hub_update trusts the handoff: staged files swap by
    // rename-aside (windows lets a running exe be renamed,
    // never overwritten), the holder hot-swaps the brain
    // generation to the new daemon exe, and a new shell
    // takes over via --shell-handoff while the holder,
    // listener, cards and station keep running. Any
    // failure before the shell launch falls back to the
    // restart-shaped staged updater, which stays forever.
    // Pure logic here; io in Services/UpdateService.cs.
    public static class UpdateHandoff
    {
        public const string ShellHandoffArg = "--shell-handoff";
        public const string ShellHandoffReadyArg =
            "--shell-handoff-ready";

        // in-place only when config allows AND the daemon
        // status proves a process-split brain is routing
        // (role "brain" + process_split). Inline/slice-2
        // daemons and older daemons (no holder block) take
        // the restart path exactly as before.
        public static (bool InPlace, string Reason) Decide(
            bool configEnabled, bool holderProcessSplit,
            string holderRole)
        {
            if (!configEnabled)
                return (false,
                    "[hub] update_in_place=false");
            if (!holderProcessSplit)
                return (false,
                    "holder process split not live");
            if (holderRole != "brain")
                return (false,
                    "holder role is \"" + holderRole +
                    "\", not a split brain");
            return (true, "holder process split live");
        }

        // component-scoped apply eligibility (oz dec 26
        // 2026). only a brain reload needs the holder
        // split: swapping daemon files under a running
        // non-split daemon has no safe in-place shape.
        // a shell-only change (daemon untouched, modules
        // may ride along) restarts the shell only -- the
        // overlap handoff never talks to the daemon, so
        // neither the split nor update_in_place gates it,
        // and it never falls back to the whole-zip path
        // that stops the daemon. module-only likewise.
        public static (bool Eligible, string Reason)
            DecideComponentApply(bool needsBrainReload,
                bool needsShellHandoff, bool configEnabled,
                bool holderProcessSplit, string holderRole)
        {
            if (needsBrainReload)
            {
                var (inPlace, reason) = Decide(
                    configEnabled, holderProcessSplit,
                    holderRole);
                return (inPlace, reason);
            }
            if (needsShellHandoff)
                return (true,
                    "shell-only: restart shell, daemon " +
                    "untouched (no holder split needed)");
            return (true,
                "module-only: no daemon/shell tier");
        }

        // rename-aside name for a running/locked install
        // file: casu-deck.exe -> casu-deck.exe.old-189.
        // Swept on next shell startup once unlocked.
        public static string RenameAsideName(
            string fileName, int build) =>
            fileName + ".old-" + build;

        public static bool IsRenameAside(string? fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            int i = fileName.LastIndexOf(
                ".old-", StringComparison.OrdinalIgnoreCase);
            if (i <= 0) return false;
            var tail = fileName.Substring(i + 5);
            if (tail.Length == 0) return false;
            foreach (var c in tail)
                if (!char.IsDigit(c)) return false;
            return true;
        }

        // --shell-handoff <old-pid>: new shell waits for
        // the single-instance mutex instead of forwarding
        // an intent and exiting. Returns old pid or -1.
        public static int ParseShellHandoffPid(string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == ShellHandoffArg &&
                    int.TryParse(args[i + 1], out var pid) &&
                    pid > 0)
                    return pid;
            return -1;
        }

        public static string ShellHandoffArgs(int oldPid) =>
            ShellHandoffArg + " " + oldPid;

        // overlap handoff (oz dec 18 2026 13:19 cst:
        // "apply in place still ends up closing then
        // reopening the window... stay entirely in
        // place"). a wpf window belongs to its process;
        // no hwnd crosses processes, and the whole shell
        // is compiled xaml in the main assembly, so a
        // collectible-ALC swap of the shell itself is
        // tier 2 module work, not a flag. what CAN be
        // entirely in place visually: the new shell
        // starts beside the old, restores + shows its
        // windows at the same geometry, signals ready,
        // and only then does the old shell quit -- the
        // new windows are already painted where the old
        // ones were, so nothing visibly closes. the
        // ready file is the signal; old shell polls it
        // instead of quitting on a fixed 3s timer.
        public static string ShellHandoffArgs(
            int oldPid, string readyPath) =>
            ShellHandoffArgs(oldPid) + " " +
            ShellHandoffReadyArg + " \"" +
            readyPath.Replace("\"", "") + "\"";

        public static string ParseShellHandoffReady(
            string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == ShellHandoffReadyArg &&
                    args[i + 1].Trim() != "")
                    return args[i + 1];
            return "";
        }

        // old shell's wait verdict while the new shell
        // overlaps: ready = quit now (windows painted);
        // exited = new shell died, old stays; timeout =
        // alive but never signaled, quit anyway (the
        // pre-overlap behavior, mutex frees for it);
        // waiting = keep polling.
        public static string OverlapVerdict(
            bool readySignaled, bool newShellExited,
            long elapsedMs, long timeoutMs)
        {
            if (readySignaled) return "ready";
            if (newShellExited) return "exited";
            if (elapsedMs >= timeoutMs) return "timeout";
            return "waiting";
        }

        public const string RestartAfterArg =
            "--restart-after";

        // --restart-after <pid>: relauncher waiter
        // spawned by hub.restart / tray restart.
        // waits for the old shell pid to exit, then
        // launches the installed exe plain. the
        // waiter runs the on-disk build, so a
        // half-applied update (files swapped, brain
        // handoff refused, old shell still running)
        // finishes into the new build. returns pid
        // or -1.
        public static int ParseRestartAfterPid(
            string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == RestartAfterArg &&
                    int.TryParse(args[i + 1],
                        out var pid) && pid > 0)
                    return pid;
            return -1;
        }

        // generation from a __holder-reload response body;
        // -1 when absent/unparseable (never invent one).
        public static long ParseGeneration(string? rawJson)
        {
            try
            {
                var node = JsonNode.Parse(rawJson ?? "");
                var gen = node?["generation"];
                return gen?.GetValue<long>() ?? -1;
            }
            catch { return -1; }
        }
    }
}
