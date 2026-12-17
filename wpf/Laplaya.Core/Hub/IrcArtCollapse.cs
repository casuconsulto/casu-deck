using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Laplaya.Core.Hub
{
    // client-side ansi collapse (oz dec 16 22:50 cst):
    // background-colored-space art lines strip to empty,
    // so daemon burst classification saw all_empty and raw
    // lines reached the panel expanded. grouping here also
    // repairs history already stored raw. a run of >=4
    // consecutive art-like chat lines, same nick/channel,
    // close in time, becomes one summary message carrying
    // the raw lines as ArtLines -- MessageRow then gives
    // summary-link/popout, or inline block when the
    // ansi-inline toggle is on.
    public static class IrcArtCollapse
    {
        public const int MinLines = 4;
        public const double MaxGapSeconds = 180;

        private static readonly Regex ColorRe = new Regex(
            "\u0003(?:[0-9]{1,2}(?:,[0-9]{1,2})?)?");
        private static readonly Regex BgColorRe = new Regex(
            "\u0003[0-9]{1,2},[0-9]{1,2}");

        public sealed class Segment
        {
            public IrcMessage Message { get; set; } =
                new IrcMessage();
            public List<IrcMessage> Sources { get; set; } =
                new List<IrcMessage>();
            public bool Collapsed => Sources.Count > 1;
        }

        public static bool IsArtLine(IrcMessage m)
        {
            if (!m.IsChat || m.Type == "action" || m.IsArt)
                return false;
            string text = m.Text ?? "";
            if (text == "") return false;
            string plain = IrcFormat.PlainText(text);
            int blocks = plain.Count(r =>
                (r >= 0x2500 && r <= 0x259f) ||
                (r >= 0x25a0 && r <= 0x25ff));
            if (blocks >= 3) return true;
            int colors = ColorRe.Matches(text).Count;
            if (colors >= 4) return true;
            // colored spaces are ink: bg code + a plain
            // body that is spaces / block-ish / low-alpha
            if (BgColorRe.IsMatch(text))
            {
                string trimmed = plain.Trim();
                if (trimmed == "") return plain.Length >= 2;
                int alpha = trimmed.Count(char.IsLetterOrDigit);
                if ((double)alpha / trimmed.Length < 0.35)
                    return true;
            }
            string clean = plain.Trim();
            if (clean.Length >= 10)
            {
                int alpha = clean.Count(char.IsLetterOrDigit);
                if ((double)alpha / clean.Length < 0.20)
                    return true;
            }
            return false;
        }

        public static List<Segment> Group(
            IEnumerable<IrcMessage> messages)
        {
            var list = messages.ToList();
            var outSegs = new List<Segment>();
            int i = 0;
            while (i < list.Count)
            {
                if (!IsArtLine(list[i]))
                {
                    outSegs.Add(Single(list[i]));
                    i++;
                    continue;
                }
                int j = i + 1;
                while (j < list.Count &&
                       IsArtLine(list[j]) &&
                       list[j].Nick == list[i].Nick &&
                       list[j].Channel == list[i].Channel &&
                       Math.Abs(list[j].Ts - list[j - 1].Ts) <=
                           MaxGapSeconds)
                    j++;
                if (j - i >= MinLines)
                {
                    var run = list.GetRange(i, j - i);
                    var first = run[0];
                    outSegs.Add(new Segment
                    {
                        Sources = run,
                        Message = new IrcMessage
                        {
                            Id = first.Id,
                            Ts = first.Ts,
                            Type = first.Type,
                            Nick = first.Nick,
                            Prefix = first.Prefix,
                            Channel = first.Channel,
                            Echo = first.Echo,
                            IsArt = true,
                            Text = "ansi art (" + run.Count +
                                " lines) — tap to view",
                            ArtLines = run.Select(m => m.Text)
                                .ToList(),
                        },
                    });
                    i = j;
                }
                else
                {
                    outSegs.Add(Single(list[i]));
                    i++;
                }
            }
            return outSegs;
        }

        private static Segment Single(IrcMessage m) =>
            new Segment
            {
                Message = m,
                Sources = new List<IrcMessage> { m },
            };
    }
}
