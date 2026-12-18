using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Laplaya.Core;

namespace LaplayaWpf.Services
{
    // one-click self-update (oz dec 14 2026). flow:
    //   check  -> GET rolling `edge` release version.json
    //   apply  -> download zip, verify sha256, extract to temp
    //             staging, stop daemon gracefully, launch the
    //             STAGED casu-deck.exe --apply-update, quit.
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
    public sealed class UpdateService
    {
        // [hub] update_url / LAPLAYA_UPDATE_URL via config;
        // empty disables updates entirely (replicator safety).
        private readonly Func<AppConfig> _config;
        public string VersionJsonUrl => _config().UpdateUrl;
        public bool Enabled => _config().UpdatesEnabled;
        public const string DisabledReason =
            "updates disabled ([hub] update_url is empty)";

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

        public static int CurrentBuild =>
            UpdateMath.ParseBuild(CurrentVersion);

        // where ApplyUpdateMain logs (target = exe dir); the
        // shell state file hands this to the daemon so
        // __diagnostics can tail the update log.
        public string UpdateLogPath =>
            Path.Combine(_exeDir, "laplaya-update.log");

        public string CurrentDescribe =>
            CurrentBuild > 0
                ? "build " + CurrentBuild + " (" + CurrentVersion + ")"
                : "dev / pre-updater build (" + CurrentVersion + ")";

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
            // box mirror primary; if the default feed is
            // unreachable fall back to github version.json
            // (its zip_url points back at the box anyway).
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
                _log.Write("update check: mirror feed failed (" +
                    ex.Message + "); github fallback");
                json = await Http.GetStringAsync(
                    ConfigResolver.FallbackUpdateUrl + "?t=" +
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    .ConfigureAwait(false);
            }
            var info = UpdateInfo.Parse(json);
            _log.Write("update check: current=" + CurrentDescribe +
                " latest=" + (info?.Describe() ?? "unparseable"));
            return info;
        }

        // download + verify + stage + hand off. returns error
        // text, or "" once the staged updater is launched and
        // the caller should quit the ui immediately.
        // beforeRestart (mcp hub_update): invoked once the
        // package is downloaded, sha256-verified, extracted
        // and staged -- the last moment the daemon is still
        // up to receive hub-action-done and post the result
        // casu-mcp waits on. awaited before stopping anything.
        public async Task<string> DownloadAndApplyAsync(UpdateInfo info,
            Action<string> progress,
            Func<Task>? beforeRestart = null)
        {
            if (!Enabled) return DisabledReason;
            if (_busy) return "update already in progress";
            _busy = true;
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
                                    _log.Write("update: build " +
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
                        while ((n = await src.ReadAsync(buf)
                                   .ConfigureAwait(false)) > 0)
                        {
                            await dst.WriteAsync(buf.AsMemory(0, n))
                                .ConfigureAwait(false);
                            done += n;
                            if (expected > 0)
                                progress("downloading… " +
                                    (done * 100 / expected) + "% (" +
                                    done / 1048576 + "/" +
                                    expected / 1048576 + " mb)");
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
                        done / 1048576 + " mb; resuming…");
                    await Task.Delay(1000 * attempt)
                        .ConfigureAwait(false);
                }
                if (expected > 0 && done != expected)
                    return "download incomplete: got " + done +
                           " of " + expected + " bytes after " +
                           UpdateMath.DownloadAttempts +
                           " attempts (" + lastError +
                           "); nothing changed, try again";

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
                    return "download corrupt (sha256 mismatch); " +
                           "nothing changed, try again";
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
                var stagedDaemon = Path.Combine(extractDir, "laplaya.exe");
                if (stagedExe == "" || !File.Exists(stagedDaemon))
                    return "update package missing exe/daemon; " +
                           "nothing changed";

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
                    return "";
                }
                if (inPlace == InPlaceResult.ShellFailed)
                    return "update applied to daemon " +
                        "(brain hot-swapped) but the new " +
                        "shell did not stay up; this shell " +
                        "keeps running -- restart casu-deck " +
                        "to finish";
                // NotEligible / FellBack: restart path.

