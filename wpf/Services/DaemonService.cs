using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Laplaya.Core;

namespace LaplayaWpf.Services
{
    // owns the daemon lifecycle from the ui side:
    // casu-daemon.exe beside casu-deck.exe (or [config]
    // daemon_path), spawned hidden as `casu-daemon.exe
    // daemon`, stopped via the protocol shutdown verb
    // (driver stop-daemon, then kill, as fallbacks).
    // legacy laplaya.exe (pre dec 26 2026 rename) still
    // resolves when the new name is absent, so an install
    // whose daemon component hasn't updated yet keeps
    // working; the new name wins when both exist.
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
                var configured = Path.IsPathRooted(raw)
                    ? raw
                    : Path.Combine(_ini.BaseDir, raw);
                // rename migration: daemon_path naming the
                // legacy exe -- follow it to casu-daemon.exe
                // beside the configured path when present
                // (new name wins, same as beside-shell), or
                // beside the shell when the legacy file was
                // retired and no sibling landed.
                if (string.Equals(
                        Path.GetFileName(configured),
                        AppIdentity.LegacyDaemonExeName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    var sibling = Path.Combine(
                        Path.GetDirectoryName(configured) ?? "",
                        AppIdentity.DaemonExeName);
                    if (File.Exists(sibling)) return sibling;
                    if (!File.Exists(configured))
                    {
                        var besideNew = Path.Combine(
                            _ini.BaseDir,
                            AppIdentity.DaemonExeName);
                        if (File.Exists(besideNew))
                            return besideNew;
                    }
                }
                return configured;
            }
            foreach (var name in new[]
                     {
                         AppIdentity.DaemonExeName,
                         AppIdentity.LegacyDaemonExeName,
                     })
            {
                var beside = Path.Combine(_ini.BaseDir, name);
                if (File.Exists(beside)) return beside;
            }
            var parent = Directory.GetParent(_ini.BaseDir)?.FullName;
            if (parent != null)
                foreach (var name in new[]
                         {
                             AppIdentity.DaemonExeName,
                             AppIdentity.LegacyDaemonExeName,
                         })
                {
                    var above = Path.Combine(parent, name);
                    if (File.Exists(above)) return above;
                }
            // for error messages
            return Path.Combine(_ini.BaseDir,
                AppIdentity.DaemonExeName);
        }

        public string DaemonLogPath =>
            Path.Combine(_ini.Current.CacheDir, "laplaya-daemon.log");
        public string DaemonStderrPath =>
            Path.Combine(_ini.Current.CacheDir, "laplaya-daemon-stderr.log");
        public string BootHistoryPath =>
            Path.Combine(_ini.Current.CacheDir, "laplaya-daemon-boots.jsonl");

        public string StatusFilePath =>
            Path.Combine(_ini.Current.CacheDir, "laplaya-status.json");

        // canonical status read (oz dec 14 flicker round 3):
        // the protocol `status` verb first -- socket polls can
        // only reach the daemon holding the control port. the
        // status FILE is a fallback at exactly one canonical
        // path (cache_dir); beside-exe candidates are gone,
        // they were stale-shadow bait. a retired ps1 daemon
        // was still writing that file empty ~1/s (and 401-
        // spamming the api with a dead token): if the file
        // shows a legacy foreign snapshot (no boot_id/seq)
        // while the socket daemon is up, say so in the log,
        // throttled, with the kill instructions.
        private DateTime _lastForeignWarn = DateTime.MinValue;

        public async Task<StatusSnapshot?> ReadStatusAsync()
        {
            var resp = await _protocol.SendAsync("status", quiet: true)
                .ConfigureAwait(false);
            if (resp.Ok)
            {
                var snap = StatusSnapshot.Parse(resp.Raw);
                if (snap != null && snap.BootId != "")
                    return snap;
                // older go daemon without the status verb answers
                // plain {"ok":true}: fall through to the file
            }
            return await ReadStatusFileAsync().ConfigureAwait(false);
        }

        private async Task<StatusSnapshot?> ReadStatusFileAsync()
        {
            try
            {
                var path = StatusFilePath;
                if (!File.Exists(path)) return null;
                string text;
                using (var fs = new FileStream(path, FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(fs))
                {
                    text = await reader.ReadToEndAsync()
                        .ConfigureAwait(false);
                }
                var snap = StatusSnapshot.Parse(text);
                if (snap != null && snap.IsLegacyForeign &&
                    snap.UpdatedAt != null &&
                    DateTimeOffset.Now - snap.UpdatedAt.Value <
                        TimeSpan.FromSeconds(10) &&
                    DateTime.Now - _lastForeignWarn >
                        TimeSpan.FromMinutes(5))
                {
                    _lastForeignWarn = DateTime.Now;
                    _log.Write("WARNING: status file is being written " +
                        "by a retired daemon (no boot_id/seq -- ps1 or " +
                        "rust era). it clears the queue/now-playing " +
                        "display and may spam api 401s. kill it: task " +
                        "manager > powershell.exe running " +
                        "laplaya-daemon.ps1 (or laplaya-ui.ps1), and " +
                        "remove any startup shortcut to " +
                        "run-laplaya.bat/laplaya-ui.ps1. the go daemon " +
                        "is the only supported daemon now.");
                }
                return snap;
            }
            catch (Exception ex)
            {
                _log.Write("status read failed " + StatusFilePath +
                    ": " + ex.Message);
                return null;
            }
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
            // supervisor: daemon lifecycle is the
            // supervisor's (spawned supervised or
            // adopted in-process); autolaunch from the
            // shell would double-own spawn/restart.
            // manual force (options start) still works.
            if (!force &&
                Laplaya.Core.SupervisorMode.IsSupervised())
                return false;

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (await _protocol.ProbeAsync().ConfigureAwait(false))
                {
                    _backoff.RecordStable();
                    return true;
                }
                // protocol down but daemon process(es) alive =
                // wedged daemon or orphan holder from a previous
                // shell (running laplaya.exe.old-<build> after an
                // in-place update). spawning a duplicate just
                // collides on the control port and reads as
                // "daemon did not come up" (oz dec 26 2026).
                // autolaunch never kills; a forced start (tray /
                // options / restart) is oz saying start, so it
                // kill-escalates the wedge first.
                var wedged = FindDaemonProcesses();
                if (wedged.Count > 0)
                {
                    var pids = string.Join(",",
                        wedged.ConvertAll(w => w.Pid.ToString()));
                    if (!force)
                    {
                        WarnWedgedThrottled(pids);
                        DisposeAll(wedged);
                        return false;
                    }
                    _log.Write("forced start: protocol down but " +
                        "daemon pid(s) " + pids + " alive (wedged); " +
                        "killing before spawn");
                    _expectExit = true;
                    var wedgedPids = wedged.ConvertAll(w => w.Pid);
                    KillProcesses(wedged);
                    if (!await WaitPidsGoneAsync(wedgedPids, 5)
                            .ConfigureAwait(false))
                    {
                        _log.Write("forced start: wedged daemon " +
                            "pid(s) " + pids + " still alive after " +
                            "kill; not spawning a duplicate");
                        return false;
                    }
                    if (await _protocol.ProbeAsync().ConfigureAwait(false))
                        return true;
                }
                var rcfg = _ini.Current;
                _backoff.BaseDelay = TimeSpan.FromSeconds(
                    rcfg.RespawnBaseSecs);
                _backoff.MaxDelay = TimeSpan.FromSeconds(
                    rcfg.RespawnMaxSecs);
                _backoff.StableAfter = TimeSpan.FromSeconds(
                    rcfg.RespawnStableSecs);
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

            // wall-clock budget, short probes: a daemon that
            // accepts tcp but never replies (wedged brain
            // behind the holder) burned the full 2s protocol
            // timeout per probe, 25 probes = ~55s of "did not
            // come up" before anyone could act (oz dec 26).
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(200).ConfigureAwait(false);
                if (await _protocol.ProbeAsync(
                        timeoutOverride: TimeSpan.FromMilliseconds(500))
                        .ConfigureAwait(false))
                    return true;
                if (_spawned != null && _spawned.HasExited) break;
            }
            _log.Write("daemon spawned but protocol still unreachable on port " +
                _ini.Current.ControlPort +
                (_spawned != null && !_spawned.HasExited
                    ? " (pid " + _spawned.Id +
                      " alive but unanswering -- wedged; " +
                      "daemon stop/restart kill-escalates)"
                    : ""));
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

        // stop, verified (oz dec 26 2026 wedge): success means
        // protocol down AND no daemon process alive -- never
        // probe alone. a wedged brain probes down while the
        // holder (laplaya.exe.old-<build> after an in-place
        // update) still owns the control port; the old code
        // found nothing to kill by exact path/name and
        // returned killed||!probe = true, so manual stop and
        // update-install both "stopped" a daemon that was
        // still there, and the next spawn collided with it.
        // escalation: shutdown verb (holder intercepts it
        // even with a wedged brain) with a drain-sized grace,
        // driver stop-daemon, then kill every matching
        // process tree, twice, verifying pids actually exit.
        public async Task<bool> StopAsync(string reason = "wpf-stop")
        {
            _expectExit = true;
            var before = FindDaemonProcesses();
            var beforePids = before.ConvertAll(w => w.Pid);
            DisposeAll(before);
            bool probeUp = await _protocol.ProbeAsync(
                timeoutOverride: TimeSpan.FromMilliseconds(500))
                .ConfigureAwait(false);
            _log.Write("daemon stop requested reason=" + reason +
                " probe=" + (probeUp ? "up" : "down") +
                " daemon pid(s)=" +
                (beforePids.Count == 0
                    ? "none" : string.Join(",", beforePids)));
            if (!probeUp && beforePids.Count == 0)
            {
                _log.Write("daemon already stopped");
                return true;
            }

            // preferred: protocol shutdown verb. grace covers
            // holder drain (10s default) + brain stop kill-wait.
            var resp = await _protocol.SendAsync("shutdown",
                new System.Text.Json.Nodes.JsonObject
                    { ["reason"] = reason }).ConfigureAwait(false);
            if (resp.Ok)
            {
                if (await WaitStoppedAsync(15).ConfigureAwait(false))
                {
                    _log.Write("daemon stopped via shutdown verb");
                    return true;
                }
                _log.Write("daemon shutdown verb accepted but " +
                    "still alive after grace; escalating to kill");
            }
            else
            {
                // fallback: driver verb (same shutdown, other
                // door -- covers a shell-side protocol config
                // drift the driver does not share)
                var (code, _, _) = await RunVerbAsync(
                    "stop-daemon", 5).ConfigureAwait(false);
                if (code == 0 &&
                    await WaitStoppedAsync(5).ConfigureAwait(false))
                {
                    _log.Write("daemon stopped via stop-daemon verb");
                    return true;
                }
                _log.Write("daemon shutdown verb failed (" +
                    resp.Error + "); escalating to kill");
            }

            bool stopped = await KillEscalateAsync()
                .ConfigureAwait(false);
            _log.Write(stopped
                ? "daemon stopped via kill escalation"
                : "daemon stop FAILED: process(es) still alive " +
                  "after kill escalation");
            return stopped;
        }

        // kill means kill (ctrl+alt+win+x): ask nicely once via
        // the shutdown verb, brief moment, then kill. caller
        // quits the ui right after regardless; still verify
        // processes, not just probe, before claiming it.
        public async Task<bool> KillAsync()
        {
            _expectExit = true;
            var resp = await _protocol.SendAsync("shutdown",
                new System.Text.Json.Nodes.JsonObject
                    { ["reason"] = "wpf-kill" })
                .ConfigureAwait(false);
            if (resp.Ok &&
                await WaitStoppedAsync(2).ConfigureAwait(false))
            {
                _log.Write("daemon killed via shutdown verb");
                return true;
            }
            bool stopped = await KillEscalateAsync()
                .ConfigureAwait(false);
            _log.Write(stopped
                ? "daemon killed by process kill"
                : "daemon kill FAILED: process(es) still alive");
            return stopped;
        }

        public async Task<bool> RestartAsync()
        {
            _log.Write("daemon restart requested (options)");
            bool stopped = await StopAsync("wpf-restart")
                .ConfigureAwait(false);
            if (!stopped)
                _log.Write("daemon restart: stop did not verify; " +
                    "forced start kill-escalates any wedge");
            await Task.Delay(300).ConfigureAwait(false);
            return await EnsureRunningAsync(force: true,
                reason: "wpf-restart").ConfigureAwait(false);
        }

        // stopped = probe down and no daemon process alive.
        // wall-clock budget with short probes; a wedged
        // accept-but-never-reply daemon must not stretch
        // each poll to the 2s protocol timeout.
        private async Task<bool> WaitStoppedAsync(double budgetSecs)
        {
            var deadline = DateTime.UtcNow.AddSeconds(budgetSecs);
            var lastScan = DateTime.MinValue;
            while (true)
            {
                bool probeUp = await _protocol.ProbeAsync(
                    timeoutOverride: TimeSpan.FromMilliseconds(500))
                    .ConfigureAwait(false);
                // process scan is a full enumeration; once a
                // second is plenty during a drain grace.
                if (!probeUp &&
                    DateTime.UtcNow - lastScan >=
                        TimeSpan.FromSeconds(1))
                {
                    lastScan = DateTime.UtcNow;
                    var left = FindDaemonProcesses();
                    int count = left.Count;
                    DisposeAll(left);
                    if (count == 0) return true;
                }
                if (DateTime.UtcNow >= deadline)
                {
                    // final verdict scan, throttle or not
                    if (probeUp) return false;
                    var left = FindDaemonProcesses();
                    int count = left.Count;
                    DisposeAll(left);
                    return count == 0;
                }
                await Task.Delay(250).ConfigureAwait(false);
            }
        }

        // kill every matching daemon process tree, verify
        // exit, rescan once (a brain can outlive its holder
        // briefly; a holder can respawn nothing, but the
        // rescan is cheap and the claim must be earned).
        private async Task<bool> KillEscalateAsync()
        {
            for (int pass = 1; pass <= 2; pass++)
            {
                var found = FindDaemonProcesses();
                if (found.Count == 0)
                    return !await _protocol.ProbeAsync(
                        timeoutOverride:
                            TimeSpan.FromMilliseconds(500))
                        .ConfigureAwait(false);
                var pids = found.ConvertAll(w => w.Pid);
                _log.Write("kill escalation pass " + pass +
                    ": daemon pid(s) " + string.Join(",", pids));
                KillProcesses(found);
                if (await WaitPidsGoneAsync(pids, 5)
                        .ConfigureAwait(false))
                    return await WaitStoppedAsync(3)
                        .ConfigureAwait(false);
            }
            var left = FindDaemonProcesses();
            var leftPids = left.ConvertAll(w => w.Pid);
            DisposeAll(left);
            if (leftPids.Count > 0)
                _log.Write("kill escalation: pid(s) " +
                    string.Join(",", leftPids) + " still alive");
            return leftPids.Count == 0;
        }

        private sealed class DaemonProc
        {
            public int Pid;
            public string Path = "";
            public Process Proc = null!;
            public bool IsSpawned;
        }

        // every process running the daemon exe, its .bak, or
        // a rename-aside of it (holder after in-place update),
        // plus our spawned handle even if its path is
        // unreadable. full scan: process name alone misses
        // laplaya.exe.old-<build>, and stop is rare enough
        // to pay for certainty. caller disposes via
        // DisposeAll/KillProcesses.
        private List<DaemonProc> FindDaemonProcesses()
        {
            var exe = ResolveDaemonPath();
            var found = new List<DaemonProc>();
            var seen = new HashSet<int>();
            try
            {
                if (_spawned != null && !_spawned.HasExited &&
                    _spawned.Id != Environment.ProcessId)
                {
                    found.Add(new DaemonProc
                    {
                        Pid = _spawned.Id,
                        Path = exe + " (spawned)",
                        Proc = _spawned,
                        IsSpawned = true,
                    });
                    seen.Add(_spawned.Id);
                }
            }
            catch { /* spawned handle raced its exit */ }
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch (Exception ex)
            {
                _log.Error("enumerating processes", ex);
                return found;
            }
            foreach (var proc in all)
            {
                try
                {
                    if (proc.Id == Environment.ProcessId ||
                        seen.Contains(proc.Id))
                    {
                        proc.Dispose();
                        continue;
                    }
                    string? path = null;
                    try { path = proc.MainModule?.FileName; }
                    catch { /* system/elevated: not ours */ }
                    if (path == null ||
                        !DaemonProcessMatch.IsDaemonExePath(path, exe))
                    {
                        proc.Dispose();
                        continue;
                    }
                    found.Add(new DaemonProc
                    {
                        Pid = proc.Id, Path = path, Proc = proc,
                    });
                    seen.Add(proc.Id);
                }
                catch
                {
                    try { proc.Dispose(); } catch { }
                }
            }
            return found;
        }

        private void KillProcesses(List<DaemonProc> procs)
        {
            foreach (var dp in procs)
            {
                try
                {
                    if (!dp.Proc.HasExited)
                    {
                        dp.Proc.Kill(entireProcessTree: true);
                        _log.Write("killed daemon pid " + dp.Pid +
                            " (" + dp.Path + ")");
                    }
                }
                catch (Exception ex)
                {
                    _log.Error("killing daemon pid " + dp.Pid, ex);
                }
            }
            DisposeAll(procs);
        }

        private static void DisposeAll(List<DaemonProc> procs)
        {
            foreach (var dp in procs)
            {
                // never dispose the shared spawned handle;
                // WatchSpawned/exit logging still owns it.
                if (dp.IsSpawned) continue;
                try { dp.Proc.Dispose(); } catch { }
            }
            procs.Clear();
        }

        private async Task<bool> WaitPidsGoneAsync(
            List<int> pids, double budgetSecs)
        {
            var deadline = DateTime.UtcNow.AddSeconds(budgetSecs);
            while (true)
            {
                bool anyAlive = false;
                foreach (var pid in pids)
                {
                    try
                    {
                        using var proc = Process.GetProcessById(pid);
                        if (!proc.HasExited) anyAlive = true;
                    }
                    catch (ArgumentException) { /* gone */ }
                    catch { /* raced exit counts as gone-ish;
                               rescan decides */ }
                }
                if (!anyAlive) return true;
                if (DateTime.UtcNow >= deadline) return false;
                await Task.Delay(200).ConfigureAwait(false);
            }
        }

        private DateTime _lastWedgedWarn = DateTime.MinValue;

        private void WarnWedgedThrottled(string pids)
        {
            if (DateTime.Now - _lastWedgedWarn <
                    TimeSpan.FromMinutes(1))
                return;
            _lastWedgedWarn = DateTime.Now;
            _log.Write("daemon pid(s) " + pids +
                " alive but protocol unanswering; not spawning " +
                "a duplicate (wedged daemon -- daemon " +
                "stop/restart kill-escalates)");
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
                    return (-1, "", "timed out: " +
                        Path.GetFileName(exe) + " " + verb);
                }
                var stdout = await stdoutTask.ConfigureAwait(false);
                var stderr = await stderrTask.ConfigureAwait(false);
                return (proc.ExitCode, stdout.Trim(), stderr.Trim());
            }
            catch (Exception ex)
            {
                _log.Error("running " +
                    Path.GetFileName(ResolveDaemonPath()) +
                    " " + verb, ex);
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
