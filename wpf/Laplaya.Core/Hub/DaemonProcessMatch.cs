using System;

namespace Laplaya.Core
{
    // which running processes ARE the daemon, for stop/kill
    // escalation (oz dec 26 2026 daemon-stop wedge). exact
    // exe-path matching missed the holder after an in-place
    // update: the swap renames the running daemon aside
    // (laplaya.exe.old-<build>), the holder keeps serving
    // from that name until a natural restart, and its
    // process name is no longer plain "laplaya" either.
    // stop then found nothing to kill, probe-down (wedged
    // brain) read as stopped, and the next spawn collided
    // with the orphan holder on the control port.
    // a process is the daemon when it runs from the daemon
    // exe, its .bak, or a rename-aside of it, in the same
    // directory. string-based on purpose: windows paths
    // must match the same in linux-run core tests, where
    // Path treats backslash as a filename character.
    public static class DaemonProcessMatch
    {
        public static bool IsDaemonExePath(string? candidatePath,
            string? daemonExePath)
        {
            if (string.IsNullOrWhiteSpace(candidatePath) ||
                string.IsNullOrWhiteSpace(daemonExePath))
                return false;
            var (candDir, candFile) = Split(candidatePath!);
            var (daemonDir, daemonFile) = Split(daemonExePath!);
            if (candFile == "" || daemonFile == "") return false;
            // never the ui, even if config points daemon_path
            // at it: killing ourselves is not a stop path.
            if (IsUiExe(daemonFile) || IsUiExe(candFile))
                return false;
            if (daemonDir != "" &&
                !string.Equals(candDir, daemonDir,
                    StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(candFile, daemonFile,
                    StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(candFile, daemonFile + ".bak",
                    StringComparison.OrdinalIgnoreCase))
                return true;
            // rename-aside: laplaya.exe.old-<build>
            var prefix = daemonFile + ".old-";
            if (candFile.StartsWith(prefix,
                    StringComparison.OrdinalIgnoreCase))
            {
                var tail = candFile.Substring(prefix.Length);
                if (tail.Length == 0) return false;
                foreach (var c in tail)
                    if (!char.IsDigit(c)) return false;
                return true;
            }
            return false;
        }

        private static bool IsUiExe(string file) =>
            string.Equals(file, "casu-deck.exe",
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(file, "laplaya-wpf.exe",
                StringComparison.OrdinalIgnoreCase) ||
            file.StartsWith("casu-deck.exe.",
                StringComparison.OrdinalIgnoreCase) ||
            file.StartsWith("laplaya-wpf.exe.",
                StringComparison.OrdinalIgnoreCase);

        private static (string Dir, string File) Split(string path)
        {
            var p = path.Trim().Replace('/', '\\')
                .TrimEnd('\\');
            int i = p.LastIndexOf('\\');
            if (i < 0) return ("", p);
            return (p.Substring(0, i), p.Substring(i + 1));
        }
    }
}
