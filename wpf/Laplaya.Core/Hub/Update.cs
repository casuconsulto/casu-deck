using System;
using System.Text.Json.Nodes;

namespace Laplaya.Core
{
    // self-update (oz dec 14 2026: redownload/extract/kill/copy/
    // relaunch every build is pain). ci publishes a rolling
    // `edge` github release: casu-deck.zip + version.json +
    // sha256. the ci run number is only the feed snapshot id
    // (top-level "build"/"snapshot"); each component owns its
    // version + build counter (ComponentVersion.cs,
    // docs/module-feed.md per-artifact versioning). pure
    // logic here, io in Services/UpdateService.cs.
    // app identity (oz dec 16 22:38 cst): the wpf shell is
    // casu-deck; laplaya-wpf is the legacy exe name kept as
    // a transition alias (tiny forwarder stub in the zip,
    // old updater hardcodes it; stub execs casu-deck.exe
    // casu-deck.exe). la.playa remains the player module.
    public static class AppIdentity
    {
        public const string Name = "casu-deck";
        // casu-deck.exe is the bootstrapper (oz dec 26
        // 2026): tiny go launcher that finds a .net 8
        // desktop runtime or installs it locally beside
        // the exe, then execs the framework-dependent
        // shell. the shell used to BE casu-deck.exe,
        // self-contained, ~68mb a download; now the
        // runtime is a dependency and the shell download
        // is app-only. every external launch path (run
        // key, watchdog, shortcuts, staged updater,
        // handoff) still names casu-deck.exe.
        public const string ExeName = "casu-deck.exe";
        public const string ShellExeName =
            "casu-deck-shell.exe";
        public const string LegacyExeName = "laplaya-wpf.exe";

        // the daemon exe (oz dec 26 2026): laplaya.exe
        // renamed casu-daemon.exe -- la.playa is one
        // module among many, the daemon is not the
        // player. legacy name stays recognized
        // everywhere a running or staged daemon is
        // matched, spawned, or stopped, so pre-rename
        // installs migrate on update instead of
        // orphaning a holder the new shell can't see.
        public const string DaemonExeName = "casu-daemon.exe";
        public const string LegacyDaemonExeName = "laplaya.exe";

        public static bool IsDaemonExeName(string? fileName) =>
            string.Equals(fileName, DaemonExeName,
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, LegacyDaemonExeName,
                StringComparison.OrdinalIgnoreCase);

        // staged daemon pick: new name wins, legacy
        // accepted so pre-rename packages still apply.
        public static string? PickDaemonExe(
            bool hasNew, bool hasLegacy) =>
            hasNew ? DaemonExeName
                : hasLegacy ? LegacyDaemonExeName : null;

        // launcher path for self-relaunch surfaces (run
        // key, restart relauncher): the bootstrapper
        // beside the running shell when present, else
        // the shell itself (dev builds, pre-bootstrapper
        // installs). launching the shell directly skips
        // the runtime check -- fine while it is running,
        // wrong at login if the runtime was local-only.
        public static string LauncherPath(
            string exeDir, string processPath,
            Func<string, bool> exists)
        {
            var launcher = System.IO.Path.Combine(
                exeDir, ExeName);
            return exists(launcher) ? launcher : processPath;
        }

        public static bool IsShellExeName(string? fileName) =>
            string.Equals(fileName, ShellExeName,
                StringComparison.OrdinalIgnoreCase);
        public const string AppUserModelId =
            "casuconsulto.casu-deck";
        public const string IconResource = "casu-deck.ico";
        public const string LegacyIconResource = "laplaya.ico";
        public const string LogName = "casu-deck.log";

        // staged/install exe pick: new name wins, legacy
        // accepted so pre-rename packages still apply.
        public static string? PickExe(bool hasNew, bool hasLegacy) =>
            hasNew ? ExeName : hasLegacy ? LegacyExeName : null;

