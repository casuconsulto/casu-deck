using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.pet toy follow-up (oz dec 19 14:26 cst):
    // carry state machine (seek/pickup/carry/drop),
    // user-grab + poke + exclusive drops, shrink
    // floor / expand on use, editor-0 disables carry,
    // probability sampling bounds. shell wiring
    // (cursor/home arrival, drag release) is in
    // PetWindow; everything decidable pure is here.
    public class PetToyCarryTests
    {
        [Fact]
        public void CarrySeekPickupDropNearMouse()
        {
            var carry = new PetToyCarry();
            Assert.Equal(PetToyCarryPhase.None,
                carry.Phase);
            // sampled act sends him to fetch it; a
            // second seek while active is refused
            Assert.True(carry.BeginSeek(20));
            Assert.True(carry.Seeking);
            Assert.False(carry.BeginSeek(20));
            // outcome sampled mouse-only weights
            var outcome = PetToyCarry.PickOutcome(
                0.5, 45, 0, 0);
            Assert.Equal(PetToyDropOutcome.Mouse,
                outcome);
            Assert.True(carry.Pickup(outcome, 10));
            Assert.True(carry.Carrying);
            Assert.False(carry.Pickup(outcome, 10));
            // arrival drop not armed at pickup instant
            // (catch may start near the mouse), armed
            // after a quarter of the carry
            Assert.False(carry.ArrivalArmed);
            Assert.False(carry.StepTimers(2.5));
            Assert.True(carry.ArrivalArmed);
            // carried toy springs to the mouth anchor
            var toy = new PetToy
            {
                X = 100, Y = 500, Visible = true,
                Radius = 28,
            };
            var bounds = new PetRect(0, 0, 1600, 900);
            for (var i = 0; i < 180; i++)
                carry.StepCarried(toy, 800, 400, 150,
                    200, 1.0 / 60, bounds);
            var (ax, ay) = carry.Anchor(800, 400, 150);
            Assert.InRange(Math.Abs(toy.X - ax), 0, 6);
            Assert.InRange(Math.Abs(toy.Y - ay), 0, 6);
            Assert.Equal(1, carry.Facing);
            // planned drop ends the state
            Assert.Equal(PetToyCarryPhase.Carrying,
                carry.Release());
            Assert.False(carry.Active);
        }

        [Fact]
        public void CarryLagSwingAndFacingFlip()
        {
            var carry = new PetToyCarry();
            carry.Pickup(PetToyDropOutcome.Wander, 20);
            var toy = new PetToy
            {
                X = 860, Y = 445, Visible = true,
                Radius = 28,
            };
            var bounds = new PetRect(0, 0, 1600, 900);
            // pet bolts left: toy lags behind the new
            // anchor instead of teleporting with him
            carry.StepCarried(toy, 400, 400, 150,
                -600, 1.0 / 60, bounds);
            Assert.Equal(-1, carry.Facing);
            var (ax, _) = carry.Anchor(400, 400, 150);
            Assert.True(toy.X > ax + 100,
                "lag, not glue: toy=" + toy.X +
                " anchor=" + ax);
            // settles at the anchor, inside bounds
            for (var i = 0; i < 300; i++)
                carry.StepCarried(toy, 400, 400, 150,
                    -600, 1.0 / 60, bounds);
            Assert.InRange(Math.Abs(toy.X - ax), 0, 6);
            Assert.InRange(toy.X, 28, 1600 - 28);
            Assert.InRange(toy.Y, 28, 900 - 28);
        }

        [Fact]
        public void CarryClockAndSeekTimeoutExpire()
        {
            var carry = new PetToyCarry();
            carry.BeginSeek(20);
            Assert.False(carry.StepTimers(19));
            Assert.True(carry.StepTimers(1.5));
            // shell cancels the seek: drops nothing
            Assert.Equal(PetToyCarryPhase.Seeking,
                carry.Release());
            carry.Pickup(PetToyDropOutcome.Home, 8);
            Assert.False(carry.StepTimers(7));
            Assert.True(carry.StepTimers(1.5));
        }

        [Fact]
        public void UserGrabReleaseAndPokeDropChance()
        {
            // shell DragStarted calls Release: user
            // wins immediately, from either phase
            var carry = new PetToyCarry();
            carry.Pickup(PetToyDropOutcome.Mouse, 15);
            Assert.Equal(PetToyCarryPhase.Carrying,
                carry.Release());
            Assert.False(carry.Active);
            carry.BeginSeek(20);
            Assert.Equal(PetToyCarryPhase.Seeking,
                carry.Release());
            // poke drop probability bounds
            Assert.Equal(0,
                PetToyCarry.PokeDropChance(0));
            Assert.Equal(0.5,
                PetToyCarry.PokeDropChance(50));
            Assert.Equal(1,
                PetToyCarry.PokeDropChance(250));
            Assert.Equal(0,
                PetToyCarry.PokeDropChance(-10));
        }

        [Fact]
        public void ExclusiveActsDropToyFirst()
        {
            foreach (var id in new[]
                     {
                         "explode-idle", "scatter",
                         "nap", "melt-reform",
                     })
                Assert.True(PetToyCarry.ShouldDropFor(
                    PetBehaviors.ById(id)!), id);
            foreach (var id in new[]
                     {
                         "hop-burst", "spin", "toy-fling",
                         "toy-carry", "glyph-heart",
                     })
                Assert.False(PetToyCarry.ShouldDropFor(
                    PetBehaviors.ById(id)!), id);
        }

        [Fact]
        public void EditorZeroDisablesCarryEverywhere()
        {
            // after-catch: editor 0 = never, even at
            // base 100 with a wired battery
            var wired = new BatteryParams
            { Energy = 1, Pace = 1 };
            Assert.Equal(0, PetToyCarry.AfterCatchChance(
                100, 0, wired));
            // sampled pool: toy-carry=0 never sampled,
            // idle ungated included; weight persists
            // through the editor csv round-trip
            var parsed = PetSettingsResolver
                .ParseActionWeights("toy-carry=0");
            Assert.Equal(0, parsed["toy-carry"]);
            Assert.Contains("toy-carry=0",
                PetSettingsResolver
                    .FormatActionWeights(parsed));
            for (var i = 0; i < 400; i++)
            {
                var act = PetBehaviors.Sample(
                    new PetSampleContext
                    {
                        Trigger = "idle", Clicks = 0,
                        Page = "hub",
                        IgnoreMinClicks = true,
                        NowMs = 10_000_000,
                        Weights = parsed,
                    }, () => i / 400.0);
                Assert.NotEqual("toy-carry", act?.Id);
            }
            // and it is in the pool when not disabled:
            // editor slider exists because the registry
            // entry does (51 entries, invented flag)
            var entry = PetBehaviors.ById("toy-carry");
            Assert.NotNull(entry);
            Assert.True(entry!.Invented);
            Assert.Contains("idle", entry.Triggers);
        }

        [Fact]
        public void CarryProbabilitySamplingBounds()
        {
            var neutral = new BatteryParams();
            Assert.Equal(0.45,
                PetToyCarry.AfterCatchChance(
                    45, 100, neutral), 6);
            // editor scales, battery tilts, all bounded
            Assert.True(PetToyCarry.AfterCatchChance(
                    45, 300, neutral) >
                PetToyCarry.AfterCatchChance(
                    45, 100, neutral));
            var droopy = new BatteryParams
            { Energy = 0.1, Droop = 1 };
            Assert.True(PetToyCarry.AfterCatchChance(
                    45, 100, droopy) <
                PetToyCarry.AfterCatchChance(
                    45, 100, neutral));
            Assert.InRange(PetToyCarry.AfterCatchChance(
                100, 300,
                new BatteryParams
                { Energy = 1, Pace = 1 }), 0, 1);
            Assert.InRange(PetToyCarry.AfterCatchChance(
                -50, 100, droopy), 0, 1);
            // outcome weights normalize; boundaries and
            // the all-zero wander fallback
            Assert.Equal(PetToyDropOutcome.Mouse,
                PetToyCarry.PickOutcome(0, 45, 25, 30));
            Assert.Equal(PetToyDropOutcome.Home,
                PetToyCarry.PickOutcome(
                    0.5, 45, 25, 30));
            Assert.Equal(PetToyDropOutcome.Wander,
                PetToyCarry.PickOutcome(
                    0.99, 45, 25, 30));
            Assert.Equal(PetToyDropOutcome.Wander,
                PetToyCarry.PickOutcome(0.1, 0, 0, 0));
            // duration inside the config range, swapped
            // bounds included
            Assert.Equal(8, PetToyCarry.CarryDuration(
                0, 8, 22));
            Assert.Equal(22, PetToyCarry.CarryDuration(
                1, 8, 22));
            Assert.InRange(PetToyCarry.CarryDuration(
                0.5, 22, 8), 8, 22);
        }

        [Fact]
        public void ToyShrinksToFloorAndExpandsOnUse()
        {
            var scale = new PetToyScale();
            Assert.Equal(1, scale.Scale(40));
            // grace: 90s unused, still full size
            for (var i = 0; i < 90; i++)
                scale.Step(1, 40, 90, 180, 0.8,
                    false, false);
            Assert.Equal(1, scale.Scale(40), 3);
            // shrink window: halfway-ish, monotonic
            var prev = 1.0;
            for (var i = 0; i < 90; i++)
            {
                scale.Step(1, 40, 90, 180, 0.8,
                    false, false);
                Assert.True(scale.Scale(40) <= prev);
                prev = scale.Scale(40);
            }
            Assert.InRange(scale.Scale(40), 0.55, 0.85);
            // floor after the full window, never below
            for (var i = 0; i < 200; i++)
                scale.Step(1, 40, 90, 180, 0.8,
                    false, false);
            Assert.Equal(0.40, scale.Scale(40), 3);
            // use (grab/throw/chase/carry/recall all
            // call Use): expands back over 0.8s
            scale.Use();
            scale.Step(0.4, 40, 90, 180, 0.8,
                false, false);
            Assert.InRange(scale.Scale(40), 0.45, 0.95);
            scale.Step(0.5, 40, 90, 180, 0.8,
                false, false);
            Assert.Equal(1, scale.Scale(40), 3);
            // in-use holds full size indefinitely
            for (var i = 0; i < 600; i++)
                scale.Step(1, 40, 90, 180, 0.8,
                    false, true);
            Assert.Equal(1, scale.Scale(40), 3);
            // floor 100 = shrink disabled by config
            var off = new PetToyScale();
            for (var i = 0; i < 600; i++)
                off.Step(1, 100, 90, 180, 0.8,
                    false, false);
            Assert.Equal(1, off.Scale(100), 3);
        }

        [Fact]
        public void ToyShrinkReducedMotionInstant()
        {
            var scale = new PetToyScale();
            // one step past grace+window: at floor,
            // no easing, no pulse
            scale.Step(300, 40, 90, 180, 0.8,
                true, false);
            Assert.Equal(0.40, scale.Scale(40), 3);
            scale.Use();
            scale.Step(0.01, 40, 90, 180, 0.8,
                true, false);
            Assert.Equal(1, scale.Scale(40), 3);
        }

        [Fact]
        public void CarryShrinkSettingsDefaultsAndClamps()
        {
            var s = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            Assert.Equal(45, s.ToyCarryChance);
            Assert.Equal(8, s.ToyCarryMinSecs);
            Assert.Equal(22, s.ToyCarryMaxSecs);
            Assert.Equal(20, s.ToyCarrySeekSecs);
            Assert.Equal(45, s.ToyCarryDropMouseWeight);
            Assert.Equal(25, s.ToyCarryDropHomeWeight);
            Assert.Equal(30,
                s.ToyCarryDropWanderWeight);
            Assert.Equal(50,
                s.ToyCarryPokeDropProbability);
            Assert.Equal(40, s.ToyShrinkFloorPct);
            Assert.Equal(90, s.ToyShrinkAfterSecs);
            Assert.Equal(180, s.ToyShrinkSecs);
            Assert.Equal(800, s.ToyExpandMs);
            var clamped = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["toy_carry_chance"] = "999",
                    ["toy_shrink_floor_pct"] = "1",
                    ["toy_expand_ms"] = "-5",
                    ["toy_carry_min_secs"] = "30",
                    ["toy_carry_max_secs"] = "10",
                });
            Assert.Equal(100, clamped.ToyCarryChance);
            Assert.Equal(10, clamped.ToyShrinkFloorPct);
            Assert.Equal(0, clamped.ToyExpandMs);
            // swapped carry range normalized
            Assert.True(clamped.ToyCarryMaxSecs >=
                clamped.ToyCarryMinSecs);
            // clone carries the new keys (live-apply)
            var clone = s.Clone();
            clone.ToyCarryChance = 1;
            Assert.Equal(45, s.ToyCarryChance);
        }
    }
}
