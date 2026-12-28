using System.Collections.Generic;
using CasuDeck.LaIrc;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    public sealed class ShareImageCardTests
    {
        private static IrcMessage Msg(string text) =>
            new IrcMessage
            {
                Type = "privmsg", Nick = "malcom",
                Channel = "#tcpdirect", Text = text,
                Ts = 1797539422.768,
            };

        [Fact]
        public void CardCarriesNickChannelTimeBody()
        {
            var c = ShareImageCard.From(
                Msg("every fuck has an equal and " +
                    "opposite find"), "");
            Assert.Equal("malcom", c.Nick);
            Assert.Equal("#tcpdirect", c.Channel);
            Assert.Contains("2026-12-17", c.Timestamp);
            Assert.Equal(
                "every fuck has an equal and " +
                "opposite find", c.Body);
            Assert.Equal("irc-malcom.png", c.FileName);
            Assert.True(c.Height > 300);
            Assert.Equal(1200, ShareImageCard.Width);
        }

        [Fact]
        public void WrapAndStripCodes()
        {
            var lines = ShareImageCard.Wrap(
                "one two three four five", 7);
            Assert.All(lines,
                l => Assert.True(l.Length <= 7));
            Assert.Equal("red plain",
                ShareImageCard.StripCodes(
                    "\u000304red\u0003 plain"));
            var longWord = ShareImageCard.Wrap(
                new string('x', 100), 44);
            Assert.Equal(3, longWord.Count);
        }

        private static IrcMessage MsgAt(
            string id, string nick, string text,
            double ts) => new IrcMessage
            {
                Id = id, Type = "privmsg", Nick = nick,
                Channel = "#tcpdirect", Text = text,
                Ts = ts,
            };

        [Fact]
        public void SliceRangeEitherDirection()
        {
            var msgs = new List<IrcMessage>
            {
                MsgAt("1", "a", "one", 1797539400),
                MsgAt("2", "b", "two", 1797539460),
                MsgAt("3", "a", "three", 1797539520),
                MsgAt("4", "b", "four", 1797539580),
            };
            var fwd = ShareImageSlice.Range(
                msgs, msgs[1], msgs[3]);
            Assert.Equal(3, fwd!.Count);
            Assert.Equal("two", fwd[0].Text);
            var rev = ShareImageSlice.Range(
                msgs, msgs[3], msgs[1]);
            Assert.Equal(3, rev!.Count);
            Assert.Equal("two", rev[0].Text);
            var stale = ShareImageSlice.Range(
                msgs, MsgAt("9", "x", "gone", 1),
                msgs[0]);
            Assert.Null(stale);
        }

        [Fact]
        public void SliceCardShape()
        {
            var msgs = new List<IrcMessage>
            {
                MsgAt("1", "malcom",
                    "every fuck has an equal and " +
                    "opposite find", 1797539422),
                new IrcMessage
                {
                    Id = "2", Type = "join",
                    Nick = "oz", Channel = "#tcpdirect",
                    Ts = 1797539482,
                },
                MsgAt("3", "oz",
                    "\u000304red\u0003 plain",
                    1797539542),
            };
            var s = ShareImageSlice.From(msgs, "");
            Assert.Equal("#tcpdirect", s.Channel);
            Assert.Equal(3, s.Entries.Count);
            Assert.Equal("malcom", s.Entries[0].Nick);
            Assert.True(s.Entries[1].System);
            Assert.Equal("", s.Entries[1].Nick);
            Assert.Contains("oz joined",
                s.Entries[1].Lines[0]);
            Assert.Equal("red plain",
                s.Entries[2].Lines[0]);
            Assert.Equal("irc-tcpdirect-slice.png",
                s.FileName);
            Assert.Contains("3 messages", s.AltText);
            Assert.Contains("2026-12-17", s.RangeText);
            Assert.True(s.Height > 400);
            Assert.False(s.Truncated);
        }

        [Fact]
        public void SliceTruncatesAtCap()
        {
            var msgs = new List<IrcMessage>();
            for (int i = 0;
                 i < ShareImageSlice.MaxMessages + 5;
                 i++)
                msgs.Add(MsgAt(i.ToString(), "a",
                    "m" + i, 1797539400 + i * 60));
            var s = ShareImageSlice.From(msgs, "#x");
            Assert.True(s.Truncated);
            Assert.Equal(ShareImageSlice.MaxMessages,
                s.Entries.Count);
        }

        [Fact]
        public void ChannelFallbackAndEmptyBody()
        {
            var m = Msg("");
            m.Channel = "";
            var c = ShareImageCard.From(m, "#fallback");
            Assert.Equal("#fallback", c.Channel);
            Assert.Single(c.Lines);
        }
    }
}