        public static bool IsLegacyExeName(string? fileName) =>
            string.Equals(fileName, LegacyExeName,
                StringComparison.OrdinalIgnoreCase);
    }

    public sealed class UpdateInfo
    {
        public int Build { get; set; }
        public string Version { get; set; } = "";
        public string Sha { get; set; } = "";
        public string ZipUrl { get; set; } = "";
        // download list, github first, box mirror fallback
        // only (oz dec 26 2026: mirror egress is metered,
        // shell zip ~73mb x many snapshots/day; github
        // resume walks past mid-body deaths, mirror serves
        // only the remainder when github truly fails).
        // parse reorders any manifest, so old mirror-first
        // manifests still download github-first.
        public System.Collections.Generic.List<string> ZipUrls
            { get; set; } = new();
        public string ZipSha256 { get; set; } = "";
        // expected zip bytes (0 = unknown, older version.json);
        // lets the downloader resume/verify size honestly
        // instead of trusting a truncated body (builds
        // 114/115 died mid-download twice identically).
        public long ZipSize { get; set; }
        public string PublishedAt { get; set; } = "";
        // manifest v2 (docs/module-feed.md): per-component
        // entries beside the v1 whole-zip fields above,
        // which stay populated so old updaters keep
        // working. v1 feed = ManifestVersion 1, no
        // components, whole-zip path.
        public int ManifestVersion { get; set; } = 1;
        public System.Collections.Generic.List<UpdateComponent>
            Components { get; set; } = new();
        public System.Collections.Generic.List<string>
            ComponentErrors { get; set; } = new();
        public bool HasComponents =>
            ManifestVersion >= 2 && Components.Count > 0;
        // per-module channels (docs/module-feed.md module
        // channels): pointers from the snapshot manifest
        // to each module's own channel manifest, so a
        // module-only publish lands without a snapshot
        // bump. ChannelNewerModules = modules whose
        // merged entry came from a channel ahead of this
        // snapshot; ModuleChannelUpdateAvailable is set by
        // the shell after hash-checking installed files
        // (channel ahead of snapshot but already installed
        // is not an update).
        public System.Collections.Generic.List<ModuleChannelRef>
            ModuleChannels { get; set; } = new();
        // declared-artifact channels, same shape: pointers
        // to each artifact:<id>'s own channel manifest.
        public System.Collections.Generic.List<ModuleChannelRef>
            ArtifactChannels { get; set; } = new();
        // component ids (module:<id> | artifact:<id>)
        // whose merged entry came from a channel ahead of
        // this snapshot.
        public System.Collections.Generic.List<string>
            ChannelNewerModules { get; set; } = new();
        public bool ModuleChannelUpdateAvailable
            { get; set; }
        public string ModuleChannelDescribe { get; set; } = "";

        public static UpdateInfo? Parse(string json)
        {
            try
            {
                var node = JsonNode.Parse(json) as JsonObject;
                if (node == null) return null;
                string S(string key) =>
                    node[key]?.GetValue<string>() ?? "";
                int build = 0;
                var b = node["build"];
                if (b != null)
                {
                    try { build = b.GetValue<int>(); }
                    catch { int.TryParse(b.ToString(), out build); }
                }
                long zipSize = 0;
                var zs = node["zip_size"];
                if (zs != null)
                {
                    try { zipSize = zs.GetValue<long>(); }
                    catch { long.TryParse(zs.ToString(), out zipSize); }
                }
                var info = new UpdateInfo
                {
                    Build = build,
                    Version = S("version"),
                    Sha = S("sha"),
                    ZipUrl = S("zip_url"),
                    ZipSha256 = S("zip_sha256").Trim().ToLowerInvariant(),
                    ZipSize = zipSize > 0 ? zipSize : 0,
                    PublishedAt = S("published_at"),
                };
                if (node["zip_urls"] is JsonArray arr)
                    foreach (var u in arr)
                    {
                        var s = u?.GetValue<string>() ?? "";
                        if (s != "" && !info.ZipUrls.Contains(s))
                            info.ZipUrls.Add(s);
                    }
                if (info.ZipUrl != "" &&
                    !info.ZipUrls.Contains(info.ZipUrl))
                    info.ZipUrls.Add(info.ZipUrl);
                info.ZipUrls = UpdateMath.OrderDownloadUrls(
                    info.ZipUrls);
                if (info.ZipUrls.Count > 0)
                    info.ZipUrl = info.ZipUrls[0];
                var (manifestVersion, components, errors) =
                    ComponentManifest.Parse(node);
                info.ManifestVersion = manifestVersion;
                info.Components = components;
                info.ComponentErrors = errors;
                var (channels, channelErrors) =
                    ModuleChannelFeed.ParseRefs(node);
                info.ModuleChannels = channels;
                info.ComponentErrors.AddRange(channelErrors);
                var (artifactChannels, artifactChannelErrors) =
                    ModuleChannelFeed.ParseRefs(node,
                        "artifact_channels");
                info.ArtifactChannels = artifactChannels;
                info.ComponentErrors.AddRange(
                    artifactChannelErrors);
                if (info.Build <= 0 || info.ZipUrl == "") return null;
                return info;
            }
            catch { return null; }
        }

