using System.Collections.Generic;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 16 2026 21:24 cst: filter in queue. view only:
    // matching indices keep original order/positions so
    // play/remove/move still hit the real queue row.
    public class QueueFilterTests
    {
        private static readonly List<(string, string)> Rows =
            new List<(string, string)>
            {
                ("Blue in Green", "Miles Davis"),
                ("So What", "Miles Davis"),
                ("Take Five", "Dave Brubeck"),
                ("green onions", "Booker T"),
            };

        [Fact]
        public void EmptyQueryMatchesEverything()
        {
            Assert.False(QueueFilter.IsFiltering(""));
            Assert.False(QueueFilter.IsFiltering("  "));
            Assert.False(QueueFilter.IsFiltering(null));
            Assert.Equal(new[] { 0, 1, 2, 3 },
                QueueFilter.MatchingIndices(Rows, ""));
        }

        [Fact]
        public void TitleAndArtistCaseInsensitive()
        {
            Assert.Equal(new[] { 0, 3 },
                QueueFilter.MatchingIndices(Rows, "GREEN"));
            Assert.Equal(new[] { 0, 1 },
                QueueFilter.MatchingIndices(Rows, "miles"));
        }

        [Fact]
        public void EveryTermMustMatchSomewhere()
        {
            Assert.Equal(new[] { 0 },
                QueueFilter.MatchingIndices(Rows,
                    "miles green"));
            Assert.Empty(QueueFilter.MatchingIndices(Rows,
                "miles brubeck"));
        }

        [Fact]
        public void NoMatchIsEmptyNotEverything()
        {
            Assert.True(QueueFilter.IsFiltering("zzzz"));
            Assert.Empty(QueueFilter.MatchingIndices(Rows,
                "zzzz"));
        }
    }
}
