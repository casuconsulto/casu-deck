using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CasuDeck.Contracts;

namespace Laplaya.Core.Hub.Modules
{
    // declared module dependencies with host
    // lifecycle (contract v16, oz dec 25 2026):
    // modules declare sidecar/daemon processes;
    // the host starts them before Activate,
    // restarts them on any exit while the
    // generation runs (clean exit 0 included --
    // drain is the only requested stop), kills
    // them at drain/unload.
    // supervision is the host's job, never each
    // module hand-rolling spawn/attach -- first
    // consumer la.logos (go brain sidecar behind
    // loopback endpoints; the deck module declares
    // it, the host supervises it).
    //
    // the process seam is an interface so core
    // tests pin the lifecycle (start / crash /
    // restart cap / kill-on-drain) with a fake
    // process, no real exe. the real launcher is
    // System.Diagnostics.Process: no shell, args
    // verbatim, stdin pipe (EOF = graceful stop
    // request), stderr -> deck log prefixed,
    // stdout drained + discarded so a chatty
    // sidecar never blocks on a full pipe (and
    // content never rides the log: sidecars must
    // not log content to stderr either).

    public interface ISidecarProcess : IDisposable
    {
        int Pid { get; }
        bool HasExited { get; }
        int? ExitCode { get; }
        event Action? Exited;
        // graceful stop request: close stdin (EOF).
        void RequestStop();
        bool WaitForExit(TimeSpan timeout);
        // hard stop: whole process tree.
        void KillTree();
    }

    public interface ISidecarLauncher
    {
        ISidecarProcess Start(
            ModuleDependencyDescriptor dependency,
            string moduleId, int generation,
            string artifactDir,
            Action<string> stderrLine);
    }

