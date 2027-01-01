using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Laplaya.Core;

namespace CasuDeck.LaScreenshots
{
    // semantic screenshot indexer, deck slice (oz go dec
    // 16 2026 21:42 cst; box contract cloud-box/
    // screenshot-indexer-contract.md, built/deployed
    // box-side dec 16). deck owns: folder watcher ->
    // size-stable debounce -> sha256 dedupe -> durable
    // queue -> POST {base_url}/img (bearer indexer token,
    // multipart file + captured_at/source/app/title/
    // privacy/sha256) -> immediate url toast+clipboard.
    // box owns: webp q90 transcode, ocr transcription,
    // harness vision description/tags, fts+vector index,
    // search/recent. deck search palette reads the box
    // search api, local mirror is the offline fallback.
    //
    // oz rulings: auto-upload ALL folder screenshots,
    // public-by-url ok (privacy=url), clipboard source
    // later toggle default OFF. pause + denylist gates
    // built anyway. originals never moved/deleted. the
    // indexer token is never logged anywhere; deck stores
    // it dpapi-encrypted (see service provisioning).
    //
    // this file is the module's pure domain:
    // [screenshots] config, denylist, debounce, queue
    // record/state/store/mirror json, dedupe, local
    // search, backfill planning, contract wire parse.
    // it lived in Laplaya.Core until core-extraction
    // step 8 (oz jan 1 2027): the module claims the
    // [screenshots] section (ScreenshotsSettings),
    // resolves it itself from the host-lent section
    // values + env, and core holds none of it. token
    // provisioning + authenticated http +
    // toast/clipboard stay the shell seam (contract
    // v11); the token value never crosses here --
    // ScreenshotsSettings.Resolve strips the secret
    // env names before this resolver sees them.
    public sealed class ScreenshotConfig
    {
        public const string DefaultBaseUrl =
            "https://up.casuconsulto.click";

        // seed denylist: password managers only. oz ruled
        // auto-upload-all; a vault screenshot is the one
        // class that should not ride that ruling by
        // accident. present-but-empty
        // denylist_processes= clears the seed.
        public static readonly string[]
            DefaultDenylistProcesses =
            {
                "1Password*", "Bitwarden*", "KeePass*",
                "LastPass*", "Dashlane*", "NordPass*",
            };

        public bool Enabled { get; set; } = true;
        // indexer base (contract): POST /img,
        // GET /screenshots/search|recent under here
        public string BaseUrl { get; set; } =
            DefaultBaseUrl;
        // one-time provisioning inputs, consumed at
        // startup: token= in ini (or token_file= path to a
        // plaintext file) is dpapi-encrypted into the
        // state dir and scrubbed from ini/disk. the value
        // is never logged. env token is runtime-only.
        public string Token { get; set; } = "";
        public string TokenFile { get; set; } = "";
        // explicit watch dirs (';'-separated, %ENV%
        // expanded). empty = Pictures\Screenshots +
        // Videos\Captures when WatchCaptures. explicit
        // list replaces defaults whole.
        public List<string> WatchDirs { get; set; } =
            new List<string>();
        public bool WatchCaptures { get; set; } = true;
        // clipboard source: later slice, toggle exists so
        // the config shape is settled; true today logs
        // not-implemented honestly, captures nothing.
        public bool Clipboard { get; set; }
        // initial pause; runtime toggle persists back to
        // this key so a restart stays paused.
        public bool Paused { get; set; }
        public List<string> DenylistProcesses { get; set; } =
            new List<string>(DefaultDenylistProcesses);
        public List<string> DenylistTitles { get; set; } =
            new List<string>();
        // privacy class sent on upload; url = public-by-
        // url (oz-approved default)
        public string Privacy { get; set; } = "url";
        // deck-side ocr: send ocr field / late ingest if
        // an engine exists. windows.media.ocr needs a
        // windows-sdk TFM this app does not target, so
        // today the field is omitted and the box
        // transcribes (contract: deck ocr wins if sent).
        public bool Ocr { get; set; } = true;
        public int SearchLimit { get; set; } = 50;
        // recent-only backfill on startup; 0 = off (the
        // existing pile is reported in status, never
        // mass-uploaded). >0 enqueues unindexed files
        // modified within that many days.
        public int BackfillRecentDays { get; set; }
        public bool CopyUrl { get; set; } = true;
        // "" = <cache_dir>/casu-deck-screenshots
        public string StateDirRaw { get; set; } = "";
        public int MaxAttempts { get; set; } = 5;
        public int RetryBaseSecs { get; set; } = 30;
        public int RetryMaxSecs { get; set; } = 1800;
        public int DebounceMs { get; set; } = 800;
        public List<string> Warnings { get; set; } =
            new List<string>();

        public static readonly string[] Extensions =
        {
            ".png", ".jpg", ".jpeg", ".webp", ".bmp",
            ".gif", ".heic",
        };

