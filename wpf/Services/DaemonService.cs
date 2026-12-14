using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Laplaya.Core;

namespace LaplayaWpf.Services
{
    // owns the daemon lifecycle from the ui side: laplaya.exe
    // beside laplaya-wpf.exe (or [config] daemon_path), spawned
    // hidden as `laplaya.exe daemon`, stopped via the protocol
    // shutdown verb (driver stop-daemon, then kill, as fallbacks).
    public sealed class DaemonService
    {
        private readonly IniStore _ini;
        private readonly ProtocolClient _protocol;
        private readonly Log _log;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private Process? _spawned;
        private DateTime _spawnedAtUtc = DateTime.MinValue;
        private bool _expectExit; // stop/kill/restart in flight
        private readonly RespawnBackoff _backoff = new RespawnBackoff();
        private readonly object _stderrGate = new object();

        public DaemonService(IniStore ini, ProtocolClient protocol, Log log)
        {
            _ini = ini;
            _protocol = protocol;
            _log = log;
        }

        public string ResolveDaemonPath()
        {
            var raw = _ini.Current.DaemonPathRaw;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                return Path.IsPathRooted(raw)
                    ? raw
                    : Path.Combine(_ini.BaseDir, raw);
            }
            var beside = Path.Combine(_ini.BaseDir, "laplaya.exe");
            if (File.Exists(beside)) return beside;
            var parent = Directory.GetParent(_ini.BaseDir)?.FullName;
            if (parent != null)
            {
                var above = Path.Combine(parent, "laplaya.exe");
                if (File.Exists(above)) return above;
            }
            return beside; // for error messages
        }

        public string DaemonLogPath =>
            Path.Combine(_ini.Current.CacheDir, "laplaya-daemon.log");
        public string DaemonStderrPath =>
            Path.Combine(_ini.Current.CacheDir, "laplaya-daemon-stderr.log");
        public string BootHistoryPath =>
            Path.Combine(_ini.Current.CacheDir, "laplaya-daemon-boots.jsonl");

        public string StatusFilePath =>
            Path.Combine(_ini.Current.CacheDir, "laplaya-status.json");

        // status file may live in cache_dir or beside the daemon exe
        public string[] StatusFileCandidates()
        {
            var daemonDir = Path.GetDirectoryName(ResolveDaemonPath()) ?? _ini.BaseDir;
            return new[]
            {
                StatusFilePath,
                Path.Combine(daemonDir, "laplaya-status.json"),
                Path.Combine(_ini.BaseDir, "laplaya-status.json"),
            };
        }

        public async Task<StatusSnapshot?> ReadStatusAsync()
        {
            // freshest candidate wins (oz dec 13 flicker: first-
            // parseable let a stale empty status file beside the
            // exe shadow the live cache_dir one whenever a read
            // raced the daemon's atomic rename). FileShare.Delete
            // so our open never blocks that rename on windows.
            var found = new System.Collections.Generic.List<StatusSnapshot?>();
            var seen = new System.Collections.Generic.HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var path in StatusFileCandidates())
            {
                if (!seen.Add(path)) continue;
                try
                {
                    if (!File.Exists(path)) continue;
                    using var fs = new FileStream(path, FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(fs);
                    var text = await reader.ReadToEndAsync()
                        .ConfigureAwait(false);
                    found.Add(StatusSnapshot.Parse(text));
                }
                catch (Exception ex)
                {
                    _log.Write("status read failed " + path + ": " + ex.Message);
                }
            }
            return StatusSelection.Freshest(found);
        }

        public Task<bool> ProbeAsync() => _protocol.ProbeAsync();

