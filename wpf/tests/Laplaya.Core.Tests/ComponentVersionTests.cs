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
        public void DownloadBarsPerComponentAndOverall()
        {
            // oz dec 26: a bar per component download
            // beneath the playhead, overall bar, and a
            // notion of how many there are to download
            var bars = new DownloadBarsState();
            Assert.False(bars.Active);
            bars.Begin(new[]
            {
                ("shell", "shell", 8000L),
                ("module:la.pet", "la.pet", 2000L),
                ("module:la.logos", "la.logos", 0L),
            });
            Assert.True(bars.Active);
            Assert.Equal(3, bars.Total);
            Assert.Equal(0, bars.Completed);
            Assert.Equal("0/3 · 0%", bars.OverallLabel);
            // queued items sit at zero, named
            var items = bars.Items;
            Assert.Equal("la.pet", items[1].Label);
            Assert.Equal(DownloadBarPhase.Queued,
                items[1].Phase);
            // byte-weighted: shell half of 8000 is not
            // half the apply
            bars.Report("shell", 4000, 8000);
            Assert.Equal(50, bars.Items[0].Percent);
            Assert.Equal(DownloadBarPhase.Downloading,
                bars.Items[0].Phase);
            bars.Complete("shell");
            bars.Report("module:la.pet", 1000, 2000);
            Assert.Equal(1, bars.Completed);
            // known bytes 9000/10000 at 2/3 share +
            // unknown queued at 1/3 share = 60%
            Assert.Equal(60, bars.OverallPercent);
            Assert.Equal("1/3 · 60%", bars.OverallLabel);
            // unknown size lands via report, then counts
            // as bytes
            bars.Report("module:la.logos", 500, 1000);
            Assert.Equal(50, bars.Items[2].Percent);
            bars.Complete("module:la.pet");
            bars.Complete("module:la.logos");
            Assert.Equal(3, bars.Completed);
            Assert.Equal(100, bars.OverallPercent);
            Assert.Equal("3/3 · 100%",
                bars.OverallLabel);
            // failure is a phase, not a disappearance;
            // unknown ids never invent items
            bars.Fail("module:la.pet");
            Assert.Equal(DownloadBarPhase.Failed,
                bars.Items[1].Phase);
            bars.Report("module:nope", 10, 10);
            Assert.Equal(3, bars.Total);
            // snapshot clones: mutating one never leaks
            bars.Items[0].Done = 0;
            Assert.Equal(8000, bars.Items[0].Done);
            bars.Clear();
            Assert.False(bars.Active);
            Assert.Equal(0, bars.Total);
        }

        [Fact]
        public void DownloadBarsVisibleWindowCapsAtThree()
        {
            // oz jan 1 2027: 20 modules updating made
            // the app-bar progress bars unreadable --
            // max 3 visible, swapping as older ones
            // complete, aggregate count for the rest
            var bars = new DownloadBarsState();
            var plan = new System.Collections.Generic
                .List<(string, string, long)>();
            for (var i = 0; i < 20; i++)
                plan.Add(("module:m" + i, "m" + i, 100L));
            bars.Begin(plan);
            Assert.Equal(3, bars.VisibleItems.Count);
            Assert.Equal("m0", bars.VisibleItems[0].Label);
            Assert.Equal("m2", bars.VisibleItems[2].Label);
            Assert.Equal(17, bars.HiddenCount);
            Assert.Equal("0/20 · 0%", bars.OverallLabel);
            // completion swaps out, next queued swaps in
            bars.Complete("module:m0");
            bars.Report("module:m1", 50, 100);
            var visible = bars.VisibleItems;
            Assert.Equal(3, visible.Count);
            Assert.Equal("m1", visible[0].Label);
            Assert.Equal("m3", visible[2].Label);
            Assert.Equal(17, bars.HiddenCount);
            Assert.Equal("1/20 · 8%", bars.OverallLabel);
            // failed holds its slot, never swaps away
            bars.Fail("module:m1");
            bars.Complete("module:m2");
            visible = bars.VisibleItems;
            Assert.Equal("m1", visible[0].Label);
            Assert.Equal(DownloadBarPhase.Failed,
                visible[0].Phase);
            // tail: fewer than 3 unfinished, recent
            // completions fill the window
            for (var i = 3; i < 20; i++)
                bars.Complete("module:m" + i);
            visible = bars.VisibleItems;
            Assert.Equal(3, visible.Count);
            Assert.Equal("m1", visible[0].Label);
            Assert.Equal("m19", visible[2].Label);
            Assert.Equal(17, bars.HiddenCount);
            // small plans are untouched by the cap
            bars.Begin(new[]
            {
                ("shell", "shell", 100L),
                ("module:la.pet", "la.pet", 100L),
            });
            Assert.Equal(2, bars.VisibleItems.Count);
            Assert.Equal(0, bars.HiddenCount);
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
