using System;
using System.Linq;
using CasuDeck.LaThemes;
using LaplayaWpf.Services;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // themes not-yets (dec 20 2026): texture/motion
    // material, bundled theme fonts + font_lock,
    // preference shape. pet palette following theme
    // moved with the pet domain (core-extraction
    // step 2): Laplaya.Wpf.Tests PetThemeTests.
    public class ThemeMaterialTests
    {
        [Fact]
        public void EveryThemeCarriesMaterialAndPet()
        {
            foreach (var t in ThemeCatalogue.All)
            {
                Assert.NotNull(t.Pet);
                Assert.NotEqual("", t.Pet!.Glyphs);
                Assert.NotEqual("", t.Pet.Color);
                Assert.NotEqual("", t.FontPreferred);
            }
        }

        [Fact]
        public void TextureTilesCoverAllKinds()
        {
            // declared-none is complete, not partial
            var bbs = ThemeCatalogue.Find("bbs")!;
            Assert.Equal(TextureShape.None,
                ThemeMaterial.Tile(bbs).Shape);
            Assert.Equal("",
                ThemeMaterial.PartialLabel(bbs));
            Assert.Equal(TextureShape.Scanlines,
                ThemeMaterial.Tile(
                    ThemeCatalogue.Find("phosphor")!)
                    .Shape);
            Assert.Equal(TextureShape.Grid,
                ThemeMaterial.Tile(
                    ThemeCatalogue.Find("synthwave")!)
                    .Shape);
            Assert.Equal(TextureShape.Ruled,
                ThemeMaterial.Tile(
                    ThemeCatalogue.Find("paper")!).Shape);
            Assert.Equal(TextureShape.Tracking,
                ThemeMaterial.Tile(
                    ThemeCatalogue.Find("vhs")!).Shape);
            // living renders resting halftone, label
            // names only the pending effects tier
            var hub = ThemeCatalogue.Find("hub")!;
            Assert.Equal(TextureShape.Dots,
                ThemeMaterial.Tile(hub).Shape);
            Assert.Contains("living effects",
                ThemeMaterial.PartialLabel(hub));
            // every other theme: no partial label
            foreach (var t in ThemeCatalogue.All
                         .Where(t => t.Id != "hub"))
                Assert.Equal("",
                    ThemeMaterial.PartialLabel(t));
        }

        [Fact]
        public void AnimationSlotsParsed()
        {
            var hub = ThemeCatalogue.Find("hub")!;
            var enter = ThemeMaterial.Slot(hub,
                "theme-enter");
            Assert.NotNull(enter);
            Assert.Equal("glyph-settle", enter!.Name);
            Assert.Equal(700, enter.DurationMs);
            Assert.Equal(7,
                ThemeMaterial.EasingSteps(enter.Easing));
            var vhs = ThemeCatalogue.Find("vhs")!;
            Assert.Equal(7000, ThemeMaterial.Slot(vhs,
                "ambient")!.DurationMs);
            Assert.Equal(0,
                ThemeMaterial.EasingSteps("ease-out"));
        }

        [Fact]
        public void MotionGateHonorsReducedMotion()
        {
            Assert.False(ThemeMaterial.MotionAllowed(
                "off", true));
            Assert.True(ThemeMaterial.MotionAllowed(
                "on", false));
            Assert.False(ThemeMaterial.MotionAllowed(
                "auto", false));
            Assert.True(ThemeMaterial.MotionAllowed(
                "", true));
            Assert.Equal("auto",
                ThemeMaterial.NormalizeMotion("junk"));
        }

        [Fact]
        public void FontLockWinsElseThemePreferred()
        {
            var vhs = ThemeCatalogue.Find("vhs")!;
            var locked = ThemeMaterial.BodyFontChain(vhs,
                true, DeckFonts.DefaultBody);
            Assert.Equal(DeckFonts.DefaultBody, locked);
            var followed = ThemeMaterial.BodyFontChain(
                vhs, false, DeckFonts.DefaultBody);
            Assert.StartsWith("Hack Nerd Font Mono",
                followed);
            // fallbacks survive behind the theme face
            Assert.Contains("Consolas", followed);
            // hub prefers gohu, bundled
            Assert.StartsWith("GohuFont",
                ThemeMaterial.BodyFontChain(
                    ThemeCatalogue.Find("hub")!, false,
                    DeckFonts.DefaultBody));
            // classic prefers system stack
            Assert.StartsWith("Segoe UI",
                ThemeMaterial.BodyFontChain(
                    ThemeCatalogue.Find("classic")!,
                    false, DeckFonts.DefaultBody));
        }

        [Fact]
        public void EveryPreferredSlugResolvesBundled()
        {
            // catalogue families register into
            // DeckFonts on themes.catalogue delivery
            // (step 6); simulate that delivery
            DeckFonts.RegisterThemeFamilies(
                ThemesBrokerProvider.FontFamilies());
            foreach (var t in ThemeCatalogue.All)
            {
                var family = ThemeCatalogue
                    .FontFamilyForSlug(t.FontPreferred);
                Assert.NotNull(family);
                if (t.FontPreferred != "system")
                    Assert.True(DeckFonts.IsBundled(
                        family!), t.Id);
            }
            Assert.Null(ThemeCatalogue
                .FontFamilyForSlug("nope"));
        }

        [Fact]
        public void PreferencePalettesAndMerge()
        {
            var pref = new ThemePreference();
            var t0 = DateTimeOffset.UtcNow;
            pref.RecordPick("terminal", "solarized-dark",
                t0);
            pref.RecordPick("bbs", "amber", t0);
            Assert.Equal("solarized-dark",
                pref.PaletteFor("terminal"));
            var encoded = ThemePreference.EncodePalettes(
                pref.Palettes);
            Assert.Equal(
                "bbs=amber,terminal=solarized-dark",
                encoded);
            Assert.Equal("amber", ThemePreference
                .DecodePalettes(encoded)["bbs"]);
            // clearing a palette forgets only that theme
            pref.RecordPick("bbs", "", t0);
            Assert.Equal("", pref.PaletteFor("bbs"));
            Assert.Equal("solarized-dark",
                pref.PaletteFor("terminal"));
            // last-writer wins, labeled; newer contract
            // version never merged over
            var remote = new ThemePreference
            {
                Theme = "vhs",
                UpdatedAt = t0.AddMinutes(1),
            };
            var (winner, source) = ThemePreference.Merge(
                pref, remote);
            Assert.Equal("remote", source);
            Assert.Equal("vhs", winner.Theme);
            remote.V = 2;
            Assert.Equal("local", ThemePreference.Merge(
                pref, remote).Source);
        }
        [Theory]
        [InlineData("#7cfc9a", "#7cfc9a")]
        [InlineData("#7CFC9A", "#7cfc9a")]
        [InlineData("7cfc9a", "#7cfc9a")]
        [InlineData(" #ff2ec4 ", "#ff2ec4")]
        [InlineData("#807cfc9a", "#807cfc9a")]
        public void NormalizesAccent(string raw,
            string expected)
        {
            Assert.True(ThemeTokens.TryNormalizeAccent(
                raw, out var n));
            Assert.Equal(expected, n);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("#fff")]
        [InlineData("#7cfc9")]
        [InlineData("green")]
        [InlineData("#7cfc9g")]
        [InlineData("rgb(124,252,154)")]
        public void RejectsBadAccent(string? raw) =>
            Assert.False(ThemeTokens.TryNormalizeAccent(
                raw, out _));

        [Fact]
        public void AccentReloadDecision()
        {
            // changed + valid: apply normalized
            Assert.Equal("#ff2ec4",
                ThemeTokens.AccentToApply(
                    "#7cfc9a", "#FF2EC4"));
            // unchanged (case/ #-insensitive): no-op
            Assert.Null(ThemeTokens.AccentToApply(
                "#7cfc9a", "7CFC9A"));
            // invalid edit: last good stays
            Assert.Null(ThemeTokens.AccentToApply(
                "#7cfc9a", "not-a-color"));
            // removed: last good stays until restart
            Assert.Null(ThemeTokens.AccentToApply(
                "#7cfc9a", ""));
            // nothing applied yet: valid applies
            Assert.Equal("#7cfc9a",
                ThemeTokens.AccentToApply("", "#7cfc9a"));
        }

        [Fact]
        public void AccentSeamFallbackParity()
        {
            // shell seam transcription agrees with
            // module ThemeTokens module-down
            Assert.Equal(
                ThemeTokens.AccentToApply(
                    "#7cfc9a", "#FF2EC4"),
                ThemesSeam.AccentToApply(null,
                    "#7cfc9a", "#FF2EC4"));
            Assert.Null(ThemesSeam.AccentToApply(
                null, "#7cfc9a", "not-a-color"));
            Assert.Equal("hub",
                ThemesSeam.Resolve(null, ""));
            Assert.Equal("vhs",
                ThemesSeam.Resolve(null, " VHS "));
            Assert.Empty(ThemesSeam.Ids(null));
        }
    }
}