        // snapshot, never "build": the global number is the
        // feed snapshot id, not any component's version.
        public string Describe() =>
            "snapshot " + Build +
            (Sha == "" ? "" : " (" + Sha + ")") +
            (PublishedAt == "" ? "" : ", " + PublishedAt) +
            (ModuleChannelDescribe == "" ? ""
                : "; " + ModuleChannelDescribe);
    }

    public static class UpdateMath
    {
        // freshness identity of an installed shell stamp:
        // "0.1.206+build.206.abc.snapshot.273" -> 273 (the
        // feed snapshot it shipped in); legacy
        // "0.1.0+build.123.abc1234" -> 123 (build WAS the
        // snapshot pre-scheme). dev/unstamped -> 0, so any
        // published snapshot counts as newer exactly once.
        public static int ParseBuild(string? informationalVersion) =>
            ComponentVersion.Parse(informationalVersion)
                .Freshness;

        // the component's own build counter:
        // "0.3.8+build.8.abc" -> 8. 0 when unstamped.
        public static int ParseComponentBuild(
            string? informationalVersion) =>
            ComponentVersion.Parse(informationalVersion).Build;

        public static bool IsNewer(int currentBuild, UpdateInfo? info) =>
            info != null && info.Build > currentBuild;

        // resumable download verdicts (builds 114/115: body
        // ended prematurely at the same byte twice; a fresh
        // restart-from-zero just dies at the same place, a
        // Range resume walks past it).
        public const int DownloadAttempts = 8;

        // complete only when expected size known and reached;
        // unknown size completes on clean stream end (sha256
        // still gates).
        public static bool DownloadComplete(long done, long expected) =>
            expected > 0 && done >= expected;

        // retry while attempts remain and bytes are missing;
        // no progress across a whole attempt still retries
        // (transient reset), attempts bound the loop.
        public static bool ShouldResume(int attempt, long done,
            long expected) =>
            attempt < DownloadAttempts &&
            !DownloadComplete(done, expected);

        // github-first ordering, whatever order the
        // manifest wrote: github hosts, then other hosts,
        // box mirror (up.*) last. stable within a tier.
        public static System.Collections.Generic.List<string>
            OrderDownloadUrls(
                System.Collections.Generic.IEnumerable<string> urls)
        {
            var list = new System.Collections.Generic
                .List<string>(urls);
            int Tier(string u)
            {
                try
                {
                    var host = new System.Uri(u).Host;
                    if (host.Contains("github")) return 0;
                    if (host.StartsWith("up.")) return 2;
                    return 1;
                }
                catch { return 1; }
            }
            // stable insertion by tier (lists are tiny).
            for (int i = 1; i < list.Count; i++)
            {
                var v = list[i];
                int j = i - 1;
                while (j >= 0 && Tier(list[j]) > Tier(v))
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = v;
            }
            return list;
        }