                progress("stopping daemon…");
                await _daemon.StopAsync("wpf-update").ConfigureAwait(false);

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
                return "";
            }
            catch (Exception ex)
            {
                _log.Error("update download/apply", ex);
                return "update failed: " + ex.Message +
                       " (nothing changed)";
            }
            finally
            {
                _busy = false;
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

            // brain generation swap: holder spawns the new
            // daemon exe, health-gates, flips, drains old.
            // music restores from the drain snapshot,
            // pending cards from cards persistence, the
            // listener never closes.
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
            {
                _log.Write("update in place: brain " +
                    "handoff refused (" + handoff.Error +
                    "); falling back to restart");
                return InPlaceResult.FellBack;
            }
            var generation =
                UpdateHandoff.ParseGeneration(handoff.Raw);
            _log.Write("update in place: brain hot-swapped" +
                (generation > 0
                    ? " (generation " + generation + ")"
                    : "") + "; launching new shell");

            // shell handoff, overlap shape (oz dec 18
            // 2026 13:19 cst): new shell starts BESIDE
            // this one, restores + shows its windows at
            // the snapshot geometry, signals ready; only
            // then does the caller quit. windows never
            // visibly close -- the new ones are painted
            // where the old ones were before the old
            // process goes. snapshot was flushed in
            // beforeRestart, before the new shell reads
            // it. ready file in temp, unique per handoff.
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
                    Arguments = UpdateHandoff.ShellHandoffArgs(
                        Environment.ProcessId, readyPath),
                    WorkingDirectory = _exeDir,
                    UseShellExecute = false,
                });
            }
            catch (Exception ex)
            {
                _log.Write("update in place: shell launch " +
                    "failed: " + ex.Message);
                return InPlaceResult.ShellFailed;
            }
            if (proc == null)
                return InPlaceResult.ShellFailed;
            // wait for the ready signal (new windows
            // painted) up to 45s; instant exit = bad
            // build, old shell stays (brain already
            // new, honest); alive-but-never-ready =
            // quit anyway, pre-overlap behavior, the
            // mutex frees for it to finish starting.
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
                return InPlaceResult.ShellFailed;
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
            return InPlaceResult.Applied;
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
            var stagedDaemon =
                Path.Combine(staging, "laplaya.exe");
            if (daemonTarget != "" &&
                File.Exists(stagedDaemon) &&
                !string.Equals(daemonTarget,
                    Path.Combine(_exeDir, "laplaya.exe"),
                    StringComparison.OrdinalIgnoreCase))
            {
                copies.Add((stagedDaemon, daemonTarget));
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
                KillProcessesAt(Path.Combine(target, "laplaya.exe"), LogLine);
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
                var stagedDaemon = Path.Combine(staging, "laplaya.exe");
                if (daemonTarget != "" && File.Exists(stagedDaemon) &&
                    !string.Equals(daemonTarget,
                        Path.Combine(target, "laplaya.exe"),
                        StringComparison.OrdinalIgnoreCase))
                {
                    copies.Add((stagedDaemon, daemonTarget));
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

        private static void KillProcessesAt(string exePath,
            Action<string> log)
        {
            var name = Path.GetFileNameWithoutExtension(exePath);
            if (name == "" ||
                string.Equals(name, "laplaya-wpf",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "casu-deck",
                    StringComparison.OrdinalIgnoreCase))
                return; // never kill a ui (incl. ourselves)
            try
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (proc.Id == Environment.ProcessId) continue;
                        string? path = null;
                        try { path = proc.MainModule?.FileName; } catch { }
                        if (path != null && !string.Equals(path, exePath,
                                StringComparison.OrdinalIgnoreCase))
                            continue;
                        log("killing straggler daemon pid " + proc.Id);
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(5000);
                    }
                    catch { }
                    finally { proc.Dispose(); }
                }
            }
            catch { }
        }
    }
}
