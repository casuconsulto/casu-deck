using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.pet mid-flight catch (oz dec 19 14:44 cst):
    // ball thrown directly at him can be caught
    // before it settles. trajectory read, verdict
    // probability bounds, miss bonk, user-grab /
    // editor-0 / reduced-motion guards, settings
    // defaults + clamps. shell wiring (arm on throw,
    // lunge, contact resolve, shared catch outcome)
    // is in PetWindow; everything decidable pure is
    // here.
    public class PetToyCatchTests
    {
        // pet at (800,400), radius 55% of 150 = 82.5
        private const double PetX = 800, PetY = 400;
        private const double Radius = 82.5;

        [Fact]
        public void TrajectoryDirectThrowHits()
        {
            // thrown straight at him from the left,
            // slight upward arc against gravity
            var hit = PetToyCatch.TrajectoryHits(
                300, 400, 1400, -180, PetX, PetY,
                Radius, 0.45, out var tHit,
                out var minDist);
            Assert.True(hit);
            Assert.InRange(tHit, 0.05, 0.45);
            Assert.True(minDist <= Radius);
            // from above, dropped fast onto him
            Assert.True(PetToyCatch.TrajectoryHits(
                800, 80, 40, 900, PetX, PetY, Radius,
                0.45, out _, out _));
            // already inside the radius counts
            Assert.True(PetToyCatch.TrajectoryHits(
                760, 400, 800, 0, PetX, PetY, Radius,
                0.45, out _, out _));
        }

        [Fact]
        public void TrajectoryMissPassesWide()
        {
            // aimed well above him: gravity over the
            // window does not pull it down onto him
            var hit = PetToyCatch.TrajectoryHits(
                300, 120, 1400, -60, PetX, PetY,
                Radius, 0.45, out var tHit,
                out var minDist);
            Assert.False(hit);
            Assert.Equal(-1, tHit);
            Assert.True(minDist > Radius);
            // thrown away from him
            Assert.False(PetToyCatch.TrajectoryHits(
                300, 400, -1400, -180, PetX, PetY,
                Radius, 0.45, out _, out _));
            // direct line but arrival past the window:
            // read again next frame, not a hit yet
            Assert.False(PetToyCatch.TrajectoryHits(
                100, 400, 700, -120, PetX, PetY,
                Radius, 0.45, out _, out _));
            // degenerate inputs never hit
            Assert.False(PetToyCatch.TrajectoryHits(
                300, 400, 1400, 0, PetX, PetY, 0, 0.45,
                out _, out _));
            Assert.False(PetToyCatch.TrajectoryHits(
                300, 400, 1400, 0, PetX, PetY, Radius,
                0, out _, out _));
        }

        [Fact]
        public void CatchProbabilityBounds()
        {
            var neutral = new BatteryParams();
            // default 70%, editor 100, comfortable
            // speed, neutral battery = exactly base
            Assert.Equal(0.70, PetToyCatch.CatchChance(
                70, 100, neutral, 800), 6);
            // editor scales, 0 disables exactly
            Assert.Equal(0, PetToyCatch.CatchChance(
                70, 0, neutral, 800));
            Assert.True(PetToyCatch.CatchChance(
                    70, 300, neutral, 800) >
                PetToyCatch.CatchChance(
                    70, 100, neutral, 800));
            // base 0 = always miss (bonk), still arms
            Assert.Equal(0, PetToyCatch.CatchChance(
                0, 100, null, 800));
            // battery tilts: energized up, droop down
            var wired = new BatteryParams
            { Energy = 1, Pace = 1 };
            var droopy = new BatteryParams
            { Energy = 0, Droop = 1 };
            Assert.True(PetToyCatch.CatchChance(
                    70, 100, wired, 800) > 0.70);
            Assert.True(PetToyCatch.CatchChance(
                    70, 100, droopy, 800) < 0.70);
            // ripped throw is harder, capped penalty
            Assert.True(PetToyCatch.CatchChance(
                    70, 100, neutral, 3000) < 0.70);
            Assert.Equal(
                PetToyCatch.CatchChance(
                    70, 100, neutral, 2300),
                PetToyCatch.CatchChance(
                    70, 100, neutral, 9000), 6);
            // bounded at every extreme
            foreach (var basePct in
                new[] { -50.0, 0, 70, 100, 999 })
            foreach (var editor in
                new[] { 0.0, 50, 100, 300, 999 })
            foreach (var batt in
                new[] { neutral, wired, droopy, null })
            foreach (var speed in
                new[] { 0.0, 900, 5000 })
                Assert.InRange(PetToyCatch.CatchChance(
                    basePct, editor, batt, speed), 0, 1);
            // verdict: roll under chance catches
            Assert.Equal(PetToyCatchVerdict.Catch,
                PetToyCatch.Decide(0.69, 0.70));
            Assert.Equal(PetToyCatchVerdict.Miss,
                PetToyCatch.Decide(0.70, 0.70));
            Assert.Equal(PetToyCatchVerdict.Miss,
                PetToyCatch.Decide(0.0, 0.0));
        }

        [Fact]
        public void MissBouncesOffCloud()
        {
            // head-on from the left, contact at his
            // left edge: velocity reverses, damped
            var (vx, vy) = PetToyCatch.BounceOff(
                1400, 100, PetX - Radius, PetY,
                PetX, PetY, 0.55);
            Assert.True(vx < 0);
            Assert.InRange(Math.Abs(vx), 700, 800);
            Assert.InRange(vy, 40, 70);
            // dead-centre hit bounces back the way it
            // came (no surface normal there)
            var (cx, _) = PetToyCatch.BounceOff(
                1400, 0, PetX, PetY, PetX, PetY, 0.55);
            Assert.True(cx < 0);
            // already leaving: heading kept, damped
            var (lx, ly) = PetToyCatch.BounceOff(
                -1400, 0, PetX - Radius, PetY,
                PetX, PetY, 0.55);
            Assert.True(lx < 0);
            Assert.InRange(Math.Abs(lx), 700, 800);
            Assert.Equal(0, ly);
            // bounced ball then settles under ordinary
            // toy physics instead of flying forever
            var toy = new PetToy
            {
                X = PetX - Radius, Y = PetY,
                Vx = vx, Vy = vy, Visible = true,
            };
            var bounds = new PetRect(0, 0, 1600, 900);
            for (var i = 0; i < 60 * 8; i++)
                toy.Step(1.0 / 60, bounds);
            Assert.Equal(0, toy.Speed);
        }

        [Fact]
        public void GuardsUserGrabEditorZeroReducedMotion()
        {
            // the one eligible shape
            Assert.True(PetToyCatch.Eligible(
                toyEnabled: true, dragging: false,
                carrying: false, exclusive: false,
                reducedMotion: false,
                editorWeightPct: 100));
            // user grab wins instantly
            Assert.False(PetToyCatch.Eligible(
                true, dragging: true, false, false,
                false, 100));
            // editor 0 disables catch-chase entirely
            Assert.False(PetToyCatch.Eligible(
                true, false, false, false, false, 0));
            // reduced motion: no catch lunge
            Assert.False(PetToyCatch.Eligible(
                true, false, false, false,
                reducedMotion: true, 100));
            // toy off / carrying / exclusive act
            Assert.False(PetToyCatch.Eligible(
                toyEnabled: false, false, false, false,
                false, 100));
            Assert.False(PetToyCatch.Eligible(
                true, false, carrying: true, false,
                false, 100));
            Assert.False(PetToyCatch.Eligible(
                true, false, false, exclusive: true,
                false, 100));
        }

        [Fact]
        public void RegistryEntryEditorOnlyNeverSampled()
        {
            // 59 entries: 38 web + toy-carry +
            // toy-catch + 16 cat (wrap slice 3, fall/climb slice 4)
            // + 4 viz + keyboard-transform
            Assert.Equal(67, PetBehaviors.All.Count);
            var entry = PetBehaviors.ById("toy-catch");
            Assert.NotNull(entry);
            Assert.True(entry!.Invented);
            Assert.Equal("toy-catch", entry.Kind);
            // reactive trigger matches no sampling
            // pool: idle/click never sample it, the
            // editor slider exists because the entry
            // does
            foreach (var trigger in new[]
                { "idle", "click", "page", "outclick",
                  "tap", "scroll" })
                Assert.DoesNotContain(trigger,
                    entry.Triggers);
            for (var i = 0; i < 400; i++)
            {
                var act = PetBehaviors.Sample(
                    new PetSampleContext
                    {
                        Trigger = "idle", Clicks = 0,
                        Page = "hub",
                        IgnoreMinClicks = true,
                        NowMs = 10_000_000,
                    }, () => i / 400.0);
                Assert.NotEqual("toy-catch", act?.Id);
            }
            // editor weight parses/persists like the
            // other toy acts; 0 stays 0
            var parsed = PetSettingsResolver
                .ParseActionWeights("toy-catch=0");
            Assert.Equal(0, parsed["toy-catch"]);
            Assert.Equal("toy-catch=0",
                PetSettingsResolver
                    .FormatActionWeights(parsed));
        }

        [Fact]
        public void SettingsDefaultsAndClamps()
        {
            var s = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            // defaults are tacitus inference, labeled
            // in spec + options help
            Assert.Equal(70, s.ToyCatchProbability);
            Assert.Equal(55, s.ToyCatchRadiusPct);
            Assert.Equal(450, s.ToyCatchWindowMs);
            Assert.Equal(320, s.ToyCatchMinSpeed);
            var clamped = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["toy_catch_probability"] = "999",
                    ["toy_catch_radius_pct"] = "1",
                    ["toy_catch_window_ms"] = "99999",
                    ["toy_catch_min_speed"] = "-5",
                });
            Assert.Equal(100,
                clamped.ToyCatchProbability);
            Assert.Equal(10, clamped.ToyCatchRadiusPct);
            Assert.Equal(2000, clamped.ToyCatchWindowMs);
            Assert.Equal(0, clamped.ToyCatchMinSpeed);
            // clone carries the new keys (live-apply)
            var clone = s.Clone();
            clone.ToyCatchProbability = 1;
            Assert.Equal(70, s.ToyCatchProbability);
            Assert.Equal(1, clone.ToyCatchProbability);
        }
    }
}
