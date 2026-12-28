using System.Linq;
using Laplaya.Core;
using Laplaya.Core.Cast;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.cast slice 1 surfaces: palette entries, protocol
    // args, status.cast parse, options rows.
    [Collection("declared-commands")]
    public class CastTests
    {
        [Fact]
        public void PaletteFindsCastCommands()
        {
            // declared module commands since the
            // la.cast extraction: live registry =
            // default + the generation's set;
            // Default() alone is module-down
            // synthetic declared set stands in for
            // la.cast (step 3; real descriptors
            // pinned in Laplaya.Wpf.Tests)
            var cast = new[]
            {
                new CommandDef { Id = "cast.open",
                    Module = "cast",
                    Title = "cast (la.cast tv)",
                    Action = "cast-open",
                    Keywords = "cast tv roku" },
                new CommandDef { Id = "cast.youtube",
                    Module = "cast",
                    Title = "cast: youtube on tv",
                    Action = "cast-youtube",
                    Keywords = "tv roku video cast youtube" },
                new CommandDef { Id = "cast.remote",
                    Module = "cast",
                    Title = "cast: tv remote",
                    Action = "cast-remote" },
                new CommandDef { Id = "cast.volume-up",
                    Module = "cast",
                    Title = "cast: tv volume up",
                    Action = "cast-volume-up" },
            };
            DeclaredCommands.Register("la.cast", cast);
            try
            {
            var registry = CommandRegistry
                .DefaultWithModules(cast);
            Assert.DoesNotContain(
                CommandRegistry.Default().Commands,
                c => c.Id == "cast.open");
            Assert.Contains(
                CommandRegistry
                    .DeclaredModuleCommands,
                c => c.Id == "cast.open" &&
                     c.Action == "cast-open");
            Assert.Equal("cast.youtube",
                registry.Search("youtube tv")[0].Command.Id);
            // general popout entry (oz dec 18)
            Assert.Equal("cast.open",
                registry.Search("cast")[0].Command.Id);
            Assert.Contains(registry.Commands,
                c => c.Id == "cast.remote" &&
                     c.Module == "cast");
            Assert.Contains(registry.Commands,
                c => c.Id == "cast.volume-up");
            // bindable in settings with zero settings code
            var rows = registry.BindableDefs();
            Assert.Contains(rows,
                r => r.Slug == "cast.youtube");
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        [Fact]
        public void ProtocolArgsShape()
        {
            Assert.Equal(
                "{\"cmd\":\"cast-youtube\",\"args\":" +
                "{\"url\":\"https://youtu.be/x\"}}",
                Protocol.BuildRequest("cast-youtube",
                    Protocol.CastYouTubeArgs(
                        "https://youtu.be/x")));
            Assert.Equal("hdmi2",
                Protocol.CastInputArgs("hdmi2")["input"]!
                    .GetValue<string>());
            Assert.Equal("ok",
                Protocol.CastRemoteArgs("ok")["key"]!
                    .GetValue<string>());
        }

        [Fact]
        public void StatusParsesCastReadout()
        {
            var s = StatusSnapshot.Parse(
                "{\"ok\":true,\"cast\":{\"enabled\":true," +
                "\"known\":true,\"device\":\"living room tv\"," +
                "\"label\":\"youtube\",\"last\":\"cast: " +
                "youtube x\",\"error\":\"\"}}");
            Assert.NotNull(s);
            Assert.True(s!.CastEnabled);
            Assert.True(s.CastKnown);
            Assert.Equal("living room tv", s.CastDevice);
            Assert.Equal("youtube", s.CastLabel);
            // older daemon without cast: hidden defaults
            var old = StatusSnapshot.Parse("{\"ok\":true}");
            Assert.False(old!.CastKnown);
            Assert.Equal("", old.CastLabel);
        }

        [Fact]
        public void LayoutOptInOrderedPairAlwaysFirst()
        {
            Assert.Equal(CastLayout.Elements,
                CastLayout.Parse(""));
            // app launcher + hdmi dropdowns bottom
            // (oz dec 18 13:51 cst); type-on-tv
            // keyboard restored under the remote
            // (oz dec 18 14:24 cst)
            Assert.Equal(
                new[] { "pair", "omnibox", "remote",
                    "keyboard", "volume", "channel",
                    "inputs" },
                CastLayout.Parse(""));
            Assert.Equal(
                new[] { "pair", "remote", "volume" },
                CastLayout.Parse("remote,volume"));
            // redesign: youtube/search merge to omnibox,
            // library gone, text = restored keyboard
            Assert.Equal(
                new[] { "pair", "omnibox", "keyboard",
                    "remote" },
                CastLayout.Parse(
                    "youtube,search,library,text,remote"));
            Assert.Equal("192.168.1.50",
                Protocol.CastPairArgs("192.168.1.50")
                    ["ip"]!.GetValue<string>());
            Assert.Equal("t1",
                Protocol.CastSendArgs("t1")["track_id"]!
                    .GetValue<string>());
        }

        [Fact]
        public void ArrowsAndEnterAreRemoteNav()
        {
            // oz dec 18 14:24 cst: remote focused,
            // arrows = d-pad, enter = ok
            Assert.Equal("up",
                CastRemoteNav.KeyFor("Up"));
            Assert.Equal("down",
                CastRemoteNav.KeyFor("Down"));
            Assert.Equal("left",
                CastRemoteNav.KeyFor("Left"));
            Assert.Equal("right",
                CastRemoteNav.KeyFor("Right"));
            Assert.Equal("ok",
                CastRemoteNav.KeyFor("Enter"));
            Assert.Equal("ok",
                CastRemoteNav.KeyFor("Return"));
            Assert.Null(CastRemoteNav.KeyFor("Space"));
            Assert.Null(CastRemoteNav.KeyFor("Tab"));
            Assert.Null(CastRemoteNav.KeyFor(""));
            Assert.Null(CastRemoteNav.KeyFor(null));
            Assert.Equal("hi there",
                Protocol.CastTextArgs("hi there")
                    ["text"]!.GetValue<string>());
        }

        [Fact]
        public void ChannelVideosOnlyThatChannel()
        {
            var html = "<script>var ytInitialData = {" +
                "\"contents\":[" +
                "{\"gridVideoRenderer\":{" +
                "\"videoId\":\"abcdefghijk\"," +
                "\"title\":{\"simpleText\":\"one\"}}}," +
                "{\"channelRenderer\":{" +
                "\"channelId\":\"UCozmos343\"," +
                "\"title\":{\"simpleText\":\"ozmos\"}}}," +
                "{\"videoRenderer\":{" +
                "\"videoId\":\"12345678901\"," +
                "\"title\":{\"runs\":[{\"text\":" +
                "\"two\"}]}}}]};</script>";
            var v = YouTubeSearch.ParseChannelVideos(
                html, "ozmos.343");
            Assert.Equal(2, v.Count);
            Assert.All(v, r =>
            {
                Assert.Equal("video", r.Kind);
                Assert.Equal("ozmos.343", r.Channel);
            });
            Assert.Equal(
                "https://www.youtube.com/channel/" +
                "UCozmos343/videos",
                YouTubeSearch.ChannelVideosUrl(
                    "UCozmos343"));
        }

        [Fact]
        public void YouTubeSearchParsesResultsPage()
        {
            var html = "<script>var ytInitialData = {" +
                "\"contents\":[{\"videoRenderer\":{" +
                "\"videoId\":\"dQw4w9WgXcQ\"," +
                "\"title\":{\"runs\":[{\"text\":" +
                "\"never gonna {give} you up\"}]}," +
                "\"ownerText\":{\"runs\":[{\"text\":" +
                "\"rick astley\"}]}," +
                "\"lengthText\":{\"simpleText\":\"3:33\"}" +
                "}},{\"videoRenderer\":{" +
                "\"videoId\":\"dQw4w9WgXcQ\"," +
                "\"title\":{\"runs\":[{\"text\":\"dupe\"}]}" +
                "}}]};</script>";
            var results = YouTubeSearch.Parse(html);
            Assert.Single(results);
            Assert.Equal("never gonna {give} you up",
                results[0].Title);
            Assert.Equal("rick astley · 3:33",
                results[0].Subtitle);
            Assert.Contains("dQw4w9WgXcQ",
                results[0].ThumbnailUrl);
            Assert.Empty(YouTubeSearch.Parse(
                "<html>consent wall</html>"));
            Assert.Contains("search_query=a%20b",
                YouTubeSearch.SearchUrl("a b"));
        }

        [Fact]
        public void SearchParsesChannelAndContinuation()
        {
            var html = "<script>var ytInitialData = {" +
                "\"contents\":[{\"channelRenderer\":{" +
                "\"channelId\":\"UCozmos343\"," +
                "\"title\":{\"simpleText\":" +
                "\"ozmos.343\"}," +
                "\"subscriberCountText\":" +
                "{\"simpleText\":\"1.2K subscribers\"}," +
                "\"thumbnail\":{\"thumbnails\":" +
                "[{\"url\":\"//yt3.example/a.jpg\"}]}" +
                "}},{\"videoRenderer\":{" +
                "\"videoId\":\"dQw4w9WgXcQ\"," +
                "\"title\":{\"runs\":[{\"text\":" +
                "\"song\"}]}," +
                "\"shortBylineText\":{\"runs\":" +
                "[{\"text\":\"ozmos.343\"}]}}}," +
                "{\"continuationItemRenderer\":{" +
                "\"continuationEndpoint\":{" +
                "\"continuationCommand\":" +
                "{\"token\":\"CONT123\"}}}}]};" +
                " \"INNERTUBE_API_KEY\":\"KEY42\"</script>";
            var results = YouTubeSearch.Parse(html);
            Assert.Equal(2, results.Count);
            Assert.Equal("channel", results[0].Kind);
            Assert.Equal("ozmos.343", results[0].Title);
            Assert.Equal("https://yt3.example/a.jpg",
                results[0].ThumbnailUrl);
            Assert.Equal("ozmos.343", results[1].Channel);
            Assert.Equal("CONT123",
                YouTubeSearch.PageContinuation(html));
            Assert.Equal("KEY42",
                YouTubeSearch.ApiKey(html));
        }

        [Fact]
        public void OmniboxClassifiesRefVsSearch()
        {
            Assert.True(YouTubeSearch.IsVideoRef(
                "https://www.youtube.com/watch?v=x"));
            Assert.True(YouTubeSearch.IsVideoRef(
                "youtu.be/dQw4w9WgXcQ"));
            Assert.True(YouTubeSearch.IsVideoRef(
                "dQw4w9WgXcQ"));
            Assert.False(YouTubeSearch.IsVideoRef(
                "lofi beats to cast to"));
            Assert.False(YouTubeSearch.IsVideoRef(""));
            Assert.False(YouTubeSearch.IsVideoRef(
                "short"));
        }

        [Fact]
        public void OptionsRowsCoverCastSection()
        {
            foreach (var key in new[]
            {
                "enabled", "device", "ip",
                "media_assistant_id",
            })
            {
                var def = OptionsRegistry.Find("cast", key);
                Assert.NotNull(def);
                Assert.Equal("cast", def!.Group);
            }
            Assert.Equal("true",
                OptionsRegistry.Find("cast", "enabled")!
                    .Default);
            Assert.Equal("782875",
                OptionsRegistry.Find("cast",
                    "media_assistant_id")!.Default);
        }
    }
}
