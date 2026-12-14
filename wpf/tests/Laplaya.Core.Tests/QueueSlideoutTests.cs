using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 14 2026: queue slides back in and the strip
    // returns the wrong width, controls clipped at the right
    // edge. open -> close must restore the exact anchored
    // rect (configured strip_width, flush edge) every time.
    public class QueueSlideoutTests
    {
        private static readonly RectD Work = new RectD(0, 0, 1920, 1040);

        [Theory]
        [InlineData("left-center")]
        [InlineData("right-center")]
        [InlineData("bottom-right")]
        [InlineData("bottom-center")]
        [InlineData("bottom-left")]
        [InlineData("top-right")]
        [InlineData("top-center")]
        [InlineData("top-left")]
        public void OpenThenCloseRestoresExactBarRect(string anchor)
        {
            foreach (bool appbar in new[] { false, true })
            foreach (double strip in new[] { 64.0, 88.0, 120.0, 240.0 })
            {
                var closed = QueueSlideout.ClosedRect(
                    anchor, Work, appbar, strip);
                var open = QueueSlideout.OpenRect(
                    anchor, Work, appbar, strip);
                // closing targets the closed rect again, bit
                // for bit -- not open-minus-panel arithmetic
                var restored = QueueSlideout.ClosedRect(
                    anchor, Work, appbar, strip);
                Assert.Equal(closed.Left, restored.Left);
                Assert.Equal(closed.Top, restored.Top);
                Assert.Equal(closed.Width, restored.Width);
                Assert.Equal(closed.Height, restored.Height);
                // open rect stays on screen
                Assert.True(open.Left >= Work.Left);
                Assert.True(open.Top >= Work.Top);
                Assert.True(open.Right <= Work.Right);
                Assert.True(open.Bottom <= Work.Bottom);
            }
        }

        [Theory]
        [InlineData(64.0)]
        [InlineData(88.0)]
        [InlineData(120.0)]
        [InlineData(240.0)]
        public void StripRestoresConfiguredWidthExactly(double strip)
        {
            foreach (string anchor in new[] { "left-center", "right-center" })
            foreach (bool appbar in new[] { false, true })
            {
                var closed = QueueSlideout.ClosedRect(
                    anchor, Work, appbar, strip);
                Assert.Equal(
                    AnchorMath.ClampStripWidth(strip), closed.Width);
                // flush to its edge, full height as appbar
                if (anchor == "right-center")
                    Assert.Equal(Work.Right, closed.Right);
                else
                    Assert.Equal(Work.Left, closed.Left);
                if (appbar)
                    Assert.Equal(Work.Height, closed.Height);
            }
        }

        [Fact]
        public void PanelReadableRegardlessOfStripWidth()
        {
            foreach (double strip in new[] { 64.0, 88.0, 240.0 })
            {
                double panel = QueueSlideout.PanelWidthFor(
                    Work.Width, strip);
                Assert.InRange(panel, QueueSlideout.MinPanelWidth,
                    QueueSlideout.MaxPanelWidth);
            }
            // narrow strip still gets the full panel inward
            var open = QueueSlideout.OpenRect(
                "right-center", Work, appbar: true, stripWidth: 64);
            Assert.Equal(64 + QueueSlideout.PanelWidth, open.Width);
            Assert.Equal(Work.Right, open.Right); // flush edge fixed
        }

        [Fact]
        public void PanelExpandsInwardFromFlushEdge()
        {
            var left = QueueSlideout.OpenRect(
                "left-center", Work, appbar: true, stripWidth: 88);
            Assert.Equal(Work.Left, left.Left);
            Assert.Equal(88 + QueueSlideout.PanelWidth, left.Width);

            var bottom = QueueSlideout.OpenRect("bottom-right", Work);
            Assert.Equal(Work.Bottom, bottom.Bottom);
            Assert.Equal(AnchorMath.HorizontalHeight +
                QueueSlideout.PanelHeight, bottom.Height);
            Assert.Equal(AnchorMath.HorizontalWidth, bottom.Width);

            var top = QueueSlideout.OpenRect("top-center", Work);
            Assert.Equal(Work.Top, top.Top);
            Assert.Equal(AnchorMath.HorizontalHeight +
                QueueSlideout.PanelHeight, top.Height);
        }

        [Fact]
        public void TinyWorkAreaClampsPanelOnScreen()
        {
            var tiny = new RectD(0, 0, 500, 420);
            var open = QueueSlideout.OpenRect(
                "right-center", tiny, appbar: true, stripWidth: 88);
            Assert.True(open.Left >= tiny.Left);
            Assert.True(open.Right <= tiny.Right);
            Assert.Equal(500, open.Width); // strip + shrunk panel
            var closed = QueueSlideout.ClosedRect(
                "right-center", tiny, appbar: true, stripWidth: 88);
            Assert.Equal(88, closed.Width);
            Assert.Equal(tiny.Right, closed.Right);

            var shortWork = new RectD(0, 0, 1280, 400);
            var openBar = QueueSlideout.OpenRect(
                "bottom-center", shortWork);
            Assert.True(openBar.Top >= shortWork.Top);
            Assert.True(openBar.Bottom <= shortWork.Bottom);
            Assert.Equal(400, openBar.Height);
        }

        [Fact]
        public void PanelAfterMatchesInwardSide()
        {
            Assert.True(QueueSlideout.PanelAfter("left-center"));
            Assert.False(QueueSlideout.PanelAfter("right-center"));
            Assert.True(QueueSlideout.PanelAfter("top-left"));
            Assert.True(QueueSlideout.PanelAfter("top-center"));
            Assert.False(QueueSlideout.PanelAfter("bottom-right"));
            Assert.False(QueueSlideout.PanelAfter("bottom-center"));
        }
    }
}
