using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using LaplayaWpf.Services;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // shell brush lending against the REAL
    // Application resources (Theme.xaml merged
    // dictionary, baml-loaded freezables), not a
    // fake host: dec 21 2026 device, every
    // la.themes activate apply failed user-
    // visibly after snapshot 410 -- the halftone
    // retint mutated the frozen XAML
    // DrawingBrush's GeometryDrawing in place
    // and threw read-only-state after the solid
    // brushes had already mutated, so texture/
    // fonts/current-theme never landed. the
    // module tests' FakeHost records the brush
    // map and never touches real resources,
    // which is how this shipped green.
    public sealed class ThemeBrushesTests
    {
        // structure tokens land in the shared
        // resources styles bind; ground brushes
        // forced opaque (appbar chrome)
        [Fact]
        public void ApplyStructureAndOpaqueGround()
        {
            WpfTestHost.Run(() =>
            {
                ThemeBrushes.ApplyStructure(
                    0, 999, 16, 3);
                var res =
                    Application.Current.Resources;
                Assert.Equal(0,
                    ((CornerRadius)res[
                        "ThemeRadiusCard"])
                    .TopLeft);
                Assert.Equal(24,
                    ((CornerRadius)res[
                        "ThemeRadiusControl"])
                    .TopLeft);
                Assert.Equal(16,
                    ((CornerRadius)res[
                        "ThemeRadiusSheet"])
                    .TopLeft);
                Assert.Equal(3,
                    ((Thickness)res[
                        "ThemeBorderWidth"]).Left);
                ThemeBrushes.Apply(
                    new Dictionary<string, string>
                    {
                        ["Bg"] = "#80112233",
                        ["Panel"] = "#80112233",
                    }, null, "#2e4a38");
                foreach (var key in
                         new[] { "Bg", "Panel" })
                {
                    var brush =
                        Assert.IsType<
                            SolidColorBrush>(
                            res[key]);
                    Assert.Equal(255,
                        brush.Color.A);
                }
            });
        }

        private static Color HalftoneColor()
        {
            var res = Application.Current.Resources;
            var hb = Assert.IsType<DrawingBrush>(
                res["HalftoneBrush"]);
            var gd = Assert.IsType<GeometryDrawing>(
                hb.Drawing);
            var brush = Assert.IsType<SolidColorBrush>(
                gd.Brush);
            return brush.Color;
        }

        [Fact]
        public void ApplyRetintsFrozenHalftoneTwice()
        {
            WpfTestHost.Run(() =>
            {
                var map = new Dictionary<string, string>
                {
                    ["Bg"] = "#0a0a0c",
                    ["Accent"] = "#7cfc9a",
                };
                try
                {
                    // first apply: frozen xaml halftone
                    // must clone + retint, never throw
                    ThemeBrushes.Apply(map, null,
                        "#112233");
                    Assert.Equal(
                        Color.FromRgb(0x11, 0x22, 0x33),
                        HalftoneColor());
                    // second apply retints the live
                    // (cloned) instance again
                    ThemeBrushes.Apply(map, "#ff2ec4",
                        "#445566");
                    Assert.Equal(
                        Color.FromRgb(0x44, 0x55, 0x66),
                        HalftoneColor());
                    var res =
                        Application.Current.Resources;
                    var accent =
                        Assert.IsType<SolidColorBrush>(
                            res["Accent"]);
                    Assert.Equal(
                        Color.FromRgb(0xff, 0x2e, 0xc4),
                        accent.Color);
                }
                finally
                {
                    // leave the shared test app on the
                    // compiled defaults' tint/accent
                    ThemeBrushes.Apply(map, "#7cfc9a",
                        "#2e4a38");
                }
            });
        }
    }
}
