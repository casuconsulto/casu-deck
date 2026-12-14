using System;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 13 2026 flicker: paused "Arms Dealer" <-> "nothing
    // playing" from stale/torn status reads.
    public class StatusGateTests
    {
        private static StatusSnapshot Snap(string title, string state,
            int atSeconds) => new StatusSnapshot
        {
            Title = title,
            Artist = title == "" ? "" : "0xdade",
            State = state,
            IsPlaying = state == "playing",
            UpdatedAt = DateTimeOffset.Parse("2026-12-13T21:00:00Z")
                .AddSeconds(atSeconds),
        };

        [Fact]
        public void PausedTrackSurvivesNullAndStaleEmpty()
        {
            var gate = new StatusGate();
            var paused = Snap("Arms Dealer", "paused", 100);
            Assert.Same(paused, gate.Accept(paused));
            Assert.Same(paused, gate.Accept(null)); // torn read
            // stale empty candidate file from another dir
            Assert.Same(paused, gate.Accept(Snap("", "empty", 10)));
            Assert.Same(paused, gate.Accept(Snap("", "empty", 10)));
            Assert.Same(paused, gate.Accept(Snap("", "empty", 10)));
        }

        [Fact]
        public void TransientFreshEmptyNeedsConfirmation()
        {
            var gate = new StatusGate();
            var paused = Snap("Arms Dealer", "paused", 100);
            gate.Accept(paused);
            Assert.Same(paused, gate.Accept(Snap("", "empty", 101)));
            Assert.Same(paused, gate.Accept(Snap("", "empty", 102)));
            // track returns: streak resets
            var back = Snap("Arms Dealer", "paused", 103);
            Assert.Same(back, gate.Accept(back));
            Assert.Same(back, gate.Accept(Snap("", "empty", 104)));
            Assert.Same(back, gate.Accept(Snap("", "empty", 105)));
            var cleared = Snap("", "empty", 106);
            Assert.Same(cleared, gate.Accept(cleared));
        }

        [Fact]
        public void StoppedWithTitleAppliesImmediately()
        {
            var gate = new StatusGate();
            gate.Accept(Snap("Arms Dealer", "playing", 100));
            var stopped = Snap("Arms Dealer", "stopped", 101);
            Assert.Same(stopped, gate.Accept(stopped));
            Assert.Equal("Arms Dealer", gate.Current!.Title);
        }

        [Fact]
        public void FreshestCandidateWins()
        {
            var staleEmpty = Snap("", "empty", 10);
            var live = Snap("Arms Dealer", "paused", 100);
            Assert.Same(live, StatusSelection.Freshest(
                new StatusSnapshot?[] { staleEmpty, null, live }));
            Assert.Same(live, StatusSelection.Freshest(
                new StatusSnapshot?[] { live, staleEmpty }));
            Assert.Null(StatusSelection.Freshest(
                new StatusSnapshot?[] { null, null }));
        }

        [Fact]
        public void ParseState()
        {
            var s = StatusSnapshot.Parse(
                "{\"title\":\"T\",\"state\":\"paused\",\"is_playing\":false}");
            Assert.Equal("paused", s!.State);
        }

        [Fact]
        public void ParseBuffering()
        {
            var s = StatusSnapshot.Parse(
                "{\"title\":\"T\",\"state\":\"playing\",\"is_playing\":true," +
                "\"buffering\":true,\"buffered_secs\":1.5,\"stream_kind\":\"http\"}");
            Assert.True(s!.Buffering);
            Assert.Equal(1.5, s.BufferedSecs);
            Assert.Equal("http", s.StreamKind);
        }
    }
}