        public bool IsScreenshotFile(string path)
        {
            var ext = Path.GetExtension(path ?? "")
                .ToLowerInvariant();
            return Extensions.Contains(ext);
        }

        public List<string> ResolveWatchDirs(
            string picturesDir, string videosDir)
        {
            if (WatchDirs.Count > 0)
                return WatchDirs
                    .Select(d => Environment
                        .ExpandEnvironmentVariables(d.Trim()))
                    .Where(d => d != "")
                    .Distinct(StringComparer
                        .OrdinalIgnoreCase)
                    .ToList();
            var dirs = new List<string>();
            if (!string.IsNullOrEmpty(picturesDir))
                dirs.Add(Path.Combine(picturesDir,
                    "Screenshots"));
            if (WatchCaptures &&
                !string.IsNullOrEmpty(videosDir))
                dirs.Add(Path.Combine(videosDir,
                    "Captures"));
            return dirs;
        }

        // state dir resolution for the module
        // half (queue.json + mirror.json):
        // explicit state_dir (%ENV% expanded,
        // relative = under cache_dir), else
        // <cache_dir>/casu-deck-screenshots. the
        // shell token seam resolves the same raw
        // key with the same rule shell-side
        // (indexer-token.dpapi beside the queue);
        // ScreenshotTests pins this half, the
        // seam helper mirrors it.
        public string ResolveStateDir(string cacheDir)
        {
            var raw = Environment
                .ExpandEnvironmentVariables(
                    StateDirRaw.Trim());
            if (raw != "")
                return Path.IsPathRooted(raw)
                    ? raw
                    : Path.Combine(cacheDir, raw);
            return Path.Combine(cacheDir,
                "casu-deck-screenshots");
        }
    }

