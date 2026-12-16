using System;
using System.Linq;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // ansi popout matched to the art (oz dec 16 2026):
    // window hugs the block, font scales to fit width,
    // caps at 95% of the work area, scrolls only past
    // the font floor / height cap.
    public class AnsiViewerSizeTests
    {
        // typical 1080p work area
        private const double W = 1920, H = 1040;

        [Fact]
        public void TinyArtGetsSmallWindow()
        {
            var lines = Enumerable.Repeat(
                "\u000313,11hello world this is art", 5);
            var r = AnsiViewerSize.Compute(lines, W, H);
            Assert.Equal(5, r.Rows);
            Assert.Equal(22, r.Columns);
            Assert.Equal(AnsiViewerSize.FontCap,
                r.FontSize);
            // 22 cols at cap font + chrome, no cavern
            Assert.True(r.Width < 400, $"w={r.Width}");
            Assert.True(r.Height < 260, $"h={r.Height}");
            Assert.False(r.ScrollsX);
            Assert.False(r.ScrollsY);
        }

        [Fact]
        public void TypicalArtAtCapFont()
        {
            var r = AnsiViewerSize.Compute(80, 24, W, H);
            Assert.Equal(AnsiViewerSize.FontCap,
                r.FontSize);
            Assert.Equal(Math.Ceiling(
                80 * AnsiViewerSize.CharRatio * 20 +
                AnsiViewerSize.ChromeWidth), r.Width);
            Assert.Equal(Math.Ceiling(
                24 * AnsiViewerSize.LineRatio * 20 +
                AnsiViewerSize.ChromeHeight), r.Height);
            Assert.False(r.ScrollsX);
            Assert.False(r.ScrollsY);
        }

        [Fact]
        public void WideArtScalesFontDownToFit()
        {
            var r = AnsiViewerSize.Compute(200, 20, W, H);
            Assert.True(r.FontSize <
                AnsiViewerSize.FontCap);
            Assert.True(r.FontSize >=
                AnsiViewerSize.FontFloor);
            Assert.True(r.Width <=
                W * AnsiViewerSize.WorkFraction);
            Assert.False(r.ScrollsX);
        }

        [Fact]
        public void HugeArtHitsFloorAndScrollsSideways()
        {
            var r = AnsiViewerSize.Compute(600, 20, W, H);
            Assert.Equal(AnsiViewerSize.FontFloor,
                r.FontSize);
            Assert.True(r.ScrollsX);
            Assert.Equal(Math.Ceiling(
                W * AnsiViewerSize.WorkFraction), r.Width);
        }

        [Fact]
        public void TallArtCapsHeightAndScrollsVertical()
        {
            var r = AnsiViewerSize.Compute(80, 100, W, H);
            // width fits at cap font; height does not
            // shrink the font, it scrolls
            Assert.Equal(AnsiViewerSize.FontCap,
                r.FontSize);
            Assert.True(r.ScrollsY);
            Assert.False(r.ScrollsX);
            Assert.Equal(Math.Ceiling(
                H * AnsiViewerSize.WorkFraction),
                r.Height);
            // scrollbar allowance keeps width honest
            Assert.True(r.Width >
                80 * AnsiViewerSize.CharRatio * 20 +
                AnsiViewerSize.ChromeWidth);
        }

        [Fact]
        public void EmptyAndDegenerateGetMinimumWindow()
        {
            var empty = AnsiViewerSize.Compute(
                Array.Empty<string>(), W, H);
            Assert.Equal(AnsiViewerSize.MinWidth,
                empty.Width);
            Assert.Equal(AnsiViewerSize.MinHeight,
                empty.Height);
            Assert.False(empty.ScrollsX);
            Assert.False(empty.ScrollsY);

            var nul = AnsiViewerSize.Compute(
                null, W, H);
            Assert.Equal(empty.Width, nul.Width);
            Assert.Equal(empty.Height, nul.Height);

            var one = AnsiViewerSize.Compute(
                new[] { "x" }, W, H);
            Assert.Equal(AnsiViewerSize.MinWidth,
                one.Width);
            Assert.True(one.Height >=
                AnsiViewerSize.MinHeight);
        }

        [Fact]
        public void SmallWorkAreaCapsEverything()
        {
            var r = AnsiViewerSize.Compute(80, 24,
                800, 600);
            Assert.True(r.Width <= 800 * 0.95);
            Assert.True(r.Height <= 600 * 0.95);
            Assert.True(r.FontSize >=
                AnsiViewerSize.FontFloor);
        }

        [Fact]
        public void WideGlyphsCountDoubleColumns()
        {
            // 10 wide glyphs = 20 columns of art
            var lines = new[]
            {
                string.Concat(Enumerable.Repeat("あ", 10)),
            };
            var r = AnsiViewerSize.Compute(lines, W, H);
            Assert.Equal(20, r.Columns);
        }
    }
}
