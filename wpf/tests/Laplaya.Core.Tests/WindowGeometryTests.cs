using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // window geometry persistence + accent token reload
    // (hot-swap slice 1): ini [windows] size.<key>/pos.<key>
    // parse/format/clamp and the [ui] accent live-reload
    // decision, pinned pure. wpf application (WindowPin,
    // IniStore watcher, App) is device proof.
    public class WindowGeometryTests
    {
        [Theory]
        [InlineData("search", true)]
        [InlineData("approvals", true)]
        [InlineData("audit", true)]
        [InlineData("bar", false)]
        [InlineData("palette", false)]
        [InlineData("prompt", false)]
        [InlineData("dialogue", false)]
        [InlineData("view", false)]
        [InlineData("ansi", false)]
        [InlineData("irc", false)]
        [InlineData("visualizer", false)]
        [InlineData("screenshots", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void PersistedKeysAreSingletonsOnly(
            string? key, bool expected) =>
            Assert.Equal(expected,
                WindowGeometry.ShouldPersist(key));

        [Theory]
        [InlineData("920x620", 920, 620)]
        [InlineData("920X620", 920, 620)]
        [InlineData(" 920 x 620 ", 920, 620)]
        [InlineData("920.5x620.25", 920.5, 620.25)]
        public void ParsesSize(string raw, double w, double h)
        {
            Assert.True(WindowGeometry.TryParseSize(
                raw, out var width, out var height));
            Assert.Equal(w, width);
            Assert.Equal(h, height);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("920")]
        [InlineData("920x")]
        [InlineData("x620")]
        [InlineData("0x620")]
        [InlineData("-920x620")]
        [InlineData("widextall")]
        [InlineData("920x620x1")]
        [InlineData("NaNx620")]
        [InlineData("Infinityx620")]
        public void RejectsBadSize(string? raw) =>
            Assert.False(WindowGeometry.TryParseSize(
                raw, out _, out _));

        [Theory]
        [InlineData("120,80", 120, 80)]
        [InlineData("-1920,0", -1920, 0)]
        [InlineData(" 120 , 80 ", 120, 80)]
        public void ParsesPos(string raw, double l, double t)
        {
            Assert.True(WindowGeometry.TryParsePos(
                raw, out var left, out var top));
            Assert.Equal(l, left);
            Assert.Equal(t, top);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("120")]
        [InlineData("120,")]
        [InlineData("left,top")]
        [InlineData("120,80,40")]
        public void RejectsBadPos(string? raw) =>
            Assert.False(WindowGeometry.TryParsePos(
                raw, out _, out _));

        [Fact]
        public void FormatsWholeDips()
        {
            Assert.Equal("920x620",
                WindowGeometry.FormatSize(920.4, 619.6));
            Assert.Equal("-120,80",
                WindowGeometry.FormatPos(-120.4, 80.2));
        }

        [Fact]
        public void ParseKeepsValidHalf()
        {
            var g = WindowGeometry.Parse("junk", "10,20");
            Assert.False(g.HasSize);
            Assert.True(g.HasPos);
            Assert.False(g.IsEmpty);
            Assert.True(WindowGeometry.Parse(
                null, null).IsEmpty);
        }

        private static WindowGeometry.Geom Clamp(
            WindowGeometry.Geom g,
            double minW = 0, double minH = 0,
            double maxW = 0, double maxH = 0,
            double curW = 600, double curH = 400) =>
            WindowGeometry.Clamp(g,
                workLeft: 0, workTop: 0,
                workWidth: 1920, workHeight: 1040,
                minW, minH, maxW, maxH, curW, curH);

        [Fact]
        public void ClampKeepsReachableGeometry()
        {
            var r = Clamp(new WindowGeometry.Geom
            {
                Left = 100, Top = 50,
                Width = 920, Height = 620,
            });
            Assert.Equal(100, r.Left);
            Assert.Equal(50, r.Top);
            Assert.Equal(920, r.Width);
            Assert.Equal(620, r.Height);
        }

        [Fact]
        public void ClampPullsOffscreenBack()
        {
            // saved on a monitor that no longer exists
            var r = Clamp(new WindowGeometry.Geom
            {
                Left = 4000, Top = -900,
                Width = 920, Height = 620,
            });
            Assert.Equal(1920 - 920, r.Left);
            Assert.Equal(0, r.Top);
        }

        [Fact]
        public void ClampSizeToWorkAndMinMax()
        {
            var big = Clamp(new WindowGeometry.Geom
            {
                Width = 5000, Height = 5000,
            }, minW: 720, minH: 480);
            Assert.Equal(1920, big.Width);
            Assert.Equal(1040, big.Height);

            var small = Clamp(new WindowGeometry.Geom
            {
                Width = 100, Height = 100,
            }, minW: 720, minH: 480);
            Assert.Equal(720, small.Width);
            Assert.Equal(480, small.Height);

            var capped = Clamp(new WindowGeometry.Geom
            {
                Width = 900, Height = 700,
            }, maxW: 800, maxH: 600);
            Assert.Equal(800, capped.Width);
            Assert.Equal(600, capped.Height);
        }

        [Fact]
        public void ClampPosWithoutSizeUsesCurrent()
        {
            var r = Clamp(new WindowGeometry.Geom
            {
                Left = 1800, Top = 1000,
            }, curW: 600, curH: 400);
            Assert.False(r.HasSize);
            Assert.Equal(1920 - 600, r.Left);
            Assert.Equal(1040 - 400, r.Top);
        }

        [Fact]
        public void ClampLeavesAbsentAbsent()
        {
            var r = Clamp(new WindowGeometry.Geom());
            Assert.True(r.IsEmpty);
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
    }
}