    public static class ScreenshotConfigResolver
    {
        // env LAPLAYA_SCREENSHOTS_* > ini [screenshots] >
        // default. invalid -> default + Warnings entry
        // (knob-layer honesty; the pipeline must not die
        // on a typo, and must not silently eat it either).
        // token values never appear in warnings.
        // values = the [screenshots] section as
        // lent by the host (GetIniSection; secret
        // keys already filtered shell-side, and
        // ScreenshotsSettings.Resolve strips the
        // secret env names). present-but-empty
        // stays distinct from absent, exactly as
        // the ini document read it in core.
        public static ScreenshotConfig Resolve(
            IReadOnlyDictionary<string, string> values,
            Func<string, string?>? env = null)
        {
            env ??= Environment.GetEnvironmentVariable;
            var cfg = new ScreenshotConfig();

            string? Raw(string envName, string key)
            {
                var e = env(envName);
                if (e != null) return e.Trim();
                if (values.TryGetValue(key, out var v))
                    return (v ?? "").Trim();
                return null;
            }
            void Warn(string key, string raw, string used) =>
                cfg.Warnings.Add("config: invalid " +
                    "[screenshots] " + key + " '" + raw +
                    "', using " + used);
            bool Bool(string envName, string key,
                bool fallback)
            {
                var raw = Raw(envName, key);
                if (string.IsNullOrEmpty(raw))
                    return fallback;
                switch (raw.ToLowerInvariant())
                {
                    case "1": case "true": case "yes":
                    case "on": return true;
                    case "0": case "false": case "no":
                    case "off": return false;
                    default:
                        Warn(key, raw,
                            fallback ? "true" : "false");
                        return fallback;
                }
            }
            int Int(string envName, string key,
                int fallback, int min, int max)
            {
                var raw = Raw(envName, key);
                if (string.IsNullOrEmpty(raw))
                    return fallback;
                if (IniValues.TryInt(raw, out var n) &&
                    n >= min && n <= max) return n;
                Warn(key, raw, fallback.ToString());
                return fallback;
            }
            List<string>? List(string envName, string key)
            {
                var raw = Raw(envName, key);
                if (raw == null) return null;
                return raw.Split(';')
                    .Select(s => s.Trim())
                    .Where(s => s != "")
                    .ToList();
            }
            bool IsUrl(string v) =>
                Uri.TryCreate(v, UriKind.Absolute,
                    out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps ||
                 uri.Scheme == Uri.UriSchemeHttp) &&
                uri.Host != "";

            cfg.Enabled = Bool(
                "LAPLAYA_SCREENSHOTS_ENABLED",
                "enabled", true);
            var baseRaw = Raw(
                "LAPLAYA_SCREENSHOTS_BASE_URL", "base_url");
            if (!string.IsNullOrEmpty(baseRaw))
            {
                if (IsUrl(baseRaw))
                    cfg.BaseUrl = baseRaw.TrimEnd('/');
                else Warn("base_url", baseRaw,
                    ScreenshotConfig.DefaultBaseUrl);
            }
            cfg.Token = Raw("LAPLAYA_SCREENSHOTS_TOKEN",
                "token") ?? "";
            cfg.TokenFile = Raw(
                "LAPLAYA_SCREENSHOTS_TOKEN_FILE",
                "token_file") ?? "";
            cfg.WatchDirs = List(
                "LAPLAYA_SCREENSHOTS_WATCH_DIRS",
                "watch_dirs") ?? new List<string>();
            cfg.WatchCaptures = Bool(
                "LAPLAYA_SCREENSHOTS_WATCH_CAPTURES",
                "watch_captures", true);
            cfg.Clipboard = Bool(
                "LAPLAYA_SCREENSHOTS_CLIPBOARD",
                "clipboard", false);
            cfg.Paused = Bool(
                "LAPLAYA_SCREENSHOTS_PAUSED",
                "paused", false);
            cfg.DenylistProcesses = List(
                "LAPLAYA_SCREENSHOTS_DENYLIST_PROCESSES",
                "denylist_processes") ??
                new List<string>(ScreenshotConfig
                    .DefaultDenylistProcesses);
            cfg.DenylistTitles = List(
                "LAPLAYA_SCREENSHOTS_DENYLIST_TITLES",
                "denylist_titles") ?? new List<string>();
            var privacy = Raw(
                "LAPLAYA_SCREENSHOTS_PRIVACY", "privacy");
            if (!string.IsNullOrEmpty(privacy))
                cfg.Privacy = privacy;
            cfg.Ocr = Bool("LAPLAYA_SCREENSHOTS_OCR",
                "ocr", true);
            cfg.SearchLimit = Int(
                "LAPLAYA_SCREENSHOTS_SEARCH_LIMIT",
                "search_limit", 50, 1, 500);
            cfg.BackfillRecentDays = Int(
                "LAPLAYA_SCREENSHOTS_BACKFILL_RECENT_DAYS",
                "backfill_recent_days", 0, 0, 3650);
            cfg.CopyUrl = Bool(
                "LAPLAYA_SCREENSHOTS_COPY_URL",
                "copy_url", true);
            cfg.StateDirRaw = Raw(
                "LAPLAYA_SCREENSHOTS_STATE_DIR",
                "state_dir") ?? "";
            cfg.MaxAttempts = Int(
                "LAPLAYA_SCREENSHOTS_MAX_ATTEMPTS",
                "max_attempts", 5, 1, 100);
            cfg.RetryBaseSecs = Int(
                "LAPLAYA_SCREENSHOTS_RETRY_BASE_SECS",
                "retry_base_secs", 30, 1, 86400);
            cfg.RetryMaxSecs = Int(
                "LAPLAYA_SCREENSHOTS_RETRY_MAX_SECS",
                "retry_max_secs", 1800, 1, 86400);
            if (cfg.RetryMaxSecs < cfg.RetryBaseSecs)
                cfg.RetryMaxSecs = cfg.RetryBaseSecs;
            cfg.DebounceMs = Int(
                "LAPLAYA_SCREENSHOTS_DEBOUNCE_MS",
                "debounce_ms", 800, 0, 60000);
            return cfg;
        }
    }

    // denylist: wildcard patterns (* ?), case-insensitive,
    // against foreground process + window title at
    // capture-detect time (approx for folder events). a
    // pattern with no wildcards is a substring match --
    // least surprising reading of a hand-written list.
    public static class ScreenshotDenylist
    {
        public static bool Matches(
            IEnumerable<string> patterns, string? value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            foreach (var p in patterns)
            {
                var pat = (p ?? "").Trim();
                if (pat == "") continue;
                if (!pat.Contains('*') &&
                    !pat.Contains('?'))
                {
                    if (value.IndexOf(pat,
                            StringComparison
                                .OrdinalIgnoreCase) >= 0)
                        return true;
                    continue;
                }
                var rx = "^" + Regex.Escape(pat)
                    .Replace("\\*", ".*")
                    .Replace("\\?", ".") + "$";
                if (Regex.IsMatch(value, rx,
                        RegexOptions.IgnoreCase))
                    return true;
            }
            return false;
        }

        public static string DenyReason(
            ScreenshotConfig cfg, string? process,
            string? title)
        {
            if (Matches(cfg.DenylistProcesses, process))
                return "denylist process " + process;
            if (Matches(cfg.DenylistTitles, title))
                return "denylist title pattern";
            return "";
        }
    }

    // file-size-stable debounce: snipping tool / game bar
    // write non-atomically, watcher events fire mid-write.
    // stable = size+mtime unchanged across at least two
    // polls spanning the debounce window, size > 0.
    public sealed class FileStabilityTracker
    {
        private sealed class Obs
        {
            public long Size;
            public long MtimeTicks;
            public DateTimeOffset FirstSeen;
            public int Polls;
        }

