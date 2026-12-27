using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // behaviour registry/settings window model
    // (oz dec 20 14:52 cst): fuzzy search returns
    // behaviours and individual settings, checkbox
    // enable/disable + params persist ini-shaped,
    // double-click triggers only off controls.
    public class PetBehaviorRegistryTests
    {
        private static Dictionary<string, double>
            NoWeights() =>
            new Dictionary<string, double>();

        [Fact]
        public void FuzzySettingSearchSurfacesField()
        {
            var rows = PetBehaviorRegistry.Search(
                NoWeights(),
                new PetBehaviorOverrides(),
                "explode-idle.probability");
            Assert.Contains(rows, r => r.IsSetting &&
                r.Setting!.Id ==
                    "explode-idle.probability");
            var byLabel = PetBehaviorRegistry.Search(
                NoWeights(),
                new PetBehaviorOverrides(),
                "probability");
            Assert.Contains(byLabel, r => r.IsSetting &&
                r.Setting!.Key == "probability");
            // bare act query does not flood settings
            var actOnly = PetBehaviorRegistry.Search(
                NoWeights(),
                new PetBehaviorOverrides(),
                "explode-idle");
            Assert.Contains(actOnly, r =>
                !r.IsSetting &&
                r.Behavior.Id == "explode-idle");
            Assert.DoesNotContain(actOnly, r =>
                r.IsSetting &&
                r.Behavior.Id == "explode-idle");
        }

        [Fact]
        public void ExplodeCurrentValueSurfaced()
        {
            var act = PetBehaviors.ById("explode-idle")!;
            Assert.Equal(0.25, act.Weight);
            var s = PetBehaviorRegistry.SettingsFor(
                act, NoWeights(),
                new PetBehaviorOverrides())
                .First(x => x.Key == "probability");
            Assert.Equal(100, s.Value);
            Assert.Contains("0.25", s.Help);
        }

        [Fact]
        public void PersistenceRoundTripPrunesDefaults()
        {
            var o = PetBehaviorOverrides.Parse(
                new Dictionary<string, string>
                {
                    ["behavior_disabled"] =
                        "explode-idle,bogus-act,cat-loaf",
                    ["behavior_params"] =
                        "explode-idle.cooldown=200," +
                        "cat-loaf.duration=150," +
                        "cat-loaf.bogus=10," +
                        "spin.duration=100," +
                        "spin.cooldown=9999",
                });
            Assert.False(o.IsEnabled("explode-idle"));
            Assert.False(o.IsEnabled("cat-loaf"));
            Assert.True(o.IsEnabled("spin"));
            Assert.Equal(200,
                o.Param("explode-idle", "cooldown"));
            Assert.Equal(1.5,
                o.DurationScale("cat-loaf"));
            Assert.Equal(500,
                o.Param("spin", "cooldown"));
            Assert.Equal("cat-loaf,explode-idle",
                string.Join(",", o.FormatDisabled()
                    .Split(',').OrderBy(x => x)));
            Assert.DoesNotContain("spin.duration",
                o.FormatParams());
            var again = PetBehaviorOverrides.Parse(
                new Dictionary<string, string>
                {
                    ["behavior_disabled"] =
                        o.FormatDisabled(),
                    ["behavior_params"] =
                        o.FormatParams(),
                });
            Assert.Equal(o.FormatDisabled(),
                again.FormatDisabled());
            Assert.Equal(o.FormatParams(),
                again.FormatParams());
            o.ResetBehavior("explode-idle");
            Assert.True(o.IsEnabled("explode-idle"));
            Assert.Equal(100,
                o.Param("explode-idle", "cooldown"));
        }

        [Fact]
        public void DisabledAndCooldownGateSampling()
        {
            var act = PetBehaviors.ById("cat-loaf")!;
            var o = new PetBehaviorOverrides();
            o.SetEnabled("cat-loaf", false);
            Assert.Contains("cat-loaf", o.Disabled);
            // extended cooldown holds past registry
            o.SetParam("cat-loaf", "cooldown", 200);
            long last = 1_000_000;
            long pastRegistry =
                last + act.CooldownMs + 1000;
            Assert.True(o.CooldownHeld(
                act, last, pastRegistry));
            Assert.False(o.CooldownHeld(act, last,
                last + act.CooldownMs * 2 + 1000));
            // default param never holds
            Assert.False(
                new PetBehaviorOverrides()
                    .CooldownHeld(
                        act, last, pastRegistry));
        }

        [Fact]
        public void DoubleClickContract()
        {
            var act = PetBehaviors.ById("cat-loaf")!;
            var behavior = new PetRegistryRow
                { Behavior = act };
            var setting = new PetRegistryRow
            {
                Behavior = act,
                Setting = PetBehaviorRegistry
                    .SettingsFor(act, NoWeights(),
                        new PetBehaviorOverrides())[1],
            };
            Assert.Equal("preview",
                PetBehaviorRegistry.DoubleClickAction(
                    behavior, onControl: false));
            Assert.Equal("none",
                PetBehaviorRegistry.DoubleClickAction(
                    behavior, onControl: true));
            Assert.Equal("expand",
                PetBehaviorRegistry.DoubleClickAction(
                    setting, onControl: false));
            Assert.Equal("none",
                PetBehaviorRegistry.DoubleClickAction(
                    setting, onControl: true));
        }

        [Fact]
        public void DeclaredParamsInEditor()
        {
            var act = PetBehaviorOverrides
                .ById("bat-toy")!;
            var settings = PetBehaviorRegistry
                .SettingsFor(act, NoWeights(),
                    new PetBehaviorOverrides());
            var strength = settings.First(
                x => x.Key == "strength");
            Assert.Equal(0, strength.Min);
            Assert.Equal(100, strength.Max);
            Assert.Equal(50, strength.Default);
            var angle = settings.First(
                x => x.Key == "angle");
            Assert.Equal("deg", angle.Unit);
            // pinned param persists ini-shaped
            var o = PetBehaviorOverrides.Parse(
                new Dictionary<string, string>
                {
                    ["behavior_params"] =
                        "bat-toy.strength=90," +
                        "bat-toy.angle=35," +
                        "bat-toy.strength2=1",
                });
            Assert.Equal(90,
                o.Param("bat-toy", "strength", 50));
            Assert.Equal(35,
                o.Param("bat-toy", "angle", 25));
            Assert.Contains("bat-toy.strength=90",
                o.FormatParams());
        }
    }
}
