using System.Collections.Generic;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // dec 21 2026 dnd/tray/clock bursts: churn
    // guards for topmost reassert + appbar SETPOS.
    // the pet particle-window guards moved with the
    // pet domain (core-extraction step 2):
    // Laplaya.Wpf.Tests PetChurnGuardTests.
    public sealed class ChurnGuardTests
    {
        // ---- topmost reassert ----

        [Fact]
        public void SteadyStateSpendsNoReassert()
        {
            // pinned+visible, bit set, same
            // foreground, recent reassert: the
            // music-playing steady state
            var (action, reason) = WindowTopmost
                .DecideReassert(true, true, false,
                    false, topmostBitSet: true,
                    foregroundChanged: false,
                    secsSinceLastReassert: 1);
            Assert.Equal(WindowTopmostAction.None,
                action);
            Assert.Equal(WindowReassertReason.None,
                reason);
        }

        [Fact]
        public void BitLostReassertsImmediately()
        {
            var (action, reason) = WindowTopmost
                .DecideReassert(true, true, false,
                    false, topmostBitSet: false,
                    foregroundChanged: false,
                    secsSinceLastReassert: 1);
            Assert.Equal(
                WindowTopmostAction.Reassert, action);
            Assert.Equal(
                WindowReassertReason.BitLost, reason);
        }

        [Fact]
        public void ForegroundChangeReasserts()
        {
            var (_, reason) = WindowTopmost
                .DecideReassert(true, true, false,
                    false, topmostBitSet: true,
                    foregroundChanged: true,
                    secsSinceLastReassert: 1);
            Assert.Equal(WindowReassertReason
                .ForegroundChanged, reason);
        }

        [Fact]
        public void HeartbeatIsSlowBackstopOnly()
        {
            var (early, _) = WindowTopmost
                .DecideReassert(true, true, false,
                    false, true, false,
                    WindowTopmost.HeartbeatSecs - 1);
            Assert.Equal(WindowTopmostAction.None,
                early);
            var (due, reason) = WindowTopmost
                .DecideReassert(true, true, false,
                    false, true, false,
                    WindowTopmost.HeartbeatSecs);
            Assert.Equal(
                WindowTopmostAction.Reassert, due);
            Assert.Equal(
                WindowReassertReason.Heartbeat,
                reason);
            Assert.True(
                WindowTopmost.HeartbeatSecs >= 30,
                "never per-second again");
        }

        [Theory]
        [InlineData(false, true, false, false)]
        [InlineData(true, false, false, false)]
        [InlineData(true, true, true, false)]
        [InlineData(true, true, false, true)]
        public void GateStillWinsOverImmediate(
            bool pinned, bool visible,
            bool ceremony, bool fullscreen)
        {
            var (action, _) = WindowTopmost
                .DecideReassert(pinned, visible,
                    ceremony, fullscreen,
                    topmostBitSet: false,
                    foregroundChanged: true,
                    secsSinceLastReassert: 9999,
                    immediate: true);
            Assert.Equal(WindowTopmostAction.None,
                action);
        }

        [Fact]
        public void ImmediateRegisterPinRaises()
        {
            var (action, reason) = WindowTopmost
                .DecideReassert(true, true, false,
                    false, topmostBitSet: true,
                    foregroundChanged: false,
                    secsSinceLastReassert: 0,
                    immediate: true);
            Assert.Equal(
                WindowTopmostAction.Reassert, action);
            Assert.Equal(
                WindowReassertReason.Immediate,
                reason);
        }

        // ---- appbar SETPOS ----

        [Fact]
        public void AppbarEchoDoesNotCommit()
        {
            var approved = new RectD(1856, 0, 64,
                1080);
            Assert.False(AppbarPlacement
                .ShouldSetPos(true, approved,
                    approved));
            // 1px dpi jitter still echo
            Assert.False(AppbarPlacement
                .ShouldSetPos(true, approved,
                    new RectD(1857, 0, 63, 1080)));
        }

        [Fact]
        public void AppbarRealChangeCommits()
        {
            var approved = new RectD(1856, 0, 64,
                1080);
            // taskbar moved: queried rect shifts
            Assert.True(AppbarPlacement
                .ShouldSetPos(true, approved,
                    new RectD(1856, 40, 64, 1040)));
            // fresh registration always commits
            Assert.True(AppbarPlacement
                .ShouldSetPos(false, null,
                    approved));
            Assert.True(AppbarPlacement
                .ShouldSetPos(true, null, approved));
        }

    }
}
