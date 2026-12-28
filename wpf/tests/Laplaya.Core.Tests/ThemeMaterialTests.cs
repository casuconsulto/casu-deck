using System;
using System.Linq;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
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
    }
}
