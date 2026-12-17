using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 17 2026 13:56 cst: double-clicking the playing
    // queue track resumes it, never queues it as a new one.
    public class QueuePlayTests
    {
        [Fact]
        public void PausedCurrentResumes()
        {
            Assert.Equal(QueuePlayAction.Resume,
                QueuePlay.Decide(2, 2, false, "paused"));
        }

        [Fact]
        public void PlayingCurrentIsNoOp()
        {
            Assert.Equal(QueuePlayAction.AlreadyPlaying,
                QueuePlay.Decide(2, 2, true, "playing"));
        }

        [Fact]
        public void OtherRowPlaysIndex()
        {
            Assert.Equal(QueuePlayAction.PlayIndex,
                QueuePlay.Decide(3, 2, true, "playing"));
            Assert.Equal(QueuePlayAction.PlayIndex,
                QueuePlay.Decide(0, -1, false, "empty"));
        }

        [Fact]
        public void StoppedCurrentRestarts()
        {
            Assert.Equal(QueuePlayAction.PlayIndex,
                QueuePlay.Decide(2, 2, false, "stopped"));
        }
    }
}
