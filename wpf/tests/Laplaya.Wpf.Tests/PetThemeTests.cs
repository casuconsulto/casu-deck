using CasuDeck.LaPet;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // pet palette following theme (dec 20 2026),
    // moved with the pet domain at core-extraction
    // step 2.
    public sealed class PetThemeTests
    {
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

    }
}
