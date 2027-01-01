using System;
using System.Collections.Generic;
using CasuDeck.Contracts;
using CasuDeck.LaPet;
using CasuDeck.LaThemes;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // pet palette following theme (dec 20 2026),
    // moved with the pet domain at core-extraction
    // step 2; catalogue feature arrives through
    // themes.catalogue broker want since step 6
    // (real engine + real la.themes provider).
    [Collection("declared-commands")]
    public sealed class PetThemeTests : IDisposable
    {
        private readonly BrokerEngine _engine =
            new BrokerEngine();
        private readonly IDisposable _provide;
        private readonly IDisposable _want;

        public PetThemeTests()
        {
            _engine.SetActiveGenerations(
                new Dictionary<string, int>
                {
                    ["la.pet"] = 1,
                    ["la.themes"] = 1,
                });
            _provide = ThemesBrokerProvider.Register(
                _engine.SessionFor("la.themes", 1));
            var pet = _engine.SessionFor("la.pet", 1);
            _want = pet.Consume(
                ThemesCapabilities.WantPetFeature(
                    null));
            PetTheme.SetBroker(pet);
        }

        public void Dispose()
        {
            PetTheme.SetBroker(null);
            _want.Dispose();
            _provide.Dispose();
        }

        [Fact]
        public void PetFollowsThemeManualWinsRamp()
        {
            var settings = new PetSettings();
            Assert.Equal("theme", settings.GlyphPalette);
            Assert.Equal(
                ThemeCatalogue.Find("phosphor")!.Pet!
                    .Glyphs,
                PetTheme.Ramp(settings, "phosphor"));
            Assert.Equal(PetPalettes.Full,
                PetTheme.Ramp(settings, "hub"));
            // manual palette beats theme ramp
            settings.GlyphPalette = "blocks";
            Assert.Equal(PetPalettes.All["blocks"],
                PetTheme.Ramp(settings, "phosphor"));
            // unknown theme falls back to hub identity
            settings.GlyphPalette = "theme";
            Assert.Equal(PetPalettes.Full,
                PetTheme.Ramp(settings, "nope"));
        }

        [Fact]
        public void PetColorModesMatchWeb()
        {
            var phosphor = PetTheme.FeatureFor("phosphor");
            var c = PetTheme.ColorFor(phosphor, 0, 0, 40,
                0.5, 0, 1, 1, 0);
            Assert.Equal(120, c.Hue);
            var gameboy = PetTheme.FeatureFor("gameboy");
            var shade = PetTheme.ColorFor(gameboy, 0, 0,
                40, 1, 0, 1, 1, 0);
            Assert.Equal("#0f380f", shade.Hex);
            var paper = PetTheme.FeatureFor("paper");
            Assert.Equal("#2b241c", PetTheme.ColorFor(
                paper, 0, 0, 40, 0.5, 0, 1, 1, 0).Hex);
            var bbs = PetTheme.FeatureFor("bbs");
            Assert.Equal(45, PetTheme.ColorFor(bbs, 0, 0,
                40, 0.9, 0, 1, 1, 0).Hue);
            Assert.Equal(190, PetTheme.ColorFor(bbs, 0, 0,
                40, 0.1, 0, 1, 1, 0).Hue);
        }


        [Fact]
        public void AbsenceFallsBackFullRainbow()
        {
            PetTheme.SetBroker(null);
            var feature = PetTheme.FeatureFor(
                "phosphor");
            Assert.Equal(PetPalettes.Full,
                feature.Glyphs);
            Assert.Equal("rainbow", feature.Color);
        }
    }
}
