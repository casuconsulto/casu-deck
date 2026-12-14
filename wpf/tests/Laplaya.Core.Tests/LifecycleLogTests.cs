using System;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 14 2026 restart-frequency audit + visible logs
    public class LifecycleLogTests
    {
        [Fact]
        public void BackoffLadderCapsAndForceBypasses()
        {
            Assert.Equal(TimeSpan.FromSeconds(15), RespawnBackoff.DelayFor(1));
            Assert.Equal(TimeSpan.FromSeconds(30), RespawnBackoff.DelayFor(2));
            Assert.Equal(TimeSpan.FromSeconds(60), RespawnBackoff.DelayFor(3));
            Assert.Equal(TimeSpan.FromSeconds(300), RespawnBackoff.DelayFor(20));
            var b = new RespawnBackoff();
            var now = DateTime.UtcNow;
            Assert.True(b.CanSpawn(now, force: false));
            b.RecordFailure(now);
            Assert.False(b.CanSpawn(now.AddSeconds(5), force: false));
            Assert.True(b.CanSpawn(now.AddSeconds(5), force: true));
            Assert.True(b.CanSpawn(now.AddSeconds(16), force: false));
            b.RecordStable();
            Assert.Equal(0, b.ConsecutiveFailures);
            Assert.True(b.CanSpawn(now, force: false));
        }

        [Fact]
        public void ShortLivedExitIsCrashLoopLongOrExpectedIsNot()
        {
            var b = new RespawnBackoff();
            var t0 = DateTime.UtcNow;
            Assert.True(b.RecordExit(t0, t0.AddSeconds(3), expected: false));
            Assert.Equal(1, b.ConsecutiveFailures);
            Assert.False(b.RecordExit(t0, t0.AddSeconds(3600),
                expected: false));
            Assert.Equal(0, b.ConsecutiveFailures);
            b.RecordFailure(t0);
            Assert.False(b.RecordExit(t0, t0.AddSeconds(3), expected: true));
            Assert.Equal(0, b.ConsecutiveFailures);
        }

        [Fact]
        public void ParsesDaemonAndWpfStampsAndBootMarkers()
        {
            var d = LogLines.Parse("daemon",
                "[2026-12-14T18:01:56.000Z] boot: daemon boot_id=1-2 pid=3 reason=wpf-restart spawned_by=wpf");
            Assert.Equal("boot", d.Level);
            Assert.True(d.IsBootMarker);
            Assert.NotNull(d.At);
            var w = LogLines.Parse("wpf",
                "[2026-12-14 12:01:56] spawned daemon pid 3 reason=wpf-restart");
            Assert.Equal("boot", w.Level);
            var e = LogLines.Parse("daemon",
                "[2026-12-14T18:02:00.000Z] heartbeat failed: timeout");
            Assert.Equal("error", e.Level);
            var ev = LogLines.ParseBootEvent(
                "{\"event\":\"exit\",\"at\":\"2026-12-14T18:03:00.000Z\",\"boot_id\":\"1-2\",\"exit_reason\":\"panic:poll\",\"uptime_secs\":64}");
            Assert.Equal("boot", ev.Level);
            Assert.Contains("panic:poll", ev.Text);
            Assert.Contains("uptime=64s", ev.Text);
        }

        [Fact]
        public void ParsesLegacyPs1Stamp()
        {
            // oz dec 14 log paste: retired ps1 daemon lines
            // showed --:--:-- (2997 of them)
            var l = LogLines.Parse("daemon",
                "2026-12-14 11:09:09 command poll 401: token expired?");
            Assert.NotNull(l.At);
            Assert.Equal("command poll 401: token expired?", l.Text);
            Assert.Equal("error", l.Level);
            Assert.StartsWith("11:09:09", l.Display);
        }

        [Fact]
        public void FilterLevelsAndSearch()
        {
            var boot = LogLines.Parse("daemon",
                "[2026-12-14T18:01:56.000Z] boot: daemon boot_id=1-2");
            var info = LogLines.Parse("daemon",
                "[2026-12-14T18:01:57.000Z] playing: x -- y");
            Assert.True(LogLines.Matches(boot, "boot", null));
            Assert.False(LogLines.Matches(info, "boot", null));
            Assert.True(LogLines.Matches(boot, "error", null));
            Assert.True(LogLines.Matches(info, "all", "PLAYING"));
            Assert.False(LogLines.Matches(info, "all", "panic"));
        }

        [Fact]
        public void LogsHotkeyRegistered()
        {
            var def = System.Linq.Enumerable.Single(Keybinds.Defaults,
                d => d.Action == "logs");
            Assert.Equal("ctrl+alt+win+g", def.Display);
        }
    }
}
