using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Core.Tests
{
    // forms + movement components + cat readability
    // (oz dec 19 16:35 cst)
    public class PetFormsTests
    {
        [Fact]
        public void BarrelRollAndSpinAreDifferentMotions()
        {
            var spin = PetBehaviors.ById("spin")!;
            var barrel =
                PetBehaviors.ById("barrel-roll")!;
            Assert.NotEqual(spin.Kind, barrel.Kind);
            Assert.Equal(PetMovement.Stay,
                spin.Movement);
            Assert.Equal(PetMovement.ArcRelative,
                barrel.Movement);
            long now = 100000;
            PetActTransform At(PetBehavior b, double p)
            {
                var inst = new PetActInstance
                {
                    Behavior = b,
                    StartMs = now -
                        (long)(p * b.DurMs),
                    DurMs = b.DurMs,
                };
                return PetActCompose.Compose(
                    new[] { inst }, now, 150, 0, 0);
            }
            var spinMid = At(spin, 0.5);
            var barrelMid = At(barrel, 0.5);
            // both rotate; only barrel travels
            Assert.Equal(180, spinMid.RotateDeg, 1);
            Assert.Equal(180, barrelMid.RotateDeg, 1);
            Assert.Equal(0, spinMid.OffsetX, 1);
            Assert.True(barrelMid.OffsetX > 40);
            Assert.True(barrelMid.OffsetY < -10);
            // barrel lands back at the anchor
            var barrelEnd = At(barrel, 1.0);
            Assert.Equal(0, barrelEnd.OffsetX, 1);
        }

        [Fact]
        public void CatActsDeclareCatFormAndMovement()
        {
            var cat = PetBehaviors.All.Where(b =>
                b.Id.StartsWith("cat-")).ToList();
            Assert.Equal(11, cat.Count);
            Assert.All(cat, b => Assert.Equal(
                PetForms.Cat, b.Form));
            Assert.Equal(PetMovement.ArcCursor,
                PetBehaviors.ById("cat-rub-cursor")!
                    .Movement);
            Assert.Equal(PetMovement.PounceCursor,
                PetBehaviors.ById("cat-poke-cursor")!
                    .Movement);
            Assert.Equal(
                PetMovement.ApproachRetreatCursor,
                PetBehaviors.ById("cat-curious")!
                    .Movement);
            Assert.Equal(PetMovement.Dart,
                PetBehaviors.ById("cat-zoomies")!
                    .Movement);
            Assert.Equal(PetMovement.ApproachToy,
                PetBehaviors.ById("cat-knock-toy")!
                    .Movement);
            // universal acts stay universal; viz is
            // the transform form
            Assert.Equal(PetForms.Any,
                PetBehaviors.ById("spin")!.Form);
            Assert.All(PetBehaviors.All.Where(b =>
                    b.Id.StartsWith("viz-")),
                b => Assert.Equal(PetForms.Viz,
                    b.Form));
        }

        [Fact]
        public void FormAffinityWeightsSampling()
        {
            Assert.True(PetForms.AffinityFactor(
                PetForms.Cat, PetForms.Cat) > 1);
            Assert.True(PetForms.AffinityFactor(
                PetForms.Cat, PetForms.Cloud) < 1);
            Assert.Equal(1, PetForms.AffinityFactor(
                PetForms.Any, PetForms.Cat));
            // deterministic sample: same rng stream,
            // cat form picks cat acts more often
            int CatPicks(string form)
            {
                var rng = new Random(7);
                var picks = 0;
                for (var i = 0; i < 400; i++)
                {
                    var act = PetBehaviors.Sample(
                        new PetSampleContext
                        {
                            Trigger = "idle",
                            Clicks = 99,
                            Page = "hub",
                            IgnoreMinClicks = true,
                            Form = form,
                            NowMs = i * 1000000L,
                        }, rng.NextDouble);
                    if (act?.Form == PetForms.Cat)
                        picks++;
                }
                return picks;
            }
            Assert.True(CatPicks(PetForms.Cat) >
                CatPicks(PetForms.Cloud));
        }

        private static double Mass(
            PetForms.CatPose pose, Func<double,
                double, bool> region)
        {
            var sum = 0.0;
            for (var row = 0; row < 28; row++)
                for (var col = 0; col < 28; col++)
                {
                    var nx = (col + 0.5) / 28 - 0.5;
                    var ny = (row + 0.5) / 28 - 0.5;
                    if (region(nx, ny))
                        sum += PetForms.CatDensity(
                            nx, ny, pose);
                }
            return sum;
        }

        [Fact]
        public void CatSilhouetteHasEarsTailPaws()
        {
            var pose = new PetForms.CatPose();
            // ears: density above the head line at
            // ear x positions, void between/above
            Assert.True(PetForms.CatDensity(
                -0.125, -0.33, pose) > 0.4);
            Assert.True(PetForms.CatDensity(
                0.125, -0.33, pose) > 0.4);
            Assert.True(PetForms.CatDensity(
                0, -0.40, pose) < 0.2);
            // tail rises off the right hip
            Assert.True(Mass(pose, (x, y) =>
                x > 0.36 && y < 0.1) > 1);
            // paws at the bottom front
            Assert.True(PetForms.CatDensity(
                -0.15, 0.33, pose) > 0.5);
            Assert.True(PetForms.CatDensity(
                0.15, 0.33, pose) > 0.5);
            // body mass low, head mass high
            Assert.True(Mass(pose, (x, y) => y > 0) >
                Mass(pose, (x, y) => y < -0.2));
        }

        [Fact]
        public void CatPosesReadDistinctly()
        {
            var rest = new PetForms.CatPose();
            // knead: paws alternate -- at p=1/8 left
            // paw lifted (less mass low-left), right
            // pressed; half a cycle later swapped
            var kneadA = PetForms.PoseFor(
                "cat-knead", 0.125);
            var kneadB = PetForms.PoseFor(
                "cat-knead", 0.375);
            Assert.True(kneadA.PawLDy <
                kneadA.PawRDy);
            Assert.True(kneadB.PawRDy <
                kneadB.PawLDy);
            // loaf: paws tucked (bottom paw mass
            // drops), tail wrap front, wider body
            var loaf = PetForms.PoseFor("cat-loaf",
                0.5);
            Assert.True(loaf.PawLScale < 0.1);
            Assert.True(loaf.TailWrap > 0.9);
            // tail wraps across the front bottom
            // (front-centre bottom gains the wrap
            // line where rest has paw gap)
            Assert.True(PetForms.CatDensity(
                    0, 0.36, loaf) >
                PetForms.CatDensity(0, 0.36, rest));
            // wider than rest on the tail-free side
            // (right side loses the upright tail to
            // the wrap, by design)
            Assert.True(Mass(loaf, (x, y) =>
                    x < -0.32 && y > 0) >
                Mass(rest, (x, y) =>
                    x < -0.32 && y > 0));
            // stretch: longer than rest, paw reaches
            var stretch = PetForms.PoseFor(
                "cat-stretch", 0.5);
            Assert.True(stretch.BodyScaleX > 1.3);
            Assert.True(stretch.PawRDx > 0.1);
            // curious: ears up; zoomies: ears back +
            // speed lines behind
            Assert.True(PetForms.PoseFor(
                "cat-curious", 0.5).EarScale > 1.3);
            var zoom = PetForms.PoseFor(
                "cat-zoomies", 0.5);
            Assert.True(zoom.EarScale < 0.7);
            Assert.True(Mass(zoom, (x, y) =>
                    x < -0.36) >
                Mass(rest, (x, y) => x < -0.36));
            // curl: ring -- centre hollow vs rest
            var curl = PetForms.PoseFor("cat-curl",
                0.5);
            Assert.True(PetForms.CatDensity(
                    0, 0.04, curl) <
                PetForms.CatDensity(0, 0.04, rest));
            // flick: tail tip moves side to side
            Assert.True(PetForms.PoseFor("cat-flick",
                1.0 / 12).TailFlick > 0.05);
            Assert.True(PetForms.PoseFor("cat-flick",
                3.0 / 12).TailFlick < -0.05);
        }

        [Fact]
        public void MovementComponentsGeometry()
        {
            var c = new PetMovement.Context
            {
                PetX = 0, PetY = 0,
                CursorX = 300, CursorY = 0,
                ToyX = 100, ToyY = 200,
                HomeX = -50, HomeY = -50,
                DartX = 400, DartY = 100,
                Size = 100,
            };
            // arc-cursor circles the cursor
            var arc0 = PetMovement.Evaluate(
                PetMovement.ArcCursor, 0, c);
            var arcHalf = PetMovement.Evaluate(
                PetMovement.ArcCursor, 0.5, c);
            Assert.True(arc0.X > 300);
            Assert.True(arcHalf.X < 300);
            // pounce lunges closer on tap beats
            var stalk = PetMovement.Evaluate(
                PetMovement.PounceCursor, 0, c);
            var lunge = PetMovement.Evaluate(
                PetMovement.PounceCursor, 1.0 / 6,
                c);
            Assert.True(Math.Abs(lunge.X - 300) <
                Math.Abs(stalk.X - 300));
            // approach-retreat goes home at the end
            var retreat = PetMovement.Evaluate(
                PetMovement.ApproachRetreatCursor,
                0.9, c);
            Assert.Equal(-50, retreat.X);
            // dart / toy / stay absolute targets
            Assert.Equal(400, PetMovement.Evaluate(
                PetMovement.Dart, 0.5, c).X);
            Assert.Equal(100, PetMovement.Evaluate(
                PetMovement.ApproachToy, 0.5, c).X);
            Assert.Equal(0, PetMovement.Evaluate(
                PetMovement.Stay, 0.5, c).X);
        }

        [Fact]
        public void FormSettingsResolve()
        {
            var s = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["form_preference"] = "cat",
                    ["form_linger_secs"] = "9999",
                });
            Assert.Equal("cat", s.FormPreference);
            Assert.Equal(600, s.FormLingerSecs);
            var bad = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["form_preference"] = "dog",
                });
            Assert.Equal("auto", bad.FormPreference);
            Assert.Equal(25, bad.FormLingerSecs);
        }

        [Fact]
        public void PreviewShowsFormAndMovement()
        {
            var entry = PetPreview.Entries(null)
                .First(e => e.Behavior.Id ==
                    "cat-knead");
            Assert.Contains("form cat", entry.Meta);
            Assert.Contains("move stay", entry.Meta);
            var found = PetPreview.Search(
                PetPreview.Entries(null), "arc-cursor");
            Assert.Contains(found, e =>
                e.Behavior.Id == "cat-rub-cursor");
        }
    }
}
