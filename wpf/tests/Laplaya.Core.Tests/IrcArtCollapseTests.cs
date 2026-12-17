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
