using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // oz dec 29 2026 batch: orbit ring variety,
    // z/explode frame freezes, trail wrong place,
    // web paw definition.
    public class PetOrbitFormationTests
    {
        [Fact]
        public void EpochPickCoversVarietyAndOff()
        {
            var seen = new HashSet<string>();
            for (long e = 0; e < 400; e++)
                seen.Add(PetOrbitFormation
                    .ForEpoch(e));
            Assert.Contains("ring", seen);
            Assert.Contains("ellipse", seen);
            Assert.Contains("spiral", seen);
            Assert.Contains("halo", seen);
            Assert.Contains("scatter", seen);
            Assert.Contains("wake", seen);
            Assert.Contains("off", seen);
            // ring is the plurality, not the whole
            var rings = Enumerable.Range(0, 400)
                .Count(e => PetOrbitFormation
                    .ForEpoch(e) == "ring");
            Assert.InRange(rings, 60, 200);
        }

        [Fact]
        public void FormationsReadDifferently()
        {
            var ring = PetOrbitFormation.Position(
                "ring", 0, 8, 0, 0);
            Assert.Equal(0.52, ring.X, 6);
            Assert.True(ring.Alpha > 0);
            var off = PetOrbitFormation.Position(
                "off", 0, 8, 0, 0);
            Assert.Equal(0, off.Alpha, 6);
            var halo = PetOrbitFormation.Position(
                "halo", 0, 8, 0, 0);
            Assert.True(halo.Y < -0.2);
            // wake trails behind heading (east =
            // glyphs west of centre)
            var wake = PetOrbitFormation.Position(
                "wake", 3, 8, 0, 0);
            Assert.True(wake.X < -0.3);
            var wakeW = PetOrbitFormation.Position(
                "wake", 3, 8, 0, Math.PI);
            Assert.True(wakeW.X > 0.3);
            // spiral radii spread across slots
            var radii = Enumerable.Range(0, 8)
                .Select(i =>
                {
                    var p = PetOrbitFormation
                        .Position("spiral", i, 8,
                            0, 0);
                    return Math.Sqrt(p.X * p.X +
                        p.Y * p.Y);
                }).ToList();
            Assert.True(radii.Max() -
                radii.Min() > 0.25);
        }

        [Fact]
        public void ActsInteractWithFormation()
        {
            var zoom = PetOrbitFormation.ForActs(
                "ring", new[] { "cat-zoomies" }, 0);
            Assert.Equal("scatter",
                zoom.Formation);
            Assert.True(zoom.Radius > 1.2);
            var loaf = PetOrbitFormation.ForActs(
                "ring", new[] { "cat-loaf" }, 0);
            Assert.Equal("halo", loaf.Formation);
            Assert.True(loaf.Radius < 0.9);
            var bat = PetOrbitFormation.ForActs(
                "ring", new[] { "cat-bat" }, 0);
            Assert.Equal("ellipse",
                bat.Formation);
            var poke = PetOrbitFormation.ForActs(
                "ring", Array.Empty<string>(), 30);
            Assert.Equal("ring", poke.Formation);
            Assert.True(poke.Radius > 1.4);
        }

        [Fact]
        public void SizeQuantizeStopsPerFrameResize()
        {
            // z ease: consecutive frame sizes land
            // on the same quantum most frames, so
            // ApplySize skips the layered resize
            var sizes = Enumerable.Range(0, 60)
                .Select(i => PetWindowGeometry
                    .QuantizeSize(150 + i * 0.11))
                .ToList();
            var changes = sizes.Zip(sizes.Skip(1),
                (a, b) => a != b).Count(x => x);
            Assert.True(changes <= 4,
                "changes=" + changes);
            Assert.Equal(152,
                PetWindowGeometry.QuantizeSize(
                    150.4), 6);
            Assert.True(PetDepth.LocksZ(
                "cat-sleep-curl"));
            Assert.True(PetDepth.LocksZ("nap"));
            Assert.True(PetDepth.LocksZ(
                "keyboard"));
            Assert.True(PetDepth.LocksZ(
                "viz-bars"));
            Assert.False(PetDepth.LocksZ(
                "cat-zoomies"));
            Assert.False(PetDepth.LocksZ(
                "cat-knock"));
        }

        [Fact]
        public void ExplodeBoundsMonotonicDuringAct()
        {
            PetRect? bounds = null;
            var rng = new Random(7);
            for (var i = 0; i < 50; i++)
            {
                var live = new PetRect(
                    rng.Next(-200, 200),
                    rng.Next(-200, 200),
                    rng.Next(50, 600),
                    rng.Next(50, 600));
                var next = PetParticleBounds
                    .GrowOnly(bounds, live);
                if (bounds != null)
                {
                    Assert.True(next.X <=
                        bounds.Value.X);
                    Assert.True(next.Y <=
                        bounds.Value.Y);
                    Assert.True(next.Right >=
                        bounds.Value.Right);
                    Assert.True(next.Bottom >=
                        bounds.Value.Bottom);
                }
                bounds = next;
            }
        }

        [Fact]
        public void SittingPawProtrudesBelowHaunch()
        {
            // web paw read (oz dec 29): paw mass
            // below the haunch bottom (0.44)
            var pose = new PetForms.CatPose();
            var atPaw = PetForms.CatDensity(
                0.17, 0.50, pose);
            var beside = PetForms.CatDensity(
                0.34, 0.50, pose);
            Assert.True(atPaw > 0.35,
                "paw density " + atPaw);
            Assert.True(atPaw > beside + 0.2);
        }
    }
}
