using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    public sealed class ShareImageTests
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
