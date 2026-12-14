using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 14 2026 one-click self-update
    public class UpdateTests
    {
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
            Assert.Contains("build 123", info.Describe());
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
        public void UpdaterNeverTouchesIniLogsBackups()
        {
            Assert.False(UpdateMath.ShouldCopy("laplaya-remote.ini"));
            Assert.False(UpdateMath.ShouldCopy("laplaya-wpf.log"));
            Assert.False(UpdateMath.ShouldCopy("laplaya.exe.bak"));
            Assert.False(UpdateMath.ShouldCopy("version.json"));
            Assert.True(UpdateMath.ShouldCopy("laplaya-wpf.exe"));
            Assert.True(UpdateMath.ShouldCopy("laplaya.exe"));
            Assert.True(UpdateMath.ShouldCopy(
                "laplaya-remote.ini.example"));
            Assert.True(UpdateMath.ShouldCopy("docs/daemon.md"));
        }
    }
}
