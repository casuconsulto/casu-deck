using Laplaya.Core;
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
    }
}
