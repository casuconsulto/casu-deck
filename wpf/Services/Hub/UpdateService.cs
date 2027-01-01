using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Laplaya.Core;
using Laplaya.Core.Hub.Modules;

namespace LaplayaWpf.Services
{
    // one-click self-update (oz dec 14 2026). flow:
    //   check  -> GET rolling `edge` release version.json
    //   apply  -> download zip, verify sha256, extract to temp
    //             staging, stop daemon gracefully, launch the
    //             STAGED casu-deck.exe --apply-update, quit.
    //             (casu-deck.exe is the bootstrapper since
    //             dec 26 2026: it ensures the .net runtime,
    //             then forwards --apply-update to the staged
    //             casu-deck-shell.exe beside it.)
    //             (pre-rename updaters launch the
    //             laplaya-wpf.exe forwarder stub in the zip;
    //             this code runs either way and relaunches
    //             casu-deck.exe.)
    //   staged -> waits for old ui pid to exit, backs up the
    //             current exes (.bak), copies new wpf+daemon
    //             (+docs/readme/example; ini/logs untouched),
    //             relaunches the installed exe, verifies it
    //             stays up; any failure rolls back to .bak and
    //             relaunches the old build.
    // the staged exe does the swap because a running exe
    // cannot overwrite itself on windows.
    // outcome of one update apply (component feed,
    // docs/module-feed.md). Error != "" = failed, nothing
    // applied unless Detail names a partial. QuitShell =
    // caller must quit now (staged updater launched, or
    // overlap shell handoff painted). Applied + !QuitShell
    // = selective apply landed in this shell (module-only
    // / daemon-only / hash-current nothing-to-do).
    public sealed class UpdateApplyResult
    {
        public string Error { get; set; } = "";
        public string Detail { get; set; } = "";
        public bool Applied { get; set; }
        public bool QuitShell { get; set; }

        public static UpdateApplyResult Fail(string error) =>
            new() { Error = error, Detail = error };
        public static UpdateApplyResult Done(string detail,
            bool applied, bool quitShell) => new()
            {
                Detail = detail, Applied = applied,
                QuitShell = quitShell,
            };
    }

    public sealed class UpdateService
    {
        // [hub] update_url / LAPLAYA_UPDATE_URL via config;
        // empty disables updates entirely (replicator safety).
        private readonly Func<AppConfig> _config;
        public string VersionJsonUrl => _config().UpdateUrl;
        public bool Enabled => _config().UpdatesEnabled;
        public const string DisabledReason =
            "updates disabled ([hub] update_url is empty)";

        // module host seam (docs/module-feed.md): when the
        // collectible-ALC module host lands, shell
        // composition wires this to its swap entry --
        // (moduleId, stagedDir) -> swapped. until then it
        // stays null and a changed module is staged beside
        // the install with a pending-swap marker, named in
        // the result detail (pending-host gap), never
        // silently dropped.
        public Func<string, string, Task<bool>>?
            ModuleSwapTrigger { get; set; }

        // app-bar download bars (oz dec 26 2026): one
        // bar per component + overall beneath the
        // playhead. shell composition wires BarsChanged
        // to the bar; reports ride the same percent
        // throttle as the text progress line, so no new
        // chatter. cleared by the shell with the text
        // progress at apply end (ClearBars).
        public DownloadBarsState Bars { get; } = new();
        public Action<DownloadBarsState>? BarsChanged
            { get; set; }

        private void ReportBar(string id, long done,
            long expected)
        {
            Bars.Report(id, done, expected);
            EmitBars();
        }

        private void EmitBars()
        {
            try { BarsChanged?.Invoke(Bars); }
            catch { /* a bar must never break a download */ }
        }

        public void ClearBars()
        {
            Bars.Clear();
            EmitBars();
        }

        private static string BarLabel(
            UpdateComponent component) =>
            component.IsModule
                ? component.ModuleId : component.Id;

        public string ModulesDirPath =>
            Path.IsPathRooted(_config().ModulesDir)
                ? _config().ModulesDir
                : Path.Combine(_exeDir, _config().ModulesDir);

        private static readonly HttpClient Http = CreateHttp();
        private readonly string _exeDir;
        private readonly DaemonService _daemon;
        private readonly ProtocolClient _protocol;
        private readonly Log _log;
        private bool _busy;

        public UpdateService(string exeDir, DaemonService daemon,
            Log log, Func<AppConfig> config,
            ProtocolClient protocol)
        {
            _exeDir = exeDir;
            _daemon = daemon;
            _log = log;
            _config = config;
            _protocol = protocol;
        }

        private static HttpClient CreateHttp()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("casu-deck-updater");
            return http;
        }

        public static string CurrentVersion =>
            typeof(UpdateService).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "dev";

        // feed snapshot this shell shipped in (freshness
        // gate only, never displayed as the shell version)
        public static int CurrentSnapshot =>
            UpdateMath.ParseBuild(CurrentVersion);

        // the shell's own build counter (per-artifact
        // versioning, docs/module-feed.md)
        public static int CurrentComponentBuild =>
            UpdateMath.ParseComponentBuild(CurrentVersion);

        // where ApplyUpdateMain logs (target = exe dir); the
        // shell state file hands this to the daemon so
        // __diagnostics can tail the update log.
        public string UpdateLogPath =>
            Path.Combine(_exeDir, "laplaya-update.log");

        // "shell 0.1.206 (build 206)" -- the shell's own
        // version; the snapshot stays out of the display.
        public string CurrentDescribe =>
            CurrentComponentBuild > 0
                ? "shell " +
                  ComponentVersion.DisplayOf(CurrentVersion)
                : "dev / pre-updater shell (" +
                  CurrentVersion + ")";

        // sweep %TEMP%\casu-deck-update-<build> staging
        // dirs (oz dec 16 23:43 cst: builds 120-143 all
        // kept). the staged updater runs from inside its
        // staging dir and cannot delete it; the relaunched
        // shell sweeps on startup instead, which also
        // clears dirs from failed/abandoned updates.
        // keep = [hub] update_staging_keep (0 default;
        // rollback is the install .bak set). crash dumps
        // beside the exe keep the newest 3. best-effort:
        // a locked dir is logged and retried next startup,
        // never a startup failure. returns dirs removed.
        public int SweepStaging(int protectBuild = -1)
        {
            int removed = 0;
            try
            {
                var temp = Path.GetTempPath();
                var names = new List<string>();
                foreach (var dir in Directory.EnumerateDirectories(
                             temp, Laplaya.Core.Hub.UpdateStaging
                                 .Prefix + "*"))
                    names.Add(Path.GetFileName(dir));
                foreach (var name in Laplaya.Core.Hub.UpdateStaging
                             .SelectSweep(names,
                                 _config().UpdateStagingKeep,
                                 protectBuild))
                {
                    try
                    {
                        Directory.Delete(Path.Combine(temp, name),
                            recursive: true);
                        removed++;
                    }
                    catch (Exception ex)
                    {
                        _log.Write("update staging sweep: " +
                            name + " kept (" + ex.Message + ")");
                    }
                }
                if (removed > 0)
                    _log.Write("update staging sweep: removed " +
                        removed + " old staging dir(s), keep=" +
                        _config().UpdateStagingKeep);
            }
            catch (Exception ex)
            {
                _log.Write("update staging sweep failed: " +
                    ex.Message);
            }
            SweepCrashDumps();
            SweepRenameAsides();
            return removed;
        }

