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
    // directory. either daemon name counts (casu-daemon.exe,
    // legacy laplaya.exe -- oz dec 26 2026 rename): after the
    // rename update the holder may still serve from the old
    // name while the shell resolves the new one, and stop
    // must still find it. string-based on purpose: windows paths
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
            // the resolved daemon name plus the other
            // rename-era name, each with .bak/.old-<build>
            // variants. a configured daemon_path with a
            // custom name still matches itself.
            foreach (var name in new[]
                     {
                         daemonFile,
                         AppIdentity.DaemonExeName,
                         AppIdentity.LegacyDaemonExeName,
                     })
            {
                if (string.Equals(candFile, name,
                        StringComparison.OrdinalIgnoreCase))
                    return true;
                if (string.Equals(candFile, name + ".bak",
                        StringComparison.OrdinalIgnoreCase))
                    return true;
                // rename-aside: casu-daemon.exe.old-<build>
                var prefix = name + ".old-";
                if (candFile.StartsWith(prefix,
                        StringComparison.OrdinalIgnoreCase))
                {
                    var tail =
                        candFile.Substring(prefix.Length);
                    if (tail.Length == 0) continue;
                    var digits = true;
                    foreach (var c in tail)
                        if (!char.IsDigit(c)) digits = false;
                    if (digits) return true;
                }
            }
            return false;
        }

        private static bool IsUiExe(string file) =>
            string.Equals(file, AppIdentity.ExeName,
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(file, AppIdentity.ShellExeName,
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(file, AppIdentity.LegacyExeName,
                StringComparison.OrdinalIgnoreCase) ||
            file.StartsWith(AppIdentity.ExeName + ".",
                StringComparison.OrdinalIgnoreCase) ||
            file.StartsWith(AppIdentity.ShellExeName + ".",
                StringComparison.OrdinalIgnoreCase) ||
            file.StartsWith(AppIdentity.LegacyExeName + ".",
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
