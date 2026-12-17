using System.Collections.Generic;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // update staging sweep (oz dec 16 23:43 cst screenshot:
    // casu-deck-update-120..143 all kept in %TEMP%) + shell
    // watchdog heartbeat shape (23:40 cst shell death).
    public class UpdateStagingTests
    {
        [Fact]
        public void ParseBuildOnlyOurs()
        {
            Assert.Equal(143,
                UpdateStaging.ParseBuild("casu-deck-update-143"));
            Assert.Equal(120,
                UpdateStaging.ParseBuild("CASU-DECK-UPDATE-120"));
            Assert.Equal(-1,
                UpdateStaging.ParseBuild("casu-deck-update-"));
            Assert.Equal(-1,
                UpdateStaging.ParseBuild("casu-deck-update-14x"));
            Assert.Equal(-1,
                UpdateStaging.ParseBuild("someone-elses-temp"));
        }

        [Fact]
        public void SweepKeepNoneRemovesAllOurs()
        {
            var dirs = new List<string>
            {
                "casu-deck-update-120", "casu-deck-update-143",
                "casu-deck-update-142", "unrelated-dir",
            };
            Assert.Equal(
                new[]
                {
                    "casu-deck-update-120",
                    "casu-deck-update-142",
                    "casu-deck-update-143",
                },
                UpdateStaging.SelectSweep(dirs, keep: 0));
        }

        [Fact]
        public void SweepKeepOneRetainsNewestAndProtect()
        {
            var dirs = new List<string>
            {
                "casu-deck-update-120", "casu-deck-update-143",
                "casu-deck-update-142",
            };
            Assert.Equal(
                new[] { "casu-deck-update-120" },
                UpdateStaging.SelectSweep(dirs, keep: 1,
                    protectBuild: 142));
        }

        [Fact]
        public void CrashDumpNamesOnlyOurs()
        {
            Assert.True(UpdateStaging.IsOurCrashDump(
                "casu-deck-crash-11996-20261216-233851.dmp"));
            Assert.True(UpdateStaging.IsOurCrashDump(
                "casu-deck.exe.11996.dmp"));
            Assert.False(UpdateStaging.IsOurCrashDump(
                "other.exe.123.dmp"));
            Assert.False(UpdateStaging.IsOurCrashDump(
                "casu-deck-crash.log"));
        }

        [Fact]
        public void ShellStateCarriesWatchdogFields()
        {
            var state = new ShellState
            {
                Build = 143,
                State = "exiting",
                ExePath = @"C:\Users\oz\laplaya\casu-deck.exe",
            };
            var json = state.ToJson();
            Assert.Contains("\"state\":\"exiting\"", json);
            Assert.Contains("\"exe_path\":", json);
            var parsed = ShellState.Parse(json);
            Assert.NotNull(parsed);
            Assert.Equal("exiting", parsed!.State);
            Assert.Equal(state.ExePath, parsed.ExePath);
            // legacy heartbeat without state reads running
            var legacy = ShellState.Parse("{\"build\":120}");
            Assert.NotNull(legacy);
            Assert.Equal("running", legacy!.State);
        }
    }
}
