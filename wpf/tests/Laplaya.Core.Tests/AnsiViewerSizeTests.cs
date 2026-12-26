using System;
using System.Linq;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // ansi popout matched to the art (oz dec 16 2026;
    // dec 26 no scrollbars): window hugs the block,
    // font scales to fit width AND height whole, caps
    // at 95% of the work area, never scrolls.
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
            Assert.Equal(23, r.Columns);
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
            Assert.True(r.Width <=
                W * AnsiViewerSize.WorkFraction);
            Assert.False(r.ScrollsX);
        }

        [Fact]
        public void HugeArtScalesBelowFloorNoScroll()
        {
            var r = AnsiViewerSize.Compute(600, 20, W, H);
            Assert.True(r.FontSize <
                AnsiViewerSize.FontFloor);
            Assert.False(r.ScrollsX);
            Assert.False(r.ScrollsY);
            Assert.True(r.Width <=
                W * AnsiViewerSize.WorkFraction);
            // whole block fits the window art area
            Assert.True(600 * AnsiViewerSize.CharRatio *
                r.FontSize <= r.Width -
                AnsiViewerSize.ChromeWidth + 1);
        }

        [Fact]
        public void TallArtScalesFontNoScroll()
        {
            var r = AnsiViewerSize.Compute(80, 100, W, H);
            Assert.True(r.FontSize <
                AnsiViewerSize.FontCap);
            Assert.False(r.ScrollsY);
            Assert.False(r.ScrollsX);
            Assert.True(r.Height <=
                H * AnsiViewerSize.WorkFraction);
            Assert.True(100 * AnsiViewerSize.LineRatio *
                r.FontSize <= r.Height -
                AnsiViewerSize.ChromeHeight + 1);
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
            Assert.False(r.ScrollsX);
            Assert.False(r.ScrollsY);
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