        private readonly Dictionary<string, Obs> _obs =
            new Dictionary<string, Obs>(
                StringComparer.OrdinalIgnoreCase);
        private readonly int _debounceMs;

        public FileStabilityTracker(int debounceMs)
        {
            _debounceMs = Math.Max(0, debounceMs);
        }

        public int Pending => _obs.Count;

        public bool Observe(string path, long size,
            long mtimeTicks, DateTimeOffset now)
        {
            if (size <= 0)
            {
                _obs.Remove(path);
                return false;
            }
            if (!_obs.TryGetValue(path, out var o) ||
                o.Size != size ||
                o.MtimeTicks != mtimeTicks)
            {
                _obs[path] = new Obs
                {
                    Size = size,
                    MtimeTicks = mtimeTicks,
                    FirstSeen = now,
                    Polls = 1,
                };
                return _debounceMs == 0;
            }
            o.Polls++;
            if (o.Polls >= 2 &&
                (now - o.FirstSeen).TotalMilliseconds >=
                    _debounceMs)
            {
                _obs.Remove(path);
                return true;
            }
            return false;
        }

        public void Forget(string path) =>
            _obs.Remove(path);

        public void Prune(DateTimeOffset now,
            TimeSpan maxAge)
        {
            var dead = _obs
                .Where(kv => now - kv.Value.FirstSeen >
                    maxAge)
                .Select(kv => kv.Key).ToList();
            foreach (var k in dead) _obs.Remove(k);
        }
    }

    // one screenshot through the deck pipeline:
    // captured -> done (uploaded; box describes async)
    // or failed (parked). server_* mirror the contract
    // row as last seen (upload response, then search
    // merges refresh description/tags/ocr/status).
    public sealed class ScreenshotRecord
    {
        public const string Captured = "captured";
        public const string Done = "done";
        public const string Failed = "failed";
        public const string StageUpload = "upload";

        public string Id { get; set; } = ""; // = sha256
        public string Sha256 { get; set; } = "";
        public string Path { get; set; } = "";
        public string FileName { get; set; } = "";
        public string Source { get; set; } = "folder";
        public DateTimeOffset CapturedAt { get; set; }
        public DateTimeOffset DetectedAt { get; set; }
        public DateTimeOffset LastSeenAt { get; set; }
        public int SeenCount { get; set; } = 1;
        public string Process { get; set; } = "";
        public string Title { get; set; } = "";
        public string TitleConfidence { get; set; } =
            "approx";
        public int Width { get; set; }
        public int Height { get; set; }
        public long Bytes { get; set; }
        public string State { get; set; } = Captured;
        public string Url { get; set; } = "";
        public string ServerId { get; set; } = "";
        // uploaded|described|describe_failed|"" (box)
        public string ServerStatus { get; set; } = "";
        public bool Deduped { get; set; }
        // box-async (omitted, box transcribes) |
        // sent (deck ocr field) | skipped
        public string OcrState { get; set; } = "box-async";
        public string OcrText { get; set; } = "";
        public string Description { get; set; } = "";
        public List<string> Tags { get; set; } =
            new List<string>();
        public int UploadAttempts { get; set; }
        public string FailedStage { get; set; } = "";
        public string LastError { get; set; } = "";
        public DateTimeOffset? NextRetryAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }

        public bool IsTerminal =>
            State == Done || State == Failed;

        public JsonObject ToJson() => new JsonObject
        {
            ["id"] = Id,
            ["sha256"] = Sha256,
            ["path"] = Path,
            ["filename"] = FileName,
            ["source"] = Source,
            ["captured_at"] = CapturedAt.ToString("o"),
            ["detected_at"] = DetectedAt.ToString("o"),
            ["last_seen_at"] = LastSeenAt.ToString("o"),
            ["seen_count"] = SeenCount,
            ["process"] = Process,
            ["title"] = Title,
            ["title_confidence"] = TitleConfidence,
            ["width"] = Width,
            ["height"] = Height,
            ["bytes"] = Bytes,
            ["state"] = State,
            ["url"] = Url,
            ["server_id"] = ServerId,
            ["server_status"] = ServerStatus,
            ["deduped"] = Deduped,
            ["ocr_state"] = OcrState,
            ["ocr_text"] = OcrText,
            ["description"] = Description,
            ["tags"] = new JsonArray(Tags
                .Select(t => (JsonNode)
                    JsonValue.Create(t)!)
                .ToArray()),
            ["upload_attempts"] = UploadAttempts,
            ["failed_stage"] = FailedStage,
            ["last_error"] = LastError,
            ["next_retry_at"] =
                NextRetryAt?.ToString("o"),
            ["updated_at"] = UpdatedAt.ToString("o"),
        };

