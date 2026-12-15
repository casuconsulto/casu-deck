using System;

namespace Laplaya.Core
{
    // queue slideout geometry (oz dec 14 2026 video/screenshot:
    // after the queue slid back in, the strip came back the
    // wrong width and its controls were clipped at the screen
    // edge). the panel is a fixed, readable size regardless of
    // strip width, expands inward from the bar/strip, clamps to
    // the work area, and closing restores the exact anchored
    // bar rect -- configured strip_width and all -- so the
    // appbar reservation re-registers at strip size, never at
    // expanded size. pure math here so it is regression-tested
    // in core; the wpf side only animates between these rects
    // and resets its grid to a single cell on close.
    public static class QueueSlideout
    {
        // readable panel width in dips, independent of how
        // narrow the strip is (strip is 64-240, default 88)
        public const double PanelWidth = 460;
        public const double MinPanelWidth = 420;
        public const double MaxPanelWidth = 520;
        // horizontal bar: panel height above/below the bar
        public const double PanelHeight = 380;

        // panel sits after the bar (right of a left strip,
        // below a top bar) or before it (left of a right
        // strip, above a bottom bar): always toward screen
        // center, never off the flush edge
        public static bool PanelAfter(string? anchor)
        {
            var a = AnchorMath.Normalize(anchor);
            return a.StartsWith("top") || a == "left-center";
        }

        // panel width for a vertical strip: the preferred
        // readable width, shrunk only when the work area
        // cannot hold strip + panel (screen clamp wins over
        // the minimum on a genuinely tiny display)
        public static double PanelWidthFor(double workWidth,
            double stripWidth)
        {
            double strip = AnchorMath.ClampStripWidth(stripWidth);
            double room = Math.Max(0, workWidth - strip);
            return Math.Min(PanelWidth, room);
        }

        // panel height for a horizontal bar, same clamp idea
        public static double PanelHeightFor(double workHeight,
            double barHeight)
        {
            double room = Math.Max(0, workHeight - barHeight);
            return Math.Min(PanelHeight, room);
        }

        // the exact rect the bar occupies with the panel
        // closed: anchored size + flush position. for a strip
        // this is ClampStripWidth(configured strip_width)
        // wide -- the regression oz hit was anything else.
        public static RectD ClosedRect(string? anchor, RectD work,
            bool appbar = false,
            double stripWidth = AnchorMath.DefaultStripWidth)
        {
            var size = AnchorMath.BarSize(anchor, work, appbar,
                stripWidth);
            var pos = AnchorMath.Position(anchor, work,
                size.Width, size.Height);
            return new RectD(pos.X, pos.Y, size.Width, size.Height);
        }

        // expanded window rect with the panel open, grown
        // inward from the closed rect and clamped inside the
        // work area. the flush edge stays flush: a right
        // strip's right edge does not move, a bottom bar's
        // bottom edge does not move, etc.
        public static RectD OpenRect(string? anchor, RectD work,
            bool appbar = false,
            double stripWidth = AnchorMath.DefaultStripWidth)
        {
            var closed = ClosedRect(anchor, work, appbar, stripWidth);
            bool after = PanelAfter(anchor);
            double left = closed.Left, top = closed.Top;
            double width = closed.Width, height = closed.Height;
            if (AnchorMath.IsVertical(anchor))
            {
                double panel = PanelWidthFor(work.Width, stripWidth);
                width = closed.Width + panel;
                if (!after) left = closed.Right - width;
            }
            else
            {
                double panel = PanelHeightFor(work.Height,
                    closed.Height);
                height = closed.Height + panel;
                if (!after) top = closed.Bottom - height;
            }
            // screen clamp: never spill past the work area,
            // even if the closed rect somehow started outside
            width = Math.Min(width, work.Width);
            height = Math.Min(height, work.Height);
            left = Math.Min(Math.Max(left, work.Left),
                work.Right - width);
            top = Math.Min(Math.Max(top, work.Top),
                work.Bottom - height);
            return new RectD(left, top, width, height);
        }
    }
}
