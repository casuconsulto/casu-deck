using Laplaya.Core.Hub;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 14 2026 one-click self-update
    public class UpdateTests
    {
        [Fact]
        public void LauncherPathPrefersBootstrapper()
        {
            // framework-dependent shell (oz dec 26 2026):
            // run key / restart relauncher name the
            // bootstrapper beside the shell so the
            // runtime check runs; dev/pre-bootstrapper
            // installs fall back to the shell itself.
            var dir = @"C:\deck";
            var shell = dir + @"\casu-deck-shell.exe";
            Assert.Equal(dir + @"\casu-deck.exe",
                AppIdentity.LauncherPath(dir, shell,
                    _ => true));
            Assert.Equal(shell,
                AppIdentity.LauncherPath(dir, shell,
                    _ => false));
            Assert.True(AppIdentity.IsShellExeName(
                "casu-deck-shell.exe"));
            Assert.False(AppIdentity.IsShellExeName(
                "casu-deck.exe"));
            Assert.True(UpdateStaging.IsOurCrashDump(
                "casu-deck-shell.exe.1234.dmp"));
        }

        [Fact]
        public void ParsesVersionJson()
        {
            var info = UpdateInfo.Parse(
                "{\"build\":123,\"version\":\"0.1.0+build.123.abc1234\"," +
                "\"sha\":\"abc1234\",\"zip_url\":\"https://x/y.zip\"," +
                "\"zip_sha256\":\"AB12\",\"published_at\":\"2026-12-14\"}");
            Assert.NotNull(info);
            Assert.Equal(123, info!.Build);
            Assert.Equal("ab12", info.ZipSha256);
            Assert.Contains("snapshot 123", info.Describe());
        }

        [Fact]
        public void ParsesZipSizeAndResumeVerdicts()
        {
            var info = UpdateInfo.Parse(
                "{\"build\":117,\"zip_url\":\"https://x/y.zip\"," +
                "\"zip_size\":144293551}");
            Assert.Equal(144293551, info!.ZipSize);
            var old = UpdateInfo.Parse(
                "{\"build\":117,\"zip_url\":\"https://x/y.zip\"}");
            Assert.Equal(0, old!.ZipSize);
            // builds 114/115 truncation: 123316122 short
            Assert.False(UpdateMath.DownloadComplete(
                20977429, 144293551));
            Assert.True(UpdateMath.ShouldResume(
                1, 20977429, 144293551));
            Assert.True(UpdateMath.DownloadComplete(
                144293551, 144293551));
            Assert.False(UpdateMath.ShouldResume(
                1, 144293551, 144293551));
            Assert.False(UpdateMath.ShouldResume(
                UpdateMath.DownloadAttempts, 1, 144293551));
        }

        [Fact]
        public void ParsesZipUrlsGithubFirstMirrorFallback()
        {
            var info = UpdateInfo.Parse(
                "{\"build\":120,\"zip_url\":\"https://up.example/deck/casu-deck-120.zip\"," +
                "\"zip_urls\":[\"https://up.example/deck/casu-deck-120.zip\"," +
                "\"https://github.example/casu-deck.zip\"]}");
            // mirror-first manifest reorders github-first
            // (egress, oz dec 26 2026); zip_url follows.
            Assert.Equal(2, info!.ZipUrls.Count);
            Assert.Equal(
                "https://github.example/casu-deck.zip",
                info.ZipUrls[0]);
            Assert.Equal(info.ZipUrl, info.ZipUrls[0]);
            // zip_urls only: first becomes zip_url
            var only = UpdateInfo.Parse(
                "{\"build\":120,\"zip_urls\":[\"https://a/z.zip\"]}");
            Assert.Equal("https://a/z.zip", only!.ZipUrl);
            // legacy: zip_url alone seeds the list
            var legacy = UpdateInfo.Parse(
                "{\"build\":120,\"zip_url\":\"https://a/z.zip\"}");
            Assert.Single(legacy!.ZipUrls);
        }

        [Fact]
        public void ResumeReResolvesFreshUrlVerdicts()
        {
            // build 121: expired signed url, resume 404s
            var cur = UpdateInfo.Parse(
                "{\"build\":121,\"zip_url\":\"https://box/z.zip\"," +
                "\"zip_sha256\":\"aa\"}")!;
            var same = UpdateInfo.Parse(
                "{\"build\":121,\"zip_url\":\"https://box/z.zip?t=2\"," +
                "\"zip_sha256\":\"aa\"}");
            Assert.Equal(UpdateMath.FreshVerdict.RefreshUrls,
                UpdateMath.JudgeFresh(cur, same));
            var newer = UpdateInfo.Parse(
                "{\"build\":122,\"zip_url\":\"https://box/z2.zip\"," +
                "\"zip_sha256\":\"bb\"}");
            Assert.Equal(UpdateMath.FreshVerdict.AdoptReset,
                UpdateMath.JudgeFresh(cur, newer));
            Assert.Equal(UpdateMath.FreshVerdict.Keep,
                UpdateMath.JudgeFresh(cur, null));
            var urls = new[] { "https://up.example/z.zip",
                "https://github/z.zip" };
            // github primary regardless of manifest order,
            // mirror only the last two attempts.
            Assert.Equal(urls[1],
                UpdateMath.PickZipUrl(urls, 1));
            Assert.Equal(urls[1], UpdateMath.PickZipUrl(urls,
                UpdateMath.DownloadAttempts - 2));
            Assert.Equal(urls[0], UpdateMath.PickZipUrl(urls,
                UpdateMath.DownloadAttempts));
            Assert.Equal("", UpdateMath.PickZipUrl(
                System.Array.Empty<string>(), 1));
        }

        [Fact]
        public void RejectsGarbageVersionJson()
        {
            Assert.Null(UpdateInfo.Parse("nope"));
            Assert.Null(UpdateInfo.Parse("{}"));
            Assert.Null(UpdateInfo.Parse(
                "{\"build\":0,\"zip_url\":\"https://x\"}"));
            Assert.Null(UpdateInfo.Parse("{\"build\":5}"));
        }

        [Fact]
        public void BuildFromInformationalVersion()
        {
            Assert.Equal(123,
                UpdateMath.ParseBuild("0.1.0+build.123.abc1234"));
            Assert.Equal(0, UpdateMath.ParseBuild("0.1.0"));
            Assert.Equal(0, UpdateMath.ParseBuild("dev"));
            Assert.Equal(0, UpdateMath.ParseBuild(null));
            Assert.Equal(0, UpdateMath.ParseBuild(""));
        }

        [Fact]
        public void NewerOnlyWhenBuildAdvances()
        {
            var info = new UpdateInfo { Build = 124, ZipUrl = "https://x" };
            Assert.True(UpdateMath.IsNewer(123, info));
            Assert.True(UpdateMath.IsNewer(0, info)); // pre-updater
            Assert.False(UpdateMath.IsNewer(124, info));
            Assert.False(UpdateMath.IsNewer(200, info));
            Assert.False(UpdateMath.IsNewer(0, null));
        }

        [Fact]
        public void Sha256Compare()
        {
            Assert.True(UpdateMath.Sha256Matches("ab12", "AB12"));
            Assert.False(UpdateMath.Sha256Matches("ab12", "cd34"));
            Assert.False(UpdateMath.Sha256Matches("", ""));
        }

        [Fact]
        public void IdentityRenameTransition()
        {
            // new name wins; legacy package still applies;
            // neither = package rejected
            Assert.Equal("casu-deck.exe",
                AppIdentity.PickExe(true, true));
            Assert.Equal("casu-deck.exe",
                AppIdentity.PickExe(true, false));
            Assert.Equal("laplaya-wpf.exe",
                AppIdentity.PickExe(false, true));
            Assert.Null(AppIdentity.PickExe(false, false));
            Assert.True(AppIdentity.IsLegacyExeName(
                "Laplaya-Wpf.EXE"));
            Assert.False(AppIdentity.IsLegacyExeName(
                "casu-deck.exe"));
            // daemon rename, same shape: casu-daemon.exe
            // wins, legacy laplaya.exe package still applies
            Assert.Equal("casu-daemon.exe",
                AppIdentity.PickDaemonExe(true, true));
            Assert.Equal("casu-daemon.exe",
                AppIdentity.PickDaemonExe(true, false));
            Assert.Equal("laplaya.exe",
                AppIdentity.PickDaemonExe(false, true));
            Assert.Null(AppIdentity.PickDaemonExe(false, false));
            Assert.True(AppIdentity.IsDaemonExeName(
                "Casu-Daemon.EXE"));
            Assert.True(AppIdentity.IsDaemonExeName(
                "laplaya.exe"));
            Assert.False(AppIdentity.IsDaemonExeName(
                "casu-deck.exe"));
        }

        [Fact]
        public void UpdaterNeverTouchesIniLogsBackups()
        {
            Assert.False(UpdateMath.ShouldCopy("laplaya-remote.ini"));
            Assert.False(UpdateMath.ShouldCopy("laplaya-wpf.log"));
            Assert.False(UpdateMath.ShouldCopy("laplaya.exe.bak"));
            Assert.False(UpdateMath.ShouldCopy("version.json"));
            Assert.True(UpdateMath.ShouldCopy("laplaya-wpf.exe"));
            Assert.True(UpdateMath.ShouldCopy("casu-deck.exe"));
            Assert.False(UpdateMath.ShouldCopy("casu-deck.log"));
            Assert.True(UpdateMath.ShouldCopy("laplaya.exe"));
            Assert.True(UpdateMath.ShouldCopy(
                "laplaya-remote.ini.example"));
            Assert.True(UpdateMath.ShouldCopy("docs/daemon.md"));
        }

        [Fact]
        public void ModuleUpdateNeverDragsShell()
        {
            // oz dec 26 2026: scoped steps, module
            // first, shell explicit separate
            Assert.Empty(UpdateScope.Steps(
                false, false));
            Assert.Equal(
                new[] { UpdateScopeStep.Module },
                UpdateScope.Steps(false, true));
            Assert.Equal(
                new[] { UpdateScopeStep.Shell },
                UpdateScope.Steps(true, false));
            Assert.Equal(
                new[]
                {
                    UpdateScopeStep.Module,
                    UpdateScopeStep.Shell,
                },
                UpdateScope.Steps(true, true));
            Assert.True(UpdateScope.ModuleOnly(
                UpdateScopeStep.Module));
            Assert.False(UpdateScope.ModuleOnly(
                UpdateScopeStep.Shell));
        }
    }
}
