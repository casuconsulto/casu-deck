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
            Assert.Empty(node["parametric"]!["filters"]!.AsArray());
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
    }
}
