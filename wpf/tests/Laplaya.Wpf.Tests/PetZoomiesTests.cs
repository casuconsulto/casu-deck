using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // desktop-wide zoomies + wall flips + orbit
    // glyphs (oz dec 20 18:18/18:19 cst): long
    // multi-leg paths at desktop scale, sharp
    // turns, wall climb/flip heading reversal,
    // registry distance/legs/speed parameters,
    // different glyph per orbit slot reshuffled
    // on acts/time.
    public class PetZoomiesTests
    {
        private static PetZoomiesPlan Plan(
            int seed, PetZoomiesParams? p = null,
            double left = 0, double top = 0,
            double right = 1920, double bottom = 1040,
            double sx = 960, double sy = 520) =>
            PetZoomiesPlanner.Plan(sx, sy, left, top,
                right, bottom, 90,
                p ?? new PetZoomiesParams(),
                new Random(seed).NextDouble);

        [Fact]
        public void LegLengthsDesktopScale()
        {
            var fracs = new List<double>();
            for (var seed = 0; seed < 60; seed++)
            {
                var plan = Plan(seed);
                Assert.Equal(6, plan.Legs.Count);
                Assert.True(plan.TotalLength >=
                    plan.Diagonal * 2.2,
                    "total " + plan.TotalLength);
                fracs.AddRange(plan.Legs.Select(
                    l => l.Length / plan.Diagonal));
            }
            fracs.Sort();
            var median = fracs[fracs.Count / 2];
            var p10 = fracs[fracs.Count / 10];
            // desktop scale, not body-scale hops:
            // median leg ~0.45x diagonal in sim
            Assert.True(median >= 0.35,
                "median " + median);
            Assert.True(p10 >= 0.22, "p10 " + p10);
            Assert.True(fracs[0] >= 0.10,
                "min " + fracs[0]);
        }

        [Fact]
        public void BoundsInsideWorkAreaUnion()
        {
            // dual monitor union, negative origin
            for (var seed = 0; seed < 40; seed++)
            {
                var plan = Plan(seed, left: -1920,
                    right: 1920, sx: 0);
                foreach (var leg in plan.Legs)
                {
                    Assert.InRange(leg.ToX,
                        plan.Left, plan.Right);
                    Assert.InRange(leg.ToY,
                        plan.Top, plan.Bottom);
                    Assert.InRange(leg.FromX,
                        plan.Left, plan.Right);
                    Assert.InRange(leg.FromY,
                        plan.Top, plan.Bottom);
                    if (leg.Wall ==
                            PetWallSide.Left)
                        Assert.Equal(plan.Left,
                            leg.ToX, 3);
                    if (leg.Wall ==
                            PetWallSide.Right)
                        Assert.Equal(plan.Right,
                            leg.ToX, 3);
                    if (leg.Wall == PetWallSide.Top)
                        Assert.Equal(plan.Top,
                            leg.ToY, 3);
                    if (leg.Wall ==
                            PetWallSide.Bottom)
                        Assert.Equal(plan.Bottom,
                            leg.ToY, 3);
                }
            }
        }

        [Fact]
        public void SharpTurnsAndWallBounces()
        {
            var plansWithWalls = 0;
            for (var seed = 0; seed < 60; seed++)
            {
                var plan = Plan(seed);
                if (plan.WallCount >= 2)
                    plansWithWalls++;
                for (var i = 1;
                     i < plan.Legs.Count; i++)
                {
                    var turn = PetZoomiesPlanner
                        .TurnAngle(
                            plan.Legs[i - 1].Heading,
                            plan.Legs[i].Heading);
                    Assert.True(turn >=
                        55 * Math.PI / 180,
                        "seed " + seed + " leg " + i +
                        " turn " + turn * 180 /
                        Math.PI);
                    // legs chain end to start
                    Assert.Equal(
                        plan.Legs[i - 1].ToX,
                        plan.Legs[i].FromX, 3);
                    Assert.Equal(
                        plan.Legs[i - 1].ToY,
                        plan.Legs[i].FromY, 3);
                }
            }
            Assert.True(plansWithWalls >= 45,
                "plansWithWalls " + plansWithWalls);
        }

        [Fact]
        public void ParameterRangesAndDefaults()
        {
            var d = new PetZoomiesParams();
            Assert.Equal(100, d.DistancePct);
            Assert.Equal(6, d.Legs);
            Assert.Equal(100, d.SpeedPct);
            // dart cap kept at 1750 by default,
            // ordinary locomotion stays slow
            Assert.Equal(1750, d.SpeedDipSec);
            Assert.True(PetLocomotion
                .OrdinaryCapDipSec < 600);

            var o = PetBehaviorOverrides.Parse(
                new Dictionary<string, string>
                {
                    ["behavior_params"] =
                        "cat-zoomies.distance=999," +
                        "cat-zoomies.legs=1," +
                        "cat-zoomies.speed=10," +
                        "cat-loaf.distance=200",
                });
            var p = PetZoomiesParams.FromOverrides(o);
            Assert.Equal(250, p.DistancePct);
            Assert.Equal(2, p.Legs);
            Assert.Equal(40, p.SpeedPct);
            // extra params are zoomies-only
            Assert.False(o.Params.ContainsKey(
                "cat-loaf.distance"));

            var fast = PetZoomiesParams.FromOverrides(
                PetBehaviorOverrides.Parse(
                    new Dictionary<string, string>
                    {
                        ["behavior_params"] =
                            "cat-zoomies.speed=200," +
                            "cat-zoomies.legs=12",
                    }));
            Assert.Equal(3500, fast.SpeedDipSec);
            Assert.Equal(12, Plan(3, fast)
                .Legs.Count);
            // defaults persist as absence
            var def = PetBehaviorOverrides.Parse(
                new Dictionary<string, string>
                {
                    ["behavior_params"] =
                        "cat-zoomies.legs=6," +
                        "cat-zoomies.distance=100",
                });
            Assert.Empty(def.Params);
        }

        [Fact]
        public void RegistryExposesZoomiesParameters()
        {
            var act = PetBehaviors.ById(
                "cat-zoomies")!;
            var settings = PetBehaviorRegistry
                .SettingsFor(act,
                    new Dictionary<string, double>(),
                    new PetBehaviorOverrides());
            var keys = settings.Select(s => s.Key)
                .ToList();
            Assert.Contains("enabled", keys);
            Assert.Contains("probability", keys);
            Assert.Contains("distance", keys);
            Assert.Contains("legs", keys);
            Assert.Contains("speed", keys);
            var legs = settings.First(
                s => s.Key == "legs");
            Assert.Equal(6, legs.Value);
            Assert.Equal(2, legs.Min);
            Assert.Equal(12, legs.Max);
            Assert.Equal("", legs.Unit);
            Assert.Equal(1, legs.Step);
            // speed/legs/path are declared act
            // params since slice 6 part 2: generic
            // declared-param editor shape, sampled
            // per act at default
            Assert.Contains("path", keys);
            var speed = settings.First(
                s => s.Key == "speed");
            Assert.Equal(100, speed.Value);
            Assert.Contains("declared",
                speed.Help);
            // other acts do not grow the params
            var loaf = PetBehaviorRegistry
                .SettingsFor(
                    PetBehaviors.ById("cat-loaf")!,
                    new Dictionary<string, double>(),
                    new PetBehaviorOverrides());
            Assert.DoesNotContain(loaf,
                s => s.Key == "distance");
            // fuzzy search surfaces the field
            var rows = PetBehaviorRegistry.Search(
                new Dictionary<string, double>(),
                new PetBehaviorOverrides(),
                "cat-zoomies.distance");
            Assert.Contains(rows, r => r.IsSetting &&
                r.Setting!.Id ==
                    "cat-zoomies.distance");
        }

        [Fact]
        public void DistanceParameterScalesLegs()
        {
            double MedianTotal(double dist)
            {
                var totals = new List<double>();
                for (var seed = 0; seed < 40; seed++)
                    totals.Add(Plan(seed,
                        new PetZoomiesParams
                        {
                            DistancePct = dist,
                        }).TotalLength);
                totals.Sort();
                return totals[totals.Count / 2];
            }
            Assert.True(MedianTotal(250) >
                MedianTotal(25) * 1.8);
        }

        [Fact]
        public void WallFlipPoseClimbAndReversal()
        {
            // east into the right wall, back west
            var climb = PetWallFlip.Pose(
                PetWallFlip.ClimbFrac,
                PetWallSide.Right, 0, Math.PI);
            // vertical wall climb pose: heading up
            Assert.Equal(-Math.PI / 2,
                climb.Heading, 3);
            Assert.Equal(1, climb.Climb, 3);
            Assert.Equal(0, climb.RotationDeg, 3);

            var mid = PetWallFlip.Pose(
                PetWallFlip.ClimbFrac +
                (1 - PetWallFlip.ClimbFrac) / 2,
                PetWallSide.Right, 0, Math.PI);
            Assert.Equal(-180, mid.RotationDeg, 1);

            var land = PetWallFlip.Pose(1,
                PetWallSide.Right, 0, Math.PI);
            Assert.Equal(-360, land.RotationDeg, 3);
            Assert.Equal(0, land.Climb, 3);
            // heading reversed: outbound west
            Assert.True(Math.Cos(land.Heading) <
                -0.99);
            // left wall flips the other way
            var left = PetWallFlip.Pose(1,
                PetWallSide.Left, Math.PI, 0);
            Assert.Equal(360, left.RotationDeg, 3);
            Assert.True(Math.Cos(left.Heading) >
                0.99);
            Assert.Equal(-Math.PI / 2,
                PetWallFlip.ClimbHeading(
                    PetWallSide.Left, Math.PI), 3);
        }

        [Fact]
        public void RunnerClimbsFlipsAndAdvances()
        {
            var plan = new PetZoomiesPlan
            {
                Left = 90, Top = 90, Right = 1830,
                Bottom = 950, Diagonal = 2180,
                Legs = new List<PetZoomiesLeg>
                {
                    new PetZoomiesLeg
                    {
                        FromX = 960, FromY = 520,
                        ToX = 1830, ToY = 520,
                        Heading = 0,
                        Wall = PetWallSide.Right,
                    },
                    new PetZoomiesLeg
                    {
                        FromX = 1830, FromY = 520,
                        ToX = 200, ToY = 300,
                        Heading = Math.PI,
                    },
                },
            };
            var run = new PetZoomiesRun(plan,
                new PetZoomiesParams(), 180);
            // arrive at the wall: climb starts,
            // heading override goes vertical
            run.Desired(1830, 520, 0.016);
            var sawClimb = false;
            var maxRot = 0.0;
            for (var i = 0; i < 80 &&
                     run.LegIndex == 0; i++)
            {
                run.Desired(1830, 520, 1.0 / 60);
                if (run.HeadingOverride is double h &&
                    Math.Abs(h + Math.PI / 2) < 0.2)
                    sawClimb = true;
                maxRot = Math.Max(maxRot,
                    Math.Abs(run.RotationDeg));
            }
            Assert.True(sawClimb);
            Assert.True(maxRot > 180,
                "maxRot " + maxRot);
            Assert.Equal(1, run.LegIndex);
            Assert.Equal(0, run.RotationDeg);
            Assert.Null(run.HeadingOverride);
            // final leg arrival finishes the run
            run.Desired(200, 300, 0.016);
            Assert.True(run.Done);
        }

        [Fact]
        public void OrbitGlyphsDifferPerSlotAndReshuffle()
        {
            const string ramp = " .:-=+*#%@";
            var epoch = PetOrbitGlyphs.EpochFor(
                100, 3);
            var glyphs = PetOrbitGlyphs.Glyphs(
                8, ramp, epoch);
            Assert.Equal(8, glyphs.Count);
            Assert.Equal(8, glyphs.Distinct()
                .Count());
            Assert.DoesNotContain(" ", glyphs);
            // deterministic within an epoch
            Assert.Equal(glyphs, PetOrbitGlyphs
                .Glyphs(8, ramp, epoch));
            // reshuffle on act epoch and on time
            var nextAct = PetOrbitGlyphs.Glyphs(8,
                ramp, PetOrbitGlyphs.EpochFor(
                    100, 4));
            var later = PetOrbitGlyphs.Glyphs(8,
                ramp, PetOrbitGlyphs.EpochFor(
                    100 + 1200, 3));
            Assert.NotEqual(glyphs, nextAct);
            Assert.NotEqual(glyphs, later);
            // pool smaller than slots: no adjacent
            // repeat across the seam
            var many = PetOrbitGlyphs.Glyphs(12,
                " *#", epoch);
            for (var i = 1; i < many.Count; i++)
                Assert.NotEqual(many[i - 1],
                    many[i]);
        }
    }
}
