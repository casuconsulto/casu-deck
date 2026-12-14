using System.Collections.Generic;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class LibraryStatusTests
    {
        [Fact]
        public void ParseTrackArray()
        {
            var tracks = Library.ParseTracks(
                "[{\"id\":\"1\",\"title\":\"Song\",\"artist\":\"Artist\"," +
                "\"audio_url\":\"https://x/1.mp3\",\"duration_ms\":123000}," +
                "{\"id\":\"2\",\"title\":\"Other\",\"artist\":\"Someone\"}," +
                "{\"title\":\"no id, dropped\"}]");
            Assert.Equal(2, tracks.Count);
            Assert.Equal("Song", tracks[0].Title);
            Assert.Equal(123000, tracks[0].DurationMs);
            Assert.Null(tracks[1].DurationMs);
        }

        [Fact]
        public void ParseWrappedAndGarbage()
        {
            var wrapped = Library.ParseTracks(
                "{\"tracks\":[{\"id\":\"9\",\"title\":\"T\",\"artist\":\"A\"}]}");
            Assert.Single(wrapped);
            Assert.Empty(Library.ParseTracks("garbage"));
            Assert.Empty(Library.ParseTracks(null));
            Assert.Empty(Library.ParseTracks("{\"nope\":[]}"));
        }

        [Fact]
        public void FilterAllTermsMustMatch()
        {
            var tracks = new List<Track>
            {
                new Track { Id = "1", Title = "Blue Suede Shoes", Artist = "Elvis" },
                new Track { Id = "2", Title = "Blue Moon", Artist = "Billie" },
                new Track { Id = "3", Title = "Red Shoes", Artist = "Elvis" },
            };
            Assert.Equal(2, Library.Filter(tracks, "blue").Count);
            Assert.Single(Library.Filter(tracks, "blue elvis"));
            Assert.Equal(3, Library.Filter(tracks, "").Count);
            Assert.Empty(Library.Filter(tracks, "green"));
            Assert.Single(Library.Filter(tracks, "shoes", cap: 1));
        }

        [Fact]
        public void ParseStatus()
        {
            var s = StatusSnapshot.Parse(
                "{\"ok\":true,\"daemon\":true,\"title\":\"T\",\"artist\":\"A\"," +
                "\"track_id\":\"42\",\"is_playing\":true,\"position\":12.5," +
                "\"duration\":200,\"volume\":0.65,\"muted\":false,\"shuffle\":true," +
                "\"repeat\":\"all\",\"queue_position\":3,\"queue_total\":9,\"index\":2," +
                "\"api_base\":\"https://api.example/player\",\"api_error\":\"\"," +
                "\"updated_at\":\"2026-12-13T19:00:00.000Z\"," +
                "\"queue\":[{\"id\":\"42\",\"title\":\"T\",\"artist\":\"A\"}]}");
            Assert.NotNull(s);
            Assert.True(s!.IsPlaying);
            Assert.Equal("42", s.TrackId);
            Assert.Equal(12.5, s.Position);
            Assert.Equal(0.65, s.Volume);
            Assert.True(s.Shuffle);
            Assert.Equal("all", s.Repeat);
            Assert.Equal(3, s.QueuePosition);
            Assert.Single(s.Queue);
            Assert.NotNull(s.UpdatedAt);
        }

        [Fact]
        public void ParseStatusTolerant()
        {
            Assert.Null(StatusSnapshot.Parse(null));
            Assert.Null(StatusSnapshot.Parse("not json"));
            Assert.Null(StatusSnapshot.Parse("[1]"));
            var s = StatusSnapshot.Parse("{\"title\":\"only\"}");
            Assert.NotNull(s);
            Assert.Equal("only", s!.Title);
            Assert.Equal("off", s.Repeat);
            Assert.Equal(0.8, s.Volume);
            // bogus repeat normalizes, volume clamps
            var s2 = StatusSnapshot.Parse("{\"repeat\":\"sometimes\",\"volume\":7}");
            Assert.Equal("off", s2!.Repeat);
            Assert.Equal(1.0, s2.Volume);
        }
    }
}
