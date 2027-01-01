using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaScreenshots
{
    // screenshot indexer pipeline, la.screenshots
    // module half (oz dec 16 2026 21:42 cst; box
    // contract cloud-box/
    // screenshot-indexer-contract.md; extracted
    // dec 20 2026 continue extractions, sequence
    // after la.cast). watcher -> debounce ->
    // dedupe -> durable queue -> POST /img through
    // the shell indexer seam (contract v11: shell
    // attaches base_url + scoped bearer, token
    // provisioning/dpapi never cross to this
    // generation; step 8 the module resolves its
    // claimed [screenshots] section itself) ->
    // immediate url toast+clipboard
    // presentation shell-side. box transcodes webp
    // q90, transcribes ocr, harness-describes,
    // indexes; search reads GET
    // /screenshots/search|recent with the local
    // mirror as offline fallback.
    //
    // headless + windowed justification: the
    // watcher/queue is a headless service (own
    // window/interface rule, oz dec 19: headless
    // services are modules too) and the search
    // window is its interface; one module owns
    // both because they share the queue/mirror
    // single-writer state -- splitting them would
    // put two generations on queue.json.
    //
    // privacy: auto-upload all folder screenshots,
    // privacy=url public-by-url (oz-approved);
    // pause (palette/tray, persisted) captures/
    // uploads nothing and shots taken while paused
    // are not retro-uploaded; denylist skips at
    // capture; clipboard source toggle default OFF,
    // not yet implemented (logs honestly).
    // originals never moved/deleted.
    //
    // ocr: windows.media.ocr needs a windows-sdk
    // TFM this app does not target, so no deck ocr
    // field is sent and the box transcribes.
    //
    // swap: drain stops watchers + cancels loops
    // and waits for them, so the next generation
    // is the only queue.json writer; an upload in
    // flight at drain stays captured (never marked
    // done on a lost response) and retries under
    // the new generation -- server sha256 dedupe
    // makes that one url, never a duplicate.
    // snapshot carries pause, debounce candidates,
    // clipboard sequences, skip counters, pending
    // ids; the durable queue itself rides
    // queue.json on disk.
    public sealed class ScreenshotPipeline :
        IDisposable
    {
        private const long UploadCapBytes =
            10L * 1024 * 1024;

        private readonly IModuleHostContext _host;
        private readonly object _gate = new object();
        private readonly CancellationTokenSource _cts =
            new CancellationTokenSource();
        private readonly SemaphoreSlim _wake =
            new SemaphoreSlim(0, 1);

        private SnapView _snap = new SnapView();
        private readonly HashSet<string>
            _loggedWarnings = new HashSet<string>();
        private ScreenshotQueue _queue =
            new ScreenshotQueue();
        private string _stateDir = "";
        private List<string> _watchDirs =
            new List<string>();
        private readonly List<FileSystemWatcher>
            _watchers = new List<FileSystemWatcher>();
        private FileStabilityTracker? _tracker;
        private readonly Dictionary<string, Candidate>
            _candidates =
                new Dictionary<string, Candidate>(
                    StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, uint>
            _clipboardSeqById =
                new Dictionary<string, uint>();
        private bool _started;
        private bool _drained;
        private bool _paused;
        private bool _pausedInitialized;
        private int _skippedDenylist;
        private int _skippedPaused;
        private ScreenshotBackfill.Plan? _backfillPlan;
        private DateTimeOffset _backfillScannedAt;
        private string _lastUploadedUrl = "";
        private Task? _candidateLoop;
        private Task? _workerLoop;
        private ScreenshotPipelineState? _restore;

        // queue/mirror changed; the search window
        // refreshes. raised on background threads.
        public event Action? Changed;

        private sealed class Candidate
        {
            public string Path = "";
            public string Source = "folder";
            public string Process = "";
            public string Title = "";
            public uint ClipboardSeq;
            public DateTimeOffset DetectedAt;
            // restored across a generation swap:
            // if the outgoing generation already
            // enqueued+uploaded it after snapshot
            // capture, the duplicate must not
            // toast/clipboard a second time
            public bool SuppressDuplicateToast;
        }

        // one resolved read: the claimed
        // [screenshots] section resolved
        // module-side (step 8) + the shell seam
        // facts (token source/provisioned). field
        // names mirror the pre-move snapshot so
        // call sites read the same; WatchDirs /
        // StateDir are the resolved dirs.
        private sealed class SnapView
        {
            public ScreenshotConfig Cfg =
                new ScreenshotConfig();
            public bool Enabled => Cfg.Enabled;
            public string BaseUrl => Cfg.BaseUrl;
            public List<string> WatchDirs =
                new List<string>();
            public string StateDir = "";
            public bool Clipboard => Cfg.Clipboard;
            public string Privacy => Cfg.Privacy;
            public int SearchLimit => Cfg.SearchLimit;
            public int BackfillRecentDays =>
                Cfg.BackfillRecentDays;
            public int DebounceMs => Cfg.DebounceMs;
            public string TokenSource = "missing";
            public bool TokenProvisioned;
        }

        public ScreenshotPipeline(
            IModuleHostContext host)
        {
            _host = host;
            _snap = Snap();
            _paused = _snap.Cfg.Paused;
            _pausedInitialized = true;
        }

        public bool Paused => _paused;
        public string QueuePath =>
            Path.Combine(_stateDir, "queue.json");
        public string MirrorPath =>
            Path.Combine(_stateDir, "mirror.json");

        // fresh resolved config: the module
        // resolves its claimed section from the
        // host-lent values + env (secret keys
        // filtered shell-side, secret env names
        // stripped in ScreenshotsSettings.Resolve;
        // the token value never crosses). invalid
        // values warn once per distinct warning
        // per generation, where the core resolver
        // warned at ini load before the move.
        private SnapView Snap()
        {
            var cfg = ScreenshotsSettings.Resolve(
                _host.GetIniSection("screenshots"));
            // runtime pause wins after construct
            // (toggle persists the ini key too);
            // the first read seeds it from ini
            if (_pausedInitialized)
                cfg.Paused = _paused;
            foreach (var warning in cfg.Warnings)
                if (_loggedWarnings.Add(warning))
                    _host.Log(warning);
            var seam = _host.GetScreenshotsConfig();
            var pictures = Environment.GetFolderPath(
                Environment.SpecialFolder.MyPictures);
            var videos = Environment.GetFolderPath(
                Environment.SpecialFolder.MyVideos);
            _snap = new SnapView
            {
                Cfg = cfg,
                WatchDirs = cfg.ResolveWatchDirs(
                    pictures, videos),
                StateDir = cfg.ResolveStateDir(
                    _host.CacheDir),
                TokenSource = seam.TokenSource,
                TokenProvisioned =
                    seam.TokenProvisioned,
            };
            return _snap;
        }

        // snapshot handoff in (before Start):
        // pause/candidates/sequences/counters
        // from the outgoing generation
        public void ApplyRestoreState(
            ScreenshotPipelineState? state)
        {
            _restore = state;
            if (state == null) return;
            if (state.Paused.HasValue)
                _paused = state.Paused.Value;
            _skippedDenylist = state.SkippedDenylist;
            _skippedPaused = state.SkippedPaused;
            _lastUploadedUrl = state.LastUploadedUrl;
            lock (_gate)
            {
                foreach (var kv in
                             state.ClipboardSeqById)
                    _clipboardSeqById[kv.Key] =
                        kv.Value;
            }
        }

        // snapshot handoff out: pause, pending
        // queue ids (durable rows ride
        // queue.json; ids name what was pending
        // at capture), debounce candidates,
        // clipboard sequences, counters. no
        // token, no image bytes.
        public ScreenshotPipelineState CaptureState()
        {
            lock (_gate)
            {
                return new ScreenshotPipelineState
                {
                    Paused = _paused,
                    PendingIds = _queue.Records
                        .Where(r => !r.IsTerminal)
                        .Select(r => r.Id).ToArray(),
                    Candidates = _candidates.Values
                        .Select(c =>
                            new ScreenshotCandidateState
                            {
                                Path = c.Path,
                                Source = c.Source,
                                Process = c.Process,
                                Title = c.Title,
                                ClipboardSeq =
                                    c.ClipboardSeq,
                                DetectedAt =
                                    c.DetectedAt,
                            }).ToList(),
                    ClipboardSeqById =
                        new Dictionary<string, uint>(
                            _clipboardSeqById),
                    SkippedDenylist =
                        _skippedDenylist,
                    SkippedPaused = _skippedPaused,
                    LastUploadedUrl =
                        _lastUploadedUrl,
                };
            }
        }

        public void Start()
        {
            if (_started || _drained) return;
            _started = true;
            var snap = Snap();
            _stateDir = snap.StateDir;
            try
            {
                Directory.CreateDirectory(_stateDir);
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "screenshots state dir " +
                    _stateDir, ex);
            }
            LoadStore();
            _watchDirs = snap.WatchDirs;
            _tracker = new FileStabilityTracker(
                snap.DebounceMs);
            StartWatchers(_watchDirs);
            // debounce candidates handed across the
            // swap: a shot mid-stability-window at
            // drain is not lost, and its duplicate
            // toast is suppressed (outgoing
            // generation may have landed it after
            // snapshot capture)
            if (_restore != null)
            {
                lock (_gate)
                {
                    foreach (var c in
                                 _restore.Candidates)
                        if (!_candidates.ContainsKey(
                                c.Path))
                            _candidates[c.Path] =
                                new Candidate
                                {
                                    Path = c.Path,
                                    Source = c.Source,
                                    Process = c.Process,
                                    Title = c.Title,
                                    ClipboardSeq =
                                        c.ClipboardSeq,
                                    DetectedAt =
                                        c.DetectedAt,
                                    SuppressDuplicateToast =
                                        true,
                                };
                }
                if (_restore.PendingIds.Length > 0)
                    _host.Log("screenshots: " +
                        _restore.PendingIds.Length +
                        " pending queue row(s) " +
                        "handed across generation " +
                        "swap (durable queue.json, " +
                        "sha dedupe on retry)");
                _restore = null;
            }
            _host.Log("screenshots: " +
                (snap.Enabled ? "enabled" : "disabled") +
                (_paused ? ", paused" : "") +
                ", base " + snap.BaseUrl +
                ", watching " +
                string.Join("; ", _watchDirs) +
                ", queue " + QueuePath + " (" +
                _queue.Count + " records)" +
                ", token " + snap.TokenSource +
                ", clipboard source " +
                (snap.Clipboard
                    ? "on (not implemented yet)"
                    : "off") +
                ", backfill_recent_days=" +
                snap.BackfillRecentDays);
            if (snap.Clipboard)
                _host.Log("screenshots: clipboard=true " +
                    "but the clipboard source is a " +
                    "later slice; folder screenshots " +
                    "only");
            _candidateLoop = Task.Run(() =>
                CandidateLoopAsync(_cts.Token));
            _workerLoop = Task.Run(() =>
                WorkerLoopAsync(_cts.Token));
            _ = Task.Run(ScanBackfillAsync);
        }

        private void StartWatchers(
            List<string> dirs)
        {
            foreach (var dir in dirs)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    var w = new FileSystemWatcher(dir)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter =
                            NotifyFilters.FileName |
                            NotifyFilters.LastWrite |
                            NotifyFilters.Size,
                        EnableRaisingEvents = true,
                    };
                    w.Created += (_, e) =>
                        NoteCandidate(e.FullPath);
                    w.Changed += (_, e) =>
                        NoteCandidate(e.FullPath);
                    w.Renamed += (_, e) =>
                        NoteCandidate(e.FullPath);
                    w.Error += (_, e) => _host.LogError(
                        "screenshots watcher " + dir,
                        e.GetException());
                    _watchers.Add(w);
                }
                catch (Exception ex)
                {
                    _host.LogError(
                        "screenshots watch " + dir, ex);
                }
            }
        }

        private void StopWatchers()
        {
            foreach (var w in _watchers)
            {
                try
                {
                    w.EnableRaisingEvents = false;
                    w.Dispose();
                }
                catch { }
            }
            _watchers.Clear();
        }

        // config changed shell-side (options save,
        // ini edit, token provisioning settled):
        // refresh the snapshot, rebuild watchers
        // when the resolved dirs/debounce moved,
        // wake the worker (token may have just
        // provisioned). state_dir is restart-
        // scoped: the running queue stays put.
        public void RefreshConfig()
        {
            if (_drained) return;
            var snap = Snap();
            if (_started &&
                (!snap.WatchDirs.SequenceEqual(
                     _watchDirs,
                     StringComparer
                         .OrdinalIgnoreCase) ||
                 _tracker == null))
            {
                StopWatchers();
                _watchDirs = snap.WatchDirs;
                _tracker = new FileStabilityTracker(
                    snap.DebounceMs);
                StartWatchers(_watchDirs);
                _host.Log("screenshots: watch dirs " +
                    "now " + string.Join("; ",
                        _watchDirs));
            }
            Wake();
            Changed?.Invoke();
        }

        // ---- store ----

        private void LoadStore()
        {
            try
            {
                if (!File.Exists(QueuePath)) return;
                var json = File.ReadAllText(QueuePath);
                var queue = ScreenshotQueue
                    .ParseStoreJson(json, out var dropped,
                        out var error);
                if (error != "")
                {
                    var bad = QueuePath + ".bad-" +
                        DateTime.Now.ToString(
                            "yyyyMMdd-HHmmss");
                    try { File.Move(QueuePath, bad); }
                    catch { }
                    _host.Log("screenshots: queue store " +
                        "unreadable (" + error + "), " +
                        "moved to " + bad +
                        ", starting empty");
                    return;
                }
                _queue = queue;
                if (dropped > 0)
                    _host.Log("screenshots: dropped " +
                        dropped + " corrupt queue rows");
            }
            catch (Exception ex)
            {
                _host.LogError("screenshots load queue", ex);
            }
        }

        private void PersistLocked()
        {
            try
            {
                Directory.CreateDirectory(_stateDir);
                WriteAtomic(QueuePath,
                    _queue.ToStoreJson());
                WriteAtomic(MirrorPath,
                    _queue.MirrorJson(
                        DateTimeOffset.Now));
            }
            catch (Exception ex)
            {
                _host.LogError("screenshots persist", ex);
            }
        }

        private static void WriteAtomic(string path,
            string text) =>
            WriteAtomicBytes(path,
                Encoding.UTF8.GetBytes(text));

        private static void WriteAtomicBytes(string path,
            byte[] bytes)
        {
            var tmp = path + ".tmp-" +
                Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, overwrite: true);
        }

        private void Wake()
        {
            try
            {
                if (_wake.CurrentCount == 0)
                    _wake.Release();
            }
            catch { }
        }

        // ---- capture ----

        private void NoteCandidate(string path)
        {
            try
            {
                if (!Snap().Cfg.IsScreenshotFile(path))
                    return;
                lock (_gate)
                {
                    if (_candidates.ContainsKey(path))
                        return;
                    var (process, title) = Foreground();
                    _candidates[path] = new Candidate
                    {
                        Path = path,
                        Process = process,
                        Title = title,
                        ClipboardSeq =
                            ClipboardSequence(),
                        DetectedAt = DateTimeOffset.Now,
                    };
                }
            }
            catch (Exception ex)
            {
                _host.LogError("screenshots candidate", ex);
            }
        }

        private async Task CandidateLoopAsync(
            CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(250, ct)
                        .ConfigureAwait(false);
                    List<Candidate> ready;
                    lock (_gate)
                    {
                        ready = new List<Candidate>();
                        foreach (var cand in _candidates
                                     .Values.ToList())
                        {
                            long size;
                            long mtime;
                            try
                            {
                                var fi = new FileInfo(
                                    cand.Path);
                                if (!fi.Exists)
                                {
                                    _tracker?.Forget(
                                        cand.Path);
                                    _candidates.Remove(
                                        cand.Path);
                                    continue;
                                }
                                size = fi.Length;
                                mtime = fi
                                    .LastWriteTimeUtc
                                    .Ticks;
                            }
                            catch
                            {
                                continue;
                            }
                            if (_tracker != null &&
                                _tracker.Observe(
                                    cand.Path, size,
                                    mtime,
                                    DateTimeOffset.Now))
                            {
                                ready.Add(cand);
                                _candidates.Remove(
                                    cand.Path);
                            }
                        }
                        _tracker?.Prune(
                            DateTimeOffset.Now,
                            TimeSpan.FromMinutes(10));
                    }
                    foreach (var cand in ready)
                        await EnqueueAsync(cand)
                            .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _host.LogError("screenshots candidate " +
                        "loop", ex);
                }
            }
        }

        private async Task EnqueueAsync(Candidate cand)
        {
            var snap = Snap();
            var scfg = snap.Cfg;
            if (!snap.Enabled) return;
            if (_paused)
            {
                lock (_gate) { _skippedPaused++; }
                _host.Log("screenshots: paused, " +
                    "skipped " +
                    Path.GetFileName(cand.Path));
                return;
            }
            var deny = ScreenshotDenylist.DenyReason(
                scfg, cand.Process, cand.Title);
            if (deny != "")
            {
                lock (_gate) { _skippedDenylist++; }
                _host.Log("screenshots: skipped " +
                    Path.GetFileName(cand.Path) +
                    " (" + deny + ")");
                return;
            }
            byte[] bytes;
            DateTimeOffset capturedAt;
            try
            {
                bytes = await File.ReadAllBytesAsync(
                    cand.Path, _cts.Token)
                    .ConfigureAwait(false);
                capturedAt = new DateTimeOffset(
                    File.GetLastWriteTime(cand.Path));
            }
            catch (Exception ex)
            {
                _host.Log("screenshots: cannot read " +
                    cand.Path + ": " + ex.Message);
                return;
            }
            if (bytes.Length == 0) return;
            var hash = ScreenshotWire.Sha256Hex(bytes);
            var (width, height) = ImageSize(bytes);
            var now = DateTimeOffset.Now;
            ScreenshotRecord record;
            bool isNew;
            lock (_gate)
            {
                (record, isNew) = _queue.AddOrDedupe(
                    new ScreenshotRecord
                    {
                        Sha256 = hash,
                        Path = cand.Path,
                        FileName = Path.GetFileName(
                            cand.Path),
                        Source = cand.Source,
                        CapturedAt = capturedAt,
                        DetectedAt = cand.DetectedAt,
                        Process = cand.Process,
                        Title = cand.Title,
                        TitleConfidence = "approx",
                        Width = width,
                        Height = height,
                        Bytes = bytes.Length,
                        OcrState = scfg.Ocr
                            ? "box-async" : "skipped",
                    }, now);
                if (isNew)
                    _clipboardSeqById[record.Id] =
                        cand.ClipboardSeq;
                PersistLocked();
            }
            if (!isNew)
            {
                _host.Log("screenshots: duplicate " +
                    record.FileName + " (seen " +
                    record.SeenCount + "x), url " +
                    (record.Url == ""
                        ? "pending" : record.Url));
                if (record.Url != "" &&
                    cand.Source == "folder" &&
                    !cand.SuppressDuplicateToast)
                    _host.ShowScreenshotUploaded(
                        record.Url,
                        cand.ClipboardSeq);
                return;
            }
            _host.Log("screenshots: captured " +
                record.FileName + " (" + width + "x" +
                height + ", " + bytes.Length +
                " bytes" +
                (cand.Process == ""
                    ? "" : ", " + cand.Process) + ")");
            Changed?.Invoke();
            Wake();
        }

        // ---- backfill report / recent-only ----

        public async Task ScanBackfillAsync()
        {
            try
            {
                var snap = Snap();
                var scfg = snap.Cfg;
                var files = new List<(string, long,
                    DateTimeOffset)>();
                foreach (var dir in _watchDirs)
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var path in Directory
                                 .EnumerateFiles(dir))
                    {
                        if (!scfg.IsScreenshotFile(path))
                            continue;
                        try
                        {
                            var fi = new FileInfo(path);
                            files.Add((path, fi.Length,
                                new DateTimeOffset(
                                    fi.LastWriteTime)));
                        }
                        catch { }
                    }
                }
                ScreenshotBackfill.Plan plan;
                lock (_gate)
                {
                    plan = ScreenshotBackfill.Make(
                        files,
                        p => _queue.KnownPath(p),
                        snap.BackfillRecentDays,
                        DateTimeOffset.Now);
                    _backfillPlan = plan;
                    _backfillScannedAt =
                        DateTimeOffset.Now;
                }
                _host.Log("screenshots: backfill pile " +
                    plan.UnindexedCount +
                    " unindexed (" +
                    Mb(plan.UnindexedBytes) + "mb)" +
                    (snap.BackfillRecentDays > 0
                        ? "; enqueueing " +
                          plan.RecentPaths.Count +
                          " from the last " +
                          snap.BackfillRecentDays + "d"
                        : "; report only " +
                          "(backfill_recent_days=0)"));
                foreach (var path in plan.RecentPaths)
                    await EnqueueAsync(new Candidate
                    {
                        Path = path,
                        Source = "backfill",
                        DetectedAt =
                            DateTimeOffset.Now,
                    }).ConfigureAwait(false);
                Changed?.Invoke();
            }
            catch (Exception ex)
            {
                _host.LogError("screenshots backfill scan",
                    ex);
            }
        }

        private static string Mb(long bytes) =>
            (bytes / 1048576.0).ToString("0.0");

        // ---- worker / upload ----

        private async Task WorkerLoopAsync(
            CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var snap = Snap();
                    ScreenshotRecord? record;
                    lock (_gate)
                    {
                        record = _paused ||
                                 !snap.Enabled ||
                                 !snap.TokenProvisioned
                            ? null
                            : _queue.NextDue(
                                DateTimeOffset.Now);
                    }
                    if (record == null)
                    {
                        var wait =
                            TimeSpan.FromSeconds(5);
                        lock (_gate)
                        {
                            var due =
                                _queue.NextRetryDue();
                            if (due != null)
                            {
                                var delta = due.Value -
                                    DateTimeOffset.Now;
                                if (delta <
                                    TimeSpan.Zero)
                                    delta = TimeSpan
                                        .FromSeconds(1);
                                if (delta < wait)
                                    wait = delta;
                            }
                        }
                        await _wake.WaitAsync(wait, ct)
                            .ConfigureAwait(false);
                        continue;
                    }
                    await UploadAsync(record)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _host.LogError("screenshots worker", ex);
                    try
                    {
                        await Task.Delay(1000, ct)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
            }
        }

        private sealed class ParkException : Exception
        {
            public ParkException(string message)
                : base(message) { }
        }

        private async Task UploadAsync(
            ScreenshotRecord record)
        {
            var snap = Snap();
            var scfg = snap.Cfg;
            try
            {
                byte[] original;
                try
                {
                    original = await File
                        .ReadAllBytesAsync(record.Path,
                            _cts.Token)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    throw new ParkException(
                        "original unreadable: " +
                        ex.Message);
                }
                var hash = ScreenshotWire
                    .Sha256Hex(original);
                if (!string.Equals(hash, record.Sha256,
                        StringComparison
                            .OrdinalIgnoreCase))
                {
                    bool rekeyed;
                    lock (_gate)
                    {
                        rekeyed = _queue.Rekey(record,
                            hash, DateTimeOffset.Now);
                        if (rekeyed) PersistLocked();
                    }
                    if (!rekeyed)
                        throw new ParkException(
                            "file changed since " +
                            "capture and the new " +
                            "content is already " +
                            "indexed under another row");
                    _host.Log("screenshots: " +
                        record.FileName +
                        " changed since capture; " +
                        "re-keyed to current bytes");
                }
                var (bytes, fileName) = PrepareUpload(
                    original, record.FileName);
                if (bytes.Length > UploadCapBytes)
                    throw new ParkException(
                        "over the 10mb upload cap even " +
                        "after recompress (" +
                        bytes.Length + " bytes)");

                // form fields are the module's
                // contract construction; transport +
                // bearer + base_url are the shell
                // seam (contract v11)
                var fields =
                    new Dictionary<string, string>
                    {
                        ["captured_at"] = record
                            .CapturedAt.ToString("o"),
                        ["source"] = record.Source,
                        // deck ocr omitted: no engine
                        // in this TFM, box transcribes
                        ["privacy"] = snap.Privacy,
                        ["sha256"] = record.Sha256,
                    };
                if (record.Process != "")
                    fields["app"] = record.Process;
                if (record.Title != "")
                    fields["title"] = record.Title;
                var http = await _host
                    .ScreenshotIndexerHttpAsync(
                        new ScreenshotHttpRequest
                        {
                            Method = "POST",
                            Path = "/img",
                            FileBytes = bytes,
                            FileName = fileName,
                            // shared rules via
                            // broker (step 4);
                            // absence = octet-stream
                            FileContentType =
                                UploadCapabilities
                                    .ContentType(
                                        _host.Broker,
                                        fileName),
                            Fields = fields,
                            TimeoutSecs = 300,
                        }, _cts.Token)
                    .ConfigureAwait(false);
                if (http.Error != "")
                    throw new Exception(http.Error);
                var result = http.StatusCode is >= 200
                        and < 300
                    ? ScreenshotWire.ParseUploadResult(
                        http.Body)
                    : null;
                if (result == null)
                {
                    var detail = ScreenshotWire.ErrorOf(
                        http.Body, "");
                    var message = "upload http " +
                        http.StatusCode +
                        (detail == ""
                            ? "" : ": " + detail);
                    // permanent contract errors park;
                    // auth/config/network retry (token
                    // may be provisioned/rotated, box
                    // may come back)
                    if (http.StatusCode == 413 ||
                        http.StatusCode == 415)
                        throw new ParkException(message);
                    throw new Exception(message);
                }

                uint clipboardSeq;
                lock (_gate)
                {
                    _queue.MarkUploaded(record, result,
                        DateTimeOffset.Now);
                    _lastUploadedUrl = result.Url;
                    PersistLocked();
                    _clipboardSeqById.TryGetValue(
                        record.Id, out clipboardSeq);
                }
                _host.Log("screenshots: uploaded " +
                    record.FileName + " -> " +
                    result.Url +
                    (result.Deduped
                        ? " (deduped)" : "") +
                    " status=" + result.Status);
                if (record.Source == "folder")
                    _host.ShowScreenshotUploaded(
                        result.Url, clipboardSeq);
            }
            catch (ParkException ex)
            {
                lock (_gate)
                {
                    _queue.ParkFailed(record, ex.Message,
                        DateTimeOffset.Now);
                    PersistLocked();
                }
                _host.Log("screenshots: parked " +
                    record.FileName + ": " + ex.Message);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                bool parked;
                lock (_gate)
                {
                    parked = _queue.MarkUploadFailed(
                        record, ex.Message, scfg,
                        DateTimeOffset.Now);
                    PersistLocked();
                }
                _host.Log("screenshots: upload failed " +
                    "for " + record.FileName + ": " +
                    ex.Message +
                    (parked
                        ? " (parked; screenshots-retry " +
                          "unparks)"
                        : " (retry scheduled; dedupe " +
                          "makes it safe)"));
            }
            Changed?.Invoke();
        }

        // contract accepts png/jpeg/webp/gif/heic
        // <=10mb, box transcodes webp q90. deck posts
        // png/original as-is; bmp re-encodes png; over
        // cap recompresses jpeg (downscale 2560).
        private static (byte[], string) PrepareUpload(
            byte[] original, string fileName)
        {
            var ext = Path.GetExtension(fileName)
                .ToLowerInvariant();
            if (original.Length <= UploadCapBytes &&
                ext is ".png" or ".jpg" or ".jpeg" or
                    ".webp" or ".gif" or ".heic")
                return (original, fileName);
            var frame = DecodeFrame(original);
            if (original.Length <= UploadCapBytes)
            {
                using var ms = new MemoryStream();
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(frame);
                enc.Save(ms);
                return (ms.ToArray(),
                    Path.GetFileNameWithoutExtension(
                        fileName) + ".png");
            }
            var jpeg = EncodeJpeg(frame, 2560, 85);
            return (jpeg,
                Path.GetFileNameWithoutExtension(
                    fileName) + ".jpg");
        }

        private static BitmapFrame DecodeFrame(
            byte[] bytes)
        {
            using var ms = new MemoryStream(bytes);
            var decoder = BitmapDecoder.Create(ms,
                BitmapCreateOptions.None,
                BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
                throw new ParkException(
                    "unreadable image (no frames)");
            return decoder.Frames[0];
        }

        private static (int, int) ImageSize(byte[] bytes)
        {
            try
            {
                var frame = DecodeFrame(bytes);
                return (frame.PixelWidth,
                    frame.PixelHeight);
            }
            catch
            {
                return (0, 0);
            }
        }

        private static byte[] EncodeJpeg(
            BitmapFrame frame, int maxDim, int quality)
        {
            BitmapSource source = frame;
            var longest = Math.Max(frame.PixelWidth,
                frame.PixelHeight);
            if (longest > maxDim && longest > 0)
            {
                var scale = (double)maxDim / longest;
                source = new TransformedBitmap(frame,
                    new ScaleTransform(scale, scale));
            }
            if (source.Format != PixelFormats.Bgr24)
                source = new FormatConvertedBitmap(
                    source, PixelFormats.Bgr24, null, 0);
            using var ms = new MemoryStream();
            var enc = new JpegBitmapEncoder
            {
                QualityLevel = quality,
            };
            enc.Frames.Add(BitmapFrame.Create(source));
            enc.Save(ms);
            return ms.ToArray();
        }

        // share/slice upload (oz dec 17 14:31
        // cst): same indexer endpoint + form
        // family as folder screenshots, routed
        // through this generation (contract v11
        // pending pull/complete); returns public
        // url, "" when unprovisioned or upload
        // fails (caller keeps clipboard/save)
        public async Task<string> UploadShareAsync(
            byte[] png, string fileName, string title)
        {
            var snap = Snap();
            if (!snap.TokenProvisioned ||
                png.Length == 0)
                return "";
            try
            {
                var fields =
                    new Dictionary<string, string>
                    {
                        ["captured_at"] =
                            DateTimeOffset.Now
                                .ToString("o"),
                        ["source"] = "irc-share",
                        ["app"] = "casu-deck",
                        ["privacy"] = snap.Privacy,
                        ["sha256"] = ScreenshotWire
                            .Sha256Hex(png),
                    };
                if (title != "")
                    fields["title"] = title;
                var http = await _host
                    .ScreenshotIndexerHttpAsync(
                        new ScreenshotHttpRequest
                        {
                            Method = "POST",
                            Path = "/img",
                            FileBytes = png,
                            FileName = fileName,
                            FileContentType =
                                "image/png",
                            Fields = fields,
                            TimeoutSecs = 120,
                        }, _cts.Token)
                    .ConfigureAwait(false);
                if (http.Error != "")
                {
                    _host.Log("share upload: " +
                        http.Error);
                    return "";
                }
                var result = http.StatusCode is >= 200
                        and < 300
                    ? ScreenshotWire.ParseUploadResult(
                        http.Body)
                    : null;
                return result?.Url ?? "";
            }
            catch (OperationCanceledException)
            {
                // drain mid-share: completion is ""
                // by the shell pending fail, named
                // there; caller keeps clipboard/save
                return "";
            }
            catch (Exception ex)
            {
                _host.LogError("share upload", ex);
                return "";
            }
        }

        // ---- search (box first, mirror fallback) ----

        public sealed class SearchOutcome
        {
            public List<ScreenshotWire.ServerRow> Rows
                { get; set; } =
                new List<ScreenshotWire.ServerRow>();
            public bool FromServer { get; set; }
            public string Note { get; set; } = "";
        }

        public async Task<SearchOutcome> SearchAsync(
            string query, CancellationToken ct)
        {
            var snap = Snap();
            if (snap.TokenProvisioned)
            {
                try
                {
                    var path = string.IsNullOrWhiteSpace(
                            query)
                        ? "/screenshots/recent?limit=" +
                          snap.SearchLimit
                        : "/screenshots/search?q=" +
                          Uri.EscapeDataString(
                              query.Trim()) +
                          "&limit=" + snap.SearchLimit;
                    var http = await _host
                        .ScreenshotIndexerHttpAsync(
                            new ScreenshotHttpRequest
                            {
                                Method = "GET",
                                Path = path,
                                TimeoutSecs = 15,
                            }, ct)
                        .ConfigureAwait(false);
                    if (http.Error != "")
                        throw new Exception(http.Error);
                    var body = http.Body;
                    var rows = http.StatusCode is >= 200
                            and < 300
                        ? ScreenshotWire
                            .ParseSearchResults(body)
                        : null;
                    if (rows != null)
                    {
                        lock (_gate)
                        {
                            var merged = false;
                            foreach (var row in rows)
                                merged |= _queue
                                    .MergeServerRow(row,
                                        DateTimeOffset
                                            .Now);
                            if (merged) PersistLocked();
                            // local path for thumbnails
                            // when the row is ours
                            foreach (var row in rows)
                            {
                                var localRec = _queue
                                    .ByServerId(row.Id);
                                if (localRec != null)
                                {
                                    row.LocalPath =
                                        localRec.Path;
                                    row.FileName =
                                        localRec.FileName;
                                }
                            }
                        }
                        return new SearchOutcome
                        {
                            Rows = rows,
                            FromServer = true,
                        };
                    }
                    _host.Log("screenshots: search http " +
                        http.StatusCode +
                        "; local mirror fallback");
                }
                catch (OperationCanceledException)
                    when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _host.Log("screenshots: search " +
                        "unreachable (" + ex.Message +
                        "); local mirror fallback");
                }
            }
            List<ScreenshotWire.ServerRow> local;
            lock (_gate)
            {
                local = _queue.Search(query,
                        snap.SearchLimit)
                    .Select(ScreenshotWire.RowFromRecord)
                    .ToList();
            }
            return new SearchOutcome
            {
                Rows = local,
                FromServer = false,
                Note = !snap.TokenProvisioned
                    ? "local mirror (indexer token not " +
                      "provisioned)"
                    : "local mirror (box unreachable)",
            };
        }

        // ---- module surface ----

        public async Task<bool> TogglePauseAsync()
        {
            _paused = !_paused;
            try
            {
                await _host.SetIniValuesAsync(
                    new[]
                    {
                        new ModuleIniWrite
                        {
                            Section = "screenshots",
                            Key = "paused",
                            Value = _paused
                                ? "true" : "false",
                        },
                    }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _host.LogError("screenshots persist pause",
                    ex);
            }
            _host.Log("screenshots: " +
                (_paused
                    ? "paused (captures + uploads held; " +
                      "shots taken while paused are " +
                      "not retro-uploaded)"
                    : "resumed"));
            Wake();
            Changed?.Invoke();
            return _paused;
        }

        public int RetryFailed()
        {
            int n;
            lock (_gate)
            {
                n = _queue.RetryFailed(
                    DateTimeOffset.Now);
                if (n > 0) PersistLocked();
            }
            if (n > 0)
            {
                _host.Log("screenshots: unparked " +
                    n + " failed rows");
                Wake();
                Changed?.Invoke();
            }
            return n;
        }

        public string StatusText()
        {
            var snap = Snap();
            lock (_gate)
            {
                var counts = _queue.CountsByState();
                var described = _queue.Records.Count(
                    r => r.ServerStatus == "described");
                var sb = new StringBuilder();
                sb.Append("screenshots: ")
                    .Append(snap.Enabled
                        ? "enabled" : "disabled")
                    .Append(_paused ? ", paused" : "")
                    .Append(", base ")
                    .Append(snap.BaseUrl)
                    .Append(", token ")
                    .Append(snap.TokenSource)
                    .Append("\nwatching ")
                    .Append(string.Join("; ",
                        _watchDirs))
                    .Append("\nqueue: ")
                    .Append(counts[
                        ScreenshotRecord.Captured])
                    .Append(" captured, ")
                    .Append(counts[
                        ScreenshotRecord.Done])
                    .Append(" uploaded (" + described +
                        " described as last seen), ")
                    .Append(counts[
                        ScreenshotRecord.Failed])
                    .Append(" failed")
                    .Append("\nskipped: ")
                    .Append(_skippedDenylist)
                    .Append(" denylist, ")
                    .Append(_skippedPaused)
                    .Append(" while paused")
                    .Append("\nclipboard source: ")
                    .Append(snap.Clipboard
                        ? "on (not implemented yet)"
                        : "off")
                    .Append(", privacy=")
                    .Append(snap.Privacy)
                    .Append(", ocr: box-side (no deck " +
                        "engine in this target)");
                if (_backfillPlan != null)
                    sb.Append("\nbackfill pile: ")
                        .Append(_backfillPlan
                            .UnindexedCount)
                        .Append(" unindexed (")
                        .Append(Mb(_backfillPlan
                            .UnindexedBytes))
                        .Append("mb), report only; " +
                            "backfill_recent_days=")
                        .Append(snap.BackfillRecentDays)
                        .Append(" (scanned ")
                        .Append(_backfillScannedAt
                            .ToLocalTime().ToString(
                                "HH:mm:ss"))
                        .Append(")");
                sb.Append("\nstate: ").Append(QueuePath)
                    .Append("\nmirror: ")
                    .Append(MirrorPath);
                if (_lastUploadedUrl != "")
                    sb.Append("\nlast url: ")
                        .Append(_lastUploadedUrl);
                return sb.ToString();
            }
        }

        // ---- foreground / clipboard sequence ----

        [DllImport("user32.dll")]
        private static extern IntPtr
            GetForegroundWindow();

        [DllImport("user32.dll", CharSet =
            CharSet.Unicode)]
        private static extern int GetWindowTextW(
            IntPtr hWnd, StringBuilder text, int count);

        [DllImport("user32.dll")]
        private static extern uint
            GetWindowThreadProcessId(IntPtr hWnd,
                out uint processId);

        [DllImport("user32.dll")]
        private static extern uint
            GetClipboardSequenceNumber();

        private static uint ClipboardSequence()
        {
            try { return GetClipboardSequenceNumber(); }
            catch { return 0; }
        }

        private static (string, string) Foreground()
        {
            try
            {
                var hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero)
                    return ("", "");
                var sb = new StringBuilder(512);
                GetWindowTextW(hwnd, sb, sb.Capacity);
                var title = sb.ToString();
                var process = "";
                GetWindowThreadProcessId(hwnd, out var pid);
                if (pid > 0)
                {
                    try
                    {
                        using var p = Process
                            .GetProcessById((int)pid);
                        process = p.ProcessName;
                    }
                    catch { }
                }
                return (process, title);
            }
            catch
            {
                return ("", "");
            }
        }

        // generation drain: stop watchers, cancel
        // loops, wait for them to actually exit
        // so this generation is never a second
        // queue.json writer beside the next. an
        // upload in flight cancels at the seam;
        // its row stays captured and retries
        // under the new generation (sha dedupe).
        // timeout is named, never silent -- the
        // host unload verify then names any
        // zombie generation.
        public void Drain()
        {
            if (_drained) return;
            _drained = true;
            StopWatchers();
            try { _cts.Cancel(); } catch { }
            Wake();
            var loops = new[]
            {
                _candidateLoop, _workerLoop,
            }.Where(t => t != null)
                .Cast<Task>().ToArray();
            if (loops.Length > 0)
            {
                try
                {
                    if (!Task.WaitAll(loops,
                            TimeSpan.FromSeconds(5)))
                        _host.Log(
                            "screenshots: drain " +
                            "timed out waiting for " +
                            "pipeline loops; queue " +
                            "rows stay durable in " +
                            QueuePath);
                }
                catch (AggregateException)
                {
                    // cancelled loops: expected
                }
            }
            lock (_gate)
            {
                if (_stateDir != "") PersistLocked();
            }
        }

        public void Dispose() => Drain();
    }

    // snapshot handoff state (module-owned
    // schema, serialized by ScreenshotsModule):
    // pause, pending queue ids, debounce
    // candidates, clipboard sequences, skip
    // counters, last url. never a token, never
    // image bytes; durable rows ride queue.json.
    public sealed class ScreenshotPipelineState
    {
        public bool? Paused { get; set; }
        public string[] PendingIds { get; set; } =
            Array.Empty<string>();
        public List<ScreenshotCandidateState>
            Candidates { get; set; } =
            new List<ScreenshotCandidateState>();
        public Dictionary<string, uint>
            ClipboardSeqById { get; set; } =
            new Dictionary<string, uint>();
        public int SkippedDenylist { get; set; }
        public int SkippedPaused { get; set; }
        public string LastUploadedUrl { get; set; } =
            "";
    }

    public sealed class ScreenshotCandidateState
    {
        public string Path { get; set; } = "";
        public string Source { get; set; } = "folder";
        public string Process { get; set; } = "";
        public string Title { get; set; } = "";
        public uint ClipboardSeq { get; set; }
        public DateTimeOffset DetectedAt { get; set; }
    }
}
