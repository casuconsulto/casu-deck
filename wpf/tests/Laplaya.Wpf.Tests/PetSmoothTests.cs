using System;
using System.Windows;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // general animation smoothness + footfall trail
    // desync (oz dec 28 2026: "sometimes la.pet in
    // general is not very smooth even when just
    // walking around. animation gets skippy" +
    // "glyph explosions underneath the feet get
    // desynced from location and tend to come from
    // random places not connected to the foot
    // steps"). causes pinned here: 33ms timer ceiling
    // + jitter, dt clamps/floors, frame-rate-dependent
    // spring/smoothing, footfall puffs spawned at the
    // current centre instead of where the paw landed,
    // gait phase advancing by smoothed speed instead
    // of ground distance, particle window following
    // live bounds per frame.
    public sealed class PetSmoothTests
    {
        [Fact]
        public void ClockActiveRunsEveryVsync()
        {
            var clock = new PetFrameClock();
            var runs = 0;
            for (var i = 0; i <= 60; i++)
                if (clock.Tick(i / 60.0, true,
                        out var dt, out var frames))
                {
                    runs++;
                    if (i > 0)
                    {
                        Assert.Equal(1.0 / 60, dt, 6);
                        Assert.Equal(1, frames, 6);
                    }
                }
            Assert.Equal(61, runs);
        }

        [Fact]
        public void ClockIdleRunsHalfRateEvenly()
        {
            var clock = new PetFrameClock();
            var runTimes = new System.Collections
                .Generic.List<double>();
            for (var i = 0; i <= 120; i++)
                if (clock.Tick(i / 60.0, false,
                        out _, out _))
                    runTimes.Add(i / 60.0);
            // ~30fps over 2s, evenly spaced
            Assert.InRange(runTimes.Count, 59, 63);
            for (var i = 2; i < runTimes.Count; i++)
                Assert.Equal(1.0 / 30,
                    runTimes[i] - runTimes[i - 1], 3);
        }

        [Fact]
        public void ClockHitchCapsAndResumeResets()
        {
            var clock = new PetFrameClock();
            clock.Tick(0, true, out _, out _);
            // 120ms hitch: dt capped, no teleport
            Assert.True(clock.Tick(0.12, true,
                out var dt, out var frames));
            Assert.Equal(PetFrameClock.MaxDtSec, dt);
            Assert.Equal(3, frames);
            // long gap (hidden/fullscreen): one
            // nominal frame, no catch-up lurch
            Assert.True(clock.Tick(5.0, true,
                out dt, out frames));
            Assert.Equal(1.0 / 60, dt, 6);
            Assert.Equal(1, frames);
            // high refresh: no dt floor speed pulse
            Assert.True(clock.Tick(5.0 + 1.0 / 240,
                true, out dt, out frames));
            Assert.Equal(0.25, frames, 3);
        }

        [Fact]
        public void SmoothAlphaIsRateIndependent()
        {
            // same wall-clock convergence at 30/60/120
            double Run(double dtFrames, int steps)
            {
                var v = 0.0;
                for (var i = 0; i < steps; i++)
                    v += (1 - v) * PetFrameClock
                        .SmoothAlpha(0.12, dtFrames);
                return v;
            }
            var at60 = Run(1, 60);
            Assert.Equal(at60, Run(2, 30), 9);
            Assert.Equal(at60, Run(0.5, 120), 9);
        }

        [Fact]
        public void LocomotionTrajectoryRateInvariant()
        {
            (double X, double Y) Run(
                double[] dtPattern)
            {
                // exactly 120 frames of travel however
                // the pattern slices them
                double x = 0, y = 0, vx = 0, vy = 0;
                var frames = 0.0;
                var i = 0;
                while (frames < 120)
                {
                    var dt = dtPattern[
                        i++ % dtPattern.Length];
                    (x, y, vx, vy) = PetLocomotion.Step(
                        x, y, vx, vy, 900, 300,
                        PetLocomotion.OrdinaryCapDipSec,
                        dt);
                    frames += dt;
                }
                return (x, y);
            }
            var at60 = Run(new[] { 1.0 });
            var at30 = Run(new[] { 2.0 });
            var hitchy = Run(
                new[] { 2.0, 2.0, 3.0, 1.0, 2.0 });
            Assert.Equal(at60.X, at30.X, 6);
            Assert.Equal(at60.Y, at30.Y, 6);
            Assert.True(Math.Abs(at60.X - hitchy.X)
                < 6, $"hitchy x {hitchy.X} vs {at60.X}");
        }

        [Fact]
        public void FootfallEventsCarryIntervalFraction()
        {
            // phase advancing 0.2: events sorted, each
            // fraction inside (0,1], leg set matches
            // the legacy Footfalls()
            var events = PetDirectional
                .FootfallEvents(0.1, 0.3);
            Assert.NotEmpty(events);
            var prev = 0.0;
            foreach (var (leg, fraction) in events)
            {
                Assert.InRange(fraction, 0.001, 1);
                Assert.True(fraction >= prev);
                prev = fraction;
                // fraction maps back to the leg's
                // footfall phase
                var phase = 0.1 + 0.2 * fraction;
                Assert.Equal(
                    PetDirectional.FootfallPhase(leg),
                    phase % 1, 6);
            }
            Assert.Equal(
                PetDirectional.Footfalls(0.1, 0.3).Count,
                events.Count);
        }

        [Fact]
        public void SpawnPointBackdatesToFootfall()
        {
            // walking east 60dip in one interval: a
            // footfall at fraction 0.25 spawns near
            // where the centre was then, not at the
            // current centre a frame ahead
            var (earlyX, _, _) = PetStepTrail.SpawnPoint(
                100, 200, 0, 160, 200, 0,
                leg: 0, fraction: 0.25,
                amplitude: 1, widthDip: 160);
            var (lateX, _, _) = PetStepTrail.SpawnPoint(
                100, 200, 0, 160, 200, 0,
                leg: 0, fraction: 1,
                amplitude: 1, widthDip: 160);
            Assert.Equal(45, lateX - earlyX, 6);
            // heading interpolates the short way:
            // prev just under +pi, cur just over -pi
            var (_, _, h) = PetStepTrail.SpawnPoint(
                0, 0, Math.PI - 0.1, 10, 0,
                -Math.PI + 0.1, 0, 0.5, 1, 160);
            Assert.True(Math.Abs(Math.Abs(h) - Math.PI)
                < 0.01, $"heading {h}");
        }

        [Fact]
        public void CatchUpCapDropsStaleFootfalls()
        {
            // normal frame: everything spawns
            Assert.True(PetStepTrail.Spawnable(
                0.1, 1.0 / 60));
            // 300ms hitch: only last 80ms worth
            Assert.False(PetStepTrail.Spawnable(
                0.5, 0.3));
            Assert.True(PetStepTrail.Spawnable(
                0.9, 0.3));
        }

        [Fact]
        public void GaitPhaseByDistanceIsExact()
        {
            // one stride of ground = one full cycle,
            // regardless of how frames slice it
            var size = 160.0;
            var stride = PetGait.StrideSizes * size;
            var whole = PetGait.AdvancePhaseByDistance(
                0.2, stride, size);
            var p = 0.2;
            for (var i = 0; i < 17; i++)
                p = PetGait.AdvancePhaseByDistance(
                    p, stride / 17, size);
            Assert.Equal(0.2, whole, 9);
            Assert.Equal(whole, p, 9);
            // no ground, no phase
            Assert.Equal(0.2, PetGait
                .AdvancePhaseByDistance(0.2, 0, size));
        }

        [Fact]
        public void ParticleBoundsHoldSteadyWhileWalking()
        {
            // trail bounds translating east a quantum
            // every few frames: held bounds move far
            // less often than live bounds, and never
            // grow unboundedly
            PetRect? held = null;
            var moves = 0;
            PetRect? prev = null;
            for (var f = 0; f < 120; f++)
            {
                var live = new PetRect(
                    96 * (f / 4), 384, 384, 192);
                held = PetParticleBounds.Hold(
                    held, live);
                if (prev != null &&
                    (held.Value.X != prev.Value.X ||
                     held.Value.W != prev.Value.W))
                    moves++;
                prev = held;
                Assert.True(held.Value.W <= 384 * 2,
                    $"held width {held.Value.W}");
            }
            Assert.True(moves < 30,
                $"bounds moved {moves}/120 frames");
            // converge: live shrinking inside held
            // bounds does not move them at all until
            // mostly empty
            var wide = new PetRect(0, 0, 960, 576);
            var inside = new PetRect(96, 96, 768, 384);
            var h = PetParticleBounds.Hold(wide, inside);
            Assert.Equal(wide.X, h.X);
            Assert.Equal(wide.W, h.W);
            var tiny = new PetRect(480, 288, 96, 96);
            h = PetParticleBounds.Hold(wide, tiny);
            Assert.Equal(tiny.X, h.X);
        }
        [Fact]
        public void BoundsCacheHitsWithinTtlAndCell()
        {
            // oz dec 29 freeze: WorkArea /
            // DesktopWorkBounds enumerated
            // Screen.AllScreens many times per
            // frame on the ui thread
            var cache = new PetBoundsCache();
            var t0 = new DateTime(2026, 12, 29,
                1, 50, 0, DateTimeKind.Utc);
            var bounds = new Rect(0, 0, 1920, 1040);
            Assert.False(cache.TryGet(t0, 1, 1,
                out _));
            cache.Store(t0, 1, 1, bounds);
            // same cell inside ttl: hit, exact
            Assert.True(cache.TryGet(
                t0.AddMilliseconds(999), 1, 1,
                out var hit));
            Assert.Equal(bounds, hit);
            // seam crossing (cell change): miss
            // even inside ttl
            Assert.False(cache.TryGet(
                t0.AddMilliseconds(100), 2, 1,
                out _));
            // ttl expiry: miss, display changes
            // land within a second
            Assert.False(cache.TryGet(
                t0.AddMilliseconds(
                    PetBoundsCache.TtlMs), 1, 1,
                out _));
            // cells bucket ordinary movement
            Assert.Equal(PetBoundsCache.Cell(100),
                PetBoundsCache.Cell(500));
            Assert.NotEqual(
                PetBoundsCache.Cell(500),
                PetBoundsCache.Cell(600));
            Assert.Equal(-1,
                PetBoundsCache.Cell(-1));
        }

    }
}
