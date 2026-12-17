using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 16 22:50 cst screenshot: orange
    // background-colored-space bars, one raw message per
    // line with timestamps, expanded. must collapse.
    public sealed class IrcArtCollapseTests
    {
        private static IrcMessage Msg(int i, string text,
            string nick = "A", double ts = 1000) =>
            new IrcMessage
            {
                Id = "m" + i, Ts = ts + i, Nick = nick,
                Text = text, Type = "privmsg",
                Channel = "#tcpdirect", Prefix = "+",
            };

        [Fact]
        public void BgColoredSpaceBarsCollapse()
        {
            var msgs = new List<IrcMessage>();
            int[] widths = { 4, 18, 30, 42, 38, 24, 12, 6 };
            for (int i = 0; i < widths.Length; i++)
                msgs.Add(Msg(i,
                    new string(' ', i) + "\u000307,07" +
                    new string(' ', widths[i]) + "\u000f"));
            var segs = IrcArtCollapse.Group(msgs);
            var seg = Assert.Single(segs);
            Assert.True(seg.Collapsed);
            Assert.True(seg.Message.IsArt);
            Assert.Equal(widths.Length,
                seg.Message.ArtLines.Count);
            Assert.Contains("8 lines", seg.Message.Text);
        }

        [Fact]
        public void ChatAndShortRunsStayRaw()
        {
            var msgs = new List<IrcMessage>
            {
                Msg(0, "hey look at this"),
                Msg(1, "\u000307,07    \u000f"),
                Msg(2, "\u000307,07      \u000f"),
                Msg(3, "only two bars, not art"),
                Msg(4, "\u000304colored words here ok\u000f"),
            };
            var segs = IrcArtCollapse.Group(msgs);
            Assert.Equal(5, segs.Count);
            Assert.All(segs, s => Assert.False(s.Collapsed));
        }

        [Fact]
        public void DifferentNickBreaksRun()
        {
            var msgs = new List<IrcMessage>();
            for (int i = 0; i < 3; i++)
                msgs.Add(Msg(i, "\u000307,07        \u000f"));
            for (int i = 3; i < 6; i++)
                msgs.Add(Msg(i, "\u000307,07        \u000f",
                    nick: "bob"));
            var segs = IrcArtCollapse.Group(msgs);
            Assert.Equal(6, segs.Count);
        }

        // oz dec 17 15:24 cst: long prose story collapsed
        // as ansi art. highlighted/bold names, many color
        // codes, bg highlights -- still prose, never art.
        [Fact]
        public void HighlightedProseNeverCollapses()
        {
            string[] lines =
            {
                "Her name was \u0002\u000300,01Mariam Abdulrab\u000f, 27, a bartender at \u0002Revery VR Bar\u000f in \u000304Atlanta\u000f. On \u0002Aug 13, 2021\u000f,",
                "around 5 a.m., she was getting out of her car in front of the home she shared with \u0002Germ\u000f (Jerry",
                "Antoine) after her late-night shift when a man held her at gunpoint and forced her into an SUV -",
                "Germ watched it happen and called 911 himself (\"I just watched her get kidnapped from in front of my",
                "house\"). About four hours later her body was found face-down outside an abandoned house roughly a mile and a",
                "half away; the medical examiner said she'd been \u0002shot multiple times\u000f. No motive was ever made public.",
                "\u0002DeMarcus Brinkley\u000f, 27, was arrested that same morning after a police pursuit in Griffin ended in",
                "a crash. He was charged with kidnapping, murder, false imprisonment, aggravated assault with a",
            };
            var msgs = lines.Select((t, i) => Msg(i,
                "\u000301" + t.Replace(" ", " \u000301")
                    .Replace("  ", " "))).ToList();
            Assert.All(msgs, m =>
                Assert.False(IrcArtCollapse.IsArtLine(m)));
            var segs = IrcArtCollapse.Group(msgs);
            Assert.Equal(lines.Length, segs.Count);
            Assert.All(segs, s => Assert.False(s.Collapsed));
        }

        [Fact]
        public void SparseBgHighlightAndBlocksStayProse()
        {
            var msgs = new List<IrcMessage>
            {
                Msg(0, "\u000300,04 alert \u000f the meeting moved to thursday afternoon, bring the notes from last week please"),
                Msg(1, "look at this ███ divider in an otherwise normal sentence about lunch tomorrow"),
                Msg(2, "\u000304red\u000f \u000303green\u000f \u000302blue\u000f \u000306purple\u000f words in a perfectly ordinary chat message here"),
                Msg(3, "another normal line with \u000300,01one highlight\u000f and plenty of plain words around it to read"),
            };
            var segs = IrcArtCollapse.Group(msgs);
            Assert.Equal(4, segs.Count);
            Assert.All(segs, s => Assert.False(s.Collapsed));
        }

        [Fact]
        public void DenseBgAndColorArtStillCollapses()
        {
            var msgs = new List<IrcMessage>();
            for (int i = 0; i < 4; i++)
                msgs.Add(Msg(i,
                    "\u000300,04" + new string(' ', 20) +
                    "\u000300,07" + new string(' ', 20) +
                    "\u000f"));
            for (int i = 4; i < 8; i++)
                msgs.Add(Msg(i,
                    "\u000304/\u000307\\\u000308_\u000309/\u000311\\\u000313_\u000304/\u000307\\"));
            var segs = IrcArtCollapse.Group(msgs);
            var seg = Assert.Single(segs);
            Assert.True(seg.Collapsed);
            Assert.Equal(8, seg.Sources.Count);
        }

        [Fact]
        public void BlockArtCollapsesChatAroundKept()
        {
            var msgs = new List<IrcMessage>
            {
                Msg(0, "incoming", nick: "bob"),
            };
            for (int i = 1; i <= 5; i++)
                msgs.Add(Msg(i, "██████  ████"));
            msgs.Add(Msg(6, "nice", nick: "bob"));
            var segs = IrcArtCollapse.Group(msgs);
            Assert.Equal(3, segs.Count);
            Assert.True(segs[1].Collapsed);
            Assert.Equal(5, segs[1].Sources.Count);
        }
    }
}
