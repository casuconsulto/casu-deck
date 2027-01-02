using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CasuDeck.LaIrc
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

        public sealed class Segment
        {
            public IrcMessage Message { get; set; } =
                new IrcMessage();
            public List<IrcMessage> Sources { get; set; } =
                new List<IrcMessage>();
            public bool Collapsed => Sources.Count > 1;
        }

        // oz dec 17 15:24 cst false positive: long plain
        // prose lines (Mariam Abdulrab story, bold names)
        // collapsed as ansi art. prose never collapses:
        // sentence-shaped text is vetoed before any color
        // rule, and color/bg rules now measure density
        // against line length instead of raw code counts --
        // four highlights in a 110-char sentence is prose
        // with emphasis, not art.
        public static bool IsArtLine(IrcMessage m)
        {
            if (!m.IsChat || m.Type == "action" || m.IsArt)
                return false;
            string text = m.Text ?? "";
            if (text == "") return false;
            var segments = IrcFormat.Parse(text);
            string plain = string.Concat(
                segments.Select(s => s.Text));
            string clean = plain.Trim();
            if (clean == "")
            {
                // colored spaces are ink only when the bg
                // actually covers the line, not a stray
                // highlighted blank in chat
                int bgSpaces = segments
                    .Where(s => s.EffectiveBg != null)
                    .Sum(s => s.Text.Count(c => c == ' '));
                return bgSpaces >= 4 &&
                    (double)bgSpaces / plain.Length >= 0.4;
            }
            int alpha = clean.Count(char.IsLetterOrDigit);
            double alphaRatio = (double)alpha / clean.Length;
            int words = clean.Split(
                new[] { ' ', '\t' },
                StringSplitOptions.RemoveEmptyEntries)
                .Count(w => w.Any(char.IsLetter));
            // prose veto: long, wordy, mostly letters.
            // no amount of fg/bg highlighting overrides it.
            if (clean.Length >= 40 && words >= 6 &&
                alphaRatio >= 0.55)
                return false;
            int nonSpace = clean.Count(c => c != ' ');
            int blocks = clean.Count(r =>
                (r >= 0x2500 && r <= 0x259f) ||
                (r >= 0x25a0 && r <= 0x25ff));
            // block glyphs must be a real share of the ink,
            // not a few decorations in a sentence
            if (blocks >= 6 && nonSpace > 0 &&
                (double)blocks / nonSpace >= 0.25)
                return true;
            // bg-colored spaces are ink when they cover a
            // solid share of the whole line
            int bgSpaceChars = segments
                .Where(s => s.EffectiveBg != null)
                .Sum(s => s.Text.Count(c => c == ' '));
            if (bgSpaceChars >= 8 &&
                (double)bgSpaceChars / plain.Length >= 0.4)
                return true;
            // bg wash over low-alpha glyphs (shaded art
            // with symbols): bg must cover most of the line
            int bgChars = segments
                .Where(s => s.EffectiveBg != null)
                .Sum(s => s.Text.Length);
            if (bgChars >= 8 && alphaRatio < 0.35 &&
                (double)bgChars / plain.Length >= 0.6)
                return true;
            // fg color churn counts only dense relative to
            // length and on non-prose: a color change every
            // few glyphs, not highlights in a sentence
            int colors = ColorRe.Matches(text).Count;
            if (colors >= 6 && alphaRatio < 0.55 &&
                colors * 12 >= clean.Length)
                return true;
            if (clean.Length >= 10 && alphaRatio < 0.20)
                return true;
            return false;
        }

        // a daemon-classified art message is an art
        // unit too (oz jan 2 2027: .ascii spoke-thefool
        // arrived as two separate ansi blocks). the
        // daemon caps one art message's lines, so tall
        // art lands as consecutive IsArt messages --
        // and IsArtLine excludes IsArt, so grouping
        // never merged them and each rendered its own
        // block. consecutive units (daemon chunks and
        // raw art lines alike), same nick/channel,
        // close in time, are one piece of art.
        public static bool IsArtUnit(IrcMessage m) =>
            IsArtLine(m) ||
            (m.IsArt && m.ArtLines.Count > 0 &&
             m.Type != "action");

        private static List<string> UnitLines(
            IrcMessage m) =>
            m.IsArt && m.ArtLines.Count > 0
                ? m.ArtLines
                : new List<string> { m.Text };

        // blank separator lines inside a piece (same
        // nick, art on both sides) belong to the art,
        // not between two blocks
        private static bool IsBlankBridge(
            IrcMessage m, IrcMessage first) =>
            m.IsChat && m.Type != "action" && !m.IsArt &&
            m.Nick == first.Nick &&
            m.Channel == first.Channel &&
            IrcFormat.PlainText(m.Text ?? "").Trim() == "";

        public static List<Segment> Group(
            IEnumerable<IrcMessage> messages)
        {
            var list = messages.ToList();
            var outSegs = new List<Segment>();
            int i = 0;
            while (i < list.Count)
            {
                if (!IsArtUnit(list[i]))
                {
                    outSegs.Add(Single(list[i]));
                    i++;
                    continue;
                }
                int j = i + 1;
                while (j < list.Count)
                {
                    var next = list[j];
                    if (next.Nick != list[i].Nick ||
                        next.Channel != list[i].Channel ||
                        Math.Abs(next.Ts - list[j - 1].Ts) >
                            MaxGapSeconds)
                        break;
                    if (IsArtUnit(next)) { j++; continue; }
                    // up to two blank bridges, only when
                    // art resumes after them
                    int k = j;
                    while (k < list.Count && k - j < 2 &&
                           IsBlankBridge(list[k], list[i]) &&
                           Math.Abs(list[k].Ts -
                               list[k - 1].Ts) <=
                               MaxGapSeconds)
                        k++;
                    if (k > j && k < list.Count &&
                        IsArtUnit(list[k]) &&
                        list[k].Nick == list[i].Nick &&
                        list[k].Channel ==
                            list[i].Channel)
                    {
                        j = k;
                        continue;
                    }
                    break;
                }
                var run = list.GetRange(i, j - i);
                bool daemonArt = run.Any(m =>
                    m.IsArt && m.ArtLines.Count > 0);
                int rawLines = run.Count(IsArtLine);
                if (run.Count == 1 && daemonArt)
                {
                    // one daemon chunk, untouched
                    outSegs.Add(Single(run[0]));
                    i = j;
                    continue;
                }
                if (daemonArt || rawLines >= MinLines)
                {
                    var first = run[0];
                    var lines = run
                        .SelectMany(m => IsArtUnit(m)
                            ? UnitLines(m)
                            : new List<string> { "" })
                        .ToList();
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
                            Text = "ansi art (" +
                                lines.Count +
                                " lines) — tap to view",
                            ArtLines = lines,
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
