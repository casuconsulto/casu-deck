using System;
using System.Collections.Generic;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // explode rebuild shake + lag (oz dec 28 2026:
    // "get all shaky when rebuilding itself... starts
    // lagging as it rebuilds"). root cause was
    // particle-window geometry: live bounds shrink a
    // 48dip quantum ~every frame during converge, so
    // the layered window resized/origin-shifted per
    // frame. spring is near-critically damped and
    // substepped; these pin trajectory stability
    // across frame rates and the grow-only bounds
    // that keep converge resize-free.
    public sealed class PetExplodeSmoothTests
    {
        private static List<PetFrameGlyph> Glyphs()
        {
            var list = new List<PetFrameGlyph>();
            for (var i = 0; i < 60; i++)
                list.Add(new PetFrameGlyph
                {
                    Ch = "#",
                    Dx = (i % 10 - 5) * 9,
                    Dy = (i / 10 - 3) * 11,
                    FontPx = 9,
                });
            return list;
        }

        private static List<ExplodeParticle> Run(
            double[] frameDts)
        {
            var view = new PetRect(0, 0, 1920, 1080);
            var rng = new Random(42);
            var parts = PetExplode.Plan(400, 500,
                1400, 450, view, Glyphs(),
                rng.NextDouble);
            var t = 0.0;
            var i = 0;
            while (t < 3.4)
            {
                var dt = frameDts[i++ % frameDts.Length];
                PetExplode.StepFrame(parts, t, dt, view);
                t += dt;
            }
            return parts;
        }

        [Fact]
        public void TrajectoryStableAcrossFrameRates()
        {
            var at30 = Run(new[] { 1.0 / 30 });
            var at60 = Run(new[] { 1.0 / 60 });
            var hitchy = Run(new[]
                { 0.033, 0.033, 0.09, 0.016, 0.05 });
            for (var i = 0; i < at30.Count; i++)
            {
                foreach (var run in new[] { at30, at60,
                    hitchy })
                {
                    Assert.True(run[i].Landed);
                    // landed pinned exactly, every rate
                    Assert.Equal(run[i].SlotX, run[i].X);
                    Assert.Equal(run[i].SlotY, run[i].Y);
                    Assert.Equal(0, run[i].Rot);
                    Assert.Equal(1, run[i].Alpha);
                }
            }
        }

        [Fact]
        public void ConvergeDoesNotOscillatePastSlot()
        {
            // one glyph converging from far out: sign
            // of (slot - x) flips at most once and
            // overshoot stays sub-dip -- shake is not
            // spring oscillation
            var view = new PetRect(0, 0, 1920, 1080);
            var p = new ExplodeParticle
            {
                X = 200, Y = 500, Vx = 0, Vy = 0,
                SlotX = 1000, SlotY = 500,
                ConvergeAt = 0,
            };
            var parts = new List<ExplodeParticle> { p };
            var t = 0.0;
            var overshoot = 0.0;
            while (!p.Landed && t < 3)
            {
                PetExplode.StepFrame(parts, t,
                    1.0 / 60, view);
                t += 1.0 / 60;
                overshoot = Math.Max(overshoot,
                    p.X - p.SlotX);
            }
            Assert.True(p.Landed);
            Assert.True(overshoot < 1,
                $"overshoot {overshoot}dip");
            Assert.Equal(p.SlotX, p.X);
        }

        [Fact]
        public void GrowOnlyNeverShrinksOrShiftsOrigin()
        {
            var wide = new PetRect(96, 96, 1440, 768);
            var narrow = new PetRect(1200, 384, 288,
                192);
            var held = PetParticleBounds.GrowOnly(
                wide, narrow);
            Assert.Equal(wide.X, held.X);
            Assert.Equal(wide.Y, held.Y);
            Assert.Equal(wide.W, held.W);
            Assert.Equal(wide.H, held.H);
            // growth still passes through
            var grown = PetParticleBounds.GrowOnly(
                narrow, wide);
            Assert.Equal(wide.X, grown.X);
            Assert.Equal(wide.Right, grown.Right);
            // first frame seeds from live bounds
            var seed = PetParticleBounds.GrowOnly(
                null, narrow);
            Assert.Equal(narrow.X, seed.X);
            Assert.Equal(narrow.W, seed.W);
        }

        [Fact]
        public void ConvergeBoundsHeldSteadyFrameToFrame()
        {
            // simulate converge: glyph cloud radius
            // shrinking toward destination; live
            // bounds move most frames, grow-only
            // bounds never move once scatter peaked
            PetRect? held = null;
            var moves = 0;
            PetRect? prevHeld = null;
            for (var f = 0; f < 90; f++)
            {
                var r = 700 * Math.Exp(-f / 22.0);
                var pts = new[]
                {
                    (1000 - r, 500.0, 9.0),
                    (1000 + r, 500.0, 9.0),
                    (1000.0, 500 - r * 0.6, 9.0),
                    (1000.0, 500 + r * 0.6, 9.0),
                };
                var live = PetParticleBounds
                    .Compute(pts)!.Value;
                held = PetParticleBounds.GrowOnly(
                    held, live);
                if (prevHeld != null &&
                    (held.Value.X != prevHeld.Value.X ||
                     held.Value.Y != prevHeld.Value.Y ||
                     held.Value.W != prevHeld.Value.W ||
                     held.Value.H != prevHeld.Value.H))
                    moves++;
                prevHeld = held;
            }
            Assert.Equal(0, moves);
        }
    }
}
