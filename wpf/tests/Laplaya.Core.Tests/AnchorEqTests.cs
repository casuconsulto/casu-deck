using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class AnchorTests
    {
        private static readonly RectD Work = new RectD(0, 0, 1920, 1040);

        [Fact]
        public void NormalizeLegacyAndBogus()
        {
            Assert.Equal("right-center", AnchorMath.Normalize("right"));
            Assert.Equal("left-center", AnchorMath.Normalize("LEFT"));
            Assert.Equal("top-center", AnchorMath.Normalize("top"));
            Assert.Equal("bottom-center", AnchorMath.Normalize("bottom"));
            Assert.Equal("bottom-right", AnchorMath.Normalize("bottom-right"));
            Assert.Equal("bottom-right", AnchorMath.Normalize("somewhere"));
            Assert.Equal("bottom-right", AnchorMath.Normalize(null));
        }

        [Fact]
        public void CornerAndEdgePositions()
        {
            var br = AnchorMath.Position("bottom-right", Work, 560, 64, margin: 10);
            Assert.Equal(1920 - 560 - 10, br.X);
            Assert.Equal(1040 - 64 - 10, br.Y);

            var tl = AnchorMath.Position("top-left", Work, 560, 64, margin: 10);
            Assert.Equal(10, tl.X);
            Assert.Equal(10, tl.Y);

            var bc = AnchorMath.Position("bottom-center", Work, 560, 64, margin: 10);
            Assert.Equal((1920 - 560) / 2.0, bc.X);
            Assert.Equal(1040 - 64 - 10, bc.Y);

            var lc = AnchorMath.Position("left-center", Work, 560, 64, margin: 10);
            Assert.Equal(10, lc.X);
            Assert.Equal((1040 - 64) / 2.0, lc.Y);
        }

        [Fact]
        public void NearestSnaps()
        {
            Assert.Equal("top-left",
                AnchorMath.Nearest(Work, 560, 64, currentX: 40, currentY: 30));
            Assert.Equal("bottom-right",
                AnchorMath.Nearest(Work, 560, 64, currentX: 1300, currentY: 950));
            Assert.Equal("bottom-center",
                AnchorMath.Nearest(Work, 560, 64, currentX: 680, currentY: 960));
            Assert.Equal("right-center",
                AnchorMath.Nearest(Work, 560, 64, currentX: 1350, currentY: 490));
        }

        [Fact]
        public void FlushByDefault()
        {
            // oz dec 14: no margin gap on any anchor
            Assert.Equal(0, AnchorMath.DefaultMargin);
            var br = AnchorMath.Position("bottom-right", Work, 760, 74);
            Assert.Equal(1920 - 760, br.X);
            Assert.Equal(1040 - 74, br.Y);
            var tl = AnchorMath.Position("top-left", Work, 760, 74);
            Assert.Equal(0, tl.X);
            Assert.Equal(0, tl.Y);
            var rc = AnchorMath.Position("right-center", Work, 88, 640);
            Assert.Equal(1920 - 88, rc.X);
            Assert.Equal((1040 - 640) / 2.0, rc.Y);
            var lc = AnchorMath.Position("left-center", Work, 88, 1040);
            Assert.Equal(0, lc.X);
            Assert.Equal(0, lc.Y);
        }

        [Fact]
        public void VerticalSideAnchorsAndSizes()
        {
            Assert.True(AnchorMath.IsVertical("left-center"));
            Assert.True(AnchorMath.IsVertical("right"));
            Assert.False(AnchorMath.IsVertical("bottom-right"));
            Assert.False(AnchorMath.IsVertical("top-center"));

            var horiz = AnchorMath.BarSize("bottom-right", Work);
            Assert.Equal(760, horiz.Width);
            Assert.Equal(74, horiz.Height);

            var vert = AnchorMath.BarSize("right-center", Work);
            Assert.Equal(88, vert.Width);
            Assert.Equal(640, vert.Height); // centered column

            var strip = AnchorMath.BarSize("right-center", Work,
                appbar: true);
            Assert.Equal(88, strip.Width);
            Assert.Equal(1040, strip.Height); // full work height

            // bottom-center appbar = horizontal full-width
            // strip (oz dec 18); corners land on right edge
            var hStrip = AnchorMath.BarSize("bottom-center", Work,
                appbar: true);
            Assert.Equal(88, hStrip.Height);
            Assert.Equal(Work.Width, hStrip.Width);
            Assert.Equal("right-center",
                AnchorMath.AppbarAnchor("bottom-right"));
            Assert.Equal("left-center",
                AnchorMath.AppbarAnchor("left-center"));
        }

        [Fact]
        public void StripRectFullMonitorHeight()
        {
            var bounds = new RectD(1920, 0, 2560, 1440);
            var right = AnchorMath.StripRect("right-center", bounds);
            Assert.Equal(1920 + 2560 - 88, right.Left);
            Assert.Equal(0, right.Top);
            Assert.Equal(88, right.Width);
            Assert.Equal(1440, right.Height);

            var left = AnchorMath.StripRect("left-center", bounds, 120);
            Assert.Equal(1920, left.Left);
            Assert.Equal(120, left.Width);

            // width clamps
            Assert.Equal(64, AnchorMath.StripRect("left-center",
                bounds, 10).Width);
            Assert.Equal(240, AnchorMath.StripRect("left-center",
                bounds, 9999).Width);
            Assert.Equal(88, AnchorMath.ClampStripWidth(0));
        }

        [Fact]
        public void FlushCornersAndEdges()
        {
            var br = AnchorMath.Corners("bottom-right");
            Assert.Equal(12, br.TopLeft);
            Assert.Equal(0, br.TopRight);
            Assert.Equal(0, br.BottomRight);
            Assert.Equal(0, br.BottomLeft);

            var lc = AnchorMath.Corners("left-center");
            Assert.Equal(0, lc.TopLeft);
            Assert.Equal(12, lc.TopRight);
            Assert.Equal(12, lc.BottomRight);
            Assert.Equal(0, lc.BottomLeft);

            Assert.Equal((false, false, true, true),
                AnchorMath.FlushEdges("bottom-right"));
            Assert.Equal((true, false, false, false),
                AnchorMath.FlushEdges("left-center"));
            Assert.Equal((true, true, false, true),
                AnchorMath.FlushEdges("left-center", appbar: true));
            Assert.Equal((false, true, true, true),
                AnchorMath.FlushEdges("right-center", appbar: true));
        }

        [Fact]
        public void NearestForDragAcrossOrientations()
        {
            // drag center near the right edge -> vertical anchor
            Assert.Equal("right-center", AnchorMath.NearestForDrag(
                Work, centerX: 1880, centerY: 520));
            Assert.Equal("left-center", AnchorMath.NearestForDrag(
                Work, centerX: 30, centerY: 520));
            Assert.Equal("bottom-right", AnchorMath.NearestForDrag(
                Work, centerX: 1700, centerY: 1010));
            Assert.Equal("top-center", AnchorMath.NearestForDrag(
                Work, centerX: 960, centerY: 20));
            // appbar strip target is full-height; still nearest
            Assert.Equal("right-center", AnchorMath.NearestForDrag(
                Work, centerX: 1900, centerY: 100, appbar: true));
        }

        [Fact]
        public void AppbarConfig()
        {
            var ini = IniDocument.Parse(
                "[ui]\nanchor=left-center\nappbar=1\nstrip_width=120\n");
            var cfg = ConfigResolver.Resolve(ini, "/base", _ => null);
            Assert.True(cfg.Appbar);
            Assert.Equal(120, cfg.StripWidth);

            var cfg2 = ConfigResolver.Resolve(
                IniDocument.Parse("[ui]\nstrip_width=9999\n"),
                "/base", name => name == "LAPLAYA_APPBAR" ? "1" : null);
            Assert.True(cfg2.Appbar); // env wins
            Assert.Equal(240, cfg2.StripWidth); // clamped

            var cfg3 = ConfigResolver.Resolve(
                IniDocument.Parse(""), "/base", _ => null);
            Assert.False(cfg3.Appbar);
            Assert.Equal(88, cfg3.StripWidth);
        }

        [Fact]
        public void OffsetWorkArea()
        {
            // second monitor to the right, taskbar on the left edge
            var work = new RectD(1980, 0, 1860, 1080);
            var p = AnchorMath.Position("bottom-right", work, 560, 64, margin: 10);
            Assert.Equal(1980 + 1860 - 560 - 10, p.X);
        }
    }

    public class EqTests
    {
        [Fact]
        public void BuildEqV2Shape()
        {
            var eq = new EqState { On = true };
            eq.Gains[0] = 6;
            var node = eq.ToJsonNode();
            Assert.Equal(2, node["v"]!.GetValue<int>());
            Assert.True(node["on"]!.GetValue<bool>());
            Assert.Equal("graphic", node["mode"]!.GetValue<string>());
            Assert.Equal(10, node["graphic"]!["count"]!.GetValue<int>());
            Assert.Equal(10, node["graphic"]!["gains"]!.AsArray().Count);
            Assert.Equal(6.0, node["graphic"]!["gains"]![0]!.GetValue<double>());
            // parametric starter bands ride along even in graphic mode
            Assert.Equal(EqState.DefaultFilters().Count,
                node["parametric"]!["filters"]!.AsArray().Count);
        }

        [Fact]
        public void GainsClampAndResize()
        {
            var eq = new EqState { Gains = new double[] { 99, -99, 3 } };
            eq.Sanitize();
            Assert.Equal(10, eq.Gains.Length);
            Assert.Equal(12, eq.Gains[0]);
            Assert.Equal(-12, eq.Gains[1]);
            Assert.Equal(3, eq.Gains[2]);
            Assert.Equal(0, eq.Gains[9]);
        }

        [Fact]
        public void ParseRoundTrip()
        {
            var eq = new EqState { On = true, Gain = -2 };
            EqPresets.TryApply("bass", eq);
            var parsed = EqState.Parse(eq.ToJsonString());
            Assert.True(parsed.On);
            Assert.Equal(-2, parsed.Gain);
            Assert.Equal(eq.Gains, parsed.Gains);
        }

        [Fact]
        public void ParseTolerant()
        {
            Assert.False(EqState.Parse(null).On);
            Assert.False(EqState.Parse("garbage").On);
            var short_ = EqState.Parse(
                "{\"v\":2,\"on\":true,\"graphic\":{\"count\":3,\"gains\":[1,2,3]}}");
            Assert.True(short_.On);
            Assert.Equal(10, short_.Gains.Length);
            Assert.Equal(3, short_.Gains[2]);
        }

        [Fact]
        public void PresetsExistAndApply()
        {
            foreach (var name in new[] { "flat", "bass", "vocal", "lofi" })
            {
                var eq = new EqState();
                Assert.True(EqPresets.TryApply(name, eq), name);
                Assert.Equal(10, eq.Gains.Length);
            }
            var flat = new EqState();
            flat.Gains[0] = 9;
            EqPresets.TryApply("flat", flat);
            Assert.All(flat.Gains, g => Assert.Equal(0, g));
            Assert.False(EqPresets.TryApply("dubstep", new EqState()));
        }
        [Fact]
        public void HorizontalAppbarTopBottom()
        {
            var work = new RectD(0, 0, 1920, 1040);
            Assert.True(AnchorMath.IsAppbarAnchor("top-center"));
            Assert.True(AnchorMath.IsAppbarAnchor("bottom-center"));
            Assert.False(AnchorMath.IsAppbarAnchor("bottom-right"));
            var size = AnchorMath.BarSize("bottom-center", work,
                appbar: true, stripWidth: 88);
            Assert.Equal(1920, size.Width);
            Assert.InRange(size.Height, 56, 96);
            var strip = AnchorMath.StripRect("top-center",
                new RectD(0, 0, 1920, 1080), 88);
            Assert.Equal(1920, strip.Width);
            Assert.Equal(0, strip.Top);
        }

    }
}
