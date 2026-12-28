using System.Collections.Generic;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // pet particle-window churn guards (dec 21 2026
    // dnd/tray/clock bursts), moved with the pet
    // domain at core-extraction step 2. root
    // candidate was a monitor-covering topmost
    // particle window while trail/sparkles lived;
    // these pin the steady-state cost at zero.
    public sealed class PetChurnGuardTests
    {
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