        // in-place update rename-asides (casu-deck.exe
        // .old-<build>): locked while the old shell/brain
        // still runs from them, swept by the next shell
        // startup once unlocked. best-effort like staging.
        private void SweepRenameAsides()
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(
                             _exeDir, "*.old-*"))
                {
                    if (!UpdateHandoff.IsRenameAside(
                            Path.GetFileName(f)))
                        continue;
                    try { File.Delete(f); }
                    catch { /* still locked; next startup */ }
                }
            }
            catch { /* housekeeping, never fatal */ }
        }

        private void SweepCrashDumps()
        {
            try
            {
                var dumps = new List<FileInfo>();
                foreach (var f in Directory.EnumerateFiles(
                             _exeDir, "*.dmp"))
                    if (Laplaya.Core.Hub.UpdateStaging
                            .IsOurCrashDump(Path.GetFileName(f)))
                        dumps.Add(new FileInfo(f));
                dumps.Sort((a, b) =>
                    b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                for (int i = 3; i < dumps.Count; i++)
                {
                    try { dumps[i].Delete(); } catch { }
                }
            }
            catch { /* sweep is housekeeping, never fatal */ }
        }

        public async Task<UpdateInfo?> CheckAsync()
        {
            if (!Enabled)
            {
                _log.Write("update check: " + DisabledReason);
                return null;
            }
            // cache-bust: the edge asset is replaced in place.
            // github feed primary; mirror version.json is
            // the fallback (egress, oz dec 26 2026).
            string json;
            try
            {
                json = await Http.GetStringAsync(VersionJsonUrl +
                    "?t=" + DateTimeOffset.UtcNow
                        .ToUnixTimeSeconds()).ConfigureAwait(false);
            }
            catch (Exception ex) when (
                VersionJsonUrl == ConfigResolver.DefaultUpdateUrl)
            {
                _log.Write("update check: github feed failed (" +
                    ex.Message + "); mirror fallback");
                json = await Http.GetStringAsync(
                    ConfigResolver.FallbackUpdateUrl + "?t=" +
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    .ConfigureAwait(false);
            }
            var info = UpdateInfo.Parse(json);
            if (info != null)
                await MergeModuleChannelsAsync(info)
                    .ConfigureAwait(false);
            _log.Write("update check: current=" + CurrentDescribe +
                " latest=" + (info?.Describe() ?? "unparseable"));
            return info;
        }

        // per-module channels (docs/module-feed.md module
        // channels): fetch each module's own channel
        // manifest (github first, mirror fallback, from
        // the snapshot manifest's module_channels pointers)
        // and merge entries ahead of the snapshot over it.
        // a channel fetch/parse failure leaves the snapshot
        // entry standing, logged -- never a failed check.
        // availability is hash-based: channel ahead of the
        // snapshot but already installed is not an update,
        // so tray/options never prompt-loop on it.
        private async Task MergeModuleChannelsAsync(
            UpdateInfo info)
        {
            if (!_config().UpdateComponentFeed ||
                (info.ModuleChannels.Count == 0 &&
                 info.ArtifactChannels.Count == 0))
                return;
            var channelComponents =
                new List<UpdateComponent>();
            // (channel ref, expected component id) pairs:
            // modules and declared artifacts share the
            // channel shape and merge rule.
            var refs = new List<(ModuleChannelRef Ref,
                string ComponentId)>();
            foreach (var ch in info.ModuleChannels)
                refs.Add((ch, "module:" + ch.Id));
            foreach (var ch in info.ArtifactChannels)
                refs.Add((ch, "artifact:" + ch.Id));
            foreach (var (channel, expectedId) in refs)
            {
                string? channelJson = null;
                string lastError = "";
                foreach (var url in channel.Urls)
                {
                    try
                    {
                        channelJson = await Http.GetStringAsync(
                            url + "?t=" + DateTimeOffset.UtcNow
                                .ToUnixTimeSeconds())
                            .ConfigureAwait(false);
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex.Message;
                    }
                }
                if (channelJson == null)
                {
                    _log.Write("component channel " +
                        expectedId +
                        ": fetch failed (" + lastError +
                        "); snapshot entry stands");
                    continue;
                }
                var manifest =
                    ModuleChannelFeed.ParseChannel(channelJson);
                foreach (var e in manifest.Errors)
                    _log.Write("component channel " +
                        expectedId + ": " + e);
                if (manifest.Component != null &&
                    string.Equals(manifest.ComponentId,
                        expectedId,
                        StringComparison.OrdinalIgnoreCase))
                    channelComponents.Add(manifest.Component);
                else if (manifest.Component != null)
                    _log.Write("component channel " +
                        expectedId +
                        ": manifest component_id " +
                        manifest.ComponentId +
                        " mismatch; snapshot entry stands");
            }
            if (channelComponents.Count == 0) return;
            var notes = ModuleChannelFeed.Merge(
                info.Components, channelComponents,
                out var newerIds);
            foreach (var note in notes)
                _log.Write(note);
            info.ChannelNewerModules = newerIds;
            if (newerIds.Count == 0) return;
            // hash-check installed files for the
            // channel-ahead components only.
            var installed = await InstalledHashesAsync(info)
                .ConfigureAwait(false);
            var plan = UpdatePlanner.Plan(info.Components,
                installed, _config().ModulesDir,
                moduleOnly: false, manifestErrors: null,
                moduleIds: null, componentIds: newerIds);
            var available = new List<string>();
            foreach (var verdict in plan.Verdicts)
                if (verdict.Changed)
                    available.Add(verdict.Component.Id +
                        " " + verdict.Component.Version);
            info.ModuleChannelUpdateAvailable =
                available.Count > 0;
            if (available.Count > 0)
                info.ModuleChannelDescribe =
                    "component channel update: " +
                    string.Join(", ", available) +
                    " (no snapshot bump, no restart)";
        }

        // download + verify + stage + hand off.
        // beforeRestart (mcp hub_update): invoked once the
        // package is downloaded, sha256-verified, extracted
        // and staged -- the last moment the daemon is still
        // up to receive hub-action-done and post the result
        // casu-mcp waits on. awaited before stopping
        // anything; selective applies that touch neither
        // daemon nor shell (module-only, hash-current)
        // never invoke it and report a final result
        // instead. moduleOnly (module.update approval
        // class) restricts the plan to module components
        // and never falls back to the whole zip.
        // moduleIds (per-module scoped pull, oz dec 28
        // 2026) restricts further to exactly those
        // modules and implies moduleOnly; a requested
        // module absent from the feed fails named with
        // nothing downloaded or changed.
        public async Task<UpdateApplyResult> DownloadAndApplyAsync(
            UpdateInfo info,
            Action<string> progress,
            Func<Task>? beforeRestart = null,
            bool moduleOnly = false,
            IReadOnlyList<string>? moduleIds = null,
            IReadOnlyList<string>? componentIds = null)
        {
            if (!Enabled)
                return UpdateApplyResult.Fail(DisabledReason);
            if (_busy)
                return UpdateApplyResult.Fail(
                    "update already in progress");
            bool scoped = (moduleIds != null &&
                moduleIds.Count > 0) ||
                (componentIds != null &&
                 componentIds.Count > 0);
            // a restricted apply (module.update class or
            // any component scope) never falls back to
            // the whole zip.
            bool restricted = moduleOnly || scoped;
            _busy = true;
            try
            {
                var selective = await TryComponentApplyAsync(
                    info, progress, beforeRestart, moduleOnly,
                    moduleIds, componentIds)
                    .ConfigureAwait(false);
                if (selective != null) return selective;
                if (restricted)
                    return UpdateApplyResult.Fail(
                        RestrictedLabel(moduleOnly, moduleIds,
                            componentIds) +
                        ScopeSuffix(moduleOnly, moduleIds,
                            componentIds) +
                        ": feed carries no " +
                        "component manifest (manifest v2 " +
                        "required); nothing downloaded or " +
                        "changed -- " +
                        "hub_update whole-zip path not " +
                        "authorized by this scope");
                return await DownloadAndApplyWholeZipAsync(
                    info, progress, beforeRestart)
                    .ConfigureAwait(false);
            }
            finally { _busy = false; }
        }

        // v1 whole-zip apply, unchanged behavior: download,
        // verify, stage, in-place handoff when eligible,
        // else staged-updater restart. also the fallback
        // when the v2 manifest is absent/incomplete or the
        // holder split is not live for a daemon/shell
        // change.
        private async Task<UpdateApplyResult>
            DownloadAndApplyWholeZipAsync(UpdateInfo info,
            Action<string> progress,
            Func<Task>? beforeRestart)
        {
            bool handedOff = false;
            string staging = "";
            try
            {
                staging = Path.Combine(Path.GetTempPath(),
                    "casu-deck-update-" + info.Build);
                if (Directory.Exists(staging))
                    Directory.Delete(staging, recursive: true);
                Directory.CreateDirectory(staging);
                var zipPath = Path.Combine(staging, "casu-deck.zip");

                progress("downloading " + info.Describe() + "…");
                // whole-zip fallback: one bar, same surface
                Bars.Begin(new[]
                {
                    ("whole-zip", info.Describe(),
                        info.ZipSize),
                });
                EmitBars();
                // resumable: builds 114/115 died mid-body at
                // the identical byte twice ("response ended
                // prematurely, N additional bytes expected").
                // keep partial bytes, Range-resume past the
                // truncation point, verify final size against
                // version.json zip_size (or content-length)
                // before sha256. honest byte counts on failure.
                long expected = info.ZipSize;
                long done = 0;
                string lastError = "";
                for (int attempt = 1;
                     attempt <= UpdateMath.DownloadAttempts; attempt++)
                {
                    // re-resolve a FRESH download url per
                    // attempt (build 121: resume reused an
                    // expired signed github url, 404 blob
                    // does not exist, 8 attempts dead at
                    // 20mb). re-fetch version.json; same
                    // build+sha refreshes urls keeping
                    // partial bytes, newer build resets.
                    if (attempt > 1)
                    {
                        try
                        {
                            var fresh = await CheckAsync()
                                .ConfigureAwait(false);
                            switch (UpdateMath.JudgeFresh(
                                info, fresh))
                            {
                                case UpdateMath.FreshVerdict
                                    .RefreshUrls:
                                    info = fresh!;
                                    break;
                                case UpdateMath.FreshVerdict
                                    .AdoptReset:
                                    _log.Write("update: snapshot " +
                                        fresh!.Build +
                                        " published mid-download; " +
                                        "restarting download");
                                    info = fresh;
                                    done = 0;
                                    expected = info.ZipSize;
                                    break;
                            }
                        }
                        catch (Exception ex)
                        {
                            _log.Write("update: url re-resolve " +
                                "failed (" + ex.Message +
                                "); keeping previous urls");
                        }
                    }
                    var zipUrl = UpdateMath.PickZipUrl(
                        info.ZipUrls, attempt);
                    if (zipUrl == "") zipUrl = info.ZipUrl;
                    try
                    {
                        using var req = new HttpRequestMessage(
                            HttpMethod.Get, zipUrl);
                        if (done > 0)
                            req.Headers.Range =
                                new System.Net.Http.Headers
                                    .RangeHeaderValue(done, null);
                        using var resp = await Http.SendAsync(req,
                            HttpCompletionOption.ResponseHeadersRead)
                            .ConfigureAwait(false);
                        if (resp.StatusCode ==
                            System.Net.HttpStatusCode
                                .RequestedRangeNotSatisfiable &&
                            UpdateMath.DownloadComplete(done, expected))
                            break;
                        resp.EnsureSuccessStatusCode();
                        bool resumed = done > 0 &&
                            resp.StatusCode ==
                            System.Net.HttpStatusCode.PartialContent;
                        if (!resumed) done = 0; // server ignored Range
                        long len = resp.Content.Headers
                            .ContentLength ?? -1;
                        if (expected <= 0 && len > 0)
                            expected = done + len;
                        await using var src = await resp.Content
                            .ReadAsStreamAsync().ConfigureAwait(false);
                        await using var dst = new FileStream(zipPath,
                            resumed ? FileMode.Append : FileMode.Create,
                            FileAccess.Write, FileShare.None);
                        var buf = new byte[81920];
                        int n;
                        long lastPct = -1;
                        progress(UpdateMath.DownloadProgress(
                            info.Describe(), done, expected,
                            attempt,
                            UpdateMath.DownloadSourceLabel(
                                zipUrl), resumed));
                        ReportBar("whole-zip", done,
                            expected);
                        while ((n = await src.ReadAsync(buf)
                                   .ConfigureAwait(false)) > 0)
                        {
                            await dst.WriteAsync(buf.AsMemory(0, n))
                                .ConfigureAwait(false);
                            done += n;
                            var pct = expected > 0
                                ? done * 100 / expected : -1;
                            if (pct != lastPct ||
                                done == expected)
                            {
                                lastPct = pct;
                                progress(UpdateMath
                                    .DownloadProgress(
                                        info.Describe(), done,
                                        expected, attempt,
                                        UpdateMath
                                            .DownloadSourceLabel(
                                                zipUrl),
                                        resumed));
                                ReportBar("whole-zip", done,
                                    expected);
                            }
                        }
                        if (expected <= 0 ||
                            UpdateMath.DownloadComplete(done, expected))
                            break;
                        lastError = "body ended at " + done + " of " +
                            expected + " bytes";
                    }
                    catch (Exception ex) when (
                        ex is HttpRequestException ||
                        ex is IOException ||
                        ex is TaskCanceledException)
                    {
                        lastError = ex.Message;
                    }
                    if (!UpdateMath.ShouldResume(attempt, done, expected))
                        break;
                    _log.Write("update download attempt " + attempt +
                        " stopped at " + done + "/" +
                        (expected > 0 ? expected.ToString() : "?") +
                        " bytes (" + lastError + "); resuming");
                    progress("download interrupted at " +
                        UpdateMath.HumanBytes(done) +
                        (expected > 0
                            ? " / " +
                              UpdateMath.HumanBytes(expected)
                            : "") + "; resuming…");
                    await Task.Delay(1000 * attempt)
                        .ConfigureAwait(false);
                }
                if (expected > 0 && done != expected)
                {
                    Bars.Fail("whole-zip");
                    EmitBars();
                    return UpdateApplyResult.Fail(
                        "download incomplete: got " + done +
                           " of " + expected + " bytes after " +
                           UpdateMath.DownloadAttempts +
                           " attempts (" + lastError +
                           "); nothing changed, try again");
                }
                Bars.Complete("whole-zip");
                EmitBars();

                progress("verifying sha256…");
                string actual;
                await using (var fs = File.OpenRead(zipPath))
                {
                    actual = Convert.ToHexString(
                        await SHA256.HashDataAsync(fs).ConfigureAwait(false))
                        .ToLowerInvariant();
                }
                if (!UpdateMath.Sha256Matches(info.ZipSha256, actual))
                {
                    _log.Write("update sha256 mismatch: expected " +
                        info.ZipSha256 + " got " + actual);
                    return UpdateApplyResult.Fail(
                        "download corrupt (sha256 mismatch); " +
                        "nothing changed, try again");
                }

                progress("extracting…");
                var extractDir = Path.Combine(staging, "app");
                ZipFile.ExtractToDirectory(zipPath, extractDir);
                var stagedName = AppIdentity.PickExe(
                    File.Exists(Path.Combine(extractDir,
                        AppIdentity.ExeName)),
                    File.Exists(Path.Combine(extractDir,
                        AppIdentity.LegacyExeName)));
                var stagedExe = stagedName == null ? ""
                    : Path.Combine(extractDir, stagedName);
                var stagedDaemonName =
                    AppIdentity.PickDaemonExe(
                        File.Exists(Path.Combine(extractDir,
                            AppIdentity.DaemonExeName)),
                        File.Exists(Path.Combine(extractDir,
                            AppIdentity.LegacyDaemonExeName)));
                var stagedDaemon = stagedDaemonName == null
                    ? ""
                    : Path.Combine(extractDir, stagedDaemonName);
                if (stagedExe == "" || stagedDaemon == "")
                    return UpdateApplyResult.Fail(
                        "update package missing exe/daemon; " +
                        "nothing changed");

                if (beforeRestart != null)
                    await beforeRestart().ConfigureAwait(false);

                // update in place (oz dec 17 2026 15:42
                // cst): holder split live -> swap files by
                // rename-aside, hot-swap brain generation,
                // hand off the shell; holder/listener/
                // cards/station never drop. any failure
                // falls through to the restart path below.
                var inPlace = await TryApplyInPlaceAsync(
                    info, extractDir, progress)
                    .ConfigureAwait(false);
                if (inPlace == InPlaceResult.Applied)
                {
                    handedOff = true;
                    return UpdateApplyResult.Done(
                        "update applied in place " +
                        info.Describe() +
                        " (brain hot-swap + shell handoff)",
                        applied: true, quitShell: true);
                }
                if (inPlace == InPlaceResult.ShellFailed)
                    return UpdateApplyResult.Fail(
                        "update applied to daemon " +
                        "(brain hot-swapped) but the new " +
                        "shell did not stay up; this shell " +
                        "keeps running -- restart casu-deck " +
                        "to finish");
                // NotEligible / FellBack: restart path.

                progress("stopping daemon…");
                // verified stop or no update: proceeding with
                // a live daemon (orphan holder on
                // laplaya.exe.old-<build>) is how updates
                // "installed" into a daemon that never came
                // up (oz dec 26 2026). nothing swapped yet on
                // this path, so aborting keeps the old build.
                if (!await _daemon.StopAsync("wpf-update")
                        .ConfigureAwait(false))
                    return UpdateApplyResult.Fail(
                        "daemon did not stop (still running " +
                        "after kill escalation); update not " +
                        "applied, nothing changed -- daemon " +
                        "stop/restart, then retry the update");

                var daemonTarget = _daemon.ResolveDaemonPath();
                var args = "--apply-update" +
                    " --target " + Quote(_exeDir) +
                    " --staging " + Quote(extractDir) +
                    " --daemon-target " + Quote(daemonTarget) +
                    " --wait-pid " + Environment.ProcessId;
                _log.Write("launching staged updater: " + stagedExe +
                    " " + args);
                progress("restarting into " + info.Describe() + "…");
                Process.Start(new ProcessStartInfo
                {
                    FileName = stagedExe,
                    Arguments = args,
                    WorkingDirectory = extractDir,
                    UseShellExecute = false,
                });
                handedOff = true;
                return UpdateApplyResult.Done(
                    "update staged " + info.Describe() +
                    "; restarting into it",
                    applied: true, quitShell: true);
            }
            catch (Exception ex)
            {
                _log.Error("update download/apply", ex);
                return UpdateApplyResult.Fail(
                    "update failed: " + ex.Message +
                    " (nothing changed)");
            }
            finally
            {
                // failed/abandoned staging does not pile up
                // (next attempt re-downloads from scratch
                // anyway); handed-off staging belongs to the
                // staged updater and is swept by the
                // relaunched shell on startup.
                if (!handedOff && staging != "" &&
                    _config().UpdateStagingKeep == 0)
                {
                    try
                    {
                        if (Directory.Exists(staging))
                            Directory.Delete(staging,
                                recursive: true);
                    }
                    catch { /* startup sweep retries */ }
                }
            }
        }

        private enum InPlaceResult
        {
            NotEligible, // no split / config off: restart
            FellBack,    // attempted, failed pre-shell: restart
            Applied,     // brain swapped + new shell up
            ShellFailed, // brain swapped, shell launch died
        }

        // scope naming for detail/log lines: a scoped
        // pull names its modules, an unscoped module
        // update says all modules, a full update has no
        // module scope to name.
        private static string ScopeLabel(bool moduleOnly,
            IReadOnlyList<string>? moduleIds,
            IReadOnlyList<string>? componentIds = null) =>
            componentIds != null && componentIds.Count > 0
                ? "components: " +
                  string.Join(", ", componentIds) + " only"
                : moduleIds != null && moduleIds.Count > 0
                ? "modules: " +
                  string.Join(", ", moduleIds) + " only"
                : moduleOnly ? "all modules" : "";

        private static string ScopeSuffix(bool moduleOnly,
            IReadOnlyList<string>? moduleIds,
            IReadOnlyList<string>? componentIds = null)
        {
            var label = ScopeLabel(moduleOnly, moduleIds,
                componentIds);
            return label == "" ? "" : " (" + label + ")";
        }

        // "module update" for the module.update class /
        // module scope (existing wording); "component
        // update" once a scope names artifacts.
        private static string RestrictedLabel(bool moduleOnly,
            IReadOnlyList<string>? moduleIds,
            IReadOnlyList<string>? componentIds) =>
            componentIds != null && componentIds.Count > 0
                ? "component update" : "module update";

        // ---- component feed selective apply ----
        // docs/module-feed.md. returns null = not applicable
        // (v1 feed, component feed disabled, manifest
        // incomplete, or daemon/shell change without a live
        // holder split): caller takes the whole-zip path.
        // moduleOnly/scoped applies never return null for
        // those: they refuse named instead, since the
        // whole zip is not authorized under module.update.
        // a non-null result is final: applied selectively,
        // hash-current nothing-to-do, or refused with
        // nothing changed. every changed artifact is
        // downloaded + hash-verified + staged-verified
        // before any file swaps.
        private async Task<UpdateApplyResult?>
            TryComponentApplyAsync(UpdateInfo info,
            Action<string> progress,
            Func<Task>? beforeRestart, bool moduleOnly,
            IReadOnlyList<string>? moduleIds = null,
            IReadOnlyList<string>? componentIds = null)
        {
            bool scoped = (moduleIds != null &&
                moduleIds.Count > 0) ||
                (componentIds != null &&
                 componentIds.Count > 0);
            bool restricted = moduleOnly || scoped;
            var label = RestrictedLabel(moduleOnly,
                moduleIds, componentIds);
            var scopeSuffix = ScopeSuffix(moduleOnly,
                moduleIds, componentIds);
            if (!_config().UpdateComponentFeed)
            {
                _log.Write("component feed: disabled " +
                    "([hub] update_component_feed=false)");
                // module.update never falls back to the
                // whole zip: refuse named, scope included.
                if (restricted)
                    return UpdateApplyResult.Fail(
                        label + scopeSuffix +
                        ": component feed disabled " +
                        "([hub] update_component_feed=" +
                        "false); nothing downloaded or " +
                        "changed -- hub_update whole-zip " +
                        "path not authorized by " +
                        "this scope");
                return null;
            }
            if (!info.HasComponents)
            {
                _log.Write("component feed: v" +
                    info.ManifestVersion +
                    " manifest, no components; whole-zip");
                if (restricted)
                    return UpdateApplyResult.Fail(
                        label + scopeSuffix +
                        ": feed carries no component " +
                        "manifest (manifest v2 required)" +
                        (scoped
                            ? "; requested component(s) " +
                              "cannot be verified in " +
                              "the feed"
                            : "") +
                        "; nothing downloaded or " +
                        "changed -- hub_update whole-zip " +
                        "path not authorized by " +
                        "this scope");
                return null;
            }
            foreach (var e in info.ComponentErrors)
                _log.Write("component feed: " + e);

            var installed = await InstalledHashesAsync(info)
                .ConfigureAwait(false);
            var plan = UpdatePlanner.Plan(info.Components,
                installed, _config().ModulesDir, moduleOnly,
                info.ComponentErrors, moduleIds,
                componentIds);
            _log.Write("component feed: " + info.Describe() +
                scopeSuffix + " " + plan.Describe());
            // a requested module the feed does not carry
            // fails the whole scoped pull before any
            // download: applying the rest would shrink
            // the approved scope silently.
            if (plan.MissingComponents.Count > 0)
            {
                var detail = label + scopeSuffix +
                    ": requested component(s) not in feed: " +
                    string.Join(", ",
                        plan.MissingComponents.Select(
                            id => "\"" + id + "\"")) +
                    "; nothing downloaded or changed";
                _log.Write("component feed: " + detail);
                progress(detail);
                return UpdateApplyResult.Fail(detail);
            }
            if (plan.ManifestIncomplete)
            {
                _log.Write("component feed: manifest " +
                    "incomplete (daemon/shell missing or " +
                    "refused); whole-zip fallback");
                if (restricted)
                    return UpdateApplyResult.Fail(
                        label + scopeSuffix +
                        ": component manifest incomplete " +
                        "(daemon/shell entry refused); " +
                        "nothing downloaded or changed " +
                        "-- hub_update whole-zip path " +
                        "not authorized by this scope");
                return null;
            }
            if (plan.NothingToDo)
            {
                var detail = "already current by component " +
                    "hash" + scopeSuffix + ": " +
                    info.Describe() + " " +
                    plan.Describe() + " (running " +
                    CurrentDescribe + ")";
                progress(detail);
                return UpdateApplyResult.Done(detail,
                    applied: false, quitShell: false);
            }

            // only a brain reload needs the holder split
            // live; without it a daemon change falls back
            // to the whole-zip restart path. shell-only
            // (daemon untouched) and module-only never
            // need the split and never fall back to the
            // path that stops the daemon (oz dec 26 2026).
            if (plan.NeedsBrainReload)
            {
                StatusSnapshot? status = null;
                try
                {
                    status = await _daemon.ReadStatusAsync()
                        .ConfigureAwait(false);
                }
                catch { /* decide on defaults */ }
                var (eligible, reason) = UpdateHandoff
                    .DecideComponentApply(
                        plan.NeedsBrainReload,
                        plan.NeedsShellHandoff,
                        _config().UpdateInPlace,
                        status?.HolderProcessSplit ?? false,
                        status?.HolderRole ?? "");
                if (!eligible)
                {
                    _log.Write("component feed: daemon " +
                        "changed but in-place not " +
                        "eligible (" + reason +
                        "); whole-zip fallback");
                    return null;
                }
            }
            else if (plan.ShellOnlyChange)
                _log.Write("component feed: shell-only " +
                    "apply; restart shell, daemon " +
                    "untouched");

            var staging = Path.Combine(Path.GetTempPath(),
                "casu-deck-update-" + info.Build);
            var details = new List<string>();
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging,
                        recursive: true);
                Directory.CreateDirectory(staging);

                // download + verify ALL changed components
                // before applying any: a hash mismatch
                // anywhere refuses the whole apply.
                var staged = new Dictionary<string, string>();
                // bars: the whole plan up front, so the
                // app bar shows how many downloads this
                // apply has before the first byte lands
                Bars.Begin(plan.Changed.Select(c =>
                    (c.Id, BarLabel(c), c.ArtifactSize)));
                EmitBars();
                foreach (var component in plan.Changed)
                {
                    var dir = await DownloadComponentAsync(
                        info, component, staging, progress)
                        .ConfigureAwait(false);
                    if (dir == null)
                    {
                        Bars.Fail(component.Id);
                        EmitBars();
                        return UpdateApplyResult.Fail(
                            "component " + component.Id +
                            " download/verify failed; " +
                            "nothing changed (see log)");
                    }
                    Bars.Complete(component.Id);
                    EmitBars();
                    staged[component.Id] = dir;
                }

                var swapped = new HashSet<string>();
                if (plan.NeedsBrainReload ||
                    plan.NeedsShellHandoff)
                {
                    // daemon/shell tier swap: same
                    // applying-report contract as the
                    // whole-zip in-place path.
                    if (beforeRestart != null)
                        await beforeRestart()
                            .ConfigureAwait(false);
                    var daemonTarget =
                        _daemon.ResolveDaemonPath();
                    foreach (var component in plan.Changed)
                    {
                        if (component.IsModule) continue;
                        var swapError = SwapComponentFiles(
                            component, staged[component.Id],
                            daemonTarget, info.Build);
                        if (swapError != "")
                        {
                            _log.Write("component feed: " +
                                component.Id + " swap " +
                                "failed (" + swapError +
                                "); whole-zip fallback " +
                                "not attempted after " +
                                "partial swap");
                            return UpdateApplyResult.Fail(
                                "component " + component.Id +
                                " file swap failed: " +
                                swapError + " (.bak set " +
                                "kept; " +
                                (plan.ShellOnlyChange
                                    ? "hub.restart-shell " +
                                      "to finish (daemon " +
                                      "untouched)"
                                    : "restart casu-deck " +
                                      "to finish") +
                                " or roll back)");
                        }
                        swapped.Add(component.Id);
                        details.Add(component.Id +
                            " files swapped");
                    }
                    if (plan.NeedsBrainReload)
                    {
                        // re-resolve after the swap: the
                        // daemon exe rename lands here, and
                        // the pre-swap target may name the
                        // retired legacy binary.
                        var (ok, generation, error) =
                            await BrainReloadAsync(
                                _daemon.ResolveDaemonPath(),
                                progress)
                                .ConfigureAwait(false);
                        if (!ok)
                            return UpdateApplyResult.Fail(
                                "daemon files swapped but " +
                                "brain handoff refused (" +
                                error + "); restart " +
                                "casu-deck to finish");
                        details.Add("brain hot-swapped" +
                            (generation > 0
                                ? " (generation " +
                                  generation + ")" : ""));
                    }
                    else
                        details.Add("daemon untouched; " +
                            "no brain reload, no daemon " +
                            "stop");
                }

                foreach (var component in plan.Changed)
                {
                    if (!component.IsModule) continue;
                    details.Add(await StageModuleAsync(
                        info, component,
                        staged[component.Id], progress)
                        .ConfigureAwait(false));
                }
                // declared artifacts with restart=none (or
                // riding a plan where no tier restarted):
                // plain verified file swap, no shell
                // handoff, no daemon reload. artifacts
                // already swapped in the tier loop above
                // are not swapped twice.
                foreach (var component in plan.Changed)
                {
                    if (!component.IsArtifact ||
                        swapped.Contains(component.Id))
                        continue;
                    var swapError = SwapComponentFiles(
                        component, staged[component.Id],
                        _daemon.ResolveDaemonPath(),
                        info.Build);
                    if (swapError != "")
                        return UpdateApplyResult.Fail(
                            "component " + component.Id +
                            " file swap failed: " +
                            swapError + " (.bak set kept; " +
                            "roll back or retry)");
                    details.Add(component.Id +
                        " files swapped (restart " +
                        component.Restart + ")");
                }
                if (restricted)
                {
                    // name what this scope did not touch
                    var full = UpdatePlanner.Plan(
                        info.Components, installed,
                        _config().ModulesDir,
                        moduleOnly: false);
                    if (!scoped && (full.DaemonChanged ||
                        full.ShellChanged))
                        details.Add("daemon/shell also " +
                            "changed in " + info.Describe() +
                            "; not applied under " +
                            "module.update -- hub_update " +
                            "owns those tiers");
                    if (scoped)
                    {
                        // scoped analogue: other changed
                        // components stayed put, named.
                        var others = full.Verdicts
                            .Where(v => v.Changed &&
                                !(moduleOnly &&
                                  v.Component.IsModule) &&
                                !plan.RequestedComponents
                                    .Contains(
                                        v.Component.Id,
                                        StringComparer
                                            .OrdinalIgnoreCase))
                            .Select(v => v.Component.Id)
                            .ToList();
                        if (others.Count > 0)
                            details.Add(
                                "other component(s) also " +
                                "changed in " +
                                info.Describe() + ": " +
                                string.Join(", ", others) +
                                "; not applied -- scope " +
                                "was " + ScopeLabel(
                                    moduleOnly, moduleIds,
                                    componentIds));
                    }
                }

                if (plan.NeedsShellHandoff)
                {
                    var handed = await ShellHandoffAsync(
                        progress).ConfigureAwait(false);
                    if (!handed)
                        return UpdateApplyResult.Fail(
                            "shell files swapped but the " +
                            "new shell did not stay up; " +
                            "this shell keeps running -- " +
                            (plan.ShellOnlyChange
                                ? "hub.restart-shell to " +
                                  "finish (daemon " +
                                  "untouched)"
                                : "restart casu-deck to " +
                                  "finish") +
                            " (" +
                            string.Join("; ", details) +
                            ")");
                    details.Add("shell handed off " +
                        "(overlap)");
                    var quitDetail = "component update " +
                        info.Describe() + scopeSuffix + " " +
                        plan.Describe() + ": " +
                        string.Join("; ", details);
                    _log.Write("component feed: " +
                        quitDetail);
                    return UpdateApplyResult.Done(
                        quitDetail, applied: true,
                        quitShell: true);
                }
                if (!plan.NeedsBrainReload &&
                    !plan.NoRestartChange)
                    details.Add("shell unchanged; no " +
                        "shell handoff");
                var detail = "component update " +
                    info.Describe() + scopeSuffix + " " +
                    plan.Describe() + ": " +
                    string.Join("; ", details);
                _log.Write("component feed: " + detail);
                progress(detail);
                return UpdateApplyResult.Done(detail,
                    applied: true, quitShell: false);
            }
            catch (Exception ex)
            {
                _log.Error("component update apply", ex);
                return UpdateApplyResult.Fail(
                    "component update failed: " +
                    ex.Message);
            }
            finally
            {
                if (_config().UpdateStagingKeep == 0)
                {
                    try
                    {
                        if (Directory.Exists(staging))
                            Directory.Delete(staging,
                                recursive: true);
                    }
                    catch { /* startup sweep retries */ }
                }
            }
        }

        // installed file hashes for every manifest file,
        // keyed by mapped install-relative path. daemon
        // files resolve against the configured daemon
        // target when it lives outside the exe dir.
        private async Task<Dictionary<string, string>>
            InstalledHashesAsync(UpdateInfo info)
        {
            var hashes = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            var daemonTarget = _daemon.ResolveDaemonPath();
            foreach (var component in info.Components)
                foreach (var f in component.Files)
                {
                    var mapped =
                        ComponentManifest.MapInstalledPath(
                            component, f,
                            _config().ModulesDir);
                    string full;
                    if (component.Kind == "daemon" &&
                        daemonTarget != "" &&
                        string.Equals(
                            Path.GetFileName(mapped),
                            Path.GetFileName(daemonTarget),
                            StringComparison
                                .OrdinalIgnoreCase))
                        full = daemonTarget;
                    else if (component.IsModule)
                        // canonical modules/<id>/... under
                        // the configured modules dir
                        full = Path.Combine(ModulesDirPath,
                            f.Path.Substring(
                                "modules/".Length)
                                .Replace('/', Path
                                    .DirectorySeparatorChar));
                    else
                        full = Path.Combine(_exeDir,
                            mapped.Replace('/',
                                Path.DirectorySeparatorChar));
                    hashes[mapped] = File.Exists(full)
                        ? await HashFileAsync(full)
                            .ConfigureAwait(false)
                        : "";
                }
            return hashes;
        }

        private static async Task<string> HashFileAsync(
            string path)
        {
            await using var fs = File.OpenRead(path);
            return Convert.ToHexString(
                await SHA256.HashDataAsync(fs)
                    .ConfigureAwait(false))
                .ToLowerInvariant();
        }

        // download one component artifact (github first,
        // github fallback, Range resume, fresh-url
        // re-resolve per attempt like the whole zip),
        // verify artifact size+sha256, extract, verify
        // every staged file hash. returns extract dir or
        // null on refusal (logged; caller applies
        // nothing).
        private async Task<string?> DownloadComponentAsync(
            UpdateInfo info, UpdateComponent component,
            string staging, Action<string> progress)
        {
            var zipPath = Path.Combine(staging,
                component.Id.Replace(':', '-') + ".zip");
            var urls = new List<string>(
                component.ArtifactUrls);
            long expected = component.ArtifactSize;
            long done = 0;
            string lastError = "";
            for (int attempt = 1;
                 attempt <= UpdateMath.DownloadAttempts;
                 attempt++)
            {
                if (attempt > 1)
                {
                    // fresh signed urls, same build only:
                    // a newer build mid-download keeps the
                    // manifest we planned against.
                    try
                    {
                        var fresh = await CheckAsync()
                            .ConfigureAwait(false);
                        if (fresh != null &&
                            fresh.Build == info.Build)
                            foreach (var fc in
                                     fresh.Components)
                                if (fc.Id == component.Id &&
                                    fc.ArtifactSha256 ==
                                        component
                                            .ArtifactSha256)
                                    urls = new List<string>(
                                        fc.ArtifactUrls);
                    }
                    catch (Exception ex)
                    {
                        _log.Write("component " +
                            component.Id + ": url " +
                            "re-resolve failed (" +
                            ex.Message + "); keeping urls");
                    }
                }
                var url = UpdateMath.PickZipUrl(urls,
                    attempt);
                try
                {
                    progress(UpdateMath.DownloadProgress(
                        component.Id, done, expected, attempt,
                        UpdateMath.DownloadSourceLabel(url),
                        done > 0));
                    ReportBar(component.Id, done, expected);
                    using var req = new HttpRequestMessage(
                        HttpMethod.Get, url);
                    if (done > 0)
                        req.Headers.Range =
                            new System.Net.Http.Headers
                                .RangeHeaderValue(done, null);
                    using var resp = await Http.SendAsync(
                        req, HttpCompletionOption
                            .ResponseHeadersRead)
                        .ConfigureAwait(false);
                    if (resp.StatusCode ==
                        System.Net.HttpStatusCode
                            .RequestedRangeNotSatisfiable &&
                        UpdateMath.DownloadComplete(
                            done, expected))
                        break;
                    resp.EnsureSuccessStatusCode();
                    bool resumed = done > 0 &&
                        resp.StatusCode ==
                        System.Net.HttpStatusCode
                            .PartialContent;
                    if (!resumed) done = 0;
                    long len = resp.Content.Headers
                        .ContentLength ?? -1;
                    if (expected <= 0 && len > 0)
                        expected = done + len;
                    await using var src = await resp.Content
                        .ReadAsStreamAsync()
                        .ConfigureAwait(false);
                    await using var dst = new FileStream(
                        zipPath,
                        resumed ? FileMode.Append
                                : FileMode.Create,
                        FileAccess.Write, FileShare.None);
                    var buf = new byte[81920];
                    int n;
                    long lastPct = -1;
                    progress(UpdateMath.DownloadProgress(
                        component.Id, done, expected, attempt,
                        UpdateMath.DownloadSourceLabel(url),
                        resumed));
                    ReportBar(component.Id, done, expected);
                    while ((n = await src.ReadAsync(buf)
                               .ConfigureAwait(false)) > 0)
                    {
                        await dst.WriteAsync(
                            buf.AsMemory(0, n))
                            .ConfigureAwait(false);
                        done += n;
                        // live current/total in the
                        // downloading notification, throttled
                        // to percent changes (oz dec 19)
                        var pct = expected > 0
                            ? done * 100 / expected : -1;
                        if (pct != lastPct ||
                            done == expected)
                        {
                            lastPct = pct;
                            progress(UpdateMath
                                .DownloadProgress(
                                    component.Id, done,
                                    expected, attempt,
                                    UpdateMath
                                        .DownloadSourceLabel(
                                            url),
                                    resumed));
                            ReportBar(component.Id, done,
                                expected);
                        }
                    }
                    if (expected <= 0 ||
                        UpdateMath.DownloadComplete(
                            done, expected))
                        break;
                    lastError = "body ended at " + done +
                        " of " + expected + " bytes";
                }
                catch (Exception ex) when (
                    ex is HttpRequestException ||
                    ex is IOException ||
                    ex is TaskCanceledException)
                {
                    lastError = ex.Message;
                }
                if (!UpdateMath.ShouldResume(
                        attempt, done, expected))
                    break;
                _log.Write("component " + component.Id +
                    " download attempt " + attempt +
                    " stopped at " + done + "/" +
                    (expected > 0
                        ? expected.ToString() : "?") +
                    " (" + lastError + "); resuming");
                progress("download interrupted at " +
                    UpdateMath.HumanBytes(done) +
                    (expected > 0
                        ? " / " +
                          UpdateMath.HumanBytes(expected)
                        : "") + " (" + component.Id +
                    "); resuming…");
                await Task.Delay(1000 * attempt)
                    .ConfigureAwait(false);
            }
            if (!File.Exists(zipPath) ||
                (expected > 0 && done != expected))
            {
                _log.Write("component " + component.Id +
                    " download incomplete: " + done + "/" +
                    expected + " (" + lastError + ")");
                return null;
            }
            var actual = await HashFileAsync(zipPath)
                .ConfigureAwait(false);
            var refusal = UpdatePlanner.VerifyArtifact(
                component, actual, done);
            if (refusal != "")
            {
                _log.Write("component feed REFUSED: " +
                    refusal);
                return null;
            }
            var extractDir = Path.Combine(staging,
                component.Id.Replace(':', '-'));
            Directory.CreateDirectory(extractDir);
            ZipFile.ExtractToDirectory(zipPath, extractDir);
            var stagedHashes =
                new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase);
            foreach (var f in component.Files)
            {
                var full = Path.Combine(extractDir,
                    f.ArtifactPath.Replace('/',
                        Path.DirectorySeparatorChar));
                stagedHashes[f.ArtifactPath] =
                    File.Exists(full)
                        ? await HashFileAsync(full)
                            .ConfigureAwait(false)
                        : "";
            }
            var problems = UpdatePlanner.VerifyStaged(
                component, stagedHashes);
            if (problems.Count > 0)
            {
                foreach (var problem in problems)
                    _log.Write("component feed REFUSED: " +
                        problem);
                return null;
            }
            _log.Write("component " + component.Id +
                " artifact verified (" + done +
                " bytes, sha256 " +
                component.ArtifactSha256 + ")");
            return extractDir;
        }

        // swap one daemon/shell component's manifest files
        // over the install: .bak first, rename-aside when
        // locked. manifest files only -- an artifact can
        // never write outside its declared set.
        private string SwapComponentFiles(
            UpdateComponent component, string stagedDir,
            string daemonTarget, int build)
        {
            var copies = new List<(string Src, string Dst)>();
            foreach (var f in component.Files)
            {
                var src = Path.Combine(stagedDir,
                    f.ArtifactPath.Replace('/',
                        Path.DirectorySeparatorChar));
                string dst;
                if (component.Kind == "daemon" &&
                    daemonTarget != "" &&
                    string.Equals(
                        Path.GetFileName(f.Path),
                        Path.GetFileName(daemonTarget),
                        StringComparison
                            .OrdinalIgnoreCase))
                    dst = daemonTarget;
                else
                    dst = Path.Combine(_exeDir,
                        f.Path.Replace('/',
                            Path.DirectorySeparatorChar));
                copies.Add((src, dst));
            }
            var backedUp = new List<string>();
            try
            {
                foreach (var (_, dst) in copies)
                {
                    if (!File.Exists(dst)) continue;
                    try
                    {
                        File.Copy(dst, dst + ".bak",
                            overwrite: true);
                        backedUp.Add(dst);
                    }
                    catch (IOException)
                    {
                        // locked: rename-aside is the
                        // rollback copy instead
                    }
                }
                foreach (var (src, dst) in copies)
                {
                    Directory.CreateDirectory(
                        Path.GetDirectoryName(dst)!);
                    try
                    {
                        File.Copy(src, dst,
                            overwrite: true);
                    }
                    catch (Exception ex) when (
                        ex is IOException ||
                        ex is UnauthorizedAccessException)
                    {
                        var aside = Path.Combine(
                            Path.GetDirectoryName(dst)!,
                            UpdateHandoff.RenameAsideName(
                                Path.GetFileName(dst),
                                build));
                        if (File.Exists(aside))
                            File.Delete(aside);
                        File.Move(dst, aside);
                        File.Copy(src, dst);
                        _log.Write("component " +
                            component.Id + ": " +
                            Path.GetFileName(dst) +
                            " was locked, renamed aside");
                    }
                }
                if (component.Kind == "daemon")
                    foreach (var (_, dst) in copies)
                        RetireLegacyDaemon(dst, build,
                            msg => _log.Write(msg));
                return "";
            }
            catch (Exception ex)
            {
                _log.Write("component " + component.Id +
                    " swap failed " + ex.Message +
                    "; rolling back .bak set");
                Rollback(backedUp, msg => _log.Write(msg));
                return ex.Message;
            }
        }

        // stage a changed module beside the install and
        // trigger the host swap when wired; otherwise the
        // pending-swap marker is the honest state
        // (pending-host gap, docs/module-feed.md).
        private async Task<string> StageModuleAsync(
            UpdateInfo info, UpdateComponent component,
            string stagedDir, Action<string> progress)
        {
            var moduleId = component.ModuleId;
            var modulesDir = ModulesDirPath;
            Directory.CreateDirectory(modulesDir);
            // staged dir + marker carry the module's own
            // build, not the feed snapshot
            var stagedName = PendingModuleSwap
                .StagedDirName(moduleId, component.Build);
            var target = Path.Combine(modulesDir,
                stagedName);
            // build the staged tree beside its final
            // name, manifest last, hash-verify, then
            // rename into place: a pending marker (or a
            // second shell) must never observe a
            // half-copied staged tree, and deleting a
            // previous staged tree in place races the
            // shell that may be loading from it.
            var tmpTarget = target + ".tmp-" +
                Guid.NewGuid().ToString("N")
                    .Substring(0, 8);
            Directory.CreateDirectory(tmpTarget);
            foreach (var f in component.Files
                         .OrderBy(f => string.Equals(
                             Path.GetFileName(
                                 f.ArtifactPath),
                             ModuleManifest.FileName,
                             StringComparison
                                 .OrdinalIgnoreCase)
                             ? 1 : 0))
            {
                // artifact-relative tree under the staged
                // dir: modules/<id>.staged-<build>/<files>
                var src = Path.Combine(stagedDir,
                    f.ArtifactPath.Replace('/',
                        Path.DirectorySeparatorChar));
                var dst = Path.Combine(tmpTarget,
                    f.ArtifactPath.Replace('/',
                        Path.DirectorySeparatorChar));
                Directory.CreateDirectory(
                    Path.GetDirectoryName(dst)!);
                File.Copy(src, dst, overwrite: true);
            }
            var stagedManifestPath = Path.Combine(
                tmpTarget, ModuleManifest.FileName);
            if (File.Exists(stagedManifestPath) &&
                ModuleManifest.TryParse(
                    File.ReadAllText(stagedManifestPath),
                    tmpTarget, stagedManifestPath,
                    out var sm, out _) && sm != null &&
                !sm.VerifyHash(out var stagedError))
            {
                _log.Write("module " + moduleId +
                    " staged tree refused: " + stagedError);
                try
                {
                    Directory.Delete(tmpTarget,
                        recursive: true);
                }
                catch { }
                return "module " + moduleId +
                    " staging refused: " + stagedError;
            }
            try
            {
                if (Directory.Exists(target))
                    Directory.Delete(target,
                        recursive: true);
                Directory.Move(tmpTarget, target);
            }
            catch (Exception ex)
            {
                // previous staged tree locked (a shell is
                // loading from it): keep the verified
                // tmp tree as the staged dir under its
                // own name; marker/trigger carry it.
                _log.Write("module " + moduleId +
                    " staged rename failed (" + ex.Message +
                    "); staging at " + tmpTarget);
                stagedName = Path.GetFileName(tmpTarget);
                target = tmpTarget;
            }
            if (ModuleSwapTrigger != null)
            {
                progress("swapping module " + moduleId +
                    " via host…");
                bool swapped;
                try
                {
                    swapped = await ModuleSwapTrigger(
                        moduleId, target)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Write("module " + moduleId +
                        " host swap threw: " + ex.Message);
                    swapped = false;
                }
                if (swapped)
                {
                    _log.Write("module " + moduleId +
                        " swapped by host from " +
                        stagedName);
                    return "module " + moduleId +
                        " swapped via host";
                }
                _log.Write("module " + moduleId +
                    " host swap refused/failed; " +
                    "pending marker written");
            }
            var marker = new PendingModuleSwap
            {
                ModuleId = moduleId,
                Build = component.Build,
                Snapshot = info.Build,
                Version = component.Version,
                StagedDir = stagedName,
                ArtifactSha256 = component.ArtifactSha256,
                StagedAt = DateTimeOffset.UtcNow
                    .ToString("yyyy-MM-ddTHH:mm:ssZ"),
            };
            var markerPath = Path.Combine(modulesDir,
                PendingModuleSwap.MarkerName(moduleId));
            await File.WriteAllTextAsync(markerPath,
                marker.ToJson()).ConfigureAwait(false);
            var gap = ModuleSwapTrigger == null
                ? "pending-host gap: no module host wired " +
                  "to take the swap trigger yet"
                : "host swap did not take it";
            _log.Write("module " + moduleId + " staged at " +
                target + " + marker " + markerPath +
                " (" + gap + ")");
            return "module " + moduleId + " staged (" +
                stagedName + ", marker " +
                PendingModuleSwap.MarkerName(moduleId) +
                "); " + gap;
        }

        // brain generation swap: holder spawns the new
        // daemon exe, health-gates, flips, drains old.
        // music restores from the drain snapshot, pending
        // cards from cards persistence, the listener never
        // closes.
        private async Task<(bool Ok, long Generation,
            string Error)> BrainReloadAsync(
            string daemonTarget, Action<string> progress)
        {
            progress("hot-swapping brain generation…");
            var args = new JsonObject
            {
                ["brain_path"] = daemonTarget,
            };
            var handoff = await _protocol.SendAsync(
                "__holder-reload", args, quiet: true,
                timeoutOverride: TimeSpan.FromSeconds(90))
                .ConfigureAwait(false);
            if (!handoff.Ok)
                return (false, -1, handoff.Error);
            return (true,
                UpdateHandoff.ParseGeneration(handoff.Raw),
                "");
        }

        // shell handoff, overlap shape (oz dec 18 2026
        // 13:19 cst): new shell starts BESIDE this one,
        // restores + shows its windows at the snapshot
        // geometry, signals ready; only then does the
        // caller quit. false = new shell died before
        // ready, old shell stays.
        private async Task<bool> ShellHandoffAsync(
            Action<string> progress)
        {
            progress("handing off shell…");
            var readyPath = Path.Combine(
                Path.GetTempPath(),
                "casu-deck-handoff-ready-" +
                Guid.NewGuid().ToString("N") + ".flag");
            var shellExe = Path.Combine(_exeDir,
                AppIdentity.ExeName);
            if (!File.Exists(shellExe))
                shellExe = Path.Combine(_exeDir,
                    AppIdentity.LegacyExeName);
            Process? proc;
            try
            {
                proc = Process.Start(new ProcessStartInfo
                {
                    FileName = shellExe,
                    Arguments = UpdateHandoff
                        .ShellHandoffArgs(
                            Environment.ProcessId, readyPath),
                    WorkingDirectory = _exeDir,
                    UseShellExecute = false,
                });
            }
            catch (Exception ex)
            {
                _log.Write("update in place: shell launch " +
                    "failed: " + ex.Message);
                return false;
            }
            if (proc == null) return false;
            var waited = System.Diagnostics.Stopwatch
                .StartNew();
            string verdict;
            while (true)
            {
                verdict = UpdateHandoff.OverlapVerdict(
                    File.Exists(readyPath), proc.HasExited,
                    waited.ElapsedMilliseconds, 45000);
                if (verdict != "waiting") break;
                await Task.Delay(100).ConfigureAwait(false);
            }
            try { File.Delete(readyPath); } catch { }
            if (verdict == "exited")
            {
                _log.Write("update in place: new shell " +
                    "exited code=" + SafeCode(proc) +
                    " before signaling ready (" +
                    waited.ElapsedMilliseconds + "ms)");
                return false;
            }
            _log.Write("update in place: new shell pid " +
                proc.Id + " " +
                (verdict == "ready"
                    ? "windows painted beside old shell " +
                      "in " + waited.ElapsedMilliseconds +
                      "ms; old shell quits, nothing " +
                      "visibly closes"
                    : "alive but never signaled ready " +
                      "in 45s; old shell quits anyway " +
                      "(pre-overlap fallback)"));
            return true;
        }

        private async Task<InPlaceResult> TryApplyInPlaceAsync(
            UpdateInfo info, string extractDir,
            Action<string> progress)
        {
            StatusSnapshot? status = null;
            try
            {
                status = await _daemon.ReadStatusAsync()
                    .ConfigureAwait(false);
            }
            catch { /* decide on defaults: restart */ }
            var (inPlace, reason) = UpdateHandoff.Decide(
                _config().UpdateInPlace,
                status?.HolderProcessSplit ?? false,
                status?.HolderRole ?? "");
            if (!inPlace)
            {
                _log.Write("update in place: not eligible (" +
                    reason + "); restart path");
                return InPlaceResult.NotEligible;
            }
            _log.Write("update in place: " + reason +
                ", brain generation " +
                (status?.HolderGeneration ?? 0) +
                " -> hot-swap to " + info.Describe());
            progress("applying in place (holder handoff)…");

            var daemonTarget = _daemon.ResolveDaemonPath();
            string swapError;
            try
            {
                swapError = SwapFilesInPlace(
                    extractDir, daemonTarget, info.Build);
            }
            catch (Exception ex)
            {
                swapError = ex.Message;
            }
            if (swapError != "")
            {
                _log.Write("update in place: file swap " +
                    "failed (" + swapError +
                    "); falling back to restart");
                return InPlaceResult.FellBack;
            }

            // re-resolve after the swap (daemon exe rename:
            // pre-swap target may name the retired legacy
            // binary).
            var (brainOk, generation, brainError) =
                await BrainReloadAsync(
                    _daemon.ResolveDaemonPath(), progress)
                    .ConfigureAwait(false);
            if (!brainOk)
            {
                _log.Write("update in place: brain " +
                    "handoff refused (" + brainError +
                    "); falling back to restart");
                return InPlaceResult.FellBack;
            }
            _log.Write("update in place: brain hot-swapped" +
                (generation > 0
                    ? " (generation " + generation + ")"
                    : "") + "; launching new shell");

            return await ShellHandoffAsync(progress)
                .ConfigureAwait(false)
                ? InPlaceResult.Applied
                : InPlaceResult.ShellFailed;
        }

        // copy staged files over the install while the
        // old shell/brain/holder still run from it:
        // overwrite when unlocked, rename-aside when
        // locked (windows allows renaming a running
        // exe/dll). .bak backups first, same rollback
        // set as the staged updater. returns "" or error.
        private string SwapFilesInPlace(string staging,
            string daemonTarget, int build)
        {
            var copies = new List<(string Src, string Dst)>();
            foreach (var src in Directory.EnumerateFiles(
                         staging, "*",
                         SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(staging, src);
                if (!UpdateMath.ShouldCopy(rel)) continue;
                copies.Add((src, Path.Combine(_exeDir, rel)));
            }
            var stagedDaemon = StagedDaemonPath(staging);
            var effectiveTarget =
                DaemonTargetFor(stagedDaemon, daemonTarget);
            if (effectiveTarget != "" &&
                stagedDaemon != "" &&
                !string.Equals(effectiveTarget,
                    Path.Combine(_exeDir,
                        Path.GetFileName(stagedDaemon)),
                    StringComparison.OrdinalIgnoreCase))
            {
                copies.Add((stagedDaemon, effectiveTarget));
            }
            var backedUp = new List<string>();
            try
            {
                foreach (var (_, dst) in copies)
                {
                    if (!File.Exists(dst)) continue;
                    try
                    {
                        File.Copy(dst, dst + ".bak",
                            overwrite: true);
                        backedUp.Add(dst);
                    }
                    catch (IOException)
                    {
                        // locked backup target: rename-aside
                        // below is the rollback copy instead
                    }
                }
                foreach (var (src, dst) in copies)
                {
                    Directory.CreateDirectory(
                        Path.GetDirectoryName(dst)!);
                    try
                    {
                        File.Copy(src, dst, overwrite: true);
                    }
                    catch (Exception ex) when (
                        ex is IOException ||
                        ex is UnauthorizedAccessException)
                    {
                        var aside = Path.Combine(
                            Path.GetDirectoryName(dst)!,
                            UpdateHandoff.RenameAsideName(
                                Path.GetFileName(dst),
                                build));
                        if (File.Exists(aside))
                            File.Delete(aside);
                        File.Move(dst, aside);
                        File.Copy(src, dst);
                        _log.Write("update in place: " +
                            Path.GetFileName(dst) +
                            " was locked, renamed aside");
                    }
                }
                if (stagedDaemon != "")
                {
                    RetireLegacyDaemon(
                        Path.Combine(_exeDir,
                            Path.GetFileName(stagedDaemon)),
                        build, msg => _log.Write(msg));
                    if (effectiveTarget != "")
                        RetireLegacyDaemon(effectiveTarget,
                            build, msg => _log.Write(msg));
                }
                return "";
            }
            catch (Exception ex)
            {
                _log.Write("update in place: swap failed " +
                    ex.Message + "; rolling back .bak set");
                Rollback(backedUp,
                    msg => _log.Write(msg));
                return ex.Message;
            }
        }

        private static string Quote(string s) =>
            "\"" + s.Replace("\"", "") + "\"";

        // staged daemon exe in a package dir: casu-daemon.exe
        // wins, legacy laplaya.exe accepted (pre-rename
        // packages). "" when neither is staged.
        private static string StagedDaemonPath(string dir)
        {
            var name = AppIdentity.PickDaemonExe(
                File.Exists(Path.Combine(dir,
                    AppIdentity.DaemonExeName)),
                File.Exists(Path.Combine(dir,
                    AppIdentity.LegacyDaemonExeName)));
            return name == null ? "" : Path.Combine(dir, name);
        }

        // where a staged daemon lands given the configured
        // daemon target: a legacy-named target migrates to
        // casu-daemon.exe in the same directory when the
        // staged daemon carries the new name, so the update
        // completes the rename instead of perpetuating the
        // old file. ResolveDaemonPath follows the same
        // migration when daemon_path still names the legacy
        // exe.
        private static string DaemonTargetFor(
            string stagedDaemon, string daemonTarget)
        {
            if (daemonTarget == "" || stagedDaemon == "")
                return daemonTarget;
            if (string.Equals(
                    Path.GetFileName(stagedDaemon),
                    AppIdentity.DaemonExeName,
                    StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    Path.GetFileName(daemonTarget),
                    AppIdentity.LegacyDaemonExeName,
                    StringComparison.OrdinalIgnoreCase))
                return Path.Combine(
                    Path.GetDirectoryName(daemonTarget) ?? "",
                    AppIdentity.DaemonExeName);
            return daemonTarget;
        }

        // after casu-daemon.exe lands, retire a legacy
        // laplaya.exe in the same directory so nothing
        // spawns the stale binary: delete, or rename-aside
        // when a holder still runs from it (windows allows
        // renaming a running exe; DaemonProcessMatch covers
        // the aside name for stop/kill). best-effort: a
        // failure leaves the file, logged, and the new name
        // still wins resolution.
        private static void RetireLegacyDaemon(
            string installedDaemon, int build,
            Action<string> log)
        {
            if (!string.Equals(
                    Path.GetFileName(installedDaemon),
                    AppIdentity.DaemonExeName,
                    StringComparison.OrdinalIgnoreCase))
                return;
            var dir = Path.GetDirectoryName(installedDaemon);
            if (string.IsNullOrEmpty(dir)) return;
            var legacy = Path.Combine(dir,
                AppIdentity.LegacyDaemonExeName);
            if (!File.Exists(legacy)) return;
            try
            {
                File.Delete(legacy);
                log("retired legacy daemon exe " + legacy);
            }
            catch (Exception)
            {
                try
                {
                    var aside = Path.Combine(dir,
                        UpdateHandoff.RenameAsideName(
                            AppIdentity.LegacyDaemonExeName,
                            build));
                    if (File.Exists(aside)) File.Delete(aside);
                    File.Move(legacy, aside);
                    log("legacy daemon exe was locked " +
                        "(holder still serving); renamed " +
                        "aside to " + aside);
                }
                catch (Exception ex)
                {
                    log("could not retire legacy daemon " +
                        "exe " + legacy + ": " + ex.Message);
                }
            }
        }

        // ---- staged side: runs in the NEW exe from temp ----
        // invoked from App.OnStartup before the single-instance
        // mutex. synchronous; returns process exit code.
        public static int ApplyUpdateMain(string[] args)
        {
            string Arg(string name)
            {
                for (int i = 0; i + 1 < args.Length; i++)
                    if (args[i] == name) return args[i + 1];
                return "";
            }
            var target = Arg("--target");
            var staging = Arg("--staging");
            var daemonTarget = Arg("--daemon-target");
            int.TryParse(Arg("--wait-pid"), out var waitPid);
            var logPath = target == ""
                ? Path.Combine(Path.GetTempPath(), "laplaya-update.log")
                : Path.Combine(target, "laplaya-update.log");
            void LogLine(string msg)
            {
                try
                {
                    File.AppendAllText(logPath,
                        "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                        "] " + msg + "\n");
                }
                catch { }
            }

            try
            {
                LogLine("apply-update start target=" + target +
                    " staging=" + staging + " wait-pid=" + waitPid);
                if (target == "" || staging == "" ||
                    AppIdentity.PickExe(
                        File.Exists(Path.Combine(staging,
                            AppIdentity.ExeName)),
                        File.Exists(Path.Combine(staging,
                            AppIdentity.LegacyExeName))) == null)
                {
                    LogLine("bad args/staging; aborting, old build kept");
                    return 2;
                }

                // wait for the old ui to fully exit (file locks)
                if (waitPid > 0 && waitPid != Environment.ProcessId)
                {
                    try
                    {
                        using var old = Process.GetProcessById(waitPid);
                        if (!old.WaitForExit(30000))
                        {
                            LogLine("old ui pid " + waitPid +
                                " still alive after 30s; aborting");
                            return 3;
                        }
                    }
                    catch (ArgumentException) { /* already gone */ }
                }
                // daemon should already be stopped gracefully;
                // kill any straggler holding the target exe
                // (either rename-era name)
                KillProcessesAt(Path.Combine(target,
                    AppIdentity.DaemonExeName), LogLine);
                KillProcessesAt(Path.Combine(target,
                    AppIdentity.LegacyDaemonExeName), LogLine);
                if (daemonTarget != "")
                    KillProcessesAt(daemonTarget, LogLine);
                Thread.Sleep(300);

                // plan: every staged file except ini/logs/.bak,
                // plus the daemon at its configured path
                var copies = new List<(string Src, string Dst)>();
                foreach (var src in Directory.EnumerateFiles(
                             staging, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(staging, src);
                    if (!UpdateMath.ShouldCopy(rel)) continue;
                    copies.Add((src, Path.Combine(target, rel)));
                }
                var stagedDaemon = StagedDaemonPath(staging);
                var effectiveTarget =
                    DaemonTargetFor(stagedDaemon, daemonTarget);
                if (effectiveTarget != "" &&
                    stagedDaemon != "" &&
                    !string.Equals(effectiveTarget,
                        Path.Combine(target,
                            Path.GetFileName(stagedDaemon)),
                        StringComparison.OrdinalIgnoreCase))
                {
                    copies.Add((stagedDaemon, effectiveTarget));
                }

                // backup then copy; rollback restores .bak
                var backedUp = new List<string>();
                try
                {
                    foreach (var (_, dst) in copies)
                    {
                        if (!File.Exists(dst)) continue;
                        File.Copy(dst, dst + ".bak", overwrite: true);
                        backedUp.Add(dst);
                    }
                    foreach (var (src, dst) in copies)
                    {
                        Directory.CreateDirectory(
                            Path.GetDirectoryName(dst)!);
                        CopyWithRetry(src, dst);
                        LogLine("copied " + Path.GetFileName(dst));
                    }
                }
                catch (Exception ex)
                {
                    LogLine("copy failed: " + ex.Message +
                        "; rolling back");
                    Rollback(backedUp, LogLine);
                    Relaunch(target, LogLine);
                    return 4;
                }

                // relaunch + verify it stays up; a new build
                // that dies instantly rolls back to the old one
                var proc = Relaunch(target, LogLine);
                if (proc != null)
                {
                    Thread.Sleep(5000);
                    if (proc.HasExited)
                    {
                        LogLine("new build exited code=" +
                            SafeCode(proc) + " within 5s; rolling back");
                        Rollback(backedUp, LogLine);
                        Relaunch(target, LogLine);
                        return 5;
                    }
                }
                // new build verified up: now retire the
                // legacy daemon exe (before this point a
                // rollback still needs it spawnable by the
                // old shell).
                if (stagedDaemon != "")
                {
                    RetireLegacyDaemon(
                        Path.Combine(target,
                            Path.GetFileName(stagedDaemon)),
                        0, LogLine);
                    if (effectiveTarget != "")
                        RetireLegacyDaemon(effectiveTarget,
                            0, LogLine);
                }
                LogLine("update applied; new build running pid=" +
                    (proc?.Id.ToString() ?? "?") +
                    " (backups kept as .bak)");
                return 0;
            }
            catch (Exception ex)
            {
                LogLine("apply-update crashed: " + ex);
                try { if (target != "") Relaunch(target, LogLine); }
                catch { }
                return 1;
            }
        }

        private static void CopyWithRetry(string src, string dst)
        {
            for (int i = 0; ; i++)
            {
                try { File.Copy(src, dst, overwrite: true); return; }
                catch (IOException) when (i < 20)
                {
                    Thread.Sleep(250); // old process releasing locks
                }
            }
        }

        private static void Rollback(List<string> backedUp,
            Action<string> log)
        {
            foreach (var dst in backedUp)
            {
                try
                {
                    CopyWithRetry(dst + ".bak", dst);
                    log("rolled back " + Path.GetFileName(dst));
                }
                catch (Exception ex)
                {
                    log("rollback failed for " + dst + ": " + ex.Message);
                }
            }
        }

        private static Process? Relaunch(string target, Action<string> log)
        {
            var name = AppIdentity.PickExe(
                File.Exists(Path.Combine(target,
                    AppIdentity.ExeName)),
                File.Exists(Path.Combine(target,
                    AppIdentity.LegacyExeName)))
                ?? AppIdentity.LegacyExeName;
            var exe = Path.Combine(target, name);
            log("relaunching " + exe);
            return Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = target,
                UseShellExecute = false,
            });
        }

        private static string SafeCode(Process p)
        {
            try { return p.ExitCode.ToString(); } catch { return "?"; }
        }

        // straggler kill for the staged updater: matcher
        // scan, not name+exact-path -- the holder runs from
        // laplaya.exe.old-<build> after an in-place swap and
        // both name and path miss it (oz dec 26 2026 daemon
        // stop wedge). two passes, survivors logged by pid.
        private static void KillProcessesAt(string exePath,
            Action<string> log)
        {
            for (int pass = 1; pass <= 2; pass++)
            {
                var survivors = new List<int>();
                try
                {
                    foreach (var proc in Process.GetProcesses())
                    {
                        try
                        {
                            if (proc.Id == Environment.ProcessId)
                                continue;
                            string? path = null;
                            try { path = proc.MainModule?.FileName; }
                            catch { /* system/elevated */ }
                            if (path == null ||
                                !DaemonProcessMatch.IsDaemonExePath(
                                    path, exePath))
                                continue;
                            log("killing straggler daemon pid " +
                                proc.Id + " (" + path + ")");
                            proc.Kill(entireProcessTree: true);
                            if (!proc.WaitForExit(5000))
                                survivors.Add(proc.Id);
                        }
                        catch { }
                        finally { proc.Dispose(); }
                    }
                }
                catch { }
                if (survivors.Count == 0) return;
                log("straggler daemon pid(s) " +
                    string.Join(",", survivors) +
                    " still alive after kill pass " + pass);
            }
        }
    }
}
