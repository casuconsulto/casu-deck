using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // deck fonts (oz dec 16 23:03 cst): bundled
    // shuretechmono body + bigblueterm emphasis load
    // from pack resources and measure monospace, so
    // ansi art columns stay aligned
    public sealed class FontResourceTests
    {
        private static double Width(FontFamily family,
            string text)
        {
            var tb = new TextBlock
            {
                FontFamily = family,
                FontSize = 16,
                Text = text,
            };
            tb.Measure(new Size(10000, 100));
            return tb.DesiredSize.Width;
        }

        [Fact]
        public void BundledFontsLoadAndMeasureMono()
        {
            WpfTestHost.Run(() =>
            {
                var body = (FontFamily)Application.Current
                    .FindResource("FontMono");
                var emph = (FontFamily)Application.Current
                    .FindResource("FontEmphasis");
                Assert.Contains("ShureTechMono", body.Source);
                Assert.Contains("BigBlueTerm", emph.Source);
                foreach (var family in new[] { body, emph })
                {
                    var narrow = Width(family, "iiiiiiii");
                    var wide = Width(family, "WWWWWWWW");
                    var blocks = Width(family, "████████");
                    Assert.True(narrow > 0);
                    Assert.True(
                        Math.Abs(narrow - wide) <= 1.0,
                        family.Source + " i/W " + narrow +
                        " vs " + wide);
                    Assert.True(
                        Math.Abs(narrow - blocks) <= 1.0,
                        family.Source + " i/block " +
                        narrow + " vs " + blocks);
                }
            });
        }
    }
}