        // pick per attempt: primary (github) until the
        // last two attempts, fallback (mirror) only then.
        // partial bytes carry across sources (same zip),
        // so mirror egress is at most the remainder.
        public static string PickZipUrl(
            System.Collections.Generic.IReadOnlyList<string> urls,
            int attempt)
        {
            if (urls.Count == 0) return "";
            var ordered = OrderDownloadUrls(urls);
            return ordered[attempt <= DownloadAttempts - 2
                ? 0 : ordered.Count - 1];
        }

        // re-resolve verdict (build 121, oz dec 16 23:00
        // cst: resume died 404 "blob does not exist" --
        // the signed github url behind the redirect had
        // expired and every resume reused the dead path).
        // each attempt re-fetches version.json for a fresh
        // url: same build+sha keeps partial bytes, a newer
        // build resets (different zip), anything else
        // keeps the old info.
        public enum FreshVerdict { Keep, RefreshUrls, AdoptReset }
        public static FreshVerdict JudgeFresh(UpdateInfo current,
            UpdateInfo? fresh)
        {
            if (fresh == null) return FreshVerdict.Keep;
            if (fresh.Build == current.Build &&
                fresh.ZipSha256 == current.ZipSha256)
                return FreshVerdict.RefreshUrls;
            if (fresh.Build > current.Build)
                return FreshVerdict.AdoptReset;
            return FreshVerdict.Keep;
        }

        // download progress line (oz dec 19 2026: the
        // downloading notification should track current /
        // total like the old full-build download did --
        // per-component artifacts are small, integer mb
        // read 0/0, so units scale kb/mb with one decimal).
        // source names the mirror actually serving this
        // attempt; resumed offset is honest bytes already
        // on disk, never a fake restart at zero.
        public static string HumanBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " b";
            if (bytes < 1024 * 1024)
                return (bytes / 1024.0).ToString("0.#",
                    System.Globalization.CultureInfo
                        .InvariantCulture) + " kb";
            return (bytes / 1048576.0).ToString("0.#",
                System.Globalization.CultureInfo
                    .InvariantCulture) + " mb";
        }

        public static string DownloadSourceLabel(string url)
        {
            try
            {
                var host = new System.Uri(url).Host;
                if (host.Contains("github")) return "github";
                if (host.StartsWith("up.")) return "mirror";
                return host;
            }
            catch { return ""; }
        }

        public static string DownloadProgress(
            string what, long done, long expected,
            int attempt = 1, string source = "",
            bool resumed = false)
        {
            var line = "downloading " + what + "… ";
            if (expected > 0)
            {
                var pct = System.Math.Min(100,
                    done * 100 / expected);
                line += pct + "% (" + HumanBytes(done) +
                    " / " + HumanBytes(expected) + ")";
            }
            else line += HumanBytes(done) + " / ?";
            if (resumed && done > 0)
                line += " resumed";
            if (attempt > 1)
                line += " attempt " + attempt;
            if (source != "")
                line += " via " + source;
            return line;
        }

        public static bool Sha256Matches(string expectedHex, string actualHex) =>
            expectedHex != "" &&
            string.Equals(expectedHex.Trim(), actualHex.Trim(),
                StringComparison.OrdinalIgnoreCase);

