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
        private DateTime _lastSpawnAttempt = DateTime.MinValue;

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
        // unless forced (options/tray start button). spawn attempts
        // are rate-limited so a crashing daemon is not respawn-looped.
        public async Task<bool> EnsureRunningAsync(bool force = false)
        {
            if (await _protocol.ProbeAsync().ConfigureAwait(false)) return true;
            if (!force && !_ini.Current.AutolaunchDaemon) return false;

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (await _protocol.ProbeAsync().ConfigureAwait(false)) return true;
                if (!force && DateTime.Now - _lastSpawnAttempt < TimeSpan.FromSeconds(15))
                    return false;
                _lastSpawnAttempt = DateTime.Now;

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
                    };
                    _spawned = Process.Start(psi);
                    _log.Write("spawned daemon: " + exe + " daemon");
                }
                catch (Exception ex)
                {
                    _log.Error("spawning daemon " + exe, ex);
                    return false;
                }
            }
            finally { _gate.Release(); }

            for (int i = 0; i < 25; i++)
            {
                await Task.Delay(200).ConfigureAwait(false);
                if (await _protocol.ProbeAsync().ConfigureAwait(false)) return true;
            }
            _log.Write("daemon spawned but protocol still unreachable on port " +
                _ini.Current.ControlPort);
            return false;
        }

        public async Task<bool> StopAsync()
        {
            // preferred: protocol shutdown verb
            var resp = await _protocol.SendAsync("shutdown").ConfigureAwait(false);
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
            var resp = await _protocol.SendAsync("shutdown")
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
            await StopAsync().ConfigureAwait(false);
            await Task.Delay(300).ConfigureAwait(false);
            return await EnsureRunningAsync(force: true).ConfigureAwait(false);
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
