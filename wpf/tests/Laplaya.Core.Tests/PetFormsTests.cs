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
            // cat-form acts: cat-* ids plus
            // bat-toy (renamed dec 27, kind
            // cat-knock, form still cat)
            var cat = PetBehaviors.All.Where(b =>
                b.Form == PetForms.Cat).ToList();
            Assert.Equal(13, cat.Count);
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
                PetBehaviors.ById("bat-toy")!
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
            // avatar sitting shape (oz dec 19 19:58
            // cst): tall ears, head high, chest
            // taper, haunch base, front legs, tail
            // curled along the ground scattering
            var pose = new PetForms.CatPose();
            // ears above the head; left taller than
            // right (avatar asymmetry); void between
            Assert.True(PetForms.CatDensity(
                -0.115, -0.42, pose) > 0.25);
            Assert.True(PetForms.CatDensity(
                0.120, -0.40, pose) > 0.25);
            Assert.True(PetForms.CatDensity(
                -0.115, -0.47, pose) >
                PetForms.CatDensity(
                    0.120, -0.47, pose));
            Assert.True(PetForms.CatDensity(
                0, -0.44, pose) < 0.2);
            // head mass high, chest narrower than
            // haunch base (sitting taper)
            Assert.True(PetForms.CatDensity(
                0, -0.235, pose) > 0.7);
            Assert.True(Mass(pose, (x, y) =>
                    Math.Abs(x) > 0.20 &&
                    y > -0.1 && y < 0.1) <
                Mass(pose, (x, y) =>
                    Math.Abs(x) > 0.20 && y > 0.15));
            // front legs: columns with a gap
            // between them above the paws
            Assert.True(PetForms.CatDensity(
                -0.09, 0.22, pose) > 0.5);
            Assert.True(PetForms.CatDensity(
                0.09, 0.22, pose) > 0.5);
            // paws at the bottom front
            Assert.True(PetForms.CatDensity(
                -0.105, 0.405, pose) > 0.5);
            Assert.True(PetForms.CatDensity(
                0.105, 0.405, pose) > 0.5);
            // tail along the ground right, density
            // fading toward the tip (scatter)
            Assert.True(Mass(pose, (x, y) =>
                x > 0.34 && y > 0.30) > 0.5);
            Assert.True(PetForms.CatDensity(
                    0.36, 0.39, pose) >
                PetForms.CatDensity(
                    0.47, 0.40, pose));
            // emergent edge: rim density is a
            // gradient, not a hard step
            var rim = PetForms.CatDensity(
                -0.30, 0.24, pose);
            Assert.True(rim > 0.05 && rim < 0.95);
        }

        [Fact]
        public void GaitPaddlesBobsAndBreathes()
        {
            // phase advances by distance / stride
            var p = PetGait.AdvancePhase(0, 135, 150,
                1.0);
            Assert.Equal(0.0, p, 3); // 135 = 0.9*150, one full cycle wraps
            Assert.Equal(0, PetGait.AmplitudeFor(
                500, reducedMotion: true));
            Assert.Equal(1, PetGait.AmplitudeFor(
                500, reducedMotion: false));
            Assert.True(PetGait.AmplitudeFor(60,
                false) < 0.5);
            // paddle alternates across half cycle
            var a = PetGait.PoseFor(0.25, 1);
            var b = PetGait.PoseFor(0.75, 1);
            Assert.True(a.PawLDy < a.PawRDy);
            Assert.True(b.PawRDy < b.PawLDy);
            // distinct frames: quarter phases differ
            var frames = new[] { 0.0, 0.25, 0.5,
                0.75 }.Select(ph =>
                PetGait.PoseFor(ph, 1)).ToList();
            Assert.True(frames.Select(f =>
                (Math.Round(f.PawLDy, 4),
                 Math.Round(f.PawLDx, 4)))
                .Distinct().Count() >= 3);
            // tail sway + ear settle present
            Assert.True(Math.Abs(
                PetGait.PoseFor(0, 1).TailFlick) >
                0.02);
            Assert.True(PetGait.PoseFor(0.25, 1)
                .EarScale < 1);
            // amplitude 0 = rest pose
            var rest = PetGait.PoseFor(0.25, 0);
            Assert.Equal(0, rest.PawLDy);
            // breathing oscillates, reduced = still
            Assert.True(PetGait.BreathingPose(0.9,
                    false).BodyScaleY >
                PetGait.BreathingPose(2.7, false)
                    .BodyScaleY);
            Assert.Equal(1, PetGait.BreathingPose(
                0.9, true).BodyScaleY);
            // compose: gait offsets add under act
            var knead = PetForms.PoseFor(
                "cat-knead", 0.125);
            var composed = PetGait.Compose(knead, a);
            Assert.Equal(knead.PawLDy + a.PawLDy,
                composed.PawLDy, 6);
        }

        [Fact]
        public void KeyboardCloudHasGapsAndRim()
        {
            bool None(PetKeycap c) => false;
            // cap centre dense, gap between caps
            // near void (q and w: x 1.5..2.5, 2.5..3.5
            // row 1; boundary x=2.5 is the gap)
            var centre = PetKeyboardCloud.Density(
                2.0, 1.5, "qwerty", None);
            var gap = PetKeyboardCloud.Density(
                2.5, 1.5, "qwerty", None);
            // label zone calms the centre (oz dec
            // 19 20:22 legibility): ring denser
            // than centre, gap still near void
            var ring = PetKeyboardCloud.Density(
                2.0, 1.15, "qwerty", None);
            Assert.True(ring > centre,
                $"ring {ring} centre {centre}");
            Assert.True(centre > 0.25);
            Assert.True(gap < ring * 0.55);
            // rim dissolves: corner cap centre less
            // dense than a middle cap, outside board
            // void
            var corner = PetKeyboardCloud.Density(
                0.5, 0.5, "qwerty", None);
            var middle = PetKeyboardCloud.Density(
                7.5, 2.5, "qwerty", None);
            Assert.True(corner < middle);
            Assert.Equal(0, PetKeyboardCloud.Density(
                -1, -1, "qwerty", None), 3);
            // pressed cap denser than unpressed
            bool Q(PetKeycap c) => c.Label == "q";
            Assert.True(PetKeyboardCloud.Density(
                    2.0, 1.5, "qwerty", Q) >
                centre);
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
                    0, 0.43, loaf) >
                PetForms.CatDensity(0, 0.43, rest));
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
                5.0 / 12).TailFlick > 0.05);
            Assert.True(PetForms.PoseFor("cat-flick",
                7.0 / 12).TailFlick < -0.05);
        }

        [Fact]
        public void TailPersistsAndBodyStaysCalm()
        {
            // loaf: tail mass present every frame
            // of the morph (wrap path, no vanish)
            for (var i = 0; i <= 10; i++)
            {
                var pose = PetForms.PoseFor(
                    "cat-loaf", i / 10.0);
                var tailMass = Mass(pose, (x, y) =>
                    y > 0.30 && x > -0.30);
                Assert.True(tailMass > 2,
                    "loaf tail mass at p=" +
                    i / 10.0);
            }
            // flick: tail tip swings, body centroid
            // barely moves (transform bounded too)
            double CentroidX(PetForms.CatPose pose)
            {
                double m = 0, mx = 0;
                for (var row = 0; row < 28; row++)
                    for (var col = 0; col < 28;
                         col++)
                    {
                        var nx = (col + 0.5) / 28 - 0.5;
                        var ny = (row + 0.5) / 28 - 0.5;
                        var d = PetForms.CatDensity(
                            nx, ny, pose);
                        m += d; mx += d * nx;
                    }
                return mx / m;
            }
            var rest = CentroidX(new PetForms
                .CatPose());
            for (var i = 0; i <= 12; i++)
            {
                var pose = PetForms.PoseFor(
                    "cat-flick", i / 12.0);
                Assert.True(Math.Abs(
                    CentroidX(pose) - rest) < 0.02);
            }
            long now = 100000;
            var flick = PetBehaviors.ById(
                "cat-tail-flick")!;
            for (var i = 1; i < 12; i++)
            {
                var inst = new PetActInstance
                {
                    Behavior = flick,
                    StartMs = now - (long)(
                        i / 12.0 * flick.DurMs),
                    DurMs = flick.DurMs,
                };
                var xf = PetActCompose.Compose(
                    new[] { inst }, now, 150, 0, 0);
                Assert.True(Math.Abs(xf.OffsetX) <
                    2);
                Assert.True(Math.Abs(xf.RotateDeg) <
                    2);
            }
            // stacked pose blend is continuous:
            // halfway loaf+knead sits between them
            var loaf = PetForms.PoseFor("cat-loaf",
                0.5);
            var knead = PetForms.PoseFor(
                "cat-knead", 0.5);
            var blend = PetForms.BlendPoses(new[]
            {
                (loaf, 0.5), (knead, 0.5),
            });
            Assert.True(blend.TailWrap > 0.2 &&
                blend.TailWrap < loaf.TailWrap);
            Assert.True(blend.PawLScale >
                loaf.PawLScale &&
                blend.PawLScale <= 1);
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
            // default home form is cat (oz dec 19
            // 20:03 cst); explicit preference in
            // ini is respected (migration: only
            // unset/invalid falls to cat)
            var dflt = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            Assert.Equal("cat", dflt.FormPreference);
            var bad = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["form_preference"] = "dog",
                });
            Assert.Equal("cat", bad.FormPreference);
            Assert.Equal(25, bad.FormLingerSecs);
        }

        [Fact]
        public void ExtentsFitEveryActAndStack()
        {
            // oz dec 20 01:35 cst wall clipping:
            // every registry act at peak envelope,
            // plus worst stacked pair, must fit
            // FieldHalf after scale-to-fit
            long now = 100000;
            const double size = 150;
            PetActTransform At(
                params PetBehavior[] bs)
            {
                var insts = bs.Select(b =>
                    new PetActInstance
                    {
                        Behavior = b,
                        StartMs = now - b.DurMs / 2,
                        DurMs = b.DurMs,
                    }).ToList();
                return PetActCompose.Compose(insts,
                    now, size, 0, 0);
            }
            var worst = "";
            var worstReq = 0.0;
            foreach (var b in PetBehaviors.All)
            {
                var xf = At(b);
                var req = PetExtents.RequiredHalf(
                    xf.OffsetX, size, xf.Scale);
                if (req > worstReq)
                {
                    worstReq = req;
                    worst = b.Id;
                }
                var fit = PetExtents.FitScale(
                    xf.OffsetX, size, xf.Scale);
                Assert.True(PetExtents.RequiredHalf(
                    xf.OffsetX, size,
                    xf.Scale * fit) <=
                    PetForms.FieldHalf + 0.001,
                    $"{b.Id} req {req}");
            }
            // audit truth: some act really did
            // overflow before fit (barrel-roll)
            Assert.True(worstReq >
                PetForms.FieldHalf,
                $"worst {worst} {worstReq}");
            // stacked worst pair fits too
            var stack = At(
                PetBehaviors.ById("barrel-roll")!,
                PetBehaviors.ById("orbit-loop")!);
            var sfit = PetExtents.FitScale(
                stack.OffsetX, size, stack.Scale);
            Assert.True(sfit < 1);
            Assert.True(PetExtents.RequiredHalf(
                stack.OffsetX, size,
                stack.Scale * sfit) <=
                PetForms.FieldHalf + 0.001);
            // rest pose never shrinks
            Assert.Equal(1, PetExtents.FitScale(
                0, size, 1), 6);
            // keyboard luminance floor (oz dec 20
            // 01:34 cst kinda dark)
            Assert.True(PetKeyboardCloud.LightFor(
                0.2, 50) >=
                PetKeyboardCloud.LightFloor);
            Assert.True(PetKeyboardCloud.LightFor(
                1, 130) > 0.62);
            Assert.True(PetKeyboardCloud.LightFor(
                1, 200) <= 0.92);
            var ks = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            Assert.Equal(130, ks.KeyboardBrightness);
        }

        [Fact]
        public void DurationsRangesAndLoafLong()
        {
            var loaf = PetBehaviors.ById("cat-loaf")!;
            Assert.Equal((12000, 45000),
                PetBehaviors.DurRange(loaf));
            Assert.True(PetBehaviors.DurRange(
                PetBehaviors.ById(
                    "cat-sleep-curl")!).Max >= 60000);
            foreach (var b in PetBehaviors.All)
            {
                var (min, max) =
                    PetBehaviors.DurRange(b);
                Assert.True(min > 0 && max >= min,
                    b.Id);
                var d = PetBehaviors.SampleDuration(
                    b, () => 0.5);
                Assert.InRange(d, min, max);
            }
            // preview shows range
            var entry = PetPreview.Entries(null)
                .First(e => e.Behavior.Id ==
                    "cat-loaf");
            Assert.Contains("dur 12-45s",
                entry.Meta);
        }

        [Fact]
        public void BatArbitrationAndTransitions()
        {
            // travelling far: still travel; near or
            // past 35%: perform (bat regression)
            Assert.False(PetArbitration
                .ShouldPerform("cat-bat", 0.1,
                    500, 150));
            Assert.True(PetArbitration
                .ShouldPerform("cat-bat", 0.1,
                    80, 150));
            Assert.True(PetArbitration
                .ShouldPerform("cat-bat", 0.4,
                    500, 150));
            // bat pose reachable: paw raised
            var pose = PetForms.PoseFor(
                "cat-bat", 0.5);
            Assert.True(pose.PawRDy < -0.15);
            // transition table generated: travel
            // state -> bat goes arrive/sit/pose
            var bat = PetBehaviors.ById(
                "cat-bat-cursor")!;
            var path = PetTransitions.Resolve(
                new PetTransitionState
                {
                    Form = PetForms.Cat,
                    Pose = "travel",
                    Locomotion = "travel",
                },
                PetTransitions.Declare(bat));
            Assert.Equal(
                new[] { "arrive", "sit",
                    "cat-bat" }, path);
            Assert.Equal("interrupt-locomotion",
                PetTransitions.Policy(bat));
            var entry = PetPreview.Entries(null)
                .First(e => e.Behavior.Id ==
                    "cat-bat-cursor");
            Assert.Contains("arrive>sit>cat-bat",
                entry.Meta);
            // every act declares + resolves
            foreach (var b in PetBehaviors.All)
            {
                var steps = PetTransitions.Resolve(
                    PetTransitions.Declare(b),
                    PetTransitions.Declare(bat));
                Assert.NotEmpty(steps);
            }
        }

        [Fact]
        public void IdleLoafEscalationWakeTail()
        {
            Assert.Equal("", PetIdleLoaf.Decide(
                60, 180, 420, false, false));
            Assert.Equal("cat-loaf",
                PetIdleLoaf.Decide(200, 180, 420,
                    false, false));
            Assert.Equal("cat-sleep-curl",
                PetIdleLoaf.Decide(500, 180, 420,
                    true, false));
            Assert.True(PetIdleLoaf.ShouldWake(
                true, false, false, false));
            Assert.True(PetIdleLoaf.ShouldWake(
                false, false, true, false));
            Assert.False(PetIdleLoaf.ShouldWake(
                false, false, false, false));
            // longer tail: mass at sitting tip
            // x=0.55 and quad tip, persistence
            // through loaf wrap midpoint
            var rest = new PetForms.CatPose();
            Assert.True(PetForms.CatDensity(
                0.55, 0.40, rest) > 0.1);
            var loafMid = PetForms.PoseFor(
                "cat-loaf", 0.5);
            var tailMass = 0.0;
            for (var ix = 0; ix < 56; ix++)
            for (var iy = 0; iy < 56; iy++)
            {
                var nx = ix / 55.0 * 1.6 - 0.8;
                var ny = iy / 55.0 * 1.6 - 0.8;
                if (ny > 0.25)
                    tailMass += PetForms.CatDensity(
                        nx, ny, loafMid);
            }
            Assert.True(tailMass > 1);
            Assert.True(PetForms.QuadDensity(
                -0.58, -0.56, rest, 0, 0) > 0.05);
        }

        [Fact]
        public void AmbientEarsBoundedIndependent()
        {
            // oz dec 20 01:32 cst: ears animate
            // ambiently, not only as a behaviour.
            // bounded under act-twitch peak,
            // ears independent (not mirrored),
            // actually moves over time
            double maxL = 0, maxR = 0, rangeL = 0;
            double minL = 0, maxLv = 0;
            var mirrored = 0;
            for (var t = 0.0; t < 120; t += 0.25)
            {
                var pose = PetAmbientEars.PoseFor(
                    t, 100, false, 0);
                Assert.InRange(pose.EarLTilt,
                    -PetAmbientEars.MaxTilt - 0.001,
                    PetAmbientEars.MaxTilt + 0.001);
                Assert.InRange(pose.EarRTilt,
                    -PetAmbientEars.MaxTilt - 0.001,
                    PetAmbientEars.MaxTilt + 0.001);
                Assert.InRange(pose.EarLScale,
                    0.85, 1.0);
                Assert.InRange(pose.EarRScale,
                    0.85, 1.0);
                maxL = Math.Max(maxL,
                    Math.Abs(pose.EarLTilt));
                maxR = Math.Max(maxR,
                    Math.Abs(pose.EarRTilt));
                minL = Math.Min(minL, pose.EarLTilt);
                maxLv = Math.Max(maxLv,
                    pose.EarLTilt);
                if (Math.Abs(pose.EarLTilt +
                        pose.EarRTilt) < 0.0005 &&
                    Math.Abs(pose.EarLTilt) > 0.005)
                    mirrored++;
            }
            Assert.True(maxL > 0.01, $"L {maxL}");
            Assert.True(maxR > 0.01, $"R {maxR}");
            rangeL = maxLv - minL;
            Assert.True(rangeL > 0.015,
                $"range {rangeL}");
            // incommensurate drift: rarely mirrored
            Assert.True(mirrored < 40,
                $"mirrored {mirrored}");
            // reduced motion / intensity 0 = rest
            var still = PetAmbientEars.PoseFor(
                3.3, 100, true, 1);
            Assert.Equal(0, still.EarLTilt, 6);
            Assert.Equal(0, still.EarRTilt, 6);
            var zero = PetAmbientEars.PoseFor(
                3.3, 0, false, 1);
            Assert.Equal(0, zero.EarLTilt, 6);
            // orient leans both ears toward gaze
            var left = PetAmbientEars.PoseFor(
                0, 100, false, -1);
            var right = PetAmbientEars.PoseFor(
                0, 100, false, 1);
            Assert.True(right.EarLTilt >
                left.EarLTilt);
            Assert.True(right.EarRTilt >
                left.EarRTilt);
            // act override: strong act tilt damps
            // ambient to nothing; rest pose takes
            // the full ambient layer
            var ambient = PetAmbientEars.PoseFor(
                4.5, 100, false, 0);
            var act = new PetForms.CatPose
            {
                EarLTilt = 0.06,
            };
            var composed = PetAmbientEars
                .ComposeAmbient(act, ambient);
            Assert.Equal(0.06, composed.EarLTilt,
                6);
            var rest = PetAmbientEars.ComposeAmbient(
                new PetForms.CatPose(), ambient);
            Assert.Equal(ambient.EarLTilt,
                rest.EarLTilt, 6);
            // settings resolve + clamp + defaults
            var s = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["ambient_ears"] = "false",
                    ["ambient_ear_intensity"] =
                        "9999",
                });
            Assert.False(s.AmbientEars);
            Assert.Equal(200,
                s.AmbientEarIntensity);
            var dflt = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            Assert.True(dflt.AmbientEars);
            Assert.Equal(100,
                dflt.AmbientEarIntensity);
        }

        [Fact]
        public void EarTwitchIndependentBounded()
        {
            // oz dec 19 20:17 cst idle ear movement:
            // one ear primary, other answers smaller,
            // bounded tilt, settles to rest both ends
            foreach (var variant in new[] { 0, 1 })
            {
                var start = PetForms.PoseFor(
                    "cat-ear", 0, variant);
                var end = PetForms.PoseFor(
                    "cat-ear", 1, variant);
                Assert.Equal(0, start.EarLTilt, 6);
                Assert.Equal(0, start.EarRTilt, 6);
                Assert.Equal(0, end.EarLTilt, 6);
                Assert.Equal(0, end.EarRTilt, 6);
                double maxL = 0, maxR = 0;
                for (var i = 0; i <= 40; i++)
                {
                    var pose = PetForms.PoseFor(
                        "cat-ear", i / 40.0, variant);
                    Assert.InRange(pose.EarLTilt,
                        -0.09, 0.09);
                    Assert.InRange(pose.EarRTilt,
                        -0.09, 0.09);
                    Assert.InRange(pose.EarLScale,
                        0.7, 1.0);
                    Assert.InRange(pose.EarRScale,
                        0.7, 1.0);
                    maxL = Math.Max(maxL,
                        Math.Abs(pose.EarLTilt));
                    maxR = Math.Max(maxR,
                        Math.Abs(pose.EarRTilt));
                }
                // primary ear moves clearly more
                if (variant == 0)
                    Assert.True(maxL > maxR * 2,
                        $"L {maxL} R {maxR}");
                else
                    Assert.True(maxR > maxL * 2,
                        $"R {maxR} L {maxL}");
                Assert.True(Math.Max(maxL, maxR) >
                    0.03);
            }
            // registry: idle cat act, editor-weighted
            var act = PetBehaviors.ById(
                "cat-ear-twitch")!;
            Assert.Equal("cat-ear", act.Kind);
            Assert.Equal(PetForms.Cat, act.Form);
            Assert.Contains("idle", act.Triggers);
            // frequency config resolves + clamps
            var s = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["ear_twitch_cooldown_secs"] =
                        "9999",
                });
            Assert.Equal(600,
                s.EarTwitchCooldownSecs);
            var dflt = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            Assert.Equal(45,
                dflt.EarTwitchCooldownSecs);
            // density: twitched ear tip moves mass
            var rest = new PetForms.CatPose();
            var twitch = PetForms.PoseFor(
                "cat-ear", 0.35, 0);
            var moved = 0.0;
            for (var ix = 0; ix < 28; ix++)
            for (var iy = 0; iy < 14; iy++)
            {
                var nx = ix / 27.0 - 0.5;
                var ny = iy / 27.0 - 0.5;
                moved += Math.Abs(
                    PetForms.CatDensity(nx, ny,
                        twitch) -
                    PetForms.CatDensity(nx, ny,
                        rest));
            }
            Assert.True(moved > 0.5, $"moved {moved}");
        }

        [Fact]
        public void FieldBoundsContainAllForms()
        {
            // oz dec 19 20:18 unclipped: every
            // form/pose extent inside +-FieldHalf
            // with margin for hop offset (0.22)
            var poses = new[]
            {
                new PetForms.CatPose(),
                PetForms.PoseFor("cat-loaf", 0.5),
                PetForms.PoseFor("cat-stretch", 0.5),
                PetForms.PoseFor("cat-flick", 0.4),
                PetForms.PoseFor("cat-bat", 0.5),
                PetForms.PoseFor("cat-ear", 0.4),
                PetForms.PoseFor("cat-curl", 1),
            };
            foreach (var pose in poses)
            {
                var (minX, maxX, minY, maxY) =
                    PetForms.Extents((x, y) =>
                        PetForms.CatDensity(x, y,
                            pose));
                Assert.True(minX > -0.72 &&
                    maxX < 0.72 && minY > -0.72 &&
                    maxY < 0.72,
                    $"sitting {minX} {maxX} " +
                    $"{minY} {maxY}");
            }
            foreach (var phase in new[]
                { 0.0, 0.25, 0.5, 0.75 })
            {
                var (minX, maxX, minY, maxY) =
                    PetForms.Extents((x, y) =>
                        PetForms.QuadDensity(x, y,
                            new PetForms.CatPose(),
                            phase, 1));
                Assert.True(minX > -0.72 &&
                    maxX < 0.72 && minY > -0.72 &&
                    maxY < 0.72,
                    $"quad {phase} {minX} {maxX} " +
                    $"{minY} {maxY}");
                // tail + head both present
                Assert.True(minX < -0.4 &&
                    maxX > 0.45);
            }
            // star points inside field
            var star = PetForms.Extents((x, y) =>
                PetBehaviors.ShapeDensity("star",
                    x / 0.42, y / 0.42));
            Assert.True(star.Item2 < 0.72 &&
                star.Item4 < 0.72);
        }

        [Fact]
        public void QuadGaitLegsDistinctAndBatPaw()
        {
            // legs move: density at foot row
            // differs across gait phases
            double FootMass(double phase)
            {
                var m = 0.0;
                for (var i = 0; i <= 80; i++)
                {
                    var x = -0.5 + i / 80.0;
                    m += PetForms.QuadDensity(x,
                        0.32, new PetForms.CatPose(),
                        phase, 1);
                }
                return m;
            }
            Assert.True(Math.Abs(FootMass(0) -
                FootMass(0.5)) > 0.1);
            // standing still: legs planted, body
            // present, head front
            Assert.True(PetForms.QuadDensity(0.42,
                -0.16, new PetForms.CatPose(), 0,
                0) > 0.5);
            // bat: paw raised separated from body
            // mass (density gap between paw + chest)
            var bat = PetForms.PoseFor("cat-bat",
                0.3);
            Assert.True(bat.PawRDy < -0.2);
            var paw = PetForms.CatDensity(
                0.165 + bat.PawRDx,
                0.405 + bat.PawRDy, bat);
            Assert.True(paw > 0.3, $"paw {paw}");
            var act = PetBehaviors.ById(
                "cat-bat-cursor")!;
            Assert.Equal(PetForms.Cat, act.Form);
            Assert.Contains("idle", act.Triggers);
            // knead paw separation: paw centre
            // denser than gap toward body
            var knead = PetForms.PoseFor(
                "cat-knead", 0.3);
            var pawC = PetForms.CatDensity(-0.165,
                0.405 + knead.PawLDy, knead);
            var gap = PetForms.CatDensity(-0.06,
                0.40, knead);
            Assert.True(pawC > gap,
                $"paw {pawC} gap {gap}");
        }

        [Fact]
        public void CursorWobbleExactReturnAndCancel()
        {
            var w = new PetCursorWobble();
            // blocked never starts
            Assert.False(w.TryStart(100, 100, 1, 0,
                10, 0, blocked: true));
            Assert.True(w.TryStart(100, 100, 1, 0,
                10, 0, blocked: false));
            var mid = w.Tick(200, false, false);
            Assert.NotNull(mid);
            Assert.True(mid!.Value.X > 100);
            // exact return at end
            var end = w.Tick(
                PetCursorWobble.DurationMs, false,
                false);
            Assert.Equal((100.0, 100.0), end);
            Assert.False(w.Active);
            // user movement cancels, no snap-back
            Assert.True(w.TryStart(50, 60, 0, 1,
                10, 1000, false));
            Assert.Null(w.Tick(1100, true, false));
            Assert.False(w.Active);
            // blocked mid-flight snaps to origin
            Assert.True(w.TryStart(50, 60, 0, 1,
                10, 2000, false));
            Assert.Equal((50.0, 60.0),
                w.Tick(2100, false, true));
            // settings default off
            var dflt = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            Assert.False(dflt.CursorWobble);
            Assert.Equal(10, dflt.CursorWobblePx);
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
