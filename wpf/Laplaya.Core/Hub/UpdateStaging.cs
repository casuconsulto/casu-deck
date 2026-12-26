using System;
using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    // update staging dirs in %TEMP% (oz dec 16 23:43 cst
    // screenshot: casu-deck-update-120..143 all kept, each
    // holding the zip + extracted app, ~150mb a build).
    // the staged updater cannot delete its own staging dir
    // (it runs from inside it), so the relaunched shell
    // sweeps on startup. pure selection here; the service
    // does the deleting.
    public static class UpdateStaging
    {
        public const string Prefix = "casu-deck-update-";

        // build number from a staging dir name, -1 when the
        // name is not one of ours (never swept: a temp dir
        // we did not create is not ours to delete).
        public static int ParseBuild(string dirName)
        {
            var name = (dirName ?? "").Trim();
            if (!name.StartsWith(Prefix,
                    StringComparison.OrdinalIgnoreCase))
                return -1;
            var rest = name.Substring(Prefix.Length);
            if (rest == "") return -1;
            foreach (var c in rest)
                if (!char.IsDigit(c)) return -1;
            return int.TryParse(rest, out var build) ? build : -1;
        }

        // which staging dirs to delete: everything of ours
        // except the newest `keep` builds (keep=0 default:
        // rollback lives in the install dir .bak files, the
        // staging copy is dead weight once the new build is
        // up; keep=1 retains the last package for manual
        // rollback/debug) and except `protectBuild` (the
        // staging an in-flight update is using, -1 = none).
        // returns dir names, oldest first.
        public static List<string> SelectSweep(
            IEnumerable<string> dirNames, int keep,
            int protectBuild = -1)
        {
            var ours = new List<(int Build, string Name)>();
            foreach (var name in dirNames ?? Array.Empty<string>())
            {
                var build = ParseBuild(name);
                if (build >= 0) ours.Add((build, name));
            }
            ours.Sort((a, b) => a.Build.CompareTo(b.Build));
            var sweep = new List<string>();
            int keepFrom = ours.Count - Math.Max(0, keep);
            for (int i = 0; i < ours.Count; i++)
            {
                if (i >= keepFrom) continue;
                if (ours[i].Build == protectBuild) continue;
                sweep.Add(ours[i].Name);
            }
            return sweep;
        }

        // crash dumps we wrote (CrashHook) plus WER's: keep
        // the newest few for diagnosis, sweep the rest.
        // names only, matched by prefix/suffix so unrelated
        // dumps in a shared folder are untouched.
        public static bool IsOurCrashDump(string fileName)
        {
            var name = (fileName ?? "").Trim();
            return name.EndsWith(".dmp",
                       StringComparison.OrdinalIgnoreCase) &&
                   (name.StartsWith("casu-deck-crash-",
                        StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("casu-deck.exe.",
                        StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("casu-deck-shell.exe.",
                        StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("laplaya-wpf.exe.",
                        StringComparison.OrdinalIgnoreCase));
        }
    }
}