        public static ScreenshotRecord? FromJson(
            JsonObject o)
        {
            string S(string k)
            {
                try
                {
                    return o[k]?.GetValue<string>() ?? "";
                }
                catch { return ""; }
            }
            int I(string k)
            {
                try { return o[k]?.GetValue<int>() ?? 0; }
                catch { return 0; }
            }
            long L(string k)
            {
                try { return o[k]?.GetValue<long>() ?? 0; }
                catch { return 0; }
            }
            bool B(string k)
            {
                try
                {
                    return o[k]?.GetValue<bool>() ?? false;
                }
                catch { return false; }
            }
            DateTimeOffset T(string k) =>
                DateTimeOffset.TryParse(S(k), out var t)
                    ? t : DateTimeOffset.MinValue;
            var rec = new ScreenshotRecord
            {
                Id = S("id"),
                Sha256 = S("sha256"),
                Path = S("path"),
                FileName = S("filename"),
                Source = S("source") is { Length: > 0 } src
                    ? src : "folder",
                CapturedAt = T("captured_at"),
                DetectedAt = T("detected_at"),
                LastSeenAt = T("last_seen_at"),
                SeenCount = Math.Max(1, I("seen_count")),
                Process = S("process"),
                Title = S("title"),
                TitleConfidence =
                    S("title_confidence")
                        is { Length: > 0 } tc
                        ? tc : "approx",
                Width = I("width"),
                Height = I("height"),
                Bytes = L("bytes"),
                State = S("state"),
                Url = S("url"),
                ServerId = S("server_id"),
                ServerStatus = S("server_status"),
                Deduped = B("deduped"),
                OcrState = S("ocr_state")
                    is { Length: > 0 } os
                    ? os : "box-async",
                OcrText = S("ocr_text"),
                Description = S("description"),
                UploadAttempts = I("upload_attempts"),
                FailedStage = S("failed_stage"),
                LastError = S("last_error"),
                UpdatedAt = T("updated_at"),
            };
            if (o["tags"] is JsonArray tags)
                foreach (var t in tags)
                {
                    try
                    {
                        var v = t?.GetValue<string>();
                        if (!string.IsNullOrEmpty(v))
                            rec.Tags.Add(v);
                    }
                    catch { }
                }
            if (DateTimeOffset.TryParse(
                    S("next_retry_at"), out var rt))
                rec.NextRetryAt = rt;
            if (rec.Sha256 == "") return null;
            if (rec.Id == "") rec.Id = rec.Sha256;
            if (rec.State is not (Captured or Done or
                    Failed))
                return null;
            return rec;
        }
    }

    // durable queue + local mirror, in memory. service
    // persists ToStoreJson() atomically on every
    // transition (queue.json) and MirrorJson() beside it
    // (mirror.json, offline-search projection). resume =
    // parse + NextDue; in-flight is never persisted, and
    // server dedupe by sha256 makes upload retries safe
    // (same id/url back, deduped=true).
    public sealed class ScreenshotQueue
    {
        public const int StoreVersion = 1;

        private readonly List<ScreenshotRecord> _records =
            new List<ScreenshotRecord>();
        private readonly Dictionary<string,
            ScreenshotRecord> _byHash =
            new Dictionary<string, ScreenshotRecord>(
                StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<ScreenshotRecord> Records =>
            _records;
        public int Count => _records.Count;

        public ScreenshotRecord? ByHash(string sha256) =>
            _byHash.TryGetValue(sha256 ?? "", out var r)
                ? r : null;

        public ScreenshotRecord? ByServerId(string id) =>
            string.IsNullOrEmpty(id)
                ? null
                : _records.FirstOrDefault(r =>
                    r.ServerId == id);

        public bool KnownPath(string path) => _records
            .Any(r => string.Equals(r.Path, path,
                StringComparison.OrdinalIgnoreCase));

        // dedupe by sha256: same image re-saved bumps
        // last_seen, never a second upload.
        public (ScreenshotRecord, bool) AddOrDedupe(
            ScreenshotRecord candidate,
            DateTimeOffset now)
        {
            if (_byHash.TryGetValue(candidate.Sha256,
                    out var existing))
            {
                existing.LastSeenAt = now;
                existing.SeenCount++;
                existing.UpdatedAt = now;
                return (existing, false);
            }
            candidate.Id = candidate.Sha256;
            candidate.LastSeenAt = now;
            candidate.UpdatedAt = now;
            _records.Add(candidate);
            _byHash[candidate.Sha256] = candidate;
            return (candidate, true);
        }

        public ScreenshotRecord? NextDue(
            DateTimeOffset now) => _records
            .Where(r => !r.IsTerminal &&
                (r.NextRetryAt == null ||
                 r.NextRetryAt <= now))
            .OrderBy(r => r.DetectedAt)
            .FirstOrDefault();

        public DateTimeOffset? NextRetryDue() => _records
            .Where(r => !r.IsTerminal &&
                r.NextRetryAt != null)
            .Select(r => r.NextRetryAt)
            .Min();

        public void MarkUploaded(ScreenshotRecord r,
            ScreenshotWire.UploadResult result,
            DateTimeOffset now)
        {
            r.Url = result.Url;
            r.ServerId = result.Id;
            r.ServerStatus = result.Status;
            r.Deduped = result.Deduped;
            r.State = ScreenshotRecord.Done;
            r.NextRetryAt = null;
            r.LastError = "";
            r.UpdatedAt = now;
        }

        // upload failure: attempts++, exponential backoff,
        // park in failed at max attempts. true = parked.
        public bool MarkUploadFailed(ScreenshotRecord r,
            string error, ScreenshotConfig cfg,
            DateTimeOffset now)
        {
            r.UploadAttempts++;
            r.LastError = error ?? "";
            r.UpdatedAt = now;
            if (r.UploadAttempts >= cfg.MaxAttempts)
            {
                r.State = ScreenshotRecord.Failed;
                r.FailedStage =
                    ScreenshotRecord.StageUpload;
                r.NextRetryAt = null;
                return true;
            }
            var backoff = Math.Min(cfg.RetryMaxSecs,
                cfg.RetryBaseSecs * Math.Pow(2,
                    Math.Max(0, r.UploadAttempts - 1)));
            r.NextRetryAt = now.AddSeconds(backoff);
            return false;
        }

        // permanent failure (corrupt, over cap after
        // recompress, file gone): park immediately.
        public void ParkFailed(ScreenshotRecord r,
            string error, DateTimeOffset now)
        {
            r.State = ScreenshotRecord.Failed;
            r.FailedStage = ScreenshotRecord.StageUpload;
            r.LastError = error ?? "";
            r.NextRetryAt = null;
            r.UpdatedAt = now;
        }

        // file changed between capture and upload (same
        // path overwritten): re-key to current bytes.
        // false when another row owns that hash.
        public bool Rekey(ScreenshotRecord r,
            string newSha256, DateTimeOffset now)
        {
            if (string.Equals(r.Sha256, newSha256,
                    StringComparison.OrdinalIgnoreCase))
                return true;
            if (_byHash.ContainsKey(newSha256))
                return false;
            _byHash.Remove(r.Sha256);
            r.Sha256 = newSha256;
            r.Id = newSha256;
            r.UpdatedAt = now;
            _byHash[newSha256] = r;
            return true;
        }

        public int RetryFailed(DateTimeOffset now)
        {
            var n = 0;
            foreach (var r in _records.Where(
                         r => r.State ==
                             ScreenshotRecord.Failed))
            {
                r.State = ScreenshotRecord.Captured;
                r.UploadAttempts = 0;
                r.FailedStage = "";
                r.LastError = "";
                r.NextRetryAt = now;
                r.UpdatedAt = now;
                n++;
            }
            return n;
        }

        // merge a server search row into the mirror when
        // it is one of ours (server id match): refresh
        // description/tags/ocr/status/url. true = merged.
        public bool MergeServerRow(
            ScreenshotWire.ServerRow row,
            DateTimeOffset now)
        {
            var r = ByServerId(row.Id);
            if (r == null) return false;
            if (row.Url != "") r.Url = row.Url;
            if (row.Status != "")
                r.ServerStatus = row.Status;
            if (row.Description != "")
                r.Description = row.Description;
            if (row.Ocr != "") r.OcrText = row.Ocr;
            if (row.Tags.Count > 0) r.Tags = row.Tags;
            r.UpdatedAt = now;
            return true;
        }

        public Dictionary<string, int> CountsByState()
        {
            var counts = new Dictionary<string, int>
            {
                [ScreenshotRecord.Captured] = 0,
                [ScreenshotRecord.Done] = 0,
                [ScreenshotRecord.Failed] = 0,
            };
            foreach (var r in _records)
                if (counts.ContainsKey(r.State))
                    counts[r.State]++;
            return counts;
        }

        public string ToStoreJson()
        {
            var root = new JsonObject
            {
                ["version"] = StoreVersion,
                ["records"] = new JsonArray(_records
                    .Select(r => (JsonNode)r.ToJson())
                    .ToArray()),
            };
            return root.ToJsonString(
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                });
        }

        public static ScreenshotQueue ParseStoreJson(
            string json, out int dropped, out string error)
        {
            dropped = 0;
            error = "";
            var queue = new ScreenshotQueue();
            try
            {
                var root = JsonNode.Parse(json)
                    as JsonObject;
                if (root?["records"] is not JsonArray arr)
                {
                    error = "no records array";
                    return queue;
                }
                foreach (var node in arr)
                {
                    var rec = node is JsonObject o
                        ? ScreenshotRecord.FromJson(o)
                        : null;
                    if (rec == null ||
                        queue._byHash.ContainsKey(
                            rec.Sha256))
                    {
                        dropped++;
                        continue;
                    }
                    queue._records.Add(rec);
                    queue._byHash[rec.Sha256] = rec;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            return queue;
        }

        // offline-search projection. no tokens, ever.
        public string MirrorJson(DateTimeOffset now)
        {
            var rows = _records
                .OrderByDescending(r => r.CapturedAt)
                .Select(r => (JsonNode)new JsonObject
                {
                    ["id"] = r.Id,
                    ["sha256"] = r.Sha256,
                    ["server_id"] = r.ServerId,
                    ["url"] = r.Url,
                    ["filename"] = r.FileName,
                    ["path"] = r.Path,
                    ["source"] = r.Source,
                    ["captured_at"] =
                        r.CapturedAt.ToString("o"),
                    ["app"] = r.Process,
                    ["title"] = r.Title,
                    ["width"] = r.Width,
                    ["height"] = r.Height,
                    ["state"] = r.State,
                    ["server_status"] = r.ServerStatus,
                    ["ocr"] = r.OcrText,
                    ["ocr_state"] = r.OcrState,
                    ["description"] = r.Description,
                    ["tags"] = new JsonArray(r.Tags
                        .Select(t => (JsonNode)
                            JsonValue.Create(t)!)
                        .ToArray()),
                })
                .ToArray();
            var root = new JsonObject
            {
                ["version"] = StoreVersion,
                ["generated_at"] = now.ToString("o"),
                ["records"] = new JsonArray(rows),
            };
            return root.ToJsonString(
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                });
        }

        // local mirror search (offline fallback): every
        // token must hit ocr/description/title/filename/
        // process/tags; title-ish outranks ocr-only.
        public List<ScreenshotRecord> Search(
            string query, int limit = 200)
        {
            var tokens = (query ?? "")
                .Split(new[] { ' ', '\t' },
                    StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.ToLowerInvariant())
                .ToArray();
            bool Hit(string hay, string tok) =>
                hay != "" && hay.IndexOf(tok,
                    StringComparison.OrdinalIgnoreCase) >= 0;
            var scored =
                new List<(ScreenshotRecord, int)>();
            foreach (var r in _records)
            {
                var score = 0;
                var ok = true;
                foreach (var tok in tokens)
                {
                    var s = 0;
                    if (Hit(r.Title, tok) ||
                        Hit(r.FileName, tok) ||
                        Hit(r.Process, tok) ||
                        Hit(r.Description, tok) ||
                        r.Tags.Any(t => Hit(t, tok)))
                        s = 3;
                    else if (Hit(r.OcrText, tok))
                        s = 1;
                    if (s == 0) { ok = false; break; }
                    score += s;
                }
                if (ok) scored.Add((r, score));
            }
            return scored
                .OrderByDescending(x => x.Item2)
                .ThenByDescending(
                    x => x.Item1.CapturedAt)
                .Take(Math.Max(1, limit))
                .Select(x => x.Item1)
                .ToList();
        }
    }

    // backfill planning (pure): unindexed pile report
    // (count+bytes, status only -- no mass upload) and
    // recent-only candidates when configured. path-based;
    // hash dedupe still catches repeats at enqueue.
    public static class ScreenshotBackfill
    {
        public sealed class Plan
        {
            public int UnindexedCount { get; set; }
            public long UnindexedBytes { get; set; }
            public List<string> RecentPaths { get; set; } =
                new List<string>();
            public long RecentBytes { get; set; }
        }

        public static Plan Make(
            IEnumerable<(string Path, long Bytes,
                DateTimeOffset Modified)> files,
            Func<string, bool> knownPath,
            int recentDays, DateTimeOffset now)
        {
            var plan = new Plan();
            var cutoff = recentDays > 0
                ? now.AddDays(-recentDays)
                : DateTimeOffset.MaxValue;
            foreach (var f in files)
            {
                if (knownPath(f.Path)) continue;
                plan.UnindexedCount++;
                plan.UnindexedBytes += f.Bytes;
                if (recentDays > 0 &&
                    f.Modified >= cutoff)
                {
                    plan.RecentPaths.Add(f.Path);
                    plan.RecentBytes += f.Bytes;
                }
            }
            return plan;
        }
    }

    // contract wire shapes (cloud-box/
    // screenshot-indexer-contract.md).
    public static class ScreenshotWire
    {
        public static string Sha256Hex(byte[] bytes)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(bytes);
            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash)
                sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public sealed class UploadResult
        {
            public bool Ok { get; set; }
            public bool Deduped { get; set; }
            public string Id { get; set; } = "";
            public string Url { get; set; } = "";
            public string Status { get; set; } = "";
        }

        // POST /img 200: {ok,deduped,id,url,status}
        public static UploadResult? ParseUploadResult(
            string json)
        {
            try
            {
                var root = JsonNode.Parse(json)
                    as JsonObject;
                if (root == null) return null;
                var result = new UploadResult
                {
                    Ok = Bool(root, "ok"),
                    Deduped = Bool(root, "deduped"),
                    Id = Str(root, "id"),
                    Url = Str(root, "url"),
                    Status = Str(root, "status"),
                };
                return result.Ok && result.Url != ""
                    ? result
                    : null;
            }
            catch
            {
                return null;
            }
        }

        public sealed class ServerRow
        {
            public string Id { get; set; } = "";
            public string Url { get; set; } = "";
            public string Slug { get; set; } = "";
            public DateTimeOffset? CapturedAt { get; set; }
            public string App { get; set; } = "";
            public string Title { get; set; } = "";
            public string Description { get; set; } = "";
            public List<string> Tags { get; set; } =
                new List<string>();
            public string Ocr { get; set; } = "";
            public string Privacy { get; set; } = "";
            public string Status { get; set; } = "";
            public double? Score { get; set; }
            // local-only fields for the palette row when
            // this row came from the mirror fallback
            public string LocalPath { get; set; } = "";
            public string FileName { get; set; } = "";
            public string LocalState { get; set; } = "";
        }

        // GET /screenshots/search|recent:
        // {ok, query?, results:[row,...]}
        public static List<ServerRow>? ParseSearchResults(
            string json)
        {
            try
            {
                var root = JsonNode.Parse(json)
                    as JsonObject;
                if (root == null || !Bool(root, "ok"))
                    return null;
                if (root["results"] is not JsonArray arr)
                    return null;
                var rows = new List<ServerRow>();
                foreach (var node in arr)
                {
                    if (node is not JsonObject o)
                        continue;
                    var row = new ServerRow
                    {
                        Id = Str(o, "id"),
                        Url = Str(o, "url"),
                        Slug = Str(o, "slug"),
                        App = Str(o, "app"),
                        Title = Str(o, "title"),
                        Description =
                            Str(o, "description"),
                        Ocr = Str(o, "ocr"),
                        Privacy = Str(o, "privacy"),
                        Status = Str(o, "status"),
                    };
                    if (DateTimeOffset.TryParse(
                            Str(o, "captured_at"),
                            out var at))
                        row.CapturedAt = at;
                    try
                    {
                        row.Score = o["score"]
                            ?.GetValue<double>();
                    }
                    catch { }
                    if (o["tags"] is JsonArray tags)
                        foreach (var t in tags)
                        {
                            try
                            {
                                var v = t
                                    ?.GetValue<string>();
                                if (!string.IsNullOrEmpty(
                                        v))
                                    row.Tags.Add(v);
                            }
                            catch { }
                        }
                    rows.Add(row);
                }
                return rows;
            }
            catch
            {
                return null;
            }
        }

        // local mirror record -> palette row shape
        public static ServerRow RowFromRecord(
            ScreenshotRecord r) => new ServerRow
        {
            Id = r.ServerId,
            Url = r.Url,
            CapturedAt = r.CapturedAt,
            App = r.Process,
            Title = r.Title,
            Description = r.Description,
            Tags = new List<string>(r.Tags),
            Ocr = r.OcrText,
            Status = r.ServerStatus,
            LocalPath = r.Path,
            FileName = r.FileName,
            LocalState = r.State,
        };

        // POST /screenshots/ingest late-metadata body
        // (deck ocr when an engine lands; privacy flip).
        public static string BuildIngestBody(
            string sha256, string? ocr, string? title,
            string? app, string? privacy)
        {
            var body = new JsonObject
            {
                ["sha256"] = sha256,
            };
            if (!string.IsNullOrEmpty(ocr))
                body["ocr"] = ocr;
            if (!string.IsNullOrEmpty(title))
                body["title"] = title;
            if (!string.IsNullOrEmpty(app))
                body["app"] = app;
            if (!string.IsNullOrEmpty(privacy))
                body["privacy"] = privacy;
            return body.ToJsonString();
        }

        // error text from a contract error body, never
        // echoing anything credential-shaped: only a
        // short error/message field if present.
        public static string ErrorOf(string json,
            string fallback)
        {
            try
            {
                var root = JsonNode.Parse(json ?? "")
                    as JsonObject;
                if (root == null) return fallback;
                var msg = Str(root, "error");
                if (msg == "") msg = Str(root, "message");
                if (msg.Length > 200)
                    msg = msg.Substring(0, 200);
                return msg == "" ? fallback : msg;
            }
            catch
            {
                return fallback;
            }
        }

        private static string Str(JsonObject o, string k)
        {
            try
            {
                return o[k]?.GetValue<string>() ?? "";
            }
            catch { return ""; }
        }

        private static bool Bool(JsonObject o, string k)
        {
            try
            {
                return o[k]?.GetValue<bool>() ?? false;
            }
            catch { return false; }
        }
    }
}