    public sealed class ProcessSidecarLauncher :
        ISidecarLauncher
    {
        public ISidecarProcess Start(
            ModuleDependencyDescriptor dependency,
            string moduleId, int generation,
            string artifactDir,
            Action<string> stderrLine)
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(artifactDir,
                    dependency.Executable),
                WorkingDirectory = artifactDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in dependency.Args ??
                     Array.Empty<string>())
                psi.ArgumentList.Add(arg);
            psi.Environment["CASU_DECK_MODULE_ID"] =
                moduleId;
            psi.Environment["CASU_DECK_DEPENDENCY_ID"] =
                dependency.Id;
            psi.Environment["CASU_DECK_GENERATION"] =
                generation.ToString();
            var process = new Process
            {
                StartInfo = psi,
                EnableRaisingEvents = true,
            };
            var wrapped = new RealSidecarProcess(process);
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null) stderrLine(e.Data);
            };
            // stdout drained + discarded (see header)
            process.OutputDataReceived += (_, _) => { };
            if (!process.Start())
                throw new InvalidOperationException(
                    "process start returned false for " +
                    dependency.Executable);
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();
            return wrapped;
        }

        private sealed class RealSidecarProcess :
            ISidecarProcess
        {
            private readonly Process _process;
            public event Action? Exited;

            public RealSidecarProcess(Process process)
            {
                _process = process;
                _process.Exited += (_, _) =>
                    Exited?.Invoke();
            }

            public int Pid
            {
                get
                {
                    try { return _process.Id; }
                    catch { return 0; }
                }
            }

            public bool HasExited
            {
                get
                {
                    try { return _process.HasExited; }
                    catch { return true; }
                }
            }

            public int? ExitCode
            {
                get
                {
                    try
                    {
                        return _process.HasExited
                            ? _process.ExitCode
                            : (int?)null;
                    }
                    catch { return null; }
                }
            }

            public void RequestStop()
            {
                try
                {
                    _process.StandardInput.Close();
                }
                catch { /* already gone */ }
            }

            public bool WaitForExit(TimeSpan timeout)
            {
                try
                {
                    return _process.WaitForExit(
                        (int)Math.Max(0,
                            timeout.TotalMilliseconds));
                }
                catch { return true; }
            }

            public void KillTree()
            {
                try
                {
                    if (!_process.HasExited)
                        _process.Kill(
                            entireProcessTree: true);
                }
                catch { /* raced exit */ }
            }

            public void Dispose()
            {
                try { _process.Dispose(); }
                catch { }
            }
        }
    }

    // one declared dependency of one generation,
    // supervised. thread-safe; exit/restart work
    // runs on process-event + delay threads, state
    // reads are snapshots. Stop is synchronous and
    // bounded (StopTimeoutMs + kill wait) because
    // drain is synchronous -- a sidecar that
    // honours stdin EOF stops in milliseconds.
    public sealed class ModuleDependencySupervisor :
        IDisposable
    {
        private readonly string _moduleId;
        private readonly int _generation;
        private readonly ModuleDependencyDescriptor
            _dependency;
        private readonly string _artifactDir;
        private readonly ISidecarLauncher _launcher;
        private readonly Action<string> _log;
        // la.logia structured seam, same shape as
        // ModuleHost.Options.LogStructured: (kind,
        // message, fields, module, level,
        // correlation_id). null = text log only.
        // sidecar death used to be a plain text line
        // at inferred info level ("exited -9;
        // restarting..."), invisible to error
        // routing and the toast rule -- the kill
        // test's silent-death leg.
        private readonly Action<string, string,
            Dictionary<string, object?>, string, string,
            string>? _logStructured;
        private readonly Action _changed;
        // last captured stderr lines, attached to
        // the exit entry: a sidecar that dies before
        // its logger initializes is still logged
        // with its last output (spec error trapping)
        private readonly List<string> _stderrTail =
            new List<string>();
        private readonly Func<TimeSpan, Task> _delay;
        private readonly Func<DateTimeOffset> _now;
        private readonly Func<string, string,
            string?>? _iniValue;

        private readonly object _gate = new object();
        private ISidecarProcess? _process;
        private string _state = "stopped";
        private int _restarts;
        private int? _lastExitCode;
        private string _lastError = "";
        private bool _stopping;
        private int _restartEpoch;
        private int _consecutiveCrashes;
        private DateTimeOffset _startedAt;
        private readonly List<DateTimeOffset>
            _restartTimes = new List<DateTimeOffset>();

        public ModuleDependencySupervisor(
            string moduleId, int generation,
            ModuleDependencyDescriptor dependency,
            string artifactDir,
            ISidecarLauncher launcher,
            Action<string> log, Action changed,
            Action<string, string,
                Dictionary<string, object?>, string,
                string, string>? logStructured = null,
            Func<TimeSpan, Task>? delay = null,
            Func<DateTimeOffset>? now = null,
            Func<string, string, string?>?
                iniValue = null)
        {
            _moduleId = moduleId;
            _generation = generation;
            _dependency = dependency;
            _artifactDir = artifactDir;
            _launcher = launcher;
            _log = log;
            _logStructured = logStructured;
            _changed = changed;
            _delay = delay ??
                (t => Task.Delay(t));
            _now = now ?? (() => DateTimeOffset.Now);
            _iniValue = iniValue;
        }

        // {ini:section.key[=default]} placeholders
        // resolve at every (re)start, so a settings
        // change applies on the next restart like
        // the module's own spawn did. unresolved
        // with no default = named start failure,
        // never a literal placeholder reaching the
        // sidecar.
        private bool ResolveArgs(
            out ModuleDependencyDescriptor resolved,
            out string error)
        {
            resolved = _dependency;
            error = "";
            var args = _dependency.Args ??
                Array.Empty<string>();
            bool any = false;
            foreach (var a in args)
                if (a.Contains("{ini:")) any = true;
            if (!any) return true;
            var outArgs = new string[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                int open;
                while ((open = arg.IndexOf("{ini:",
                           StringComparison.Ordinal))
                       >= 0)
                {
                    int close = arg.IndexOf('}',
                        open);
                    var inner = arg.Substring(
                        open + 5, close - open - 5);
                    var eq = inner.IndexOf('=');
                    var path = eq >= 0
                        ? inner.Substring(0, eq)
                        : inner;
                    var fallback = eq >= 0
                        ? inner.Substring(eq + 1)
                        : null;
                    int dot = path.IndexOf('.');
                    var value = _iniValue?.Invoke(
                        path.Substring(0, dot),
                        path.Substring(dot + 1));
                    if (string.IsNullOrEmpty(value))
                        value = fallback;
                    if (value == null)
                    {
                        error = "dependency " +
                            _dependency.Id +
                            " arg placeholder {ini:" +
                            path + "} unresolved " +
                            "(no ini value, no " +
                            "default)";
                        return false;
                    }
                    arg = arg.Substring(0, open) +
                        value +
                        arg.Substring(close + 1);
                }
                outArgs[i] = arg;
            }
            resolved = new ModuleDependencyDescriptor
            {
                Id = _dependency.Id,
                Executable = _dependency.Executable,
                Sha256 = _dependency.Sha256,
                Args = outArgs,
                HealthUrl = _dependency.HealthUrl,
                Required = _dependency.Required,
                Restart = _dependency.Restart,
                MaxRestarts = _dependency.MaxRestarts,
                RestartWindowSeconds =
                    _dependency.RestartWindowSeconds,
                BackoffMs = _dependency.BackoffMs,
                StopTimeoutMs =
                    _dependency.StopTimeoutMs,
            };
            return true;
        }

        public string Id => _dependency.Id;
        public bool Required => _dependency.Required;

        public ModuleDependencyState Snapshot()
        {
            lock (_gate)
                return new ModuleDependencyState
                {
                    Id = _dependency.Id,
                    State = _state,
                    Pid = _process != null &&
                        !_process.HasExited
                        ? _process.Pid : 0,
                    Restarts = _restarts,
                    LastExitCode = _lastExitCode,
                    LastError = _lastError,
                };
        }

        // first start, before Activate. false +
        // named error on hash refusal / launch
        // failure; the host decides whether that
        // fails the swap (required) or degrades
        // (optional). a hash refusal is permanent
        // for this artifact: no restart loop.
        public bool Start(out string error)
        {
            lock (_gate)
            {
                _stopping = false;
                _state = "starting";
            }
            return StartInternal(out error,
                permanentOnHashFailure: true);
        }

        private bool StartInternal(out string error,
            bool permanentOnHashFailure)
        {
            error = "";
            var path = Path.Combine(_artifactDir,
                _dependency.Executable);
            if (!File.Exists(path))
            {
                error = "dependency " + _dependency.Id +
                    " executable missing: " +
                    _dependency.Executable;
                SetFailed(error);
                return false;
            }
            string actual;
            try
            {
                actual = ModuleManifest.Sha256OfFile(
                    path);
            }
            catch (Exception ex)
            {
                error = "dependency " + _dependency.Id +
                    " executable unreadable: " +
                    ex.Message;
                SetFailed(error);
                return false;
            }
            if (!string.Equals(actual,
                    _dependency.Sha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                error = "dependency " + _dependency.Id +
                    " sha256 mismatch for " +
                    _dependency.Executable +
                    " (declared " +
                    _dependency.Sha256.Substring(0,
                        Math.Min(12,
                            _dependency.Sha256.Length)) +
                    "…, file " +
                    actual.Substring(0, 12) +
                    "…); refusing to start";
                SetFailed(error);
                return false;
            }
            if (!ResolveArgs(out var resolved,
                    out error))
            {
                SetFailed(error);
                return false;
            }
            ISidecarProcess process;
            try
            {
                process = _launcher.Start(resolved,
                    _moduleId, _generation,
                    _artifactDir,
                    line =>
                    {
                        lock (_gate)
                        {
                            _stderrTail.Add(
                                Truncate(line));
                            if (_stderrTail.Count > 20)
                                _stderrTail.RemoveAt(0);
                        }
                        _log("module " + _moduleId +
                            " dependency " +
                            _dependency.Id + ": " +
                            Truncate(line));
                    });
            }
            catch (Exception ex)
            {
                error = "dependency " + _dependency.Id +
                    " start failed: " + ex.Message;
                SetFailed(error);
                return false;
            }
            bool stopping;
            lock (_gate)
            {
                stopping = _stopping;
                if (!stopping)
                {
                    _process = process;
                    _state = "running";
                    _startedAt = _now();
                    _lastError = "";
                }
            }
            if (stopping)
            {
                // generation drained while launching:
                // never leave an orphan sidecar
                try { process.RequestStop(); }
                catch { }
                if (!process.WaitForExit(
                        TimeSpan.FromMilliseconds(
                            Math.Max(0,
                                _dependency
                                    .StopTimeoutMs))))
                    process.KillTree();
                process.Dispose();
                error = "dependency " + _dependency.Id +
                    " start raced generation stop";
                return false;
            }
            process.Exited += () => OnExited(process);
            // exit may have raced the subscription
            if (process.HasExited) OnExited(process);
            _log("module " + _moduleId + " gen " +
                _generation + " dependency " +
                _dependency.Id + " running (pid " +
                process.Pid + ")");
            _changed();
            return true;
        }

        // one entry per trap event; the structured
        // seam also writes the human text line, so
        // never both. fields tag component=sidecar
        // (the spool producer is the shell) plus
        // dependency/generation/exit facts.
        private void LogEntry(string kind, string level,
            string message,
            Dictionary<string, object?>? extra = null)
        {
            if (_logStructured == null)
            {
                _log(message);
                return;
            }
            var fields = new Dictionary<string, object?>
            {
                ["component"] = "sidecar",
                ["dependency"] = _dependency.Id,
                ["generation"] = _generation,
            };
            if (extra != null)
                foreach (var kv in extra)
                    fields[kv.Key] = kv.Value;
            _logStructured(kind, message, fields,
                _moduleId, level, "");
        }

        private string StderrTailText()
        {
            lock (_gate)
                return string.Join("\n", _stderrTail);
        }

        private void OnExited(ISidecarProcess process)
        {
            int? exitCode;
            bool stopping;
            int pid = process.Pid;
            lock (_gate)
            {
                if (!ReferenceEquals(_process, process))
                    return; // stale generation of proc
                exitCode = process.ExitCode;
                _lastExitCode = exitCode;
                stopping = _stopping;
                _process = null;
                if (stopping)
                {
                    _state = "stopped";
                }
            }
            try { process.Dispose(); } catch { }
            if (stopping)
            {
                _changed();
                return;
            }
            var clean = exitCode == 0;
            var policy = (_dependency.Restart ?? "")
                .Trim().ToLowerInvariant();
            // an exit while the generation is active
            // is never a requested stop: drain sets
            // _stopping first (handled above). a clean
            // exit 0 is the overlap-handoff orphan --
            // the new shell's brain bind-conflicts
            // with the old shell's brain and exits 0,
            // on-failure read that as silent "stopped"
            // at info level, then the old shell
            // drained and killed the old brain:
            // active module, no brain, nothing named.
            // so on-failure restarts a clean exit like
            // a crash (same backoff + cap; cap
            // exhaustion is the named failed state +
            // fatal entry), and never lands in named
            // failed instead of silent stopped. the
            // clean-exit restart entry is warn, not
            // error: supervision absorbing an expected
            // handoff transient is not a crash, and
            // the cap path still toasts via fatal.
            var wantRestart = policy == "always" ||
                policy == "on-failure";
            var exitText = clean
                ? "clean exit 0 while module active"
                : "exited " +
                  (exitCode?.ToString() ?? "?");
            if (!wantRestart)
            {
                lock (_gate)
                {
                    _state = "failed";
                    _lastError = exitText +
                        "; restart policy " + policy;
                }
                LogEntry("sidecar.exit", "error",
                    "module " + _moduleId +
                    " dependency " + _dependency.Id +
                    " " + exitText +
                    " (restart policy " + policy +
                    ", not restarting)",
                    new Dictionary<string, object?>
                    {
                        ["exit_code"] = exitCode,
                        ["clean_exit"] = clean,
                        ["pid"] = pid,
                        ["restart_policy"] = policy,
                        ["restarting"] = false,
                        ["last_stderr"] =
                            StderrTailText(),
                    });
                _changed();
                return;
            }
            // the exit entry itself, before restart
            // bookkeeping: kill -9 lands error-level
            // and tagged even though supervision
            // recovers it a backoff later
            LogEntry("sidecar.exit",
                clean ? "warn" : "error",
                "module " + _moduleId +
                " dependency " + _dependency.Id +
                " " + exitText +
                " (restart policy " + policy +
                ", restarting)",
                new Dictionary<string, object?>
                {
                    ["exit_code"] = exitCode,
                    ["clean_exit"] = clean,
                    ["pid"] = pid,
                    ["restart_policy"] = policy,
                    ["restarting"] = true,
                    ["last_stderr"] = StderrTailText(),
                });
            ScheduleRestart(exitText);
        }

        private void ScheduleRestart(string reason)
        {
            int epoch;
            TimeSpan backoff;
            lock (_gate)
            {
                if (_stopping) return;
                var now = _now();
                // a run that survived the window
                // resets the crash streak + cap
                if (_startedAt != default &&
                    now - _startedAt >=
                    TimeSpan.FromSeconds(Math.Max(1,
                        _dependency
                            .RestartWindowSeconds)))
                {
                    _consecutiveCrashes = 0;
                    _restartTimes.Clear();
                }
                _consecutiveCrashes++;
                var windowStart = now -
                    TimeSpan.FromSeconds(Math.Max(1,
                        _dependency
                            .RestartWindowSeconds));
                _restartTimes.RemoveAll(
                    t => t < windowStart);
                if (_dependency.MaxRestarts > 0 &&
                    _restartTimes.Count >=
                    _dependency.MaxRestarts)
                {
                    _state = "failed";
                    _lastError = reason +
                        "; crash-loop cap hit (" +
                        _dependency.MaxRestarts +
                        " restarts in " +
                        _dependency
                            .RestartWindowSeconds +
                        "s); not restarting until " +
                        "the module reloads";
                    LogEntry("sidecar.crash-loop",
                        "fatal",
                        "module " + _moduleId +
                        " dependency " + _dependency.Id +
                        " " + _lastError,
                        new Dictionary<string, object?>
                        {
                            ["max_restarts"] =
                                _dependency.MaxRestarts,
                            ["last_stderr"] =
                                StderrTailText(),
                        });
                    _changed();
                    return;
                }
                _restartTimes.Add(now);
                _restarts++;
                _state = "restarting";
                _lastError = reason;
                epoch = ++_restartEpoch;
                var ms = Math.Max(0,
                    _dependency.BackoffMs) *
                    Math.Pow(2,
                        Math.Min(6,
                            _consecutiveCrashes - 1));
                backoff = TimeSpan.FromMilliseconds(
                    Math.Min(30000, ms));
            }
            _log("module " + _moduleId +
                " dependency " + _dependency.Id + " " +
                reason + "; restarting in " +
                (int)backoff.TotalMilliseconds +
                "ms (restart " + _restarts + ")");
            _changed();
            _ = _delay(backoff).ContinueWith(_ =>
            {
                lock (_gate)
                {
                    if (_stopping ||
                        epoch != _restartEpoch)
                        return;
                    _state = "starting";
                }
                if (!StartInternal(out var error,
                        permanentOnHashFailure: false))
                {
                    // launch/hash failure on restart
                    // counts like a crash, except a
                    // hash refusal is permanent for
                    // this artifact (bytes changed
                    // under a running generation)
                    if (error.Contains("sha256"))
                    {
                        _log("module " + _moduleId +
                            " dependency " +
                            _dependency.Id + " " +
                            error);
                        _changed();
                        return;
                    }
                    ScheduleRestart(error);
                }
            }, TaskScheduler.Default);
        }

        private void SetFailed(string error)
        {
            lock (_gate)
            {
                _state = "failed";
                _lastError = error;
            }
            LogEntry("sidecar.failed", "error",
                "module " + _moduleId +
                " dependency " + _dependency.Id +
                " failed: " + error);
            _changed();
        }

        // kill at drain/unload: graceful stdin EOF,
        // bounded wait, then kill the tree. cancels
        // any pending restart. idempotent.
        public void Stop()
        {
            ISidecarProcess? process;
            lock (_gate)
            {
                _stopping = true;
                _restartEpoch++;
                process = _process;
                _process = null;
                _state = "stopped";
            }
            if (process != null)
            {
                try { process.RequestStop(); }
                catch { }
                var timeout = TimeSpan.FromMilliseconds(
                    Math.Max(0,
                        _dependency.StopTimeoutMs));
                if (!process.WaitForExit(timeout))
                {
                    _log("module " + _moduleId +
                        " dependency " + _dependency.Id +
                        " ignored stdin EOF for " +
                        _dependency.StopTimeoutMs +
                        "ms; killing process tree");
                    process.KillTree();
                    process.WaitForExit(
                        TimeSpan.FromSeconds(2));
                }
                try { process.Dispose(); } catch { }
                _log("module " + _moduleId + " gen " +
                    _generation + " dependency " +
                    _dependency.Id + " stopped");
            }
            _changed();
        }

        public void Dispose() => Stop();

        private static string Truncate(string line) =>
            line.Length <= 500
                ? line
                : line.Substring(0, 500) + "…";
    }

    // declaration validation shared by manifest
    // parse + host stage: one shape, named
    // refusals. returns "" when valid.
    public static class ModuleDependencyValidation
    {
        public static string Validate(
            IReadOnlyList<ModuleDependencyDescriptor>
                dependencies)
        {
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var d in dependencies)
            {
                if (!ModuleManifest.IsValidId(d.Id ?? ""))
                    return "dependency id '" + d.Id +
                        "' invalid (lowercase letters, " +
                        "digits, '.', '-', '_')";
                if (!seen.Add(d.Id))
                    return "duplicate dependency id: " +
                        d.Id;
                if (string.IsNullOrEmpty(d.Executable) ||
                    Path.GetFileName(d.Executable) !=
                        d.Executable)
                    return "dependency " + d.Id +
                        " executable '" + d.Executable +
                        "' must be a plain file name " +
                        "beside the module assembly";
                if ((d.Sha256 ?? "").Length != 64)
                    return "dependency " + d.Id +
                        " sha256 missing or not 64 " +
                        "hex chars; refusing to start " +
                        "unhashed code";
                foreach (var c in d.Sha256!)
                {
                    bool hex = (c >= '0' && c <= '9') ||
                        (c >= 'a' && c <= 'f') ||
                        (c >= 'A' && c <= 'F');
                    if (!hex)
                        return "dependency " + d.Id +
                            " sha256 is not hex";
                }
                var policy = (d.Restart ?? "").Trim()
                    .ToLowerInvariant();
                if (policy != "always" &&
                    policy != "on-failure" &&
                    policy != "never")
                    return "dependency " + d.Id +
                        " restart '" + d.Restart +
                        "' unknown (always | " +
                        "on-failure | never)";
                if (d.MaxRestarts < 0 ||
                    d.RestartWindowSeconds < 0 ||
                    d.BackoffMs < 0 ||
                    d.StopTimeoutMs < 0)
                    return "dependency " + d.Id +
                        " restart/backoff/stop values " +
                        "must be >= 0";
                foreach (var arg in d.Args ??
                         Array.Empty<string>())
                {
                    if (arg == null)
                        return "dependency " + d.Id +
                            " has a null arg";
                    // {ini:section.key} /
                    // {ini:section.key=default}
                    // placeholders resolve from the
                    // deck ini at every (re)start
                    // (la.logos -model-dir/-python
                    // are settings, not artifact
                    // contents)
                    int open = arg.IndexOf("{ini:",
                        StringComparison.Ordinal);
                    while (open >= 0)
                    {
                        int close = arg.IndexOf('}',
                            open);
                        if (close < 0)
                            return "dependency " +
                                d.Id + " arg '" + arg +
                                "' has an unclosed " +
                                "{ini:...} placeholder";
                        var inner = arg.Substring(
                            open + 5,
                            close - open - 5);
                        var eq = inner.IndexOf('=');
                        var path = eq >= 0
                            ? inner.Substring(0, eq)
                            : inner;
                        if (!path.Contains("."))
                            return "dependency " +
                                d.Id + " arg '" + arg +
                                "' placeholder must " +
                                "be {ini:section.key}";
                        open = arg.IndexOf("{ini:",
                            close,
                            StringComparison.Ordinal);
                    }
                }
                if ((d.HealthUrl ?? "") != "")
                {
                    if (!Uri.TryCreate(d.HealthUrl,
                            UriKind.Absolute,
                            out var health) ||
                        (health.Scheme != "http" &&
                         health.Scheme != "https") ||
                        !health.IsLoopback)
                        return "dependency " + d.Id +
                            " health_url '" +
                            d.HealthUrl +
                            "' must be a loopback " +
                            "http(s) url";
                }
            }
            return "";
        }

        // code declaration vs manifest declaration:
        // the two carriers must agree, or the
        // generation is refused by name before
        // cutover (a module must not declare one
        // sidecar in the manifest the approver saw
        // and start another from code).
        public static string Compare(
            IReadOnlyList<ModuleDependencyDescriptor>
                fromCode,
            IReadOnlyList<ModuleDependencyDescriptor>
                fromManifest)
        {
            if (fromCode.Count != fromManifest.Count)
                return "module declares " +
                    fromCode.Count +
                    " dependencies in code but " +
                    "module.json declares " +
                    fromManifest.Count +
                    "; the two must agree";
            var byId = new Dictionary<string,
                ModuleDependencyDescriptor>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var d in fromManifest)
                byId[d.Id] = d;
            foreach (var code in fromCode)
            {
                if (!byId.TryGetValue(code.Id,
                        out var manifest))
                    return "dependency " + code.Id +
                        " declared in code but not " +
                        "in module.json";
                if (!string.Equals(code.Executable,
                        manifest.Executable,
                        StringComparison
                            .OrdinalIgnoreCase) ||
                    !string.Equals(code.Sha256,
                        manifest.Sha256,
                        StringComparison
                            .OrdinalIgnoreCase) ||
                    code.Required != manifest.Required ||
                    !string.Equals(
                        (code.Restart ?? "").Trim(),
                        (manifest.Restart ?? "").Trim(),
                        StringComparison
                            .OrdinalIgnoreCase) ||
                    code.MaxRestarts !=
                        manifest.MaxRestarts ||
                    code.RestartWindowSeconds !=
                        manifest.RestartWindowSeconds ||
                    code.BackoffMs !=
                        manifest.BackoffMs ||
                    code.StopTimeoutMs !=
                        manifest.StopTimeoutMs ||
                    !string.Equals(
                        code.HealthUrl ?? "",
                        manifest.HealthUrl ?? "",
                        StringComparison
                            .OrdinalIgnoreCase) ||
                    !ArgsEqual(code.Args,
                        manifest.Args))
                    return "dependency " + code.Id +
                        " declaration in code does " +
                        "not match module.json";
            }
            return "";
        }

        private static bool ArgsEqual(string[]? a,
            string[]? b)
        {
            a ??= Array.Empty<string>();
            b ??= Array.Empty<string>();
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!string.Equals(a[i], b[i],
                        StringComparison.Ordinal))
                    return false;
            return true;
        }
    }
}
