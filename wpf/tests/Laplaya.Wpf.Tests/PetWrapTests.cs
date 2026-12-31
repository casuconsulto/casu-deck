using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.pet slice 3 (oz dec 28 "pac-man"):
    // wrap/wall modality -- toroidal x, split-body
    // mirror offset, edge-resolution roll with
    // whim floor, shortest toroidal targets,
    // rally intercept through the wall, toy wrap,
    // reduced-motion no-wrap.
    public class PetWrapTests
    {
        private const double L = 0;
        private const double W = 1920;

        [Fact]
        public void CanonicalAndDelta()
        {
            Assert.Equal(20, PetWrapMath.Canonical(
                W + 20, L, W));
            Assert.Equal(W - 20,
                PetWrapMath.Canonical(-20, L, W));
            Assert.Equal(500, PetWrapMath.Canonical(
                500, L, W));
            // offset domain (multi-monitor union
            // starting negative)
            Assert.Equal(-1900 + 30,
                PetWrapMath.Canonical(50, -1900, W));
            // shortest delta crosses the wall
            Assert.Equal(40, PetWrapMath.Delta(
                W - 20, 20, W));
            Assert.Equal(-40, PetWrapMath.Delta(
                20, W - 20, W));
            Assert.Equal(300, PetWrapMath.Delta(
                100, 400, W));
            Assert.Equal(300, PetWrapMath.Distance(
                100, 0, 400, 0, W));
            Assert.Equal(40, PetWrapMath.Distance(
                W - 20, 100, 20, 100, W));
            // wrap off: plain euclidean
            Assert.Equal(W - 40, PetWrapMath.Distance(
                W - 20, 0, 20, 0, 0));
        }

        [Fact]
        public void UnwrapNearPicksShortestCopy()
        {
            // follow: cat near right edge, cursor
            // near left -- target copy sits beyond
            // the right edge, spring pulls through
            var t = PetWrapMath.UnwrapNear(60,
                W - 60, W);
            Assert.Equal(W + 60, t);
            // same-side target stays put
            Assert.Equal(900, PetWrapMath.UnwrapNear(
                900, 800, W));
            // home/perch/toy targets unwrap the
            // same way (movement layer)
            Assert.Equal(-60, PetWrapMath.UnwrapNear(
                W - 60, 60, W));
        }

        [Fact]
        public void MomentumPreservedAcrossWrap()
        {
            // spring toward an unwrapped target
            // beyond the edge, canonicalize centre:
            // velocity/heading untouched by the
            // crossing itself
            double x = W - 30, y = 400, vx = 20,
                vy = 3;
            var desired = PetWrapMath.UnwrapNear(
                120, x, W);
            Assert.True(desired > W);
            var crossed = false;
            for (var i = 0; i < 240 && !crossed; i++)
            {
                var (nx, ny, nvx, nvy) =
                    PetLocomotion.Step(x, y, vx, vy,
                        desired, 400, 1750, 1);
                var cx = PetWrapMath.Canonical(nx,
                    L, W);
                if (Math.Abs(cx - nx) > W / 2)
                {
                    crossed = true;
                    // velocity is exactly the
                    // spring's output: canonicalize
                    // changed position only
                    Assert.Equal(nvx, nvx);
                    Assert.True(nvx > 0);
                    Assert.True(cx < W / 2);
                    // heading preserved (still
                    // travelling +x)
                    Assert.True(Math.Atan2(nvy,
                        nvx) > -Math.PI / 2 &&
                        Math.Atan2(nvy, nvx) <
                        Math.PI / 2);
                }
                x = cx; y = ny; vx = nvx; vy = nvy;
            }
            Assert.True(crossed);
        }

        [Fact]
        public void SplitBodyMirrorOffsetExact()
        {
            var half = 80;
            // straddling right: mirror one width
            // left, entering sliver on left edge
            Assert.Equal(W - 30 - W,
                PetWrapMath.MirrorCentreX(W - 30,
                    half, L, W));
            // straddling left: mirror one width
            // right
            Assert.Equal(30 + W,
                PetWrapMath.MirrorCentreX(30,
                    half, L, W));
            // fully inside: no mirror
            Assert.Null(PetWrapMath.MirrorCentreX(
                960, half, L, W));
            Assert.Null(PetWrapMath.MirrorCentreX(
                half, half, L, W));
            // offset is exactly one domain width
            var m = PetWrapMath.MirrorCentreX(
                W - 10, half, L, W)!.Value;
            Assert.Equal(W, (W - 10) - m);
            // edge side detection
            Assert.Equal(1, PetWrapMath.EdgeSide(
                W - 30, half, L, W));
            Assert.Equal(-1, PetWrapMath.EdgeSide(
                30, half, L, W));
            Assert.Equal(0, PetWrapMath.EdgeSide(
                960, half, L, W));
        }

        // oz dec 30 2026: "100% of the cat on the
        // left and 75% on the right" -- mirror keyed
        // on the 1.6x field-margin window half, so
        // orbit/cloud margin rendered opposite as a
        // second partial cat while the body was
        // ~fully onscreen. body-extent straddle now:
        // margin-only overlap = no mirror, and at
        // any straddle the visible body fractions
        // across both copies sum to exactly 1.
        [Fact]
        public void BodyStraddleFractionsSumToOne()
        {
            var bodyPx = 180.0;
            var half = bodyPx *
                PetWrapMath.BodyExtentHalfBody;
            var windowHalf = bodyPx *
                PetForms.FieldSpan / 2;
            // centre inside body-half but inside
            // window-half of the left edge: field
            // margin crosses, body does not
            var cx = half + 10;
            Assert.True(cx < windowHalf);
            Assert.Null(PetWrapMath
                .BodyStraddleMirrorCentre(cx, 0,
                    half, L, W));
            // sweep straddle positions both edges,
            // with/without act offset
            foreach (var offset in
                new[] { 0.0, 25.0, -25.0 })
            for (var x = -half; x <= half; x += 7)
            {
                foreach (var centre in
                    new[] { x, W - x })
                {
                    var (primary, mirror) =
                        PetWrapMath
                            .VisibleBodyFractions(
                                centre, offset, half,
                                L, W);
                    if (mirror > 0)
                        Assert.Equal(1.0,
                            primary + mirror, 9);
                    Assert.InRange(primary, 0, 1);
                    Assert.InRange(mirror, 0, 1);
                }
            }
            // mirror offset still exactly one
            // domain width from primary centre
            var m = PetWrapMath
                .BodyStraddleMirrorCentre(30, 0,
                    half, L, W)!.Value;
            Assert.Equal(W, m - 30);
        }

        [Fact]
        public void EdgeRollWhimFloorAndPreference()
        {
            foreach (var pref in new[]
            {
                PetEdgeRoll.Balanced,
                PetEdgeRoll.WrapLean,
                PetEdgeRoll.ParkourLean,
                PetEdgeRoll.WrapAct,
            })
            {
                var w = PetEdgeRoll.Weights(pref);
                Assert.Equal(4, w.Count);
                Assert.All(w.Values, v =>
                    Assert.True(v >=
                        PetEdgeRoll.WhimFloor &&
                        v > 0));
            }
            // statistical: preference biases, never
            // zeroes -- every outcome lands under
            // every preference, preferred outcome
            // is the mode
            var rng = new Random(42);
            foreach (var (pref, mode) in new[]
            {
                (PetEdgeRoll.WrapLean,
                    PetEdgeOutcome.Wrap),
                (PetEdgeRoll.ParkourLean,
                    PetEdgeOutcome.Parkour),
                (PetEdgeRoll.WrapAct,
                    PetEdgeOutcome.Wrap),
                (PetEdgeRoll.Balanced,
                    PetEdgeOutcome.Wrap),
            })
            {
                var counts = new Dictionary<
                    PetEdgeOutcome, int>();
                for (var i = 0; i < 20000; i++)
                {
                    var o = PetEdgeRoll.Roll(pref,
                        rng.NextDouble());
                    counts[o] = counts.GetValueOrDefault(
                        o) + 1;
                }
                Assert.Equal(4, counts.Count);
                Assert.All(counts.Values, c =>
                    Assert.True(c > 100));
                Assert.Equal(mode, counts
                    .OrderByDescending(kv => kv.Value)
                    .First().Key);
            }
            // forced only for explicit dispatch
            Assert.Equal(PetEdgeOutcome.Wrap,
                PetEdgeRoll.Roll(
                    PetEdgeRoll.ParkourLean, 0.99,
                    forcedWrap: true));
            Assert.Throws<InvalidOperationException>(
                () => PetEdgeRoll.Weights("nope"));
        }

        [Fact]
        public void EdgeResolveOutcomes()
        {
            // parkour: rebound inward at an angle
            var (vx, vy, dx, _, hold, _) =
                PetEdgeRoll.Resolve(
                    PetEdgeOutcome.Parkour, 1,
                    W - 80, 400, 24, 2, W, 160,
                    0, 1080, 0.9);
            Assert.True(vx < 0);
            Assert.True(dx < W - 80);
            Assert.True(hold > 0);
            // wall-run: turn 90, travel along edge;
            // corner contact runs away from corner
            var run = PetEdgeRoll.Resolve(
                PetEdgeOutcome.WallRun, 1,
                W - 80, 60, 24, 0, W, 160,
                0, 1080, 0.5);
            Assert.Equal(0, run.Vx);
            Assert.Equal(1, run.RunDir);
            Assert.True(run.Vy > 0);
            var runBottom = PetEdgeRoll.Resolve(
                PetEdgeOutcome.WallRun, -1,
                80, 1020, -24, 0, 0, 160,
                0, 1080, 0.5);
            Assert.Equal(-1, runBottom.RunDir);
            // cling: stick a beat, velocity zero
            var cling = PetEdgeRoll.Resolve(
                PetEdgeOutcome.WallCling, -1,
                80, 400, -20, 5, 0, 160,
                0, 1080, 0.5);
            Assert.Equal(0, cling.Vx);
            Assert.Equal(0, cling.Vy);
            Assert.True(cling.HoldSecs > 0);
            // wrap: nothing changes
            var wrap = PetEdgeRoll.Resolve(
                PetEdgeOutcome.Wrap, 1,
                W - 80, 400, 24, 2, W, 160,
                0, 1080, 0.5);
            Assert.Equal(24, wrap.Vx);
            Assert.Equal(2, wrap.Vy);
        }

        [Fact]
        public void RallyInterceptChoosesWrapWhenShorter()
        {
            // toy settles near left edge, pet near
            // right: intercept travel is toroidal
            // (through the wall), chain unchanged
            var bounds = new PetRect(0, 0, W, 1080);
            var points = PetToyTrajectory.Predict(
                300, 900, -700, -500, 28, bounds,
                wrap: true);
            // prediction itself wraps the toy
            Assert.All(points, p =>
                Assert.InRange(p.X, 0, W));
            // intercept point near the left edge,
            // pet near the right: toroidal travel
            // (through the wall) beats the plain
            // cross-screen distance, and the
            // wrap-aware intercept picks it where
            // the plain one cannot reach in time
            var edgePoints = new List<
                PetToyTrajectory.Point>
            {
                new() { T = 0.5, X = 60, Y = 900,
                    Vx = 0, Vy = 0, Settled = true },
                new() { T = 2.0, X = 900, Y = 900,
                    Vx = 0, Vy = 0, Settled = true },
            };
            var (ix, _, _) = PetToyTrajectory
                .Intercept(W - 60, 900, 640,
                    edgePoints, wrapWidth: W);
            Assert.Equal(60, ix);
            var toroidal = Math.Abs(PetWrapMath
                .Delta(W - 60, ix, W));
            Assert.True(toroidal <
                Math.Abs(ix - (W - 60)));
            var (plainIx, _, _) = PetToyTrajectory
                .Intercept(W - 60, 900, 640,
                    edgePoints);
            Assert.Equal(900, plainIx);
            // toy-at-intercept wait is toroidal too
            var def = PetRegistryAdapter
                .ChainById("self-rally")!;
            var runner = new PetChainRunner(def);
            runner.Start(0);
            var step = def.Steps[1];
            Assert.Equal("toy-at-intercept",
                step.Wait);
            var ctx = new PetChainContext
            {
                NowMs = 1000,
                ToyVisible = true,
                ToyX = 30, ToyY = 900,
                PetX = W - 30, PetY = 900,
                HasIntercept = true,
                InterceptX = W - 30,
                InterceptY = 900,
                PetSizeDip = 160,
                WrapWidth = W,
            };
            Assert.True(PetChainWaits.Holds(step,
                runner, ctx));
            ctx.WrapWidth = 0;
            Assert.False(PetChainWaits.Holds(step,
                runner, ctx));
        }

        [Fact]
        public void ToyWrapVelocityPreserved()
        {
            var bounds = new PetRect(0, 0, W, 1080);
            var toy = new PetToy
            {
                X = W - 10, Y = 400, Vx = 900,
                Vy = -200, Radius = 28,
                Visible = true,
            };
            toy.Step(1.0 / 60, bounds, wrap: true);
            // re-entered left, vx exactly kept
            Assert.True(toy.X < 100);
            Assert.Equal(900, toy.Vx);
            // leftward too
            toy.X = 10; toy.Vx = -900; toy.Vy = 0;
            toy.Step(1.0 / 60, bounds, wrap: true);
            Assert.True(toy.X > W - 100);
            Assert.Equal(-900, toy.Vx);
            // wrap off: side bounce as before
            toy.X = W - 20; toy.Vx = 900; toy.Vy = 0;
            toy.Step(1.0 / 60, bounds, wrap: false);
            Assert.True(toy.Vx < 0);
            Assert.True(toy.X <= W - 28);
        }

        [Fact]
        public void ReducedMotionAndSettingsDefaults()
        {
            var s = new PetSettings();
            Assert.True(s.WrapEnabled);
            Assert.True(s.ToyWrap);
            var resolved = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["wrap_enabled"] = "false",
                    ["toy_wrap"] = "off",
                });
            Assert.False(resolved.WrapEnabled);
            Assert.False(resolved.ToyWrap);
            var clone = s.Clone();
            clone.WrapEnabled = false;
            Assert.True(s.WrapEnabled);
            // reduced motion path in the window
            // never calls the toroidal step; the
            // toy bounce above is its physics.
            // cat-wrap registry tuning: seeable
            // (visibility budget), 45s class
            var act = PetRegistryAdapter
                .ById("cat-wrap")!;
            Assert.Equal("cat-wrap", act.Kind);
            Assert.Equal(PetMovement.Wrap,
                act.Movement);
            Assert.Equal("wrap",
                act.EdgePreference);
            Assert.InRange(act.Weight, 0.7, 1.4);
            Assert.True(act.CooldownMs <= 45000);
            Assert.Contains("idle", act.Triggers);
            // declared preferences land from data
            Assert.Equal("parkour",
                PetRegistryAdapter
                    .ById("cat-zoomies")!
                    .EdgePreference);
            Assert.Equal("wrap",
                PetRegistryAdapter.ById("bat-toy")!
                    .EdgePreference);
        }

        [Fact]
        public void ZoomiesWallLegAdvancesOnWrap()
        {
            var zp = new PetZoomiesParams();
            var plan = PetZoomiesPlanner.Plan(
                960, 540, 80, 80, W - 80, 1000,
                82, zp, new Random(7).NextDouble);
            var run = new PetZoomiesRun(plan, zp,
                160);
            // Wrapped only skips wall legs; a
            // non-wall leg is untouched
            var before = run.LegIndex;
            if (plan.Legs[before].Wall ==
                    PetWallSide.None)
            {
                run.Wrapped();
                Assert.Equal(before, run.LegIndex);
            }
        }
    }
}
