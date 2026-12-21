using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Laplaya.Core.Hub;

namespace CasuDeck.LaIrc
{
    // renders a ShareImageCard to a themed png (oz dec 17
    // 14:31 cst): deck panel/ink/accent + mono/emphasis
    // fonts from app resources, nick in its palette color.
    public static class ShareImageRenderer
    {
        private static readonly string[] NickHex =
        {
            "#7CFC9A", "#FF2EC4", "#4DD8FF", "#FFD24D",
            "#B48CFF", "#FF8A5C", "#5CFFD1", "#FF5C7A",
        };

        private static Brush Res(string key, string hex)
        {
            if (Application.Current?.TryFindResource(key)
                    is Brush b)
                return b;
            var fb = new SolidColorBrush(
                (Color)ColorConverter
                    .ConvertFromString(hex));
            fb.Freeze();
            return fb;
        }

        private static FontFamily Font(
            string key, string fallback)
        {
            if (Application.Current?.TryFindResource(key)
                    is FontFamily f)
                return f;
            return new FontFamily(fallback);
        }

        private static FormattedText Text(
            string s, FontFamily font, double size,
            Brush brush, bool bold = false)
        {
            return new FormattedText(
                s, CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface(font,
                    FontStyles.Normal,
                    bold ? FontWeights.Bold
                         : FontWeights.Normal,
                    FontStretches.Normal),
                size, brush, 1.0);
        }

        public static BitmapSource Render(
            ShareImageCard card)
        {
            int w = ShareImageCard.Width;
            int h = card.Height;
            var bg = Res("Bg", "#0A0A0C");
            var panel = Res("Panel", "#121216");
            var ink = Res("Ink", "#E8E8E8");
            var muted = Res("Muted", "#8A8A94");
            var accent = Res("Accent", "#7CFC9A");
            var line = Res("Line", "#2A2A32");
            var nickBrush = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(
                    NickHex[((card.NickColorSlot %
                        NickHex.Length) +
                        NickHex.Length) %
                        NickHex.Length]));
            var mono = Font("FontMono", "Consolas");
            var emph = Font("FontEmphasis", "Consolas");
            int pad = ShareImageCard.Pad;

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(bg, null,
                    new Rect(0, 0, w, h));
                dc.DrawRoundedRectangle(panel,
                    new Pen(line, 2),
                    new Rect(24, 24, w - 48, h - 48),
                    18, 18);
                // accent bar left
                dc.DrawRectangle(accent, null,
                    new Rect(24, 24, 8, h - 48));
                // header: nick + channel/timestamp
                dc.DrawText(Text(card.Nick, emph, 44,
                    nickBrush, true), new Point(pad, pad));
                var meta = card.Channel + "  ·  " +
                    card.Timestamp;
                dc.DrawText(Text(meta, mono, 28, muted),
                    new Point(pad,
                        pad + 58));
                // body
                double y = pad +
                    ShareImageCard.HeaderH + 24;
                foreach (var l in card.Lines)
                {
                    dc.DrawText(Text(l, mono, 42, ink),
                        new Point(pad, y));
                    y += ShareImageCard.LineH;
                }
                // footer
                dc.DrawText(Text("la.irc · casu-deck",
                    mono, 24, muted),
                    new Point(pad, h - pad - 34));
            }
            var bmp = new RenderTargetBitmap(
                w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }

        private static Brush NickBrush(int slot)
        {
            var b = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(
                    NickHex[((slot % NickHex.Length) +
                        NickHex.Length) %
                        NickHex.Length]));
            b.Freeze();
            return b;
        }

        // slice card (oz dec 18 14:04 cst): channel +
        // range header, then chat-log rows -- time muted,
        // nick palette-colored, body wrapped with hanging
        // indent; system rows muted whole
        public static BitmapSource RenderSlice(
            ShareImageSlice slice)
        {
            int w = ShareImageSlice.Width;
            int h = slice.Height;
            var bg = Res("Bg", "#0A0A0C");
            var panel = Res("Panel", "#121216");
            var ink = Res("Ink", "#E8E8E8");
            var muted = Res("Muted", "#8A8A94");
            var accent = Res("Accent", "#7CFC9A");
            var line = Res("Line", "#2A2A32");
            var mono = Font("FontMono", "Consolas");
            var emph = Font("FontEmphasis", "Consolas");
            int pad = ShareImageSlice.Pad;

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(bg, null,
                    new Rect(0, 0, w, h));
                dc.DrawRoundedRectangle(panel,
                    new Pen(line, 2),
                    new Rect(24, 24, w - 48, h - 48),
                    18, 18);
                dc.DrawRectangle(accent, null,
                    new Rect(24, 24, 8, h - 48));
                dc.DrawText(Text(slice.Channel, emph, 40,
                    ink, true), new Point(pad, pad));
                dc.DrawText(Text(
                    slice.RangeText + "  ·  " +
                    slice.Entries.Count + " messages" +
                    (slice.Truncated
                        ? " (first " +
                          ShareImageSlice.MaxMessages +
                          ")"
                        : ""),
                    mono, 26, muted),
                    new Point(pad, pad + 52));
                double y = pad +
                    ShareImageSlice.HeaderH + 20;
                foreach (var e in slice.Entries)
                {
                    var bodyBrush =
                        e.System ? muted : ink;
                    for (int i = 0;
                         i < e.Lines.Count; i++)
                    {
                        double x = pad;
                        if (i == 0)
                        {
                            var time = Text(e.Time + " ",
                                mono, 30, muted);
                            dc.DrawText(time,
                                new Point(x, y));
                            x += time.Width;
                            if (e.Nick != "")
                            {
                                var nick = Text(
                                    e.Nick + " ", emph, 30,
                                    NickBrush(
                                        e.NickColorSlot),
                                    true);
                                dc.DrawText(nick,
                                    new Point(x, y));
                                x += nick.Width;
                            }
                        }
                        else x = pad + 36;
                        dc.DrawText(Text(e.Lines[i],
                            mono, 30, bodyBrush),
                            new Point(x, y));
                        y += ShareImageSlice.LineH;
                    }
                    y += ShareImageSlice.EntryGap;
                }
                dc.DrawText(Text("la.irc · casu-deck",
                    mono, 24, muted),
                    new Point(pad, h - pad - 34));
            }
            var bmp = new RenderTargetBitmap(
                w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }

        public static byte[] PngBytes(BitmapSource bmp)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }
    }
}
