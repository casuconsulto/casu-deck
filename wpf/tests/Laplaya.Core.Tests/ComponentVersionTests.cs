using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // per-artifact versioning (docs/module-feed.md, oz dec
    // 19 2026): each artifact owns its build counter; the
    // global number is only the feed snapshot.
    public class ComponentVersionTests
    {
        [Fact]
        public void ParsesModuleStamp()
        {
            var v = ComponentVersion.Parse(
                "0.3.8+build.8.361664a");
            Assert.Equal("0.3.8", v.Semver);
            Assert.Equal(8, v.Build);
            Assert.Equal(0, v.Snapshot);
            Assert.Equal("361664a", v.InputSha);
            Assert.Equal("0.3.8 (build 8)", v.Display);
        }

        [Fact]
        public void ShellStampSnapshotIsNotItsBuild()
        {
            var v = ComponentVersion.Parse(
                "0.1.206+build.206.abc1234.snapshot.273");
            Assert.Equal(206, v.Build);
            Assert.Equal(273, v.Snapshot);
            Assert.Equal(273, v.Freshness);
            // display shows the shell's own version only
            Assert.Equal("0.1.206 (build 206)", v.Display);
            Assert.DoesNotContain("273", v.Display);
        }

        [Fact]
        public void LegacyStampFreshnessIsItsBuild()
        {
            // pre-scheme: build WAS the snapshot
            var v = ComponentVersion.Parse(
                "0.1.0+build.123.abc1234");
            Assert.Equal(123, v.Build);
            Assert.Equal(123, v.Freshness);
            Assert.Equal(123, UpdateMath.ParseBuild(
                "0.1.0+build.123.abc1234"));
        }

        [Fact]
        public void FreshnessVsComponentBuild()
        {
            var stamp =
                "0.1.206+build.206.abc1234.snapshot.273";
            Assert.Equal(273, UpdateMath.ParseBuild(stamp));
            Assert.Equal(206,
                UpdateMath.ParseComponentBuild(stamp));
            // a shell from snapshot 273 is not "newer" than
            // snapshot 273 just because 206 < 273
            var info = new UpdateInfo
            {
                Build = 273, ZipUrl = "https://x",
            };
            Assert.False(UpdateMath.IsNewer(
                UpdateMath.ParseBuild(stamp), info));
        }

        [Fact]
        public void SdkSourceRevisionSuffixMatchesManifest()
        {
            // oz dec 19: assembly stamp carried sdk-appended
            // .<full-sha>, manifest did not; host refused
            // the new pet and fell back to 1.0.0
            var full = "204d340" + new string('a', 33);
            var assembly = "0.3.11+build.11.204d340." + full;
            var manifest = "0.3.11+build.11.204d340";
            Assert.Equal(manifest,
                ComponentVersion.NormalizeStamp(assembly));
            Assert.True(ComponentVersion.StampsMatch(
                assembly, manifest));
            Assert.True(ComponentVersion.StampsMatch(
                manifest, assembly));
            // drift still refused
            Assert.False(ComponentVersion.StampsMatch(
                "0.3.12+build.12.204d340", manifest));
            Assert.False(ComponentVersion.StampsMatch(
                "0.3.11+build.11.fffffff", manifest));
            Assert.False(ComponentVersion.StampsMatch(
                "", manifest));
        }

        [Fact]
        public void DownloadProgressCurrentTotal()
        {
            var line = UpdateMath.DownloadProgress(
                "module:la.pet", 15141, 30282, attempt: 2,
                source: "github", resumed: true);
            Assert.Contains("module:la.pet", line);
            Assert.Contains("50%", line);
            Assert.Contains("14.8 kb / 29.6 kb", line);
            Assert.Contains("resumed", line);
            Assert.Contains("attempt 2", line);
            Assert.Contains("via github", line);
            Assert.Equal("mirror",
                UpdateMath.DownloadSourceLabel(
                    "https://up.casuconsulto.click/deck/x.zip"));
            Assert.Contains("0 b / 29.6 kb",
                UpdateMath.DownloadProgress(
                    "module:la.pet", 0, 30282));
        }

        [Fact]
        public void BarSubtitleHoldsDownloadProgress()
        {
            // oz dec 19: progress also in the app bar under
            // the now-playing title, held for the whole
            // apply (flash expires in 5s), normal subtitle
            // returns after clear
            var state = new UpdateProgressState();
            Assert.False(state.Active);
            Assert.Null(state.SubtitleOverride(
                flashIsError: false, flashActive: false));
            state.Report(UpdateMath.DownloadProgress(
                "module:la.pet", 15141, 30282,
                source: "mirror"));
            Assert.True(state.Active);
            var line = state.SubtitleOverride(
                flashIsError: false, flashActive: true);
            Assert.Contains("module:la.pet", line);
            Assert.Contains("50%", line);
            Assert.Contains("14.8 kb / 29.6 kb", line);
            // later ticks replace, blank never clears
            state.Report("verifying sha256…");
            state.Report("  ");
            Assert.Equal("verifying sha256…",
                state.SubtitleOverride(false, false));
            // error flash breaks through, info does not
            Assert.Null(state.SubtitleOverride(
                flashIsError: true, flashActive: true));
            state.Clear();
            Assert.False(state.Active);
            Assert.Null(state.SubtitleOverride(
                flashIsError: false, flashActive: false));
        }

        [Fact]
        public void UnstampedAndDev()
        {
            Assert.Equal(0, ComponentVersion.Parse("dev")
                .Build);
            Assert.Equal("dev",
                ComponentVersion.DisplayOf("dev"));
            Assert.Equal("?",
                ComponentVersion.DisplayOf(""));
            Assert.Equal("?",
                ComponentVersion.DisplayOf(null));
            Assert.Equal(0, UpdateMath.ParseBuild("dev"));
            Assert.Equal(0,
                UpdateMath.ParseComponentBuild("0.3.0"));
        }
        [Fact]
        public void SubtitleConciseNotPlanWall()
        {
            // oz dec 20 14:49: already-current
            // plan detail was yellow wall under
            // now-playing; subtitle is human line,
            // full detail stays toast/log/report
            Assert.Equal("already up to date",
                ToastText.ForSubtitle(
                    "already current by component " +
                    "hash: snapshot 320 plan[" +
                    "daemon=current, shell=current] " +
                    "nothing-to-do"));
            Assert.Equal("applying update…",
                ToastText.ForSubtitle(
                    "update staged and verified; " +
                    "applying snapshot 321"));
            Assert.True(ToastText.ForSubtitle(
                "downloading module:la.pet… 50% " +
                "(14.8 kb / 29.6 kb) via mirror")
                .Contains("50%"));
            Assert.True(ToastText.ForSubtitle(
                new string('x', 300)).Length <= 80);
        }
    }
}
