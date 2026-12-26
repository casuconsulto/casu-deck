using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Hub
{
    // ansi popout sizing (oz dec 16 2026: "ansi art viewer
    // matched to the size of the ansi art"; dec 26: no
    // scrollbars, art fully displayed). pure math so the
    // window is a thin shell: font scales down to fit
    // BOTH the widest line and the full height inside
    // the work area -- below the old floor if that is
    // what fitting takes (fontFloor kept for config
    // compat, no longer a scroll trigger). window hugs
    // the block plus chrome, capped at 95% of the work
    // area; the viewer scales content to the window on
    // manual resize, so nothing ever scrolls. small art
    // gets a small window, never a cavern.
    public static class AnsiViewerSize
    {
        public const double FontCap = 20;
        public const double FontFloor = 8;
        // consolas advance ~0.55em; 0.58 leaves slack so
        // the matched width never triggers a stray
        // horizontal scrollbar from rounding
        public const double CharRatio = 0.58;
        public const double LineRatio = 1.25;
        // window chrome around the art: border padding
        // 14*2 + pre padding 12*2 horizontally; border
        // 14*2 + header row ~38 + pre padding 12*2
        // vertically. keep in sync with AnsiViewerWindow.
        public const double ChromeWidth = 52;
        public const double ChromeHeight = 90;
        public const double Scrollbar = 16;
        // header (copy + close + pin overlay) needs room
        // even for a 1-column block
        public const double MinWidth = 280;
        public const double MinHeight = 180;
        public const double WorkFraction = 0.95;

        public sealed class Result
        {
            public double FontSize;
            public double Width;
            public double Height;
            public bool ScrollsX;
            public bool ScrollsY;
            public int Columns;
            public int Rows;
        }

        public static Result Compute(
            IEnumerable<string>? lines,
            double workWidth, double workHeight,
            double fontCap = FontCap, double fontFloor = FontFloor)
        {
            var list = IrcFormat.SanitizeArtLines(lines);
            int cols = list.Count == 0 ? 0
                : list.Max(IrcFormat.VisibleColumns);
            return Compute(cols, list.Count,
                workWidth, workHeight, fontCap, fontFloor);
        }

        public static Result Compute(int columns, int rows,
            double workWidth, double workHeight,
            double fontCap = FontCap, double fontFloor = FontFloor)
        {
            fontCap = Math.Max(2, fontCap);
            fontFloor = Math.Min(fontCap, Math.Max(2, fontFloor));
            columns = Math.Max(0, columns);
            rows = Math.Max(0, rows);
            double capW = Math.Max(200,
                workWidth * WorkFraction);
            double capH = Math.Max(160,
                workHeight * WorkFraction);

            // font: largest size whose whole block fits
            // the capped width AND height, at most cap.
            // no floor clamp: fitting beats legibility
            // floor, and the viewer's content scaling
            // covers any residual rounding.
            double font = fontCap;
            if (columns > 0)
                font = Math.Min(font,
                    (capW - ChromeWidth) /
                    (columns * CharRatio));
            if (rows > 0)
                font = Math.Min(font,
                    (capH - ChromeHeight) /
                    (rows * LineRatio));
            font = Math.Max(0.5, font);

            double artW = columns * CharRatio * font;
            double artH = rows * LineRatio * font;
            double width = Math.Min(capW,
                artW + ChromeWidth);
            double height = Math.Min(capH,
                artH + ChromeHeight);
            bool scrollsX = false;
            bool scrollsY = false;

            width = Math.Min(capW,
                Math.Max(MinWidth, width));
            height = Math.Min(capH,
                Math.Max(MinHeight, height));

            return new Result
            {
                FontSize = font,
                Width = Math.Ceiling(width),
                Height = Math.Ceiling(height),
                ScrollsX = scrollsX,
                ScrollsY = scrollsY,
                Columns = columns,
                Rows = rows,
            };
        }
    }
}
