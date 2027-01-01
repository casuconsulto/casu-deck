using System.Linq;
using CasuDeck.LaThemes;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    public class ThemeCatalogueTests
    {
        [Fact]
        public void CatalogueHas24ThemesWithTokens()
        {
            Assert.Equal(24, ThemeCatalogue.All.Count);
            foreach (var t in ThemeCatalogue.All)
            {
                Assert.True(t.Colors.Count >= 19, t.Id);
                Assert.Contains("background", t.Colors.Keys);
                Assert.Contains("positive", t.Colors.Keys);
            }
            Assert.NotNull(ThemeCatalogue.Find("paper"));
            Assert.Equal(34, ThemeCatalogue.Find("terminal")!
                .Palettes.Count);
        }

        [Fact]
        public void BrushMapSelectionContrastHolds()
        {
            foreach (var t in ThemeCatalogue.All)
            {
                var map = ThemeCatalogue.BrushMap(
                    t.EffectiveColors(null));
                Assert.True(ThemeCatalogue.Contrast(
                    map["Selection"],
                    map["SelectionInk"]) >= 4.5, t.Id);
                foreach (var p in t.Palettes)
                {
                    var pm = ThemeCatalogue.BrushMap(
                        t.EffectiveColors(p.Id));
                    Assert.True(ThemeCatalogue.Contrast(
                        pm["Selection"],
                        pm["SelectionInk"]) >= 4.5,
                        t.Id + "/" + p.Id);
                }
            }
        }

        [Fact]
        public void UnknownThemeFallsBackHub()
        {
            Assert.Null(ThemeCatalogue.Find("nope"));
            Assert.Equal("hub", ThemeCatalogue.Default.Id);
        }
    }
}
