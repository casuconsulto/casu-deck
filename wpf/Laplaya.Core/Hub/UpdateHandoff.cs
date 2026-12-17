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
