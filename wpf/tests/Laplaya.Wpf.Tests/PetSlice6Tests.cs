using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // slice 6 part 2 (oz dec 31 2026): pounce /
    // hide-peek / mirror / chase-tail / bonk,
    // fall = cat-fall + dignity (no duplicate),
    // parameterized zoomies/explode/orbit/echo/
    // barrel-roll/follow, ambush/perch-knock/
    // morph-spell chains, z-gait interpolation,
    // visibility budget sightings.
    public class PetSlice6Tests
    {
        private static PetBehavior Act(string id) =>
            PetRegistryAdapter.ById(id)!;

        [Fact]
        public void NewActsInRegistryWithParams()
        {
            foreach (var id in new[]
                {
                    "cat-pounce", "cat-hide-peek",
                    "cat-mirror", "cat-chase-tail",
                    "cat-bonk",
                })
            {
                var act = Act(id);
                Assert.Equal(id, act.Kind);
                Assert.True(act.Params.Length >= 2,
                    id);
                Assert.Contains("idle",
                    act.Triggers);
                // visibility budget: cooldown
                // anti-repeat only, capped 45s
                Assert.InRange(act.CooldownMs,
                    1, 45000);
                Assert.True(act.Weight >= 1.0, id);
                // fallback list carries it too
                Assert.NotNull(
                    PetBehaviors.ById(id));
            }
            // spec names resolve as aliases
            Assert.Equal("cat-pounce",
                PetRegistryAdapter.Resolve(
                    "pounce")!.Id);
            Assert.Equal("cat-fall",
                PetRegistryAdapter.Resolve(
                    "fall")!.Id);
            Assert.Equal("zoom-chase",
                PetRegistryAdapter.Resolve(
                    "follow")!.Id);
        }

        [Fact]
        public void FallIsCatFallParameterized()
        {
            // no duplicate fall act; cat-fall gains
            // dignity beside bounces
            Assert.Null(PetRegistryAdapter
                .ById("fall"));
            var keys = Act("cat-fall").Params
                .Select(p => p.Key).ToArray();
            Assert.Contains("bounces", keys);
            Assert.Contains("dignity", keys);
        }

        [Fact]
        public void ParameterizedExistingActs()
        {
            string[] Keys(string id) => Act(id)
                .Params.Select(p => p.Key)
                .ToArray();
            Assert.Contains("speed",
                Keys("cat-zoomies"));
            Assert.Contains("legs",
                Keys("cat-zoomies"));
            Assert.Contains("path",
                Keys("cat-zoomies"));
            Assert.Contains("depth",
                Keys("cat-zoomies"));
            foreach (var id in new[]
                { "explode-teleport",
                  "explode-idle" })
            {
                Assert.Contains("scatter", Keys(id));
                Assert.Contains("reassemble",
                    Keys(id));
                Assert.Contains("spin", Keys(id));
            }
            Assert.Contains("radius",
                Keys("orbit-loop"));
            Assert.Contains("revolutions",
                Keys("orbit-loop"));
            Assert.Contains("center",
                Keys("orbit-loop"));
            foreach (var id in new[]
                { "echo-ghost", "split-echo" })
            {
                Assert.Contains("delay", Keys(id));
                Assert.Contains("count", Keys(id));
                Assert.Contains("offset", Keys(id));
            }
            Assert.Contains("direction",
                Keys("barrel-roll"));
            Assert.Contains("travel",
                Keys("barrel-roll"));
            Assert.Contains("distance",
                Keys("zoom-chase"));
            Assert.Contains("spring",
                Keys("zoom-chase"));
        }

        [Fact]
        public void ParamsSamplePinDispatch()
        {
            var pounce = Act("cat-pounce");
            // sampled numeric in sample range
            var sampled = PetActParams.Resolve(
                pounce, rng: () => 0.5);
            Assert.InRange(sampled["arc"], 40, 130);
            Assert.InRange(sampled["miss"], 5, 40);
            // pinned beats sampled, explicit beats
            // pinned
            var pinned = PetActParams.Resolve(
                pounce,
                new Dictionary<string, double>
                    { ["arc"] = 100 },
                new Dictionary<string, double>
                    { ["arc"] = 150 },
                () => 0.5);
            Assert.Equal(150, pinned["arc"]);
            // choice dispatch exact, unknown refuses
            var strings = PetActParams
                .ResolveStrings(pounce, null,
                    new Dictionary<string, string>
                        { ["target"] = "toy" },
                    () => 0.5);
            Assert.Equal("toy", strings["target"]);
            Assert.Throws<InvalidOperationException>(
                () => PetActParams.ResolveStrings(
                    pounce, null,
                    new Dictionary<string, string>
                        { ["target"] = "moon" },
                    () => 0.5));
            // out-of-range numeric refuses loudly
            Assert.Throws<InvalidOperationException>(
                () => PetActParams.Resolve(pounce,
                    null,
                    new Dictionary<string, double>
                        { ["arc"] = 999 }));
        }

        [Fact]
        public void ChainsParseWithStringSteps()
        {
            var ambush = PetRegistryAdapter
                .ChainById("ambush")!;
            Assert.Equal("cat-hide-peek",
                ambush.Steps[0].ActId);
            Assert.Equal("cursor-near",
                ambush.Steps[0].Wait);
            Assert.Equal(7000,
                ambush.Steps[0].TimeoutMs);
            Assert.Equal("cat-pounce",
                ambush.Steps[1].ActId);
            Assert.Equal("cursor",
                ambush.Steps[1]
                    .StringParams["target"]);
            var perch = PetRegistryAdapter
                .ChainById("perch-knock")!;
            Assert.Equal(
                new[]
                {
                    "cat-perch", "bat-toy",
                    "dive-swoop", "toy-catch",
                },
                perch.Steps.Select(s => s.ActId)
                    .ToArray());
            var spell = PetRegistryAdapter
                .ChainById("morph-spell")!;
            Assert.Equal("o", spell.Steps[0]
                .StringParams["target"]);
            Assert.Equal("z", spell.Steps[1]
                .StringParams["target"]);
            // chain cooldowns entry-only, capped
            foreach (var c in new[]
                { ambush, perch, spell })
                Assert.InRange(c.CooldownMs,
                    1, 45000);
        }

        [Fact]
        public void AmbushWaitsForCursorThenTimesOut()
        {
            var ambush = PetRegistryAdapter
                .ChainById("ambush")!;
            var run = new PetChainRunner(ambush);
            run.Start(0);
            PetChainContext Ctx(long now,
                double cursorDist) => new()
            {
                NowMs = now,
                StepActRunning = true,
                CursorDistDip = cursorDist,
                PetSizeDip = 160,
            };
            // cursor far: peek holds
            Assert.Equal(PetChainTick.None,
                run.Tick(Ctx(2000, 900)));
            // cursor near but min hold not met
            Assert.Equal(PetChainTick.None,
                run.Tick(Ctx(300, 50)));
            // cursor near after hold: pounce step
            Assert.Equal(PetChainTick.StartStep,
                run.Tick(Ctx(2000, 50)));
            Assert.Equal("cat-pounce",
                run.Current!.ActId);
            // timeout path: fresh runner, cursor
            // never comes, timeout springs it
            var run2 = new PetChainRunner(ambush);
            run2.Start(0);
            Assert.Equal(PetChainTick.StartStep,
                run2.Tick(Ctx(8000, 900)));
        }

        [Fact]
        public void ChainStringParamValidation()
        {
            var bad = new PetChainDef
            {
                Id = "bad-spell",
                Weight = 1,
                Steps = new List<PetChainStep>
                {
                    new()
                    {
                        ActId = "glyph-heart",
                        StringParams =
                            new Dictionary<string,
                                string>
                            {
                                ["target"] = "q",
                            },
                    },
                },
            };
            Assert.Throws<InvalidOperationException>(
                () => PetChains.Validate(bad,
                    id => PetRegistryAdapter
                        .ById(id)));
        }

        [Fact]
        public void PouncePhasesArcAndMiss()
        {
            Assert.Equal("stalk",
                PetPounce.Phase(0.1));
            Assert.Equal("crouch",
                PetPounce.Phase(0.45));
            Assert.Equal("launch",
                PetPounce.Phase(0.65));
            Assert.Equal("land",
                PetPounce.Phase(0.9));
            Assert.Equal(0, PetPounce.ArcLift(
                0.4, 100));
            Assert.True(PetPounce.ArcLift(
                0.675, 160) >
                PetPounce.ArcLift(0.675, 40));
            Assert.True(PetPounce.Misses(40, 0.1));
            Assert.False(PetPounce.Misses(5, 0.5));
            var (ox, oy) = PetPounce.MissOffset(
                100, 0, 0);
            Assert.True(Math.Abs(ox) > 40);
        }

        [Fact]
        public void HidePeekMirrorChaseTailBonk()
        {
            // peek fraction: more peek, less tuck
            var (lx, _) = PetHidePeek.Offset(
                "left", 20, 0.5);
            var (lx2, _) = PetHidePeek.Offset(
                "left", 70, 0.5);
            Assert.True(lx < lx2 && lx2 < 0);
            Assert.Equal("left",
                PetHidePeek.NearestEdge(10, 300,
                    0, 0, 1000, 600));
            // mirror flip x inverts cursor delta
            var (mx, my) = PetMirror.Target(
                500, 300, 100, 100, 160, 130, "x");
            Assert.Equal(440, mx);
            Assert.Equal(330, my);
            Assert.Equal(1, PetMirror.LagAlpha(
                0, 0.016));
            Assert.True(PetMirror.LagAlpha(
                1200, 0.016) <
                PetMirror.LagAlpha(120, 0.016));
            // chase-tail circle radius/speed
            var (cx, cy) = PetChaseTail.Point(
                0, 0, 100, 80, 110, 0);
            Assert.Equal(80, cx);
            Assert.Equal(0, cy);
            Assert.True(PetChaseTail.Catches(
                45, 0.2));
            Assert.False(PetChaseTail.Catches(
                10, 0.5));
            // bonk contact + impulse scaling
            var (hx, hy) = PetBonk.HeadAt(
                0, 0, 100, 1, 0.55);
            Assert.NotNull(PetBonk.ContactQuality(
                hx, hy, hx, hy, 14, 100));
            Assert.Null(PetBonk.ContactQuality(
                hx, hy, hx + 400, hy, 14, 100));
            var soft = PetBonk.Impulse(10, 1, 1);
            var hard = PetBonk.Impulse(100, 1, 1);
            Assert.True(hard.Vx > soft.Vx * 2);
            Assert.True(PetBonk.Impulse(
                100, -1, 1).Vx < 0);
        }

        [Fact]
        public void GaitInterpolationByDirection()
        {
            var still = PetZGait.Weights(0, 0, 0);
            Assert.Equal(1, still.Lateral);
            var lat = PetZGait.Weights(300, 0, 0);
            Assert.Equal(1, lat.Lateral);
            var toward = PetZGait.Weights(
                0, 0, 300);
            Assert.Equal(1, toward.Toward);
            var away = PetZGait.Weights(0, 0, -300);
            Assert.Equal(1, away.Away);
            // diagonal approach blends, sums to 1
            var diag = PetZGait.Weights(
                200, 0, 200);
            Assert.Equal(1, diag.Lateral +
                diag.Toward + diag.Away, 6);
            Assert.InRange(diag.Toward, 0.4, 0.6);
            // pose: toward taller than away
            var pToward = PetZGait.Pose(0, 1, 0, 0);
            var pAway = PetZGait.Pose(0, 0, 1, 0);
            Assert.True(pToward.ScaleY >
                pAway.ScaleY);
            var pDiag = PetZGait.Pose(
                diag.Lateral, diag.Toward,
                diag.Away, 0);
            Assert.InRange(pDiag.ScaleY,
                pAway.ScaleY, pToward.ScaleY);
        }

        [Fact]
        public void ComposeNewAndParameterizedActs()
        {
            PetActInstance Inst(string id,
                Dictionary<string, double>? p = null,
                Dictionary<string, string>? sp =
                    null) => new()
            {
                Behavior = Act(id),
                StartMs = 0,
                DurMs = 1000,
                Params = p ??
                    new Dictionary<string,
                        double>(),
                StringParams = sp ??
                    new Dictionary<string,
                        string>(),
            };
            // barrel-roll direction/revolutions
            var right = PetActCompose.Compose(
                new[]
                {
                    Inst("barrel-roll",
                        new() { ["revolutions"] = 2,
                                ["travel"] = 100 },
                        new() { ["direction"] =
                            "right" }),
                }, 500, 160, 0, 0);
            var left = PetActCompose.Compose(
                new[]
                {
                    Inst("barrel-roll",
                        new() { ["revolutions"] = 2,
                                ["travel"] = 100 },
                        new() { ["direction"] =
                            "left" }),
                }, 500, 160, 0, 0);
            Assert.Equal(360, right.RotateDeg);
            Assert.Equal(-360, left.RotateDeg);
            Assert.True(right.OffsetX > 0 &&
                left.OffsetX < 0);
            // orbit radius scales offset
            var small = PetActCompose.Compose(
                new[]
                {
                    Inst("orbit-loop",
                        new() { ["radius"] = 40,
                                ["revolutions"] =
                                    1 }),
                }, 0, 160, 0, 0);
            var big = PetActCompose.Compose(
                new[]
                {
                    Inst("orbit-loop",
                        new() { ["radius"] = 200,
                                ["revolutions"] =
                                    1 }),
                }, 0, 160, 0, 0);
            Assert.True(big.OffsetX >
                small.OffsetX * 3);
            // echo count/offset ride transform
            var echo = PetActCompose.Compose(
                new[]
                {
                    Inst("echo-ghost",
                        new() { ["delay"] = 0,
                                ["count"] = 3,
                                ["offset"] = 150 }),
                }, 500, 160, 0, 0);
            Assert.Equal(3, echo.GhostCount);
            Assert.Equal(1.5, echo.GhostOffset);
            Assert.True(echo.GhostAlpha > 0);
            // pounce launch lifts, crouch squashes
            var launch = PetActCompose.Compose(
                new[]
                {
                    Inst("cat-pounce",
                        new() { ["arc"] = 160 }),
                }, 675, 160, 0, 0);
            Assert.True(launch.OffsetY < -20);
            var crouch = PetActCompose.Compose(
                new[] { Inst("cat-pounce") },
                450, 160, 0, 0);
            Assert.True(crouch.Scale < 1);
            // hide-peek tucks toward edge
            var peek = PetActCompose.Compose(
                new[]
                {
                    Inst("cat-hide-peek",
                        new() { ["peek"] = 20 },
                        new() { ["edge"] = "left" }),
                }, 500, 160, 0, 0);
            Assert.True(peek.OffsetX < 0);
            // fall dignity: flail rotates more
            var dignified = PetActCompose.Compose(
                new[]
                {
                    Inst("cat-fall", null,
                        new() { ["dignity"] =
                            "dignified" }),
                }, 125, 160, 0, 0);
            var flail = PetActCompose.Compose(
                new[]
                {
                    Inst("cat-fall", null,
                        new() { ["dignity"] =
                            "flail" }),
                }, 125, 160, 0, 0);
            Assert.True(Math.Abs(flail.RotateDeg) >
                Math.Abs(dignified.RotateDeg));
        }

        [Fact]
        public void ZoomiesPathShapesTurns()
        {
            double MeanTurn(string path)
            {
                var rng = new Random(42);
                var plan = PetZoomiesPlanner.Plan(
                    960, 540, 0, 0, 1920, 1080, 82,
                    new PetZoomiesParams
                    {
                        Legs = 8,
                        Path = path,
                    },
                    rng.NextDouble);
                var turns = new List<double>();
                for (var i = 1;
                     i < plan.Legs.Count; i++)
                    turns.Add(PetZoomiesPlanner
                        .TurnAngle(
                            plan.Legs[i - 1].Heading,
                            plan.Legs[i].Heading));
                return turns.Average();
            }
            // straight turns shallower than zigzag
            Assert.True(MeanTurn("straight") <
                MeanTurn("zigzag"));
        }

        [Fact]
        public void ExplodeScatterSpinParams()
        {
            var glyphs = new List<PetFrameGlyph>
            {
                new() { Dx = 30, Dy = 0 },
                new() { Dx = -30, Dy = 10 },
            };
            var view = new PetRect(0, 0, 1920, 1080);
            double Speed(double scatter)
            {
                var rng = new Random(7);
                var parts = PetExplode.Plan(
                    500, 500, 900, 500, view,
                    glyphs, rng.NextDouble,
                    scatter, 100);
                return parts.Average(p =>
                    Math.Sqrt(p.Vx * p.Vx +
                        p.Vy * p.Vy));
            }
            Assert.True(Speed(200) > Speed(40) * 2);
            var rng2 = new Random(7);
            var still = PetExplode.Plan(
                500, 500, 900, 500, view, glyphs,
                rng2.NextDouble, 100, 0);
            Assert.All(still,
                p => Assert.Equal(0, p.Spin));
        }

        [Fact]
        public void SightingsBudgetSeeable()
        {
            // desktop idle pool + chains, registry
            // model: new acts/chains seeable in a
            // normal session, none invisible
            var pool = PetRegistryAdapter.All
                .Where(b => b.Triggers.Contains(
                        "idle") && !b.OutOfCage)
                .Concat(PetRegistryAdapter.Chains
                    .Select(c => c.AsBehavior()))
                .ToList();
            var sight = PetSightings.PerHour(pool);
            foreach (var id in new[]
                {
                    "cat-pounce", "cat-hide-peek",
                    "cat-mirror", "cat-chase-tail",
                    "cat-bonk", "ambush",
                    "perch-knock", "morph-spell",
                })
                Assert.True(sight[id] >= 3,
                    id + " " + sight[id]);
        }
    }
}
