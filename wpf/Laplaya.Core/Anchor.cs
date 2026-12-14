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

    // anchored bar placement: 4 corners + 4 edge-centers inside the
    // work area (above the taskbar). alt-drag snaps to the nearest;
    // the anchor is the position, free-floating coords are ignored.
    // same anchor set + legacy aliases as old/laplaya-remote.ahk.
    public static class AnchorMath
    {
        public const string Default = "bottom-right";
        public const double DefaultMargin = 10;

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

        // top-left for the bar at an anchor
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
    }
}
