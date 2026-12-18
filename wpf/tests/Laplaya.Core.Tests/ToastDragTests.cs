using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // sideways drag dismisses one toast; no stack
    // dragging at all (oz dec 18 13:08 cst + correction).
    public sealed class ToastDragTests
    {
        [Theory]
        [InlineData(0, 0)]
        [InlineData(5, -5)]
        [InlineData(13, 13)]
        public void SmallMovementIsUndecided(
            double dx, double dy)
        {
            Assert.Equal(ToastDragMode.Undecided,
                ToastDrag.Decide(dx, dy));
        }

        [Theory]
        [InlineData(40, 0)]
        [InlineData(-40, 5)]
        [InlineData(30, 20)]   // exactly 1.5x dominates
        [InlineData(-120, -40)]
        public void HorizontalDragSwipes(
            double dx, double dy)
        {
            Assert.Equal(ToastDragMode.Swipe,
                ToastDrag.Decide(dx, dy));
        }

        [Theory]
        [InlineData(0, 40)]
        [InlineData(5, -60)]
        [InlineData(29, 20)]   // diagonal: ignored
        [InlineData(-20, -20)]
        public void VerticalOrDiagonalDragIsIgnored(
            double dx, double dy)
        {
            Assert.Equal(ToastDragMode.Ignored,
                ToastDrag.Decide(dx, dy));
        }

        [Fact]
        public void DismissThresholdIsFloorOrWidthFraction()
        {
            // toast width 380: 25% = 95 > 90 floor
            Assert.Equal(95,
                ToastDrag.DismissThresholdPx(380));
            // narrow toast: floor wins
            Assert.Equal(90,
                ToastDrag.DismissThresholdPx(200));
            Assert.Equal(90,
                ToastDrag.DismissThresholdPx(0));
        }

        [Theory]
        [InlineData(94, false)]
        [InlineData(95, true)]
        [InlineData(-200, true)]
        [InlineData(0, false)]
        public void ReleasePastThresholdDismisses(
            double dx, bool expected)
        {
            Assert.Equal(expected,
                ToastDrag.ShouldDismiss(dx, 380));
        }

        [Fact]
        public void SwipeFadesWithTravelButNeverVanishes()
        {
            Assert.Equal(1, ToastDrag.SwipeOpacity(0, 380));
            var mid = ToastDrag.SwipeOpacity(95, 380);
            Assert.InRange(mid, 0.7, 0.85);
            Assert.Equal(0.15,
                ToastDrag.SwipeOpacity(1000, 380), 10);
            Assert.Equal(
                ToastDrag.SwipeOpacity(120, 380),
                ToastDrag.SwipeOpacity(-120, 380));
        }
    }
}
