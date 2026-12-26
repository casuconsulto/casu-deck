using Laplaya.Core.Player;
using Xunit;

namespace Laplaya.Core.Tests
{
    // format pinned to hardchats /np 1 (bownser
    // format_np with_link=true, oz dec 26 2026):
    // "♪ NP: <title> - <artist> | <listen link>".
    public class NowPlayingInsertTests
    {
        private const string Web =
            "https://tunes.casuconsulto.click";

        [Fact]
        public void NowJsonPrefersShortUrl()
        {
            var json = "{\"is_playing\":true,\"stale\":false," +
                "\"track\":{\"title\":\"wannacry\"," +
                "\"artist\":\"yung innanet\"," +
                "\"listen_url\":\"/listen/yin:x/\"," +
                "\"short_url\":\"/listen/9VlyW1fo/\"}}";
            Assert.Equal(
                "♪ NP: wannacry - yung innanet | " +
                Web + "/listen/9VlyW1fo/",
                NowPlayingInsert.FormatNowJson(json, Web));
        }

        [Fact]
        public void NowJsonFallsBackToListenUrl()
        {
            var json = "{\"is_playing\":true," +
                "\"track\":{\"title\":\"Song\"," +
                "\"artist\":\"Artist\"," +
                "\"listen_url\":\"/listen/yt:abc/\"}}";
            Assert.Equal(
                "♪ NP: Song - Artist | " +
                Web + "/listen/yt:abc/",
                NowPlayingInsert.FormatNowJson(json, Web));
        }

        [Fact]
        public void NowJsonSilentWhenNotPlayingOrStale()
        {
            Assert.Equal("", NowPlayingInsert.FormatNowJson(
                "{\"is_playing\":false,\"track\":" +
                "{\"title\":\"Song\"}}", Web));
            Assert.Equal("", NowPlayingInsert.FormatNowJson(
                "{\"is_playing\":true,\"stale\":true," +
                "\"track\":{\"title\":\"Song\"}}", Web));
            Assert.Equal("", NowPlayingInsert.FormatNowJson(
                "not json", Web));
            Assert.Equal("", NowPlayingInsert.FormatNowJson(
                null, Web));
        }

        [Fact]
        public void LocalFallbackDerivesLongListenLink()
        {
            Assert.Equal(
                "♪ NP: Mente Positiva - Junior H | " +
                Web + "/listen/yt:lxncEr-WiuM/",
                NowPlayingInsert.Format("Mente Positiva",
                    "Junior H",
                    NowPlayingInsert.ListenLink(
                        "yt:lxncEr-WiuM", Web)));
            // any source id works, not just yt:
            Assert.Equal(Web + "/listen/sc:12345/",
                NowPlayingInsert.ListenLink("sc:12345", Web));
        }

        [Fact]
        public void NoArtistOrLinkDropsSegment()
        {
            Assert.Equal("♪ NP: Song",
                NowPlayingInsert.Format("Song", "", ""));
            Assert.Equal("♪ NP: Song - Artist",
                NowPlayingInsert.Format("Song", "Artist", ""));
        }

        [Fact]
        public void NothingPlayingFormatsEmpty()
        {
            Assert.Equal("", NowPlayingInsert.Format("", "A", "x"));
            Assert.Equal("", NowPlayingInsert.Format(null, null, null));
        }

        [Fact]
        public void MalformedTrackIdGetsNoGuessedLink()
        {
            Assert.Equal("",
                NowPlayingInsert.ListenLink("yt:a b", Web));
            Assert.Equal("",
                NowPlayingInsert.ListenLink("", Web));
            Assert.Equal("",
                NowPlayingInsert.ListenLink("yt:abc", ""));
        }
    }
}
