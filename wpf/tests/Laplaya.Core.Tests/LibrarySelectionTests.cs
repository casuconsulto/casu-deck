using System.Linq;
using Laplaya.Core;
using Laplaya.Core.Player;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 18 2026 14:51 cst: shift/ctrl click in
    // library like queue; actions in display order.
    public class LibrarySelectionTests
    {
        private static Track T(string id) =>
            new Track { Id = id, Title = id };

        [Fact]
        public void OrderedIsDisplayOrderNotClickOrder()
        {
            var shown = new[] { T("a"), T("b"), T("c"), T("d") };
            var clicked = new[] { shown[3], shown[1], shown[3] };
            Assert.Equal(new[] { "b", "d" },
                LibrarySelection.Ordered(shown, clicked)
                    .Select(t => t.Id));
        }

        [Fact]
        public void OrderedDropsStaleSelection()
        {
            var shown = new[] { T("a") };
            Assert.Single(LibrarySelection.Ordered(
                shown, new[] { T("a"), T("gone") }));
            Assert.Empty(LibrarySelection.Ordered(
                shown, new Track[0]));
        }

        [Fact]
        public void LabelsCountSelection()
        {
            Assert.Equal("play track",
                LibrarySelection.PlayLabel(1));
            Assert.Equal("play 3 tracks",
                LibrarySelection.PlayLabel(3));
            Assert.Equal("queue 3 next",
                LibrarySelection.QueueNextLabel(3));
            Assert.Equal("queue last",
                LibrarySelection.QueueLastLabel(1));
            Assert.Equal("cast 2 tracks to tv 📺",
                LibrarySelection.CastLabel(2));
            Assert.Equal("remove 4 from queue",
                LibrarySelection.RemoveLabel(4));
        }

        [Fact]
        public void ProtocolCarriesTrackIdsBlock()
        {
            var play = Protocol.PlayTracksArgs(
                new[] { "a", "", "b" });
            Assert.Equal("[\"a\",\"b\"]",
                play["track_ids"]!.ToJsonString());
            var q = Protocol.QueueTracksArgs(
                new[] { "a", "b" }, next: true);
            Assert.True(q["next"]!.GetValue<bool>());
            var cast = Protocol.CastTracksArgs(
                new[] { "a" }, "selection");
            Assert.Equal("selection",
                cast["name"]!.GetValue<string>());
            var rm = Protocol.QueueRemoveTracksArgs(
                new[] { "a", "b" });
            Assert.Equal("[\"a\",\"b\"]",
                rm["track_ids"]!.ToJsonString());
        }
    }
}
