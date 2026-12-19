using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.pet slice 2: explode plan/step ported from
    // web pet.js, jet emission physics + panes, toy,
    // act stacking, idle ungating (oz dec 19 rulings).
    public class PetSlice2Tests
    {
        private static Func<double> Rng(int seed)
        {
            var r = new Random(seed);
            return r.NextDouble;
        }

        private static List<PetFrameGlyph> Glyphs() =>
            new()
            {
                new() { Ch = "@", Dx = 0, Dy = 0,
                    FontPx = 8 },
                new() { Ch = "#", Dx = 40, Dy = 0,
                    FontPx = 8 },
                new() { Ch = "*", Dx = -30, Dy = 25,
                    FontPx = 8 },
                new() { Ch = "+", Dx = 10, Dy = -45,
                    FontPx = 8 },
            };

        [Fact]
        public void ExplodePlanStartsAtFrameSlotsAtDest()
        {
            var view = new PetRect(0, 0, 1600, 900);
            var parts = PetExplode.Plan(200, 200,
                1200, 600, view, Glyphs(), Rng(7));
            Assert.Equal(4, parts.Count);
            // starts exactly where drawn (no fade seam:
            // first particle frame is the body frame)
            Assert.Equal(240, parts[1].X);
            Assert.Equal(200, parts[1].Y);
            // slots = destination + same offset
            Assert.Equal(1240, parts[1].SlotX);
            Assert.Equal(600, parts[1].SlotY);
            Assert.Equal(1170, parts[2].SlotX);
            Assert.Equal(625, parts[2].SlotY);
            // radial outflow: glyph right of centre
            // bursts generally rightward, speed > 0
            Assert.True(parts[1].Vx > 0);
            Assert.All(parts, p =>
                Assert.True(Math.Sqrt(p.Vx * p.Vx +
                    p.Vy * p.Vy) > 100));
            Assert.All(parts, p =>
                Assert.InRange(p.ConvergeAt, 0.7, 1.55));
        }

        [Fact]
        public void ExplodeStepScattersThenLandsNoFade()
        {
            var view = new PetRect(100, 50, 1600, 900);
            var parts = PetExplode.Plan(300, 300,
                1300, 700, view, Glyphs(), Rng(11));
            var startX = parts[1].X;
            var t = 0.0;
            var moved = false;
            // simulate the 3400ms registry duration
            for (var i = 0; i < 3400 / 16; i++)
            {
                t += 0.016;
                foreach (var p in parts)
                {
                    PetExplode.Step(p, t, 0.016, view);
                    // alpha never touched: no fade seam
                    Assert.Equal(1, p.Alpha);
                    Assert.InRange(p.X, view.X + 5,
                        view.Right - 5);
                    Assert.InRange(p.Y, view.Y + 5,
                        view.Bottom - 5);
                }
                if (Math.Abs(parts[1].X - startX) > 80)
                    moved = true;
            }
            Assert.True(moved, "glyphs scatter");
            Assert.All(parts, p =>
            {
                Assert.True(p.Landed);
                Assert.Equal(p.SlotX, p.X);
                Assert.Equal(p.SlotY, p.Y);
                Assert.Equal(0, p.Rot);
            });
        }

        [Fact]
        public void ExplodeDestinationElsewhereInBounds()
        {
            var view = new PetRect(1920, 0, 1600, 900);
            for (var seed = 0; seed < 20; seed++)
            {
                var (x, y) = PetExplode.Destination(
                    2400, 450, view, 150, Rng(seed));
                Assert.InRange(x, view.X + 80,
                    view.Right - 80);
                Assert.InRange(y, view.Y + 80,
                    view.Bottom - 80);
                var d = Math.Sqrt(
                    Math.Pow(x - 2400, 2) +
                    Math.Pow(y - 450, 2));
                Assert.True(d > 200,
                    "genuinely elsewhere, seed " + seed);
            }
        }

        [Fact]
        public void EmissionCapsAndShedding()
        {
            // rate cap 80/s at density 100
            Assert.Equal(80, PetMotion.EmissionRate(
                100, 100, 16, 3));
            // below threshold = nothing; density 0 = off
            Assert.Equal(0, PetMotion.EmissionRate(
                3, 100, 16, 3));
            Assert.Equal(0, PetMotion.EmissionRate(
                100, 0, 16, 3));
            // adaptive shedding: >25ms half, >40 quarter
            var full = PetMotion.EmissionRate(
                10, 100, 16, 3);
            Assert.Equal(full / 2, PetMotion
                .EmissionRate(10, 100, 30, 3), 6);
            Assert.Equal(full / 4, PetMotion
                .EmissionRate(10, 100, 50, 3), 6);
            // ordinary chase speed visibly sheds at
            // desktop defaults (density 100, thr 3)
            Assert.True(PetMotion.EmissionRate(
                8, 100, 16, 3) >= 30);
            Assert.Equal(90, PetMotion.EmissionCap);
        }

        [Fact]
        public void EmissionStepGravityBounceAndCull()
        {
            var view = new PetRect(0, 0, 1000, 800);
            // gravity pulls down, life ticks out
            var p = new EmissionParticle
            { X = 500, Y = 100, Vx = 0, Vy = 0, Life = 1 };
            Assert.True(PetEmission.Step(p, 0.1, view,
                null, "bounce"));
            Assert.True(p.Vy > 0 && p.Y > 100);
            p.Life = 0.01;
            Assert.False(PetEmission.Step(p, 0.1, view,
                null, "bounce"));
            // bounce off work-area floor
            var q = new EmissionParticle
            { X = 500, Y = 795, Vx = 10, Vy = 300,
              Life = 2, FontPx = 12 };
            PetEmission.Step(q, 0.05, view, null,
                "bounce");
            Assert.True(q.Y <= 800 - 4);
            Assert.True(q.Vy < 0);
            // off mode: culled leaving bounds
            var r = new EmissionParticle
            { X = -100, Y = 100, Vx = -10, Vy = 0,
              Life = 2 };
            Assert.False(PetEmission.Step(r, 0.016,
                view, null, "off"));
        }

        [Fact]
        public void EmissionPaneBounceInnermostPassThrough()
        {
            var view = new PetRect(0, 0, 1600, 900);
            var wrapper = new PhysicsRect
            { Id = 1, X = 0, Y = 0, W = 1600, H = 900 };
            var card = new PhysicsRect
            { Id = 2, X = 400, Y = 300, W = 300, H = 200 };
            var other = new PhysicsRect
            { Id = 3, X = 1000, Y = 100, W = 300,
              H = 200 };
            // innermost wins: wrapper dropped
            var kept = PetEmission.SelectRects(
                new[] { wrapper, card, other });
            Assert.Equal(2, kept.Count);
            Assert.DoesNotContain(kept, b => b.Id == 1);
            // pass pane = smallest containing spawn
            Assert.Equal(2, PetEmission.PassPaneAt(
                kept, 500, 400));
            Assert.Null(PetEmission.PassPaneAt(
                kept, 100, 100));
            // glyph falling onto card top bounces + hit
            var p = new EmissionParticle
            { X = 550, Y = 290, Vx = 0, Vy = 400,
              Life = 2, FontPx = 12 };
            PetEmission.Step(p, 0.05, view, kept,
                "full");
            Assert.NotNull(p.Hit);
            Assert.Equal(2, p.Hit!.Value.Id);
            Assert.True(p.Vy < 0);
            Assert.True(p.Y < 300);
            // pass-through: spawned over card, falls
            // through it until exit, no hit
            var q = new EmissionParticle
            { X = 550, Y = 350, Vx = 0, Vy = 100,
              Life = 2, FontPx = 12, PassId = 2 };
            PetEmission.Step(q, 0.05, view, kept,
                "bounce");
            Assert.Null(q.Hit);
            Assert.True(q.Y > 350);
        }

        [Fact]
        public void ToyPhysicsThrowBounceSettle()
        {
            var bounds = new PetRect(0, 0, 1600, 900);
            var toy = new PetToy
            {
                X = 200, Y = 200, Vx = 900, Vy = -500,
                Visible = true, Radius = 28,
            };
            var maxX = 0.0;
            for (var i = 0; i < 60 * 8; i++)
            {
                toy.Step(1.0 / 60, bounds);
                maxX = Math.Max(maxX, toy.X);
                Assert.InRange(toy.X, 28, 1600 - 28);
                Assert.InRange(toy.Y, 28, 900 - 28);
            }
            Assert.True(maxX > 600, "throw travels");
            Assert.Equal(0, toy.Vx);
            Assert.Equal(0, toy.Vy);
            Assert.Equal(900 - 28, toy.Y);
            Assert.False(toy.Moving);
            // drag = gaze priority regardless of speed
            toy.Dragging = true;
            Assert.True(toy.Moving);
        }

        [Fact]
        public void ToyChaseChanceKnobAndBatteryTilt()
        {
            var neutral = new BatteryParams();
            Assert.Equal(0.65, PetToy.ChaseChance(
                65, neutral), 6);
            Assert.Equal(0, PetToy.ChaseChance(
                0, neutral), 6);
            var droopy = new BatteryParams
            { Energy = 0.1, Droop = 1 };
            Assert.True(PetToy.ChaseChance(65, droopy) <
                PetToy.ChaseChance(65, neutral));
            var wired = new BatteryParams
            { Energy = 1, Pace = 1 };
            Assert.True(PetToy.ChaseChance(65, wired) >
                PetToy.ChaseChance(65, neutral));
        }

        [Fact]
        public void EditorPersistOnlyChangedAndZeroDisables()
        {
            // 100 pruned, unknown dropped, clamp 0-300
            var parsed = PetSettingsResolver
                .ParseActionWeights(
                    "nap=100,spin=0,bogus=10,hop-burst=450");
            Assert.False(parsed.ContainsKey("nap"));
            Assert.False(parsed.ContainsKey("bogus"));
            Assert.Equal(0, parsed["spin"]);
            Assert.Equal(300, parsed["hop-burst"]);
            var text = PetSettingsResolver
                .FormatActionWeights(parsed);
            Assert.DoesNotContain("nap", text);
            Assert.Contains("spin=0", text);
            // 0 disables in every sampled pool, even
            // ungated idle at clicks=0
            var ctx = new PetSampleContext
            {
                Trigger = "idle", Clicks = 0,
                IgnoreMinClicks = true,
                NowMs = 10_000_000,
                Weights = PetBehaviors.All.ToDictionary(
                    b => b.Id, b => 0.0),
            };
            Assert.Null(PetBehaviors.Sample(ctx,
                () => 0.5));
        }

        [Fact]
        public void IdlePoolUngatedAtZeroClicks()
        {
            // oz dec 19 ruling: autonomous pools ignore
            // minClicks. before: 4 effective (moon/nap/
            // chase/constellation; explode+hub inert).
            // after: 21 incl hub toy showoff scope.
            var idle = PetBehaviors.All.Where(b =>
                b.Triggers.Contains("idle") &&
                (b.Pages.Length == 0 ||
                 b.Pages.Contains("hub"))).ToList();
            Assert.True(idle.Count >= 18,
                "idle pool floor, got " + idle.Count);
            Assert.Contains(idle, b => b.Id == "spin");
            Assert.Contains(idle,
                b => b.Id == "toy-fling");
            Assert.Contains(idle,
                b => b.Id == "explode-idle");
            // sampler honours it at clicks=0
            var seen = new HashSet<string>();
            for (var i = 0; i < 400; i++)
            {
                var act = PetBehaviors.Sample(
                    new PetSampleContext
                    {
                        Trigger = "idle", Clicks = 0,
                        Page = "hub",
                        IgnoreMinClicks = true,
                        NowMs = 10_000_000,
                    }, Rng(i));
                if (act != null) seen.Add(act.Id);
            }
            Assert.True(seen.Count >= 12,
                "sampled variety " + seen.Count);
            // click pool keeps the ladder at clicks=0
            var clickSeen = new HashSet<string>();
            for (var i = 0; i < 200; i++)
            {
                var act = PetBehaviors.Sample(
                    new PetSampleContext
                    {
                        Trigger = "click", Clicks = 0,
                        NowMs = 10_000_000,
                    }, Rng(i + 999));
                if (act != null) clickSeen.Add(act.Id);
            }
            Assert.DoesNotContain("spin", clickSeen);
            Assert.DoesNotContain("toy-fling",
                clickSeen);
        }

        [Fact]
        public void IdleActRateSimulatedInBand()
        {
            // simulate 1h of 4s idle checks, neutral
            // battery, defaults, clicks=0, cooldowns +
            // act durations + exclude-last honoured.
            // stated band: mean gap 12-45s.
            var rng = Rng(42);
            var lastRun = new Dictionary<string, long>();
            var lastId = "";
            long busyUntil = 0;
            var acts = 0;
            var chase = 0;
            for (long now = 0; now < 3600_000;
                 now += 4000)
            {
                if (now < busyUntil) continue;
                if (rng() > PetMotion.IdleChance(
                        new BatteryParams(), 100))
                    continue;
                var act = PetBehaviors.Sample(
                    new PetSampleContext
                    {
                        Trigger = "idle", Clicks = 0,
                        Page = "hub",
                        IgnoreMinClicks = true,
                        Batt = new BatteryParams(),
                        LastRun = lastRun, NowMs = now,
                        Exclude = lastId,
                        Disabled = PetBehaviors
                            .DisabledBehaviors(
                                new PetSettings()),
                    }, rng);
                if (act == null) continue;
                acts++;
                if (act.Id == "zoom-chase") chase++;
                lastRun[act.Id] = now;
                lastId = act.Id;
                busyUntil = now + act.DurMs;
            }
            var meanGap = 3600.0 / acts;
            Assert.InRange(meanGap, 12, 45);
            Assert.True(chase < acts / 2,
                "chase no longer dominates: " + chase +
                "/" + acts);
        }

        [Fact]
        public void ActStackClickDuringActKeepsBoth()
        {
            var stack = new PetActStack { Cap = 5 };
            var hop = PetBehaviors.ById("hop-burst")!;
            var spin = PetBehaviors.ById("spin")!;
            stack.Add(hop, 0);
            // click during hop adds spin, hop survives
            stack.Add(spin, 400);
            Assert.Equal(2, stack.Count);
            Assert.Contains(stack.Acts,
                a => a.Behavior.Id == "hop-burst");
            Assert.Contains(stack.Acts,
                a => a.Behavior.Id == "spin");
            // composition: hop offset + spin rotation
            var t = PetActCompose.Compose(stack.Acts,
                700, 150, 0, 0);
            Assert.True(t.OffsetY < 0);
            Assert.True(t.RotateDeg > 0);
            // same act refreshes, never duplicates
            stack.Add(spin, 800);
            Assert.Equal(2, stack.Count);
            // expired drop out on their own clocks
            stack.Prune(800 + spin.DurMs + 1);
            Assert.Equal(0, stack.Count);
        }

        [Fact]
        public void ActStackCapEvictionAndExclusiveClears()
        {
            var stack = new PetActStack { Cap = 3 };
            foreach (var id in new[]
                     { "hop-burst", "wave",
                       "glyph-heart", "spin" })
                stack.Add(PetBehaviors.ById(id)!, 0);
            Assert.Equal(3, stack.Count);
            Assert.DoesNotContain(stack.Acts,
                a => a.Behavior.Id == "hop-burst");
            // exclusive clears the stack, runs alone
            stack.Add(PetBehaviors.ById("nap")!, 100);
            Assert.Equal(1, stack.Count);
            Assert.True(stack.HasExclusive);
            // non-exclusive refused during exclusive
            Assert.Null(stack.Add(
                PetBehaviors.ById("hop-burst")!, 200));
            Assert.Equal(1, stack.Count);
            // explode exclusive too
            stack.Add(PetBehaviors.ById(
                "explode-idle")!, 300);
            Assert.Equal(1, stack.Count);
            Assert.Equal("explode",
                stack.Acts[0].Behavior.Kind);
        }

        [Fact]
        public void Slice2SettingsDefaults()
        {
            var s = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            Assert.True(s.ToyEnabled);
            Assert.Equal(56, s.ToySizePx);
            Assert.Equal(65, s.ToyChaseProbability);
            Assert.Equal(90, s.ParticleCap);
            Assert.Equal(5, s.ActStackCap);
            // desktop jet threshold retune (web 5 read
            // as nothing on ordinary movement)
            Assert.Equal(3, s.GlyphEmissionThreshold);
            var clamped = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["toy_size_px"] = "999",
                    ["act_stack_cap"] = "0",
                });
            Assert.Equal(128, clamped.ToySizePx);
            Assert.Equal(1, clamped.ActStackCap);
        }
    }
}
