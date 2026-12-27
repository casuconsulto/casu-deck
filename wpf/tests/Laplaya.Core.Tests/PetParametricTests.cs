using System;
using System.Collections.Generic;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Core.Tests
{
    // parametric acts slice 1 (oz dec 27 2026):
    // declared params, sampling, pinned/explicit
    // layers, bat-toy impulse by strength,
    // cursor-reactive bat gating.
    public class PetParametricTests
    {
        private static PetBehavior BatToy =>
            PetBehaviors.ById("bat-toy")!;

        [Fact]
        public void BatToyDeclaresStrengthAngle()
        {
            Assert.Equal(2, BatToy.Params.Length);
            Assert.Equal("strength",
                BatToy.Params[0].Key);
            Assert.Equal("angle",
                BatToy.Params[1].Key);
            PetActParams.ValidateSpecs(BatToy);
            // legacy id is gone as an act
            Assert.Null(PetBehaviors.ById(
                "cat-knock-toy"));
        }

        [Fact]
        public void SamplingFillsParamsInRange()
        {
            var lo = PetActParams.Resolve(BatToy,
                rng: () => 0);
            Assert.Equal(5, lo["strength"]);
            Assert.Equal(5, lo["angle"]);
            var hi = PetActParams.Resolve(BatToy,
                rng: () => 1);
            Assert.Equal(100, hi["strength"]);
            Assert.Equal(50, hi["angle"]);
            // no rng = defaults
            var dflt = PetActParams.Resolve(BatToy);
            Assert.Equal(50, dflt["strength"]);
            Assert.Equal(25, dflt["angle"]);
        }

        [Fact]
        public void PinnedBeatsSampledExplicitBeatsPinned()
        {
            var v = PetActParams.Resolve(BatToy,
                pinned: new Dictionary<string,
                    double> { ["strength"] = 10 },
                explicitParams:
                    new Dictionary<string, double>
                    {
                        ["strength"] = 90,
                    },
                rng: () => 0);
            Assert.Equal(90, v["strength"]);
            Assert.Equal(5, v["angle"]);
        }

        [Fact]
        public void BadParamsRefuseLoudly()
        {
            Assert.Throws<InvalidOperationException>(
                () => PetActParams.Resolve(BatToy,
                    explicitParams:
                        new Dictionary<string,
                            double>
                        {
                            ["strength"] = 101,
                        }));
            Assert.Throws<InvalidOperationException>(
                () => PetActParams.Resolve(BatToy,
                    explicitParams:
                        new Dictionary<string,
                            double>
                        {
                            ["velocity"] = 3,
                        }));
            var badKind = new PetBehavior
            {
                Id = "x",
                Params = new[]
                {
                    new PetParamSpec
                    {
                        Key = "k", Kind = "quaternion",
                        Min = 0, Max = 1,
                        Default = 0,
                    },
                },
            };
            Assert.Throws<InvalidOperationException>(
                () => PetActParams.ValidateSpecs(
                    badKind));
        }

        [Fact]
        public void BatToyImpulseScalesWithStrength()
        {
            var gentle = PetBatToy.Impulse(
                5, 25, 1);
            var full = PetBatToy.Impulse(
                100, 25, 1);
            Assert.True(gentle.Vx > 0 &&
                        gentle.Vx < 120,
                "barely-touch stays gentle: " +
                gentle.Vx);
            Assert.True(full.Vx > 700,
                "full send flies: " + full.Vx);
            Assert.True(full.Vy < gentle.Vy);
            // angle aims: steeper = more up,
            // less across; direction flips x
            var steep = PetBatToy.Impulse(
                80, 60, -1);
            var flat = PetBatToy.Impulse(
                80, 5, -1);
            Assert.True(steep.Vx < 0 &&
                        Math.Abs(steep.Vx) <
                        Math.Abs(flat.Vx));
            Assert.True(steep.Vy < flat.Vy);
            // windup pose scales too
            Assert.True(PetBatToy.Windup(100) >
                        PetBatToy.Windup(5));
        }

        [Fact]
        public void PreviewActionCarriesParams()
        {
            var action = PetPreview.ActionFor(
                "bat-toy", false,
                new Dictionary<string, double>
                {
                    ["strength"] = 90,
                    ["angle"] = 35,
                });
            Assert.True(PetPreview.TryParseAction(
                action, out var id, out var stack,
                out var parms));
            Assert.Equal("bat-toy", id);
            Assert.False(stack);
            Assert.Equal(90, parms["strength"]);
            Assert.Equal(35, parms["angle"]);
            // legacy dispatch id resolves
            Assert.True(PetPreview.TryParseAction(
                "pet-preview-act:cat-knock-toy",
                out var legacy, out _));
            Assert.Equal("bat-toy", legacy);
            Assert.Throws<InvalidOperationException>(
                () => PetActParams.ParseEncoded(
                    "strength"));
        }

        [Fact]
        public void BatCursorWeightFatter()
        {
            var bat = PetBehaviors.ById(
                "cat-bat-cursor")!;
            Assert.True(bat.Weight >= 2);
            Assert.True(bat.CooldownMs <= 60000);
        }

        private static PetCursorBatContext Near()
            => new()
            {
                CursorDistDip = 200,
                PetSizeDip = 160,
                CursorSpeedDipSec = 400,
                NowMs = 100000,
                LastReactiveMs = 0,
                Roll = 0.1,
            };

        [Fact]
        public void CursorBatFiresNearAndMoving()
        {
            Assert.True(PetCursorBat.Decide(Near()));
            var far = Near();
            far.CursorDistDip = 900;
            Assert.False(PetCursorBat.Decide(far));
            var still = Near();
            still.CursorSpeedDipSec = 10;
            Assert.False(PetCursorBat.Decide(still));
            var unlucky = Near();
            unlucky.Roll = 0.99;
            Assert.False(
                PetCursorBat.Decide(unlucky));
        }

        [Fact]
        public void CursorBatSuppressionGates()
        {
            foreach (var mutate in new Action<
                PetCursorBatContext>[]
            {
                c => c.MouseButtonDown = true,
                c => c.CeremonyActive = true,
                c => c.FullscreenHidden = true,
                c => c.WindowHidden = true,
                c => c.ReducedMotion = true,
                c => c.Enabled = false,
                c => c.AlreadyBatting = true,
                c => c.ExclusiveRunning = true,
                c => c.LastReactiveMs =
                    c.NowMs - 1000,
            })
            {
                var c = Near();
                mutate(c);
                Assert.False(PetCursorBat.Decide(c));
            }
            // rate limit expires
            var ok = Near();
            ok.LastReactiveMs =
                ok.NowMs - PetCursorBat.RateLimitMs;
            Assert.True(PetCursorBat.Decide(ok));
        }

        [Fact]
        public void ActInstanceCarriesParams()
        {
            var stack = new PetActStack();
            var inst = stack.Add(BatToy, 1000, 2200,
                new Dictionary<string, double>
                {
                    ["strength"] = 90,
                });
            Assert.NotNull(inst);
            Assert.Equal(90,
                inst!.Param("strength", 50));
            Assert.Equal(25,
                inst.Param("angle", 25));
        }
    }
}
