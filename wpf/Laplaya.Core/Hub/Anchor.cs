using System;
using System.Collections.Generic;

namespace Laplaya.Core
{
    public readonly struct RectD
    {
        public RectD(double left, double top, double width, double height)
        {
            Left = left; Top = top; Width = width; Height = height;
        }
        public double Left { get; }
        public double Top { get; }
        public double Width { get; }
        public double Height { get; }
        public double Right => Left + Width;
        public double Bottom => Top + Height;
    }

    public readonly struct PointD
    {
        public PointD(double x, double y) { X = x; Y = y; }
        public double X { get; }
        public double Y { get; }
    }

    public readonly struct SizeD
    {
        public SizeD(double width, double height)
        {
            Width = width; Height = height;
        }
        public double Width { get; }
        public double Height { get; }
    }

    // corner radii in wpf CornerRadius order (tl, tr, br, bl)
    public readonly struct CornersD
    {
        public CornersD(double topLeft, double topRight,
            double bottomRight, double bottomLeft)
        {
            TopLeft = topLeft; TopRight = topRight;
            BottomRight = bottomRight; BottomLeft = bottomLeft;
        }
        public double TopLeft { get; }
        public double TopRight { get; }
        public double BottomRight { get; }
        public double BottomLeft { get; }
    }

    // anchored bar placement: 4 corners + 4 edge-centers, flush
    // against the work-area edges (no margin gap; oz dec 14).
    // side-middle anchors (left-center/right-center) switch the
    // bar to a vertical layout; with appbar mode on they become a
    // full-height strip that reserves screen space (windows
    // appbar), so maximized/fullscreen windows stop at its edge.
    // alt-drag snaps to the nearest anchor; the anchor is the
    // position, free-floating coords are ignored.
    // same anchor set + legacy aliases as old/laplaya-remote.ahk.
    public static class AnchorMath
    {
        public const string Default = "bottom-right";
        // flush: anchors sit directly on the work-area edge
        public const double DefaultMargin = 0;

        public const double HorizontalWidth = 760;
        public const double HorizontalHeight = 74;
        public const double DefaultStripWidth = 88;
        public const double MinStripWidth = 64;
        public const double MaxStripWidth = 240;
        // vertical bar without appbar: centered, this tall at most
        public const double VerticalMaxHeight = 640;

        public static readonly IReadOnlyList<string> All = new[]
        {
            "bottom-right", "bottom-center", "bottom-left",
            "top-right", "top-center", "top-left",
            "right-center", "left-center",
        };

        public static string Normalize(string? anchor)
        {
            switch ((anchor ?? "").Trim().ToLowerInvariant())
            {
                case "right": return "right-center";
                case "left": return "left-center";
                case "top": return "top-center";
                case "bottom": return "bottom-center";
            }
            var a = (anchor ?? "").Trim().ToLowerInvariant();
            foreach (var known in All)
                if (known == a) return a;
            return Default;
        }

        // side-middle anchors get the vertical layout
        public static bool IsVertical(string? anchor)
        {
            var a = Normalize(anchor);
            return a == "left-center" || a == "right-center";
        }

        // appbar strip: side edges vertical, top/bottom-center
        // horizontal full-width (oz dec 18); corners exit
        public static bool IsAppbarAnchor(string? anchor)
        {
            var a = Normalize(anchor);
            return IsVertical(a) || a == "top-center" ||
                a == "bottom-center";
        }

        public static string AppbarAnchor(string? anchor) =>
            IsAppbarAnchor(anchor) ? Normalize(anchor)
                : "right-center";

        public static double ClampStripWidth(double width)
        {
            if (double.IsNaN(width) || width <= 0) return DefaultStripWidth;
            return Math.Min(MaxStripWidth, Math.Max(MinStripWidth, width));
        }

        // bar size at an anchor. vertical + appbar = full work-area
        // height strip; vertical alone = centered column.
        public static SizeD BarSize(string? anchor, RectD work,
            bool appbar = false, double stripWidth = DefaultStripWidth)
        {
            if (!IsVertical(anchor))
                return appbar && IsAppbarAnchor(anchor)
                    ? new SizeD(work.Width, Math.Min(96,
                        Math.Max(56, ClampStripWidth(stripWidth))))
                    : new SizeD(
                        Math.Min(HorizontalWidth, work.Width),
                        HorizontalHeight);
            double w = Math.Min(ClampStripWidth(stripWidth), work.Width);
            double h = appbar
                ? work.Height
                : Math.Min(VerticalMaxHeight, work.Height);
            return new SizeD(w, h);
        }

        // top-left for the bar at an anchor, flush by default
        public static PointD Position(string? anchor, RectD work,
            double width, double height, double margin = DefaultMargin)
        {
            double left = work.Left + margin;
            double right = work.Right - width - margin;
            double centerX = work.Left + (work.Width - width) / 2;
            double top = work.Top + margin;
            double bottom = work.Bottom - height - margin;
            double centerY = work.Top + (work.Height - height) / 2;
            switch (Normalize(anchor))
            {
                case "bottom-left": return new PointD(left, bottom);
                case "bottom-center": return new PointD(centerX, bottom);
                case "top-left": return new PointD(left, top);
                case "top-center": return new PointD(centerX, top);
                case "top-right": return new PointD(right, top);
                case "left-center": return new PointD(left, centerY);
                case "right-center": return new PointD(right, centerY);
                default: return new PointD(right, bottom); // bottom-right
            }
        }

