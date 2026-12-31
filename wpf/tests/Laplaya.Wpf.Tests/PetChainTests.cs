using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // parametric slice 2 (oz dec 27-28 2026):
    // chains + self-rally, contact batting,
    // cooldown-entry-only, visibility retune.
    public class PetChainTests
    {
        private static PetChainDef Rally() =>
            PetRegistryAdapter.ChainById("self-rally")!;

        [Fact]
        public void RegistryChainsParseAndValidate()
        {
            var ids = PetRegistryAdapter.Chains
                .Select(c => c.Id).ToArray();
            Assert.Contains("self-rally", ids);
            Assert.Contains("wind-down", ids);
            Assert.Contains("zoomie-lap", ids);
            var rally = Rally();
            Assert.Equal(3, rally.Steps.Count);
            Assert.Equal("bat-toy",
                rally.Steps[0].ActId);
            Assert.Equal("intercept",
                rally.Steps[1].Travel);
            Assert.Equal(1, rally.LoopFrom);
        }

        [Fact]
        public void RallyLoopsExchangesAndEnds()
        {
            var run = new PetChainRunner(Rally(),
                new Dictionary<string, double>
                    { ["exchanges"] = 3 });
            run.Start(0);
            // bat -> stalk -> bat -> stalk -> bat
            var seen = new List<string>();
            var now = 0L;
            for (var i = 0; i < 10 && run.Running;
                 i++)
            {
                seen.Add(run.Current!.ActId);
                now += 1000;
                var tick = run.Tick(
                    new PetChainContext
                    {
                        NowMs = now,
                        StepActRunning = false,
                        ToyVisible = true,
                        ToySettled = true,
                        PetSizeDip = 160,
                    });
                if (tick == PetChainTick.Done)
                    break;
                Assert.Equal(
                    PetChainTick.StartStep, tick);
            }
            Assert.Equal(
                new[]
                {
                    "bat-toy", "cat-stare", "bat-toy",
                    "cat-stare", "bat-toy",
                }, seen);
            Assert.False(run.Running);
        }

        [Fact]
        public void SecondBatFiresInsideActCooldown()
        {
            // cooldowns gate sampling entry only
            // (oz dec 28): chain steps never check
            // bat-toy's individual cooldown. sample
            // refuses bat-toy inside its cooldown;
            // the rally runner still advances to
            // its second bat step in that window.
            var bat = PetBehaviors.ById("bat-toy")!;
            Assert.True(bat.CooldownMs > 0);
            var ctx = new PetSampleContext
            {
                Trigger = "idle",
                IgnoreMinClicks = true,
                LastRun = new Dictionary<string,
                    long> { ["bat-toy"] = 1000 },
                NowMs = 1000 + bat.CooldownMs / 2,
                Disabled = PetBehaviors.All
                    .Where(b => b.Id != "bat-toy")
                    .Select(b => b.Id).ToArray(),
            };
            Assert.Null(PetBehaviors.Sample(ctx,
                () => 0.5));
            var run = new PetChainRunner(Rally(),
                new Dictionary<string, double>
                    { ["exchanges"] = 2 });
            run.Start(1000);
            run.Tick(new PetChainContext
            {
                NowMs = 2000, StepActRunning = false,
                ToyVisible = true, ToySettled = true,
            });
            var tick = run.Tick(new PetChainContext
            {
                NowMs = 3000, StepActRunning = false,
                ToyVisible = true, ToySettled = true,
            });
            Assert.Equal(PetChainTick.StartStep, tick);
            Assert.Equal("bat-toy",
                run.Current!.ActId);
        }

        [Fact]
        public void CancelImmediateVsBoundary()
        {
            var grab = new PetChainRunner(Rally());
            grab.Start(0);
            grab.Cancel("toy-grab", immediate: true);
            Assert.False(grab.Running);

            var poke = new PetChainRunner(Rally());
            poke.Start(0);
            poke.Cancel("poke", immediate: false);
            Assert.True(poke.Running);
            var tick = poke.Tick(
                new PetChainContext
                {
                    NowMs = 1000,
                    StepActRunning = false,
                    ToyVisible = true,
                    ToySettled = true,
                });
            Assert.Equal(PetChainTick.Cancelled,
                tick);
            Assert.False(poke.Running);
        }

        [Fact]
        public void WaitConditionsHold()
        {
            var run = new PetChainRunner(Rally());
            run.Start(0);
            // act still running: no advance
            Assert.Equal(PetChainTick.None,
                run.Tick(new PetChainContext
                {
                    NowMs = 500,
                    StepActRunning = true,
                }));
            // timer wait (zoomie-lap middle step)
            var lap = new PetChainRunner(
                PetRegistryAdapter.ChainById(
                    "zoomie-lap")!);
            lap.Start(0);
            lap.Tick(new PetChainContext
            {
                NowMs = 1000, StepActRunning = false,
            });
            Assert.Equal("timer", lap.Current!.Wait);
            Assert.Equal(PetChainTick.None,
                lap.Tick(new PetChainContext
                {
                    NowMs = 1100,
                    StepActRunning = true,
                }));
            Assert.Equal(PetChainTick.StartStep,
                lap.Tick(new PetChainContext
                {
                    NowMs = 1500,
                    StepActRunning = true,
                }));
        }

        [Fact]
        public void ChainSamplingGatesEntryOnly()
        {
            var chains = PetRegistryAdapter.Chains;
            // cooldown holds the chain out
            var held = PetChains.Sample(chains,
                "idle", null, PetForms.Cat,
                new Dictionary<string, long>
                {
                    ["self-rally"] = 0,
                    ["wind-down"] = 0,
                    ["zoomie-lap"] = 0,
                    ["ambush"] = 0,
                    ["perch-knock"] = 0,
                    ["morph-spell"] = 0,
                }, 1000, Array.Empty<string>(),
                new Dictionary<string, double>(),
                () => 0.5);
            Assert.Null(held);
            // disabled holds it out
            var dis = PetChains.Sample(chains,
                "idle", null, PetForms.Cat,
                new Dictionary<string, long>(),
                100000,
                new[] { "self-rally", "wind-down",
                    "zoomie-lap", "ambush",
                    "perch-knock", "morph-spell" },
                new Dictionary<string, double>(),
                () => 0.5);
            Assert.Null(dis);
            var pick = PetChains.Sample(chains,
                "idle", null, PetForms.Cat,
                new Dictionary<string, long>(),
                100000, Array.Empty<string>(),
                new Dictionary<string, double>(),
                () => 0.01);
            Assert.NotNull(pick);
        }

        [Fact]
        public void TrajectoryPredictionMatchesPhysics()
        {
            var bounds = new PetRect(0, 0, 1600, 900);
            var points = PetToyTrajectory.Predict(
                200, 800, 700, -500, 28, bounds);
            // simulate the real toy at frame dt and
            // compare against prediction at ~1s
            var toy = new PetToy
            {
                X = 200, Y = 800, Vx = 700,
                Vy = -500, Radius = 28,
                Visible = true,
            };
            for (var t = 0.0; t < 1.0; t += 1.0 / 60)
                toy.Step(1.0 / 60, bounds);
            var pred = points.OrderBy(p =>
                Math.Abs(p.T - 1.0)).First();
            Assert.True(Math.Abs(pred.X - toy.X) < 25,
                $"pred {pred.X} vs toy {toy.X}");
            Assert.True(Math.Abs(pred.Y - toy.Y) < 25,
                $"pred {pred.Y} vs toy {toy.Y}");
            // intercept is reachable-ish and ahead
            var (ix, iy, it) = PetToyTrajectory
                .Intercept(200, 800, 640, points);
            Assert.True(it > 0);
            Assert.True(ix > 200);
        }

        [Fact]
        public void ContactOnlyOnCollision()
        {
            // paw far from toy: no contact
            var (px, py) = PetBatContact.PawAt(
                0.6, 80, 0, 0, 100, 1);
            Assert.Null(PetBatContact.ContactQuality(
                px, py, 500, 500, 28, 100));
            // toy at paw: centre contact, full-ish
            var q = PetBatContact.ContactQuality(
                px, py, px, py, 28, 100);
            Assert.NotNull(q);
            Assert.True(q!.Value > 0.95);
            // glancing: partial quality, weaker and
            // deflected impulse vs centre
            var gq = PetBatContact.ContactQuality(
                px, py, px + 38, py, 28, 100);
            Assert.NotNull(gq);
            Assert.True(gq!.Value < q.Value);
            var centre = PetBatContact.Impulse(
                80, 25, 1, q.Value, 1);
            var glance = PetBatContact.Impulse(
                80, 25, 1, gq.Value, 1);
            var cs = Math.Sqrt(centre.Vx * centre.Vx +
                centre.Vy * centre.Vy);
            var gs = Math.Sqrt(glance.Vx * glance.Vx +
                glance.Vy * glance.Vy);
            Assert.True(gs < cs);
            // whiff: swing arc never reaches a toy
            // parked far away, any progress
            for (var p = PetBatContact.SwingStart;
                 p <= PetBatContact.SwingEnd;
                 p += 0.02)
            {
                var (wx, wy) = PetBatContact.PawAt(
                    p, 80, 0, 0, 100, 1);
                Assert.Null(PetBatContact
                    .ContactQuality(wx, wy, -400,
                        -400, 28, 100));
            }
        }

        [Fact]
        public void VisibilityRetuneCapsCooldowns()
        {
            // oz dec 28 visibility budget: rarity by
            // weight, cooldowns anti-repeat only
            foreach (var a in PetRegistryAdapter.All)
            {
                var cap = a.Id is "nap" or "cat-loaf"
                        or "cat-sleep-curl"
                        or "cat-perch"
                        or "examine-content" ||
                    a.Kind.StartsWith("viz-")
                    ? 60000 : 45000;
                Assert.True(a.CooldownMs <= cap,
                    a.Id + " cooldown " +
                    a.CooldownMs + " > " + cap);
            }
            var bat = PetRegistryAdapter
                .ById("bat-toy")!;
            Assert.True(bat.Weight >= 2.0);
            Assert.True(bat.CooldownMs <= 45000);
            var cursor = PetRegistryAdapter
                .ById("cat-bat-cursor")!;
            Assert.True(cursor.Weight >= 2.5);
        }

        [Fact]
        public void PreviewDispatchAcceptsChains()
        {
            Assert.True(PetPreview.TryParseAction(
                "pet-preview-act:self-rally" +
                "?exchanges=4",
                out var id, out _, out var parms));
            Assert.Equal("self-rally", id);
            Assert.Equal(4, parms["exchanges"]);
            var entries = PetPreview.Entries(null);
            Assert.Contains(entries,
                e => e.Behavior.Id == "self-rally" &&
                     e.Category == "chain");
        }

        [Fact]
        public void IdlePoolRunsWhileFloating()
        {
            // follow/wander: floating=true must not
            // empty the idle pool (dec 28 visibility)
            var act = PetBehaviors.Sample(
                new PetSampleContext
                {
                    Trigger = "idle",
                    OutOfCage = true,
                    IgnoreMinClicks = true,
                    Form = PetForms.Cat,
                }, () => 0.5);
            Assert.NotNull(act);
            Assert.False(act!.OutOfCage);
        }

        [Fact]
        public void WindDownEntryByBattery()
        {
            Assert.Equal(0, PetChains.WindDownEntry(
                new BatteryParams { Droop = 0.1 }));
            Assert.Equal(1, PetChains.WindDownEntry(
                new BatteryParams { Droop = 0.6 }));
            Assert.Equal(2, PetChains.WindDownEntry(
                new BatteryParams { Droop = 0.9 }));
        }
    }
}
