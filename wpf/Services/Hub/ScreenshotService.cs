using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Laplaya.Core;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // screenshot indexer deck service (oz dec 16 2026
    // 21:42 cst; box contract cloud-box/
    // screenshot-indexer-contract.md). watcher ->
    // debounce -> dedupe -> durable queue -> POST
    // {base_url}/img bearer indexer token -> immediate
    // url toast+clipboard. box transcodes webp q90,
    // transcribes ocr, harness-describes, indexes;
    // palette search reads GET /screenshots/search|recent
    // with the local mirror as offline fallback.
    //
    // token provisioning (value never logged/chat/git):
    // oz puts the indexer token in ini [screenshots]
    // token= once (or token_file= path to a plaintext
    // file); on startup the deck dpapi-encrypts it
    // (current-user scope) to <state_dir>/
    // indexer-token.dpapi and scrubs the plaintext
    // (ini key removed / token file deleted). later
    // starts decrypt from the dpapi file. env
    // LAPLAYA_SCREENSHOTS_TOKEN is runtime-only and is
    // not persisted. rotation: paste new token=, restart.
    //
    // privacy: auto-upload all folder screenshots,
    // privacy=url public-by-url (oz-approved); pause
    // (palette/tray, persisted) captures/uploads nothing;
    // denylist skips at capture; clipboard source toggle
    // default OFF, not yet implemented (logs honestly).
    // originals never moved/deleted.
    //
    // ocr: windows.media.ocr needs a windows-sdk TFM
    // (net8.0-windows10.0.19041.0) or SDK contracts; this
    // app targets plain net8.0-windows, so no deck ocr
    // field is sent and the box transcribes (contract:
    // deck ocr would win if sent; late ingest seam is
    // ScreenshotWire.BuildIngestBody).
    public sealed class ScreenshotService : IDisposable
    {
        private static readonly HttpClient Http =
            new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
        private const long UploadCapBytes =
            10L * 1024 * 1024;

        private readonly IniStore _ini;
        private readonly Log _log;
        private readonly object _gate = new object();
        private readonly CancellationTokenSource _cts =
            new CancellationTokenSource();
        private readonly SemaphoreSlim _wake =
            new SemaphoreSlim(0, 1);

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
        private bool _paused;
        private string _indexerToken = "";
        private string _tokenSource = "missing";
        private int _skippedDenylist;
        private int _skippedPaused;
        private ScreenshotBackfill.Plan? _backfillPlan;
        private DateTimeOffset _backfillScannedAt;
        private string _lastUploadedUrl = "";

        // raised on background threads; shell marshals.
        // clipboardSeq = clipboard sequence at capture
        // detect, so the shell can avoid clobbering text
        // oz copied since.
        public event Action<ScreenshotRecord, uint>?
            Uploaded;
        public event Action? Changed;

        private sealed class Candidate
        {
            public string Path = "";
            public string Source = "folder";
            public string Process = "";
            public string Title = "";
            public uint ClipboardSeq;
            public DateTimeOffset DetectedAt;
        }

        public ScreenshotService(IniStore ini, Log log)
        {
            _ini = ini;
            _log = log;
            _paused = ini.Current.Screenshots.Paused;
        }

        public bool Paused => _paused;
        public string QueuePath =>
            Path.Combine(_stateDir, "queue.json");
        public string MirrorPath =>
            Path.Combine(_stateDir, "mirror.json");
        private string TokenPath => Path.Combine(
            _stateDir, "indexer-token.dpapi");

        private AppConfig Cfg => _ini.Current;
        private ScreenshotConfig SCfg => Cfg.Screenshots;

        public void Start()
        {
            if (_started) return;
            _started = true;
            var cfg = Cfg;
            var scfg = SCfg;
            _stateDir = ResolveStateDir(cfg, scfg);
            try
            {
                Directory.CreateDirectory(_stateDir);
            }
            catch (Exception ex)
            {
                _log.Error("screenshots state dir " +
                    _stateDir, ex);
            }
            LoadStore();
            var pictures = Environment.GetFolderPath(
                Environment.SpecialFolder.MyPictures);
            var videos = Environment.GetFolderPath(
                Environment.SpecialFolder.MyVideos);
            _watchDirs = scfg.ResolveWatchDirs(pictures,
                videos);
            _tracker = new FileStabilityTracker(
                scfg.DebounceMs);
            foreach (var dir in _watchDirs)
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
                    w.Error += (_, e) => _log.Error(
                        "screenshots watcher " + dir,
                        e.GetException());
                    _watchers.Add(w);
                }
                catch (Exception ex)
                {
                    _log.Error("screenshots watch " + dir,
                        ex);
                }
            }
            _log.Write("screenshots: " +
                (scfg.Enabled ? "enabled" : "disabled") +
                (_paused ? ", paused" : "") +
                ", base " + scfg.BaseUrl +
                ", watching " +
                string.Join("; ", _watchDirs) +
                ", queue " + QueuePath + " (" +
                _queue.Count + " records)" +
                ", clipboard source " +
                (scfg.Clipboard
                    ? "on (not implemented yet)"
                    : "off") +
                ", backfill_recent_days=" +
                scfg.BackfillRecentDays);
            if (scfg.Clipboard)
                _log.Write("screenshots: clipboard=true " +
                    "but the clipboard source is a later " +
                    "slice; folder screenshots only");
            _ = Task.Run(async () =>
            {
                await ProvisionTokenAsync()
                    .ConfigureAwait(false);
                Wake();
            });
            _ = Task.Run(() => CandidateLoopAsync(
                _cts.Token));
            _ = Task.Run(() => WorkerLoopAsync(
                _cts.Token));
            _ = Task.Run(ScanBackfillAsync);
        }

        private string ResolveStateDir(AppConfig cfg,
            ScreenshotConfig scfg)
        {
            var raw = Environment
                .ExpandEnvironmentVariables(
                    scfg.StateDirRaw.Trim());
            if (raw != "")
                return Path.IsPathRooted(raw)
                    ? raw
                    : Path.Combine(cfg.CacheDir, raw);
            return Path.Combine(cfg.CacheDir,
                "casu-deck-screenshots");
        }

        // ---- token provisioning (dpapi) ----

        private async Task ProvisionTokenAsync()
        {
            try
            {
                var scfg = SCfg;
                var envToken = Environment
                    .GetEnvironmentVariable(
                        "LAPLAYA_SCREENSHOTS_TOKEN");
                // ini token= (but not the env echo of it:
                // resolver already merged env over ini, so
                // treat a config token equal to env as env)
                if (!string.IsNullOrEmpty(envToken) &&
                    scfg.Token == envToken)
                {
                    _indexerToken = envToken;
                    _tokenSource = "env";
                    _log.Write("screenshots: indexer " +
                        "token from env (runtime only, " +
                        "not persisted)");
                    return;
                }
                if (scfg.Token != "")
                {
                    await StoreTokenDpapiAsync(scfg.Token,
                        "ini [screenshots] token")
                        .ConfigureAwait(false);
                    // scrub plaintext from ini; if the
                    // scrub fails the token still works
                    // this run but oz must remove it
                    try
                    {
                        await _ini.SetAsync(
                            "screenshots", "token", null)
                            .ConfigureAwait(false);
                        _log.Write("screenshots: ini " +
                            "token scrubbed after dpapi " +
                            "provisioning");
                    }
                    catch (Exception ex)
                    {
                        _log.Error("screenshots: could " +
                            "not scrub ini token -- " +
                            "remove [screenshots] token= " +
                            "by hand", ex);
                    }
                    return;
                }
                if (scfg.TokenFile != "")
                {
                    var path = Environment
                        .ExpandEnvironmentVariables(
                            scfg.TokenFile);
                    if (File.Exists(path))
                    {
                        var value = (await File
                            .ReadAllTextAsync(path)
                            .ConfigureAwait(false)).Trim();
                        if (value != "")
                        {
                            await StoreTokenDpapiAsync(
                                value, "token_file")
                                .ConfigureAwait(false);
                            try
                            {
                                File.Delete(path);
                                _log.Write(
                                    "screenshots: " +
                                    "token_file scrubbed " +
                                    "after dpapi " +
                                    "provisioning");
                            }
                            catch (Exception ex)
                            {
                                _log.Error(
                                    "screenshots: could " +
                                    "not delete " +
                                    "token_file -- " +
                                    "delete it by hand",
                                    ex);
                            }
                            return;
                        }
                    }
                    _log.Write("screenshots: token_file " +
                        "set but missing/empty; falling " +
                        "back to dpapi store");
                }
                if (File.Exists(TokenPath))
                {
                    var plain = DpapiUnprotect(
                        await File.ReadAllBytesAsync(
                            TokenPath)
                            .ConfigureAwait(false));
                    if (!string.IsNullOrEmpty(plain))
                    {
                        _indexerToken = plain;
                        _tokenSource = "dpapi";
                        _log.Write("screenshots: indexer " +
                            "token loaded from dpapi " +
                            "store");
                        return;
                    }
                    _log.Write("screenshots: dpapi token " +
                        "store unreadable (different " +
                        "user/machine?); re-provision " +
                        "via [screenshots] token=");
                }
                _tokenSource = "missing";
                _log.Write("screenshots: indexer token " +
                    "not provisioned -- uploads will " +
                    "retry/park. provision: put token= " +
                    "under [screenshots] in " +
                    "laplaya-remote.ini once and restart " +
                    "the deck; it dpapi-encrypts + " +
                    "scrubs the plaintext");
            }
            catch (Exception ex)
            {
                _log.Error("screenshots token " +
                    "provisioning", ex);
            }
        }

        private async Task StoreTokenDpapiAsync(
            string token, string source)
        {
            var cipher = DpapiProtect(token);
            WriteAtomicBytes(TokenPath, cipher);
            _indexerToken = token;
            _tokenSource = "dpapi";
            _log.Write("screenshots: indexer token " +
                "provisioned from " + source +
                " into dpapi store " + TokenPath);
            await Task.CompletedTask
                .ConfigureAwait(false);
        }

        // crypt32 dpapi, current-user scope. P/Invoke
        // because ProtectedData needs a nuget package on
        // this target; crypt32 is always present.
        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern bool CryptProtectData(
            ref DataBlob pDataIn, string? szDataDescr,
            IntPtr pOptionalEntropy, IntPtr pvReserved,
            IntPtr pPromptStruct, int dwFlags,
            ref DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern bool CryptUnprotectData(
            ref DataBlob pDataIn, IntPtr ppszDataDescr,
            IntPtr pOptionalEntropy, IntPtr pvReserved,
            IntPtr pPromptStruct, int dwFlags,
            ref DataBlob pDataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(
            IntPtr hMem);

        private const int CryptProtectUiForbidden = 0x1;

        private static byte[] DpapiProtect(string plain)
        {
            var bytes = Encoding.UTF8.GetBytes(plain);
            var inBlob = new DataBlob
            {
                cbData = bytes.Length,
                pbData = Marshal.AllocHGlobal(
                    bytes.Length),
            };
            var outBlob = new DataBlob();
            try
            {
                Marshal.Copy(bytes, 0, inBlob.pbData,
                    bytes.Length);
                if (!CryptProtectData(ref inBlob,
                        "casu-deck screenshot indexer",
                        IntPtr.Zero, IntPtr.Zero,
                        IntPtr.Zero,
                        CryptProtectUiForbidden,
                        ref outBlob))
                    throw new InvalidOperationException(
                        "CryptProtectData failed: " +
                        Marshal.GetLastWin32Error());
                var cipher = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, cipher, 0,
                    outBlob.cbData);
                return cipher;
            }
            finally
            {
                Marshal.FreeHGlobal(inBlob.pbData);
                if (outBlob.pbData != IntPtr.Zero)
                    LocalFree(outBlob.pbData);
            }
        }

        private static string DpapiUnprotect(
            byte[] cipher)
        {
            var inBlob = new DataBlob
            {
                cbData = cipher.Length,
                pbData = Marshal.AllocHGlobal(
                    cipher.Length),
            };
            var outBlob = new DataBlob();
            try
            {
                Marshal.Copy(cipher, 0, inBlob.pbData,
                    cipher.Length);
                if (!CryptUnprotectData(ref inBlob,
                        IntPtr.Zero, IntPtr.Zero,
                        IntPtr.Zero, IntPtr.Zero,
                        CryptProtectUiForbidden,
                        ref outBlob))
                    return "";
                var plain = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, plain, 0,
                    outBlob.cbData);
                return Encoding.UTF8.GetString(plain);
            }
            finally
            {
                Marshal.FreeHGlobal(inBlob.pbData);
                if (outBlob.pbData != IntPtr.Zero)
                    LocalFree(outBlob.pbData);
            }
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
                    _log.Write("screenshots: queue store " +
                        "unreadable (" + error + "), " +
                        "moved to " + bad +
                        ", starting empty");
                    return;
                }
                _queue = queue;
                if (dropped > 0)
                    _log.Write("screenshots: dropped " +
                        dropped + " corrupt queue rows");
            }
            catch (Exception ex)
            {
                _log.Error("screenshots load queue", ex);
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
                _log.Error("screenshots persist", ex);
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
                if (!SCfg.IsScreenshotFile(path)) return;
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
                _log.Error("screenshots candidate", ex);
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
                    _log.Error("screenshots candidate " +
                        "loop", ex);
                }
            }
        }

        private async Task EnqueueAsync(Candidate cand)
        {
            var cfg = await _ini.LoadAsync()
                .ConfigureAwait(false);
            var scfg = cfg.Screenshots;
            if (!scfg.Enabled) return;
            if (_paused)
            {
                lock (_gate) { _skippedPaused++; }
                _log.Write("screenshots: paused, " +
                    "skipped " +
                    Path.GetFileName(cand.Path));
                return;
            }
            var deny = ScreenshotDenylist.DenyReason(
                scfg, cand.Process, cand.Title);
            if (deny != "")
            {
                lock (_gate) { _skippedDenylist++; }
                _log.Write("screenshots: skipped " +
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
                _log.Write("screenshots: cannot read " +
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
                _log.Write("screenshots: duplicate " +
                    record.FileName + " (seen " +
                    record.SeenCount + "x), url " +
                    (record.Url == ""
                        ? "pending" : record.Url));
                if (record.Url != "" &&
                    cand.Source == "folder")
                    Uploaded?.Invoke(record,
                        cand.ClipboardSeq);
                return;
            }
            _log.Write("screenshots: captured " +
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
                var scfg = SCfg;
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
                        scfg.BackfillRecentDays,
                        DateTimeOffset.Now);
                    _backfillPlan = plan;
                    _backfillScannedAt =
                        DateTimeOffset.Now;
                }
                _log.Write("screenshots: backfill pile " +
                    plan.UnindexedCount +
                    " unindexed (" +
                    Mb(plan.UnindexedBytes) + "mb)" +
                    (scfg.BackfillRecentDays > 0
                        ? "; enqueueing " +
                          plan.RecentPaths.Count +
                          " from the last " +
                          scfg.BackfillRecentDays + "d"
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
                _log.Error("screenshots backfill scan",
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
                    ScreenshotRecord? record;
                    lock (_gate)
                    {
                        record = _paused ||
                                 !SCfg.Enabled ||
                                 _indexerToken == ""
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
                    _log.Error("screenshots worker", ex);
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
            var cfg = await _ini.LoadAsync()
                .ConfigureAwait(false);
            var scfg = cfg.Screenshots;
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
                    _log.Write("screenshots: " +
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

                using var form =
                    new MultipartFormDataContent();
                var fileContent =
                    new ByteArrayContent(bytes);
                fileContent.Headers.ContentType =
                    new MediaTypeHeaderValue(
                        UploadRules.ContentTypeFor(
                            fileName));
                form.Add(fileContent, "file", fileName);
                form.Add(new StringContent(
                    record.CapturedAt.ToString("o")),
                    "captured_at");
                form.Add(new StringContent(
                    record.Source), "source");
                if (record.Process != "")
                    form.Add(new StringContent(
                        record.Process), "app");
                if (record.Title != "")
                    form.Add(new StringContent(
                        record.Title), "title");
                // deck ocr omitted: no engine in this
                // TFM, box transcribes (see class note)
                form.Add(new StringContent(
                    scfg.Privacy), "privacy");
                form.Add(new StringContent(
                    record.Sha256), "sha256");

                using var req = new HttpRequestMessage(
                    HttpMethod.Post,
                    scfg.BaseUrl + "/img");
                req.Headers.Authorization =
                    new AuthenticationHeaderValue(
                        "Bearer", _indexerToken);
                req.Content = form;
                using var timeout =
                    new CancellationTokenSource(
                        TimeSpan.FromMinutes(5));
                using var linked = CancellationTokenSource
                    .CreateLinkedTokenSource(_cts.Token,
                        timeout.Token);
                using var resp = await Http.SendAsync(
                    req, linked.Token)
                    .ConfigureAwait(false);
                var body = await resp.Content
                    .ReadAsStringAsync()
                    .ConfigureAwait(false);
                var result = resp.IsSuccessStatusCode
                    ? ScreenshotWire.ParseUploadResult(
                        body)
                    : null;
                if (result == null)
                {
                    var detail = ScreenshotWire.ErrorOf(
                        body, "");
                    var message = "upload http " +
                        (int)resp.StatusCode +
                        (detail == ""
                            ? "" : ": " + detail);
                    // permanent contract errors park;
                    // auth/config/network retry (token
                    // may be provisioned/rotated, box
                    // may come back)
                    if ((int)resp.StatusCode == 413 ||
                        (int)resp.StatusCode == 415)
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
                _log.Write("screenshots: uploaded " +
                    record.FileName + " -> " +
                    result.Url +
                    (result.Deduped
                        ? " (deduped)" : "") +
                    " status=" + result.Status);
                if (record.Source == "folder")
                    Uploaded?.Invoke(record,
                        clipboardSeq);
            }
            catch (ParkException ex)
            {
                lock (_gate)
                {
                    _queue.ParkFailed(record, ex.Message,
                        DateTimeOffset.Now);
                    PersistLocked();
                }
                _log.Write("screenshots: parked " +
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
                _log.Write("screenshots: upload failed " +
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

        // share-image upload (oz dec 17 14:31 cst): same
        // indexer endpoint/token as screenshots; returns
        // public url, "" when no token or upload fails
        // (caller keeps clipboard/save path regardless)
        public async Task<string> UploadShareAsync(
            byte[] png, string fileName, string title)
        {
            if (_indexerToken == "" || png.Length == 0)
                return "";
            try
            {
                var scfg = SCfg;
                using var form =
                    new MultipartFormDataContent();
                var file = new ByteArrayContent(png);
                file.Headers.ContentType =
                    new MediaTypeHeaderValue("image/png");
                form.Add(file, "file", fileName);
                form.Add(new StringContent(
                    DateTimeOffset.Now.ToString("o")),
                    "captured_at");
                form.Add(new StringContent("irc-share"),
                    "source");
                form.Add(new StringContent("casu-deck"),
                    "app");
                if (title != "")
                    form.Add(new StringContent(title),
                        "title");
                form.Add(new StringContent(scfg.Privacy),
                    "privacy");
                form.Add(new StringContent(
                    ScreenshotWire.Sha256Hex(png)),
                    "sha256");
                using var req = new HttpRequestMessage(
                    HttpMethod.Post,
                    scfg.BaseUrl + "/img");
                req.Headers.Authorization =
                    new AuthenticationHeaderValue(
                        "Bearer", _indexerToken);
                req.Content = form;
                using var timeout =
                    new CancellationTokenSource(
                        TimeSpan.FromMinutes(2));
                using var resp = await Http.SendAsync(
                    req, timeout.Token)
                    .ConfigureAwait(false);
                var body = await resp.Content
                    .ReadAsStringAsync()
                    .ConfigureAwait(false);
                var result = resp.IsSuccessStatusCode
                    ? ScreenshotWire.ParseUploadResult(
                        body)
                    : null;
                return result?.Url ?? "";
            }
            catch (Exception ex)
            {
                _log.Error("share upload", ex);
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
            var scfg = SCfg;
            if (_indexerToken != "")
            {
                try
                {
                    var path = string.IsNullOrWhiteSpace(
                            query)
                        ? "/screenshots/recent?limit=" +
                          scfg.SearchLimit
                        : "/screenshots/search?q=" +
                          Uri.EscapeDataString(
                              query.Trim()) +
                          "&limit=" + scfg.SearchLimit;
                    using var req =
                        new HttpRequestMessage(
                            HttpMethod.Get,
                            scfg.BaseUrl + path);
                    req.Headers.Authorization =
                        new AuthenticationHeaderValue(
                            "Bearer", _indexerToken);
                    using var timeout =
                        new CancellationTokenSource(
                            TimeSpan.FromSeconds(15));
                    using var linked =
                        CancellationTokenSource
                            .CreateLinkedTokenSource(ct,
                                timeout.Token);
                    using var resp = await Http
                        .SendAsync(req, linked.Token)
                        .ConfigureAwait(false);
                    var body = await resp.Content
                        .ReadAsStringAsync()
                        .ConfigureAwait(false);
                    var rows = resp.IsSuccessStatusCode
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
                    _log.Write("screenshots: search http " +
                        (int)resp.StatusCode +
                        "; local mirror fallback");
                }
                catch (OperationCanceledException)
                    when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.Write("screenshots: search " +
                        "unreachable (" + ex.Message +
                        "); local mirror fallback");
                }
            }
            List<ScreenshotWire.ServerRow> local;
            lock (_gate)
            {
                local = _queue.Search(query,
                        scfg.SearchLimit)
                    .Select(ScreenshotWire.RowFromRecord)
                    .ToList();
            }
            return new SearchOutcome
            {
                Rows = local,
                FromServer = false,
                Note = _indexerToken == ""
                    ? "local mirror (indexer token not " +
                      "provisioned)"
                    : "local mirror (box unreachable)",
            };
        }

        // ---- shell surface ----

        public async Task<bool> TogglePauseAsync()
        {
            _paused = !_paused;
            try
            {
                await _ini.SetAsync("screenshots",
                    "paused",
                    _paused ? "true" : "false")
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Error("screenshots persist pause",
                    ex);
            }
            _log.Write("screenshots: " +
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
                _log.Write("screenshots: unparked " +
                    n + " failed rows");
                Wake();
                Changed?.Invoke();
            }
            return n;
        }

        public string StatusText()
        {
            lock (_gate)
            {
                var counts = _queue.CountsByState();
                var described = _queue.Records.Count(
                    r => r.ServerStatus == "described");
                var sb = new StringBuilder();
                sb.Append("screenshots: ")
                    .Append(SCfg.Enabled
                        ? "enabled" : "disabled")
                    .Append(_paused ? ", paused" : "")
                    .Append(", base ")
                    .Append(SCfg.BaseUrl)
                    .Append(", token ")
                    .Append(_tokenSource)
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
                    .Append(SCfg.Clipboard
                        ? "on (not implemented yet)"
                        : "off")
                    .Append(", privacy=")
                    .Append(SCfg.Privacy)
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
                        .Append(SCfg.BackfillRecentDays)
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

        public void Dispose()
        {
            try { _cts.Cancel(); } catch { }
            foreach (var w in _watchers)
            {
                try
                {
                    w.EnableRaisingEvents = false;
                    w.Dispose();
                }
                catch { }
            }
            Wake();
        }
    }
}
