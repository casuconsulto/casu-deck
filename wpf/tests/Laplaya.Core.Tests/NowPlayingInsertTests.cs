using Laplaya.Core.Player;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class NowPlayingInsertTests
    {
        [Fact]
        public void YoutubeTrackGetsWatchLink()
        {
            Assert.Equal(
                "Mente Positiva — Junior H " +
                "https://www.youtube.com/watch?v=lxncEr-WiuM",
                NowPlayingInsert.Format("Mente Positiva",
                    "Junior H", "yt:lxncEr-WiuM"));
        }

        [Fact]
        public void NonYoutubeIdInsertsNameOnly()
        {
            Assert.Equal("Song — Artist",
                NowPlayingInsert.Format("Song", "Artist", "sc:12345"));
            Assert.Equal("Song",
                NowPlayingInsert.Format("Song", "", ""));
        }

        [Fact]
        public void NothingPlayingFormatsEmpty()
        {
            Assert.Equal("", NowPlayingInsert.Format("", "A", "yt:x"));
            Assert.Equal("", NowPlayingInsert.Format(null, null, null));
        }

        [Fact]
        public void MalformedYoutubeIdGetsNoGuessedLink()
        {
            Assert.Equal("Song — Artist",
                NowPlayingInsert.Format("Song", "Artist", "yt:a b"));
            Assert.Equal("",
                NowPlayingInsert.LinkFor("yt:"));
        }
    }
}
