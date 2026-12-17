using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 17 2026 14:05 cst: shift/ctrl click selects
    // multiple queue rows, delete removes them; the
    // currently playing track is protected from bulk
    // delete.
    public class QueueSelectionTests
    {
        [Fact]
        public void ShiftRangeRemovesAllSortedDeduped()
        {
            var plan = QueueSelection.Decide(
                new[] { 4, 2, 3, 3, -1 }, 0, true);
            Assert.Equal(new[] { 2, 3, 4 }, plan.Remove);
            Assert.False(plan.KeptCurrentPlaying);
        }

        [Fact]
        public void PlayingCurrentIsKept()
        {
            var plan = QueueSelection.Decide(
                new[] { 1, 2, 3 }, 2, true);
            Assert.Equal(new[] { 1, 3 }, plan.Remove);
            Assert.True(plan.KeptCurrentPlaying);
        }

        [Fact]
        public void PausedCurrentIsRemovable()
        {
            var plan = QueueSelection.Decide(
                new[] { 2 }, 2, false);
            Assert.Equal(new[] { 2 }, plan.Remove);
            Assert.False(plan.KeptCurrentPlaying);
        }

        [Fact]
        public void LabelsAndMessages()
        {
            Assert.Equal("remove selected",
                QueueSelection.RemoveLabel(1));
            Assert.Equal("remove 3 selected",
                QueueSelection.RemoveLabel(3));
            Assert.Equal(
                "removed 2 tracks from queue " +
                "(kept current playing track)",
                QueueSelection.RemovedMessage(2, true));
        }
    }
}
