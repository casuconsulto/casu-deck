using System;
using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    // where the toast stack anchors (oz jan 1 2027:
    // library button on the bar stopped receiving
    // hover/click below a certain point -- the
    // bottom-right toast stack sat topmost over the
    // bar's lower buttons, so mouse-enter/click
    // landed on a toast, the bar faded idle, and
    // dragging one toast aside just restacked the
    // next into the same spot). the stack must
    // never cover the bar: placement starts at the
    // legacy bottom-right corner and, when that
    // rect intersects the bar's actual bounds,
    // shifts the smallest distance that clears it
    // (left of a right strip, above a bottom bar),
    // then falls back to the other corners. pure
    // math; the shell lends the bar's live bounds
    // through the toasts config snapshot and the
    // module applies the result in Restack.
    public readonly struct ToastStackPlacement
    {
        public ToastStackPlacement(double left,
            double edgeY, bool growUp)
        {
            Left = left; EdgeY = edgeY;
            GrowUp = growUp;
        }
        // stack column left edge
        public double Left { get; }
        // bottom edge when GrowUp, top edge when not
        public double EdgeY { get; }
        public bool GrowUp { get; }
    }

    public static class ToastPlacement
    {
        public const double Margin = 12;

        public static ToastStackPlacement Place(
            RectD work, RectD bar, double toastWidth,
            double stackHeight, double margin = Margin)
        {
            double w = Math.Max(1, toastWidth);
            double h = Math.Max(1, stackHeight);
            // legacy corner: bottom-right, grow up
            var home = new ToastStackPlacement(
                work.Right - w - margin,
                work.Bottom - margin, true);
            if (bar.Width <= 0 || bar.Height <= 0)
                return home;
            if (!Intersects(StackRect(home, w, h), bar))
                return home;

            var candidates =
                new List<ToastStackPlacement>
                {
                    // left of the bar, same baseline
                    new ToastStackPlacement(
                        bar.Left - margin - w,
                        work.Bottom - margin, true),
                    // above the bar, same right edge
                    new ToastStackPlacement(
                        work.Right - w - margin,
                        bar.Top - margin, true),
                    // other corners
                    new ToastStackPlacement(
                        work.Left + margin,
                        work.Bottom - margin, true),
                    new ToastStackPlacement(
                        work.Right - w - margin,
                        work.Top + margin, false),
                    new ToastStackPlacement(
                        work.Left + margin,
                        work.Top + margin, false),
                };

            ToastStackPlacement? best = null;
            double bestCost = double.MaxValue;
            foreach (var c in candidates)
            {
                var rect = StackRect(c, w, h);
                if (!Inside(rect, work)) continue;
                if (Intersects(rect, bar)) continue;
                double dx = c.Left - home.Left;
                double dy = (c.GrowUp
                    ? c.EdgeY : c.EdgeY + h) - home.EdgeY;
                double cost = dx * dx + dy * dy;
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = c;
                }
            }
            if (best != null) return best.Value;

            // nothing fully clears (bar + stack fill
            // the work area): least bar overlap wins,
            // home corner keeps ties -- deterministic,
            // never worse than the legacy spot.
            var fallback = home;
            double fallbackOverlap =
                OverlapArea(StackRect(home, w, h), bar);
            foreach (var c in candidates)
            {
                var rect = StackRect(c, w, h);
                if (!Inside(rect, work)) continue;
                double overlap = OverlapArea(rect, bar);
                if (overlap < fallbackOverlap)
                {
                    fallbackOverlap = overlap;
                    fallback = c;
                }
            }
            return fallback;
        }

        public static RectD StackRect(
            ToastStackPlacement p, double width,
            double height) =>
            new RectD(p.Left,
                p.GrowUp ? p.EdgeY - height : p.EdgeY,
                width, height);

        private static bool Intersects(RectD a, RectD b) =>
            a.Left < b.Right && b.Left < a.Right &&
            a.Top < b.Bottom && b.Top < a.Bottom;

        private static bool Inside(RectD r, RectD work) =>
            r.Left >= work.Left && r.Top >= work.Top &&
            r.Right <= work.Right &&
            r.Bottom <= work.Bottom;

        private static double OverlapArea(RectD a, RectD b)
        {
            double w = Math.Min(a.Right, b.Right) -
                Math.Max(a.Left, b.Left);
            double h = Math.Min(a.Bottom, b.Bottom) -
                Math.Max(a.Top, b.Top);
            return w <= 0 || h <= 0 ? 0 : w * h;
        }
    }
}
