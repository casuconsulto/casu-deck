using System;
using System.Collections.Generic;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.pet slice 5 (oz dec 28): z modality --
    // scale/speed/horizon/density couplings, limits,
    // contact depth-plane whiff, toy z physics +
    // impulse, anchor z retention, act targets.
    public class PetDepthTests
    {
        [Fact]
        public void ScaleCouplings()
        {
            Assert.Equal(1, PetDepth.Scale(0), 6);
            Assert.True(PetDepth.Scale(1) >
                PetDepth.Scale(0.5));
            Assert.True(PetDepth.Scale(-1) <
                PetDepth.Scale(-0.5));
            // limits: readability floor, ceiling
            Assert.True(PetDepth.Scale(-1) >=
                PetDepth.MinScale);
            Assert.True(PetDepth.Scale(1) <=
                PetDepth.MaxScale);
            Assert.Equal(PetDepth.Scale(1),
                PetDepth.Scale(5), 6);
            // speed coupling = scale (same world
            // speed, screen speed by depth)
            Assert.Equal(PetDepth.Scale(0.7),
                PetDepth.SpeedFactor(0.7), 6);
            // intensity 0 = flat
            Assert.Equal(1, PetDepth.Scale(1, 0), 6);
        }

        [Fact]
        public void HorizonAndDensity()
        {
            // far rises, near sinks, neutral level
            Assert.True(PetDepth.HorizonOffset(
                -1, 900) < 0);
            Assert.True(PetDepth.HorizonOffset(
                1, 900) > 0);
            Assert.Equal(0, PetDepth.HorizonOffset(
                0, 900), 6);
            // near sparser glyphs, far finer
            Assert.True(PetDepth.GlyphCols(1) <
                PetDepth.GlyphCols(0));
            Assert.True(PetDepth.GlyphCols(-1) >
                PetDepth.GlyphCols(0));
            Assert.Equal(28, PetDepth.GlyphCols(0));
        }

        [Fact]
        public void StepEasesAndClamps()
        {
            var z = 0.0;
            for (var i = 0; i < 60; i++)
                z = PetDepth.Step(z, 1, 1.0 / 60);
            Assert.True(z > 0.4 && z < 0.7);
            for (var i = 0; i < 600; i++)
                z = PetDepth.Step(z, 1, 1.0 / 60);
            Assert.Equal(1, z, 6);
            Assert.Equal(-1, PetDepth.ClampZ(-9));
        }

        [Fact]
        public void ContactPlaneWhiff()
        {
            Assert.Equal(1, PetDepth.PlaneQuality(
                0.3, 0.3), 6);
            // paw nearer than toy: whiff past
            Assert.Equal(0, PetDepth.PlaneQuality(
                0.9, -0.5));
            Assert.Equal(0, PetDepth.PlaneQuality(
                -0.9, 0.5));
            var mid = PetDepth.PlaneQuality(0, 0.2);
            Assert.True(mid > 0 && mid < 1);
        }

        [Fact]
        public void BatImpulseZ()
        {
            // depth -80 = away/shrinking, +40 toward
            Assert.True(PetDepth.ImpulseVz(
                90, -80, 1) < 0);
            Assert.True(PetDepth.ImpulseVz(
                90, 40, 1) > 0);
            // glancing contact = partial impulse
            Assert.True(Math.Abs(PetDepth.ImpulseVz(
                    90, -80, 0.1)) <
                Math.Abs(PetDepth.ImpulseVz(
                    90, -80, 1)));
        }

        [Fact]
        public void ToyZPhysicsSettles()
        {
            var toy = new PetToy
            {
                Visible = true, X = 400, Y = 300,
                Z = 0, Vz = -1.4,
            };
            var bounds = new PetRect(0, 0, 1200, 800);
            for (var i = 0; i < 600; i++)
                toy.Step(1.0 / 60, bounds);
            Assert.True(toy.Z >= -1 && toy.Z < -0.5);
            Assert.Equal(0, toy.Vz);
        }

        [Fact]
        public void AnchorKeepsSurfaceZ()
        {
            var shelf = new PetPlatform
            {
                Id = 7, Left = 100, Right = 300,
                Top = 200, Bottom = 214,
                Kind = PetPlatformKind.Shelf,
                Z = -0.7,
            };
            var toy = new PetToy
            {
                Visible = true, X = 200, Y = 172,
                Z = 0.5,
            };
            var anchor = new PetToyAnchor();
            anchor.Set(shelf);
            Assert.True(anchor.Ride(toy,
                new List<PetPlatform> { shelf }));
            Assert.Equal(-0.7, toy.Z, 6);
            // surface moves: delta ride + z kept
            shelf.Left += 40; shelf.Right += 40;
            shelf.Top += 10; shelf.Bottom += 10;
            Assert.True(anchor.Ride(toy,
                new List<PetPlatform> { shelf }));
            Assert.Equal(240, toy.X, 6);
            Assert.Equal(-0.7, toy.Z, 6);
        }

        [Fact]
        public void ActTargets()
        {
            Assert.Equal(1.0,
                PetDepth.ActTarget("cat-loaf", null));
            Assert.True(PetDepth.ActTarget(
                "cat-zoomies", null) > 0.5);
            Assert.True(PetDepth.ActTarget(
                "shrink-peek", null) < -0.5);
            Assert.Null(PetDepth.ActTarget(
                "cat-knead", null));
            // declared depth param overrides kind
            Assert.Equal(-0.8, PetDepth.ActTarget(
                "cat-loaf", -80));
        }

        [Fact]
        public void RoomShelvesHaveDepths()
        {
            var layout = PetRoomLayout.Build(880, 620);
            var platforms = layout.PlatformsAt(0, 0);
            var zs = new HashSet<double>();
            foreach (var p in platforms) zs.Add(p.Z);
            // shelves/perch at distinct depths,
            // floor neutral
            Assert.True(zs.Count >= 4);
        }
    }
}
