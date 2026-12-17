using System.Collections.Generic;
using System.Linq;
using Laplaya.Core;
using Laplaya.Core.Player;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class TrackSortTests
    {
        private static Track T(string id, string title,
            string artist = "", string album = "",
            double? dur = null, string added = "",
            int plays = 0) => new Track
            {
                Id = id, Title = title, Artist = artist,
                Album = album, DurationMs = dur,
                CreatedAt = added, PlayCount = plays,
            };

        [Fact]
        public void KeysAscDesc()
        {
            var ts = new List<Track>
            {
                T("1", "beta", "zed", "b-alb", 300, "2026-01-02", 5),
                T("2", "Alpha", "amy", "a-alb", 100, "2026-01-01", 9),
                T("3", "gamma", "amy", "", null, "", 0),
            };
            Assert.Equal(new[] { "2", "1", "3" },
                TrackSort.Apply(ts, "title:asc")
                    .Select(t => t.Id));
            Assert.Equal(new[] { "3", "1", "2" },
                TrackSort.Apply(ts, "title:desc")
                    .Select(t => t.Id));
            Assert.Equal(new[] { "2", "3", "1" },
                TrackSort.Apply(ts, "artist:asc")
                    .Select(t => t.Id));
            // missing album last both directions
            Assert.Equal("3", TrackSort.Apply(ts, "album:asc")
                .Last().Id);
            Assert.Equal("3", TrackSort.Apply(ts, "album:desc")
                .Last().Id);
            Assert.Equal(new[] { "2", "1", "3" },
                TrackSort.Apply(ts, "duration:asc")
                    .Select(t => t.Id));
            Assert.Equal(new[] { "1", "2", "3" },
                TrackSort.Apply(ts, "duration:desc")
                    .Select(t => t.Id));
            Assert.Equal(new[] { "2", "1", "3" },
                TrackSort.Apply(ts, "added:asc")
                    .Select(t => t.Id));
            Assert.Equal(new[] { "2", "1", "3" },
                TrackSort.Apply(ts, "playcount:desc")
                    .Select(t => t.Id));
            Assert.Equal(new[] { "1", "2", "3" },
                TrackSort.Apply(ts, "none:asc")
                    .Select(t => t.Id));
        }

        [Fact]
        public void NormalizeAliasesAndJunk()
        {
            Assert.Equal("added:desc",
                TrackSort.Normalize("date-added:desc"));
            Assert.Equal("playcount:asc",
                TrackSort.Normalize("plays"));
            Assert.Equal("none:asc",
                TrackSort.Normalize("bogus:desc"));
            Assert.Equal("none:asc", TrackSort.Normalize(""));
            Assert.Equal("title:asc",
                TrackSort.Normalize(" Title "));
        }
    }
}
