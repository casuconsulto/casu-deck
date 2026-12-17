using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 17 15:48 cst: la.irc rows split words
    // mid-word. normal words carry no internal break
    // opportunity; long tokens break at punctuation
    // (fallback chunks); strip restores the original.
    public sealed class IrcWrapTests
    {
        [Fact]
        public void NormalWordsHaveNoInternalBreak()
        {
            var s = IrcWrap.SoftBreaks(
                "notifications are dwelling tonight");
            Assert.True(s.IndexOf(
                IrcWrap.ZeroWidthSpace) < 0);
            // every intra-word gap is word-joined
            foreach (var word in s.Split(' '))
                Assert.Equal(word.Length,
                    IrcWrap.Strip(word).Length * 2 - 1);
            Assert.Equal(
                "notifications are dwelling tonight",
                IrcWrap.Strip(s));
        }

        [Fact]
        public void LongUrlBreaksAtPunctuation()
        {
            var url =
                "https://example.com/some/very/long/" +
                "path-name_here?query=value&other=thing";
            var s = IrcWrap.SoftBreaks("see " + url);
            Assert.True(s.IndexOf("/" + IrcWrap.ZeroWidthSpace,
                System.StringComparison.Ordinal) >= 0);
            Assert.True(s.IndexOf("?" + IrcWrap.ZeroWidthSpace,
                System.StringComparison.Ordinal) >= 0);
            Assert.True(s.IndexOf("&" + IrcWrap.ZeroWidthSpace,
                System.StringComparison.Ordinal) >= 0);
            // no chunk between breaks is huge
            foreach (var chunk in s.Split(
                         IrcWrap.ZeroWidthSpace))
                Assert.True(
                    IrcWrap.Strip(chunk).Length <=
                        IrcWrap.ChunkChars + 8,
                    chunk);
            Assert.Equal("see " + url, IrcWrap.Strip(s));
        }

        [Fact]
        public void LongTokenWithoutPunctuationChunks()
        {
            var token = new string('a', 80);
            var s = IrcWrap.SoftBreaks(token);
            var chunks = s.Split(IrcWrap.ZeroWidthSpace);
            Assert.True(chunks.Length >= 4);
            foreach (var chunk in chunks)
                Assert.True(
                    IrcWrap.Strip(chunk).Length <=
                        IrcWrap.ChunkChars);
            Assert.Equal(token, IrcWrap.Strip(s));
        }

        [Fact]
        public void SpacesAndEmptyUntouched()
        {
            Assert.Equal("", IrcWrap.SoftBreaks(""));
            Assert.Equal("  a  b ",
                IrcWrap.Strip(IrcWrap.SoftBreaks("  a  b ")));
            Assert.Equal("plain",
                IrcWrap.Strip("plain"));
        }
    }
}