        // spawn if unreachable. autolaunch=0 in [player] opts out
        // unless forced (options/tray start button). respawn
        // policy (oz dec 14 restart audit): exponential backoff
        // on crash loops, never spawn a duplicate while our
        // spawned process is still alive (alive-but-unanswering
        // = wedged, a second daemon just exits port-busy and
        // reads as another restart), every spawn/exit logged
        // with reason + uptime, daemon stderr captured to
        // laplaya-daemon-stderr.log (panics used to vanish).
        public async Task<bool> EnsureRunningAsync(bool force = false,
            string reason = "wpf-autolaunch")
        {
            if (await _protocol.ProbeAsync().ConfigureAwait(false))
            {
                _backoff.RecordStable();
                return true;
            }
            if (!force && !_ini.Current.AutolaunchDaemon) return false;

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (await _protocol.ProbeAsync().ConfigureAwait(false))
                {
                    _backoff.RecordStable();
                    return true;
                }
                if (_spawned != null && !_spawned.HasExited)
                {
                    _log.Write("daemon pid " + _spawned.Id +
                        " alive but protocol unanswering; not spawning " +
                        "a duplicate (wedged daemon, see logs)");
                    return false;
                }
                var now = DateTime.UtcNow;
                if (!_backoff.CanSpawn(now, force))
                {
                    _log.Write("respawn backing off: " +
                        _backoff.ConsecutiveFailures +
                        " consecutive failed/short-lived spawns, next " +
                        "attempt in " +
                        Math.Ceiling(_backoff.Remaining(now).TotalSeconds) +
                        "s (options > daemon start forces)");
                    return false;
                }
                var exe = ResolveDaemonPath();
                if (!File.Exists(exe))
                {
                    _log.Write("daemon exe not found: " + exe);
                    return false;
                }
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = exe,
                        Arguments = "daemon",
                        WorkingDirectory = Path.GetDirectoryName(exe) ?? _ini.BaseDir,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    };
                    psi.Environment["LAPLAYA_BOOT_REASON"] = reason;
                    psi.Environment["LAPLAYA_SPAWNED_BY"] = "wpf";
                    _expectExit = false;
                    _spawned = Process.Start(psi);
                    _spawnedAtUtc = DateTime.UtcNow;
                    if (_spawned != null)
                    {
                        WatchSpawned(_spawned, reason);
                        _log.Write("spawned daemon pid " + _spawned.Id +
                            ": " + exe + " daemon reason=" + reason);
                    }
                }
                catch (Exception ex)
                {
                    _log.Error("spawning daemon " + exe, ex);
                    _backoff.RecordFailure(DateTime.UtcNow);
                    return false;
                }
            }
            finally { _gate.Release(); }

            for (int i = 0; i < 25; i++)
            {
                await Task.Delay(200).ConfigureAwait(false);
                if (await _protocol.ProbeAsync().ConfigureAwait(false))
                    return true;
                if (_spawned != null && _spawned.HasExited) break;
            }
            _log.Write("daemon spawned but protocol still unreachable on port " +
                _ini.Current.ControlPort);
            return false;
        }

        // capture daemon stdout/stderr (panic stacks!) and log
        // the exit with code + uptime + expected-or-crash.
        private void WatchSpawned(Process proc, string reason)
        {
            void Capture(System.IO.StreamReader reader, string tag)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        string? line;
                        while ((line = await reader.ReadLineAsync()
                                   .ConfigureAwait(false)) != null)
                        {
                            lock (_stderrGate)
                            {
                                try
                                {
                                    Directory.CreateDirectory(
                                        _ini.Current.CacheDir);
                                    File.AppendAllText(DaemonStderrPath,
                                        "[" + DateTime.UtcNow.ToString(
                                            "yyyy-MM-ddTHH:mm:ss.fffZ") +
                                        "] [" + tag + "] " + line + "\n");
                                }
                                catch { /* capture must not crash ui */ }
                            }
                        }
                    }
                    catch { /* pipe closed on exit */ }
                });
            }
            Capture(proc.StandardOutput, "stdout");
            Capture(proc.StandardError, "stderr");
            proc.EnableRaisingEvents = true;
            proc.Exited += (_, _) =>
            {
                try
                {
                    var exitedUtc = DateTime.UtcNow;
                    double uptime = (exitedUtc - _spawnedAtUtc).TotalSeconds;
                    bool crashLoop = _backoff.RecordExit(
                        _spawnedAtUtc, exitedUtc, _expectExit);
                    _log.Write("daemon exited pid " + proc.Id +
                        " code=" + SafeExitCode(proc) +
                        " uptime=" + Math.Round(uptime) + "s" +
                        " boot_reason=" + reason +
                        (_expectExit
                            ? " expected (stop/kill/restart)"
                            : " UNEXPECTED (crash or external kill)") +
                        (crashLoop
                            ? "; respawn backoff now " +
                              Math.Round(_backoff.Remaining(exitedUtc)
                                  .TotalSeconds) + "s"
                            : ""));
                }
                catch (Exception ex)
                {
                    _log.Error("daemon exit watcher", ex);
                }
            };
        }

        private static string SafeExitCode(Process proc)
        {
            try { return proc.ExitCode.ToString(); }
            catch { return "?"; }
        }

        public async Task<bool> StopAsync(string reason = "wpf-stop")
        {
            _expectExit = true;
            // preferred: protocol shutdown verb
            var resp = await _protocol.SendAsync("shutdown",
                new System.Text.Json.Nodes.JsonObject
                    { ["reason"] = reason }).ConfigureAwait(false);
            if (resp.Ok && await WaitDownAsync().ConfigureAwait(false))
            {
                _log.Write("daemon stopped via shutdown verb");
                return true;
            }
            // fallback: driver verb
            var (code, _, _) = await RunVerbAsync("stop-daemon", 5).ConfigureAwait(false);
            if (code == 0 && await WaitDownAsync().ConfigureAwait(false))
            {
                _log.Write("daemon stopped via stop-daemon verb");
                return true;
            }
            // last resort: kill by exe name/path. never ourselves:
            // this process is laplaya-wpf.exe, the daemon laplaya.exe.
            bool killed = KillDaemonProcesses();
            if (killed) await WaitDownAsync().ConfigureAwait(false);
            return killed || !await _protocol.ProbeAsync().ConfigureAwait(false);
        }

        private async Task<bool> WaitDownAsync()
        {
            for (int i = 0; i < 15; i++)
            {
                if (!await _protocol.ProbeAsync().ConfigureAwait(false)) return true;
                await Task.Delay(200).ConfigureAwait(false);
            }
            return false;
        }

        private bool KillDaemonProcesses()
        {
            bool any = false;
            try
            {
                if (_spawned != null && !_spawned.HasExited)
                {
                    _spawned.Kill(entireProcessTree: true);
                    any = true;
                }
            }
            catch (Exception ex) { _log.Error("killing spawned daemon", ex); }

            var exe = ResolveDaemonPath();
            var name = Path.GetFileNameWithoutExtension(exe);
            if (string.IsNullOrEmpty(name) ||
                string.Equals(name, "laplaya-wpf", StringComparison.OrdinalIgnoreCase))
                return any;
            try
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (proc.Id == Environment.ProcessId) continue;
                        string? path = null;
                        try { path = proc.MainModule?.FileName; } catch { }
                        if (path != null &&
                            !string.Equals(path, exe, StringComparison.OrdinalIgnoreCase))
                            continue;
                        proc.Kill(entireProcessTree: true);
                        any = true;
                        _log.Write("killed daemon pid " + proc.Id);
                    }
                    catch (Exception ex)
                    {
                        _log.Error("killing daemon process", ex);
                    }
                    finally { proc.Dispose(); }
                }
            }
            catch (Exception ex)
            {
                _log.Error("enumerating daemon processes", ex);
            }
            return any;
        }

        // kill means kill (ctrl+alt+win+x): ask nicely once via the
        // shutdown verb, give it a brief moment, then kill the
        // process. no long wait-down loops -- the caller quits the
        // ui right after regardless of the result.
        public async Task<bool> KillAsync()
        {
            _expectExit = true;
            var resp = await _protocol.SendAsync("shutdown",
                new System.Text.Json.Nodes.JsonObject
                    { ["reason"] = "wpf-kill" })
                .ConfigureAwait(false);
            if (resp.Ok)
            {
                for (int i = 0; i < 5; i++)
                {
                    if (!await _protocol.ProbeAsync().ConfigureAwait(false))
                    {
                        _log.Write("daemon killed via shutdown verb");
                        return true;
                    }
                    await Task.Delay(200).ConfigureAwait(false);
                }
            }
            bool killed = KillDaemonProcesses();
            if (killed) _log.Write("daemon killed by process kill");
            return killed ||
                !await _protocol.ProbeAsync().ConfigureAwait(false);
        }

        public async Task<bool> RestartAsync()
        {
            _log.Write("daemon restart requested (options)");
            await StopAsync("wpf-restart").ConfigureAwait(false);
            await Task.Delay(300).ConfigureAwait(false);
            return await EnsureRunningAsync(force: true,
                reason: "wpf-restart").ConfigureAwait(false);
        }

        // driver verbs: status, reset-auth, config-path,
        // auth-status, health, stop-daemon. older daemons may not
        // know all of them; callers treat failure as "unavailable".
        public async Task<(int ExitCode, string Stdout, string Stderr)> RunVerbAsync(
            string verb, int timeoutSeconds = 10)
        {
            var exe = ResolveDaemonPath();
            if (!File.Exists(exe))
                return (-1, "", "daemon exe not found: " + exe);
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = verb,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? _ini.BaseDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using var proc = Process.Start(psi);
                if (proc == null) return (-1, "", "could not start " + exe);
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                using var cts = new CancellationTokenSource(
                    TimeSpan.FromSeconds(timeoutSeconds));
                try
                {
                    await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return (-1, "", "timed out: laplaya.exe " + verb);
                }
                var stdout = await stdoutTask.ConfigureAwait(false);
                var stderr = await stderrTask.ConfigureAwait(false);
                return (proc.ExitCode, stdout.Trim(), stderr.Trim());
            }
            catch (Exception ex)
            {
                _log.Error("running laplaya.exe " + verb, ex);
                return (-1, "", ex.Message);
            }
        }

        public async Task<string> StatusTextAsync()
        {
            bool up = await _protocol.ProbeAsync().ConfigureAwait(false);
            var status = await ReadStatusAsync().ConfigureAwait(false);
            var parts = new System.Collections.Generic.List<string>();
            parts.Add(up
                ? "daemon up on 127.0.0.1:" + _ini.Current.ControlPort
                : "daemon unreachable on 127.0.0.1:" + _ini.Current.ControlPort);
            if (status?.UpdatedAt != null)
            {
                var age = DateTimeOffset.Now - status.UpdatedAt.Value;
                parts.Add("status file " + Math.Max(0, (int)age.TotalSeconds) + "s old");
            }
            else
            {
                parts.Add("no status file yet");
            }
            if (status != null && status.ApiError != "")
                parts.Add("api error: " + status.ApiError);
            var (code, stdout, _) = await RunVerbAsync("status", 4).ConfigureAwait(false);
            if (code == 0 && stdout != "") parts.Add(stdout);
            return string.Join("\n", parts);
        }
    }
}
