using System.Collections.Generic;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Core.Tests
{
    // dec 21 2026 dnd/tray/clock bursts: churn
    // guards for topmost reassert, appbar
    // SETPOS, and the pet particle window.
    // root candidate: monitor-covering topmost
    // particle window while trail/sparkles
    // lived (playing = toggle, chase = steady
    // on, stop = off). guards below pin the
    // steady-state cost at zero regardless.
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

        // ---- particle bounds ----

        [Fact]
        public void EmptyParticlesHide()
        {
            Assert.Null(PetParticleBounds.Compute(
                new List<(double, double, double)>()));
        }

        [Fact]
        public void ChaseTrailBoundsNeverCoverMonitor()
        {
            // footfall puffs trailing a chase
            // across a 1920x1080 monitor: bounds
            // hug the puff cloud, never the screen
            var monitor = new PetRect(0, 0, 1920,
                1080);
            var pts =
                new List<(double, double, double)>();
            for (var i = 0; i < 40; i++)
                pts.Add((900 + i * 6, 540 +
                    (i % 5) * 4, 14));
            var bounds = PetParticleBounds
                .Compute(pts);
            Assert.NotNull(bounds);
            Assert.False(PetParticleBounds
                .CoversMonitor(bounds!.Value,
                    monitor));
            Assert.True(bounds.Value.W < 600);
            Assert.True(bounds.Value.H < 300);
        }

        [Fact]
        public void BoundsContainEveryGlyph()
        {
            var pts =
                new List<(double, double, double)>
                {
                    (-500, -300, 20), (100, 50, 10),
                    (300, 400, 24),
                };
            var b = PetParticleBounds.Compute(pts)!
                .Value;
            foreach (var (x, y, _) in pts)
                Assert.True(b.Contains(x, y),
                    "glyph inside window bounds");
        }

        [Fact]
        public void BoundsQuantizedStable()
        {
            // small motion inside a quantum does
            // not resize the window frame to frame
            var a = PetParticleBounds.Compute(
                new[] { (500.0, 500.0, 12.0) })!.Value;
            var b = PetParticleBounds.Compute(
                new[] { (505.0, 503.0, 12.0) })!.Value;
            Assert.Equal(a.X, b.X);
            Assert.Equal(a.Y, b.Y);
            Assert.Equal(a.W, b.W);
            Assert.Equal(a.H, b.H);
        }

        // ---- glyph churn continues (glitch
        // freeze report: no chase gate exists in
        // the time/hash path; pin variation) ----

        [Fact]
        public void GlyphRotationVariesWithTime()
        {
            var seen = new HashSet<int>();
            for (var t = 0; t < 960; t += 12)
                seen.Add(PetPalettes.RotatedLevel(
                    " .:-=+*#%@", 4, 3, 5, t, 50));
            Assert.True(seen.Count > 1,
                "rotation churns over time");
        }

        [Fact]
        public void HashCullSeedVariesWithTime()
        {
            var seen = new HashSet<double>();
            for (var t = 0; t < 70; t += 7)
                seen.Add(PetMath.Hash(3, 5,
                    (int)(t / 7)));
            Assert.True(seen.Count > 1);
        }
    }
}