        // full strip rect for appbar registration: flush to the
        // side edge, spanning the whole monitor height (the shell
        // adjusts via ABM_QUERYPOS/SETPOS around taskbar + other
        // appbars). bounds = monitor rect, not work area.
        public static RectD StripRect(string? anchor, RectD bounds,
            double stripWidth = DefaultStripWidth)
        {
            double w = Math.Min(ClampStripWidth(stripWidth), bounds.Width);
            switch (Normalize(anchor))
            {
                case "left-center":
                    return new RectD(bounds.Left, bounds.Top, w,
                        bounds.Height);
                case "top-center":
                    return new RectD(bounds.Left, bounds.Top,
                        bounds.Width, Math.Min(96,
                            Math.Max(56, w)));
                case "bottom-center":
                    var h = Math.Min(96, Math.Max(56, w));
                    return new RectD(bounds.Left,
                        bounds.Bottom - h, bounds.Width, h);
                default:
                    return new RectD(bounds.Right - w, bounds.Top,
                        w, bounds.Height);
            }
        }

        // flush edges are square, free edges keep the radius, so
        // the bar reads as docked rather than floating near an edge
        public static CornersD Corners(string? anchor, double radius = 12)
        {
            switch (Normalize(anchor))
            {
                // flush right + bottom: only top-left is free
                case "bottom-right": return new CornersD(radius, 0, 0, 0);
                case "bottom-left": return new CornersD(0, radius, 0, 0);
                case "top-right": return new CornersD(0, 0, 0, radius);
                case "top-left": return new CornersD(0, 0, radius, 0);
                // flush bottom only
                case "bottom-center":
                    return new CornersD(radius, radius, 0, 0);
                case "top-center":
                    return new CornersD(0, 0, radius, radius);
                // flush side only: inner corners rounded
                case "left-center":
                    return new CornersD(0, radius, radius, 0);
                case "right-center":
                    return new CornersD(radius, 0, 0, radius);
                default: return new CornersD(radius, 0, 0, 0);
            }
        }

        // which edges sit flush on the work area / monitor, so
        // the border can drop on those sides (left, top, right,
        // bottom). appbar strip is flush top+bottom too.
        public static (bool Left, bool Top, bool Right, bool Bottom)
            FlushEdges(string? anchor, bool appbar = false)
        {
            switch (Normalize(anchor))
            {
                case "bottom-right": return (false, false, true, true);
                case "bottom-left": return (true, false, false, true);
                case "top-right": return (false, true, true, false);
                case "top-left": return (true, true, false, false);
                case "bottom-center": return (appbar, false, appbar, true);
                case "top-center": return (appbar, true, appbar, false);
                case "left-center": return (true, appbar, false, appbar);
                case "right-center": return (false, appbar, true, appbar);
                default: return (false, false, true, true);
            }
        }

        public static string Nearest(RectD work, double width, double height,
            double currentX, double currentY, double margin = DefaultMargin)
        {
            string best = Default;
            double bestDist = double.MaxValue;
            foreach (var anchor in All)
            {
                var p = Position(anchor, work, width, height, margin);
                double dx = p.X - currentX, dy = p.Y - currentY;
                double d = dx * dx + dy * dy;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = anchor;
                }
            }
            return best;
        }

        // nearest anchor for a dragged bar whose size changes with
        // orientation: distance from the drag center to each
        // anchor's target rect (0 when inside it), so a horizontal
        // bar dragged to a side edge snaps to the (vertical) side
        // anchor, and a full-height strip target wins anywhere
        // along its edge, not just near its center
        public static string NearestForDrag(RectD work,
            double centerX, double centerY,
            bool appbar = false, double stripWidth = DefaultStripWidth)
        {
            string best = Default;
            double bestDist = double.MaxValue;
            foreach (var anchor in All)
            {
                var size = BarSize(anchor, work, appbar, stripWidth);
                var p = Position(anchor, work, size.Width, size.Height);
                double dx = Math.Max(0, Math.Max(
                    p.X - centerX, centerX - (p.X + size.Width)));
                double dy = Math.Max(0, Math.Max(
                    p.Y - centerY, centerY - (p.Y + size.Height)));
                double d = dx * dx + dy * dy;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = anchor;
                }
            }
            return best;
        }
    }

    // appbar reservation churn guard (oz dec 21
    // 2026 dnd/tray/clock-doubling bursts):
    // ABM_SETPOS can broadcast ABN_POSCHANGED,
    // whose handler repositions, whose SETPOS
    // broadcasts again -- a self-loop resizing
    // the work area / taskbar in bursts. the
    // break: query first (ABM_QUERYPOS is a
    // question, not a commit), commit only
    // when the shell-approved rect actually
    // changed. taskbar really moved -> approved
    // rect differs -> SETPOS lands. our own
    // echo -> approved identical -> no commit,
    // loop dies in one iteration.
    public static class AppbarPlacement
    {
        // physical px; 1px tolerance absorbs
        // dpi rounding jitter between queries
        public static bool RectNearlyEqual(
            RectD a, RectD b, double tol = 1) =>
            Math.Abs(a.Left - b.Left) <= tol &&
            Math.Abs(a.Top - b.Top) <= tol &&
            Math.Abs(a.Width - b.Width) <= tol &&
            Math.Abs(a.Height - b.Height) <= tol;

        // registered=false (fresh ABM_NEW) always
        // commits; otherwise commit only on a
        // real approved-rect change
        public static bool ShouldSetPos(
            bool registered, RectD? lastApproved,
            RectD queriedApproved) =>
            !registered || lastApproved == null ||
            !RectNearlyEqual(lastApproved.Value,
                queriedApproved);
    }
}
