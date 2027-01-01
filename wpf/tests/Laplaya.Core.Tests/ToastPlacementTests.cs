using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // toast stack never covers the bar (oz jan 1
    // 2027: library button under the stack lost
    // hover/click). work area 1920x1040, toast
    // column 380 wide.
    public sealed class ToastPlacementTests
    {
        private static readonly RectD Work =
            new RectD(0, 0, 1920, 1040);

        private static RectD Rect(
            ToastStackPlacement p, double h = 200) =>
            ToastPlacement.StackRect(p, 380, h);

        [Fact]
        public void NoBarKeepsLegacyBottomRight()
        {
            var p = ToastPlacement.Place(Work,
                new RectD(0, 0, 0, 0), 380, 200);
            Assert.True(p.GrowUp);
            Assert.Equal(1920 - 380 - 12, p.Left);
            Assert.Equal(1040 - 12, p.EdgeY);
        }

        [Fact]
        public void RightStripBarShiftsStackLeftOfIt()
        {
            // vertical bar, right edge, 88 wide,
            // centered 640 tall -- the reported case
            var bar = new RectD(1920 - 88, 200, 88, 640);
            var p = ToastPlacement.Place(Work, bar,
                380, 300);
            var r = Rect(p, 300);
            Assert.True(p.GrowUp);
            Assert.True(r.Right <= bar.Left,
                "stack right " + r.Right +
                " overlaps bar left " + bar.Left);
            // same baseline, smallest shift
            Assert.Equal(1040 - 12, p.EdgeY);
            Assert.Equal(bar.Left - 12 - 380, p.Left);
        }

        [Fact]
        public void FullHeightRightStripAlsoClears()
        {
            var bar = new RectD(1920 - 88, 0, 88, 1040);
            var p = ToastPlacement.Place(Work, bar,
                380, 300);
            Assert.True(Rect(p, 300).Right <= bar.Left);
        }

        [Fact]
        public void BottomBarShiftsStackAboveIt()
        {
            var bar = new RectD(1160, 1040 - 74,
                760, 74);
            var p = ToastPlacement.Place(Work, bar,
                380, 200);
            var r = Rect(p);
            Assert.True(p.GrowUp);
            Assert.True(r.Bottom <= bar.Top,
                "stack bottom " + r.Bottom +
                " overlaps bar top " + bar.Top);
            Assert.Equal(1920 - 380 - 12, p.Left);
        }

        [Fact]
        public void LeftStripBarKeepsBottomRight()
        {
            var bar = new RectD(0, 200, 88, 640);
            var p = ToastPlacement.Place(Work, bar,
                380, 300);
            Assert.Equal(1920 - 380 - 12, p.Left);
            Assert.Equal(1040 - 12, p.EdgeY);
        }

        [Fact]
        public void TallStackStillClearsRightStrip()
        {
            // billion notifications: stack nearly
            // work-height still clears horizontally
            var bar = new RectD(1920 - 88, 200, 88, 640);
            var p = ToastPlacement.Place(Work, bar,
                380, 900);
            Assert.True(Rect(p, 900).Right <= bar.Left);
        }
    }
}