        // files the updater may overwrite in the install dir.
        // the live ini (token/config), logs and backups are
        // never touched -- config survives every update.
        public static bool ShouldCopy(string relativePath)
        {
            var name = relativePath.Replace('\\', '/');
            var leaf = name.Substring(name.LastIndexOf('/') + 1)
                .ToLowerInvariant();
            if (leaf == "laplaya-remote.ini") return false;
            if (leaf.EndsWith(".log")) return false;
            if (leaf.EndsWith(".bak")) return false;
            if (leaf == "version.json") return false;
            return true;
        }
    }

    // app-bar download progress (oz dec 19 2026: not just
    // the toast -- the display in the app bar underneath
    // the now-playing song name should show it too). the
    // flash subtitle expires in 5s, so a slow download
    // reverted to artist/time between percent ticks; this
    // state holds the latest progress line for the whole
    // apply, fed by the same progress callback as the
    // toast (one counter, two surfaces), and clears when
    // the apply ends so the normal subtitle returns.
    public sealed class UpdateProgressState
    {
        public string Text { get; private set; } = "";
        public bool Active => Text != "";

        public void Report(string line)
        {
            if (!string.IsNullOrWhiteSpace(line))
                Text = line.Trim();
        }

        public void Clear() => Text = "";

        // subtitle precedence: live update progress holds
        // the line; an error flash still breaks through;
        // info flash and the normal now-playing subtitle
        // wait underneath.
        public string? SubtitleOverride(bool flashIsError,
            bool flashActive)
        {
            if (!Active) return null;
            if (flashActive && flashIsError) return null;
            return Text;
        }
    }

    // app-bar download bars (oz dec 26 2026): beneath the
    // playhead, one bar per component being downloaded
    // plus an overall bar, with a notion of how many
    // components the apply has to fetch. the text line
    // above says what the current download is doing; this
    // state carries the structured per-component bytes so
    // the bar can draw it. overall is byte-weighted (a
    // 8mb shell and a 30kb module are not half each);
    // components with unknown size count by completion
    // until their expected size lands.
    public enum DownloadBarPhase
    {
        Queued, Downloading, Done, Failed,
    }

    public sealed class DownloadBarItem
    {
        public string Id { get; set; } = "";
        public string Label { get; set; } = "";
        public long Done { get; set; }
        public long Expected { get; set; }
        public DownloadBarPhase Phase { get; set; } =
            DownloadBarPhase.Queued;

        public double Ratio => Phase ==
                DownloadBarPhase.Done ? 1
            : Expected > 0
                ? System.Math.Min(1,
                    (double)Done / Expected)
                : 0;

        public int Percent => (int)System.Math.Round(
            Ratio * 100);

        public DownloadBarItem Clone() => new()
        {
            Id = Id, Label = Label, Done = Done,
            Expected = Expected, Phase = Phase,
        };
    }

    public sealed class DownloadBarsState
    {
        private readonly System.Collections.Generic.List
            <DownloadBarItem> _items = new();
        private readonly object _gate = new();

        public bool Active
        {
            get { lock (_gate) return _items.Count > 0; }
        }

        // plan known: every component the apply will
        // download, queued at zero. replaces any prior
        // apply's bars.
        public void Begin(
            System.Collections.Generic.IEnumerable
                <(string Id, string Label, long Expected)>
                plan)
        {
            lock (_gate)
            {
                _items.Clear();
                foreach (var (id, label, expected) in plan)
                    _items.Add(new DownloadBarItem
                    {
                        Id = id, Label = label,
                        Expected = expected,
                    });
            }
        }

        public void Report(string id, long done,
            long expected = 0)
        {
            lock (_gate)
            {
                var item = Find(id);
                if (item == null) return;
                item.Done = System.Math.Max(0, done);
                if (expected > 0)
                    item.Expected = expected;
                if (item.Phase == DownloadBarPhase.Queued)
                    item.Phase =
                        DownloadBarPhase.Downloading;
            }
        }

        public void Complete(string id)
        {
            lock (_gate)
            {
                var item = Find(id);
                if (item == null) return;
                if (item.Expected > 0)
                    item.Done = item.Expected;
                item.Phase = DownloadBarPhase.Done;
            }
        }

        public void Fail(string id)
        {
            lock (_gate)
            {
                var item = Find(id);
                if (item != null)
                    item.Phase = DownloadBarPhase.Failed;
            }
        }

        public void Clear()
        {
            lock (_gate) _items.Clear();
        }

        private DownloadBarItem? Find(string id)
        {
            foreach (var item in _items)
                if (item.Id == id) return item;
            return null;
        }

        // snapshot for the ui thread: clones, so drawing
        // never races the download thread's reports.
        public System.Collections.Generic.List
            <DownloadBarItem> Items
        {
            get
            {
                lock (_gate)
                {
                    var copy = new System.Collections
                        .Generic.List<DownloadBarItem>();
                    foreach (var item in _items)
                        copy.Add(item.Clone());
                    return copy;
                }
            }
        }

        public int Total
        {
            get { lock (_gate) return _items.Count; }
        }

        public int Completed
        {
            get
            {
                lock (_gate)
                {
                    var n = 0;
                    foreach (var item in _items)
                        if (item.Phase ==
                            DownloadBarPhase.Done) n++;
                    return n;
                }
            }
        }

        // byte-weighted across known sizes; unknown-size
        // items contribute their completion fraction of
        // an equal share so the bar still moves honestly
        // instead of pretending bytes it does not know.
        public double OverallRatio
        {
            get
            {
                lock (_gate)
                {
                    if (_items.Count == 0) return 0;
                    long done = 0, expected = 0;
                    var unknown = 0;
                    double unknownRatio = 0;
                    foreach (var item in _items)
                    {
                        if (item.Expected > 0)
                        {
                            expected += item.Expected;
                            done += item.Phase ==
                                    DownloadBarPhase.Done
                                ? item.Expected
                                : System.Math.Min(
                                    item.Done,
                                    item.Expected);
                        }
                        else
                        {
                            unknown++;
                            unknownRatio += item.Ratio;
                        }
                    }
                    if (expected == 0)
                        return unknownRatio / _items.Count;
                    if (unknown == 0)
                        return (double)done / expected;
                    // known bytes carry their share of the
                    // item count, unknown items the rest
                    var knownShare = (double)
                        (_items.Count - unknown) /
                        _items.Count;
                    return knownShare * done / expected +
                        (1 - knownShare) *
                        (unknownRatio / unknown);
                }
            }
        }

        public int OverallPercent => (int)System.Math
            .Round(OverallRatio * 100);

        // "2/5 · 43%" beside the overall bar: count and
        // percent as text, never color alone.
        public string OverallLabel =>
            Completed + "/" + Total + " · " +
            OverallPercent + "%";

        // visible window (oz jan 1 2027: 20 modules
        // updating made the app-bar bars unreadable):
        // at most 3 per-component bars at a time. the
        // window is the first 3 not-done items in plan
        // order -- downloading/queued/failed all hold
        // their slot, a completion swaps out and the
        // next queued item swaps in. when fewer than 3
        // remain unfinished, the most recent completions
        // fill the window so the tail of the apply is
        // still visible before the bars clear. the
        // overall bar + OverallLabel carry the aggregate
        // count for everything outside the window.
        public const int MaxVisible = 3;

        public System.Collections.Generic.List
            <DownloadBarItem> VisibleItems
        {
            get
            {
                lock (_gate)
                {
                    var picked = new System.Collections
                        .Generic.List<int>();
                    for (var i = 0;
                        i < _items.Count &&
                        picked.Count < MaxVisible; i++)
                        if (_items[i].Phase !=
                            DownloadBarPhase.Done)
                            picked.Add(i);
                    for (var i = _items.Count - 1;
                        i >= 0 &&
                        picked.Count < MaxVisible; i--)
                        if (_items[i].Phase ==
                                DownloadBarPhase.Done &&
                            !picked.Contains(i))
                            picked.Add(i);
                    picked.Sort();
                    var copy = new System.Collections
                        .Generic.List<DownloadBarItem>();
                    foreach (var i in picked)
                        copy.Add(_items[i].Clone());
                    return copy;
                }
            }
        }

        // items outside the visible window, for the
        // "+N more" aggregate cell beside the bars.
        public int HiddenCount
        {
            get
            {
                lock (_gate)
                    return System.Math.Max(0,
                        _items.Count - MaxVisible);
            }
        }
    }
}
