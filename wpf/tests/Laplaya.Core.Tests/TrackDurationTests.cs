using Laplaya.Core;
using Laplaya.Core.Player;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 21 2026 01:00 cst: per-track runtime in
    // queue rows, m:ss (h:mm:ss >= 1h), unknown --:--
    // never 0:00, real 0 honest.
    public class TrackDurationTests
    {
        [Theory]
        [InlineData(0, "0:00")]          // real zero
        [InlineData(1000, "0:01")]
        [InlineData(59000, "0:59")]
        [InlineData(59900, "0:59")]      // floor, not round
        [InlineData(60000, "1:00")]
        [InlineData(185000, "3:05")]
        [InlineData(599000, "9:59")]
        [InlineData(3599000, "59:59")]
        [InlineData(3599900, "59:59")]   // not 1:00:00 early
        [InlineData(3600000, "1:00:00")]
        [InlineData(3723000, "1:02:03")]
        [InlineData(36000000, "10:00:00")]
        public void FormatMsKnown(double ms, string want) =>
            Assert.Equal(want, TrackDuration.FormatMs(ms));

        [Fact]
        public void FormatMsUnknownIsPlaceholderNeverZero()
        {
            Assert.Equal("--:--", TrackDuration.FormatMs(null));
            Assert.Equal("--:--", TrackDuration.FormatMs(-1));
            Assert.Equal("--:--",
                TrackDuration.FormatMs(double.NaN));
            Assert.Equal("--:--",
                TrackDuration.FormatMs(double.PositiveInfinity));
            Assert.NotEqual(TrackDuration.FormatMs(null),
                TrackDuration.FormatMs(0));
        }

        [Theory]
        [InlineData(0, "0:00")]
        [InlineData(65, "1:05")]
        [InlineData(3661, "1:01:01")]
        [InlineData(-5, "0:00")]  // now-playing clamp kept
        public void FormatSecondsNowPlaying(double secs,
            string want) =>
            Assert.Equal(want,
                TrackDuration.FormatSeconds(secs));

        [Fact]
        public void StatusParseQueueDurationMs()
        {
            var s = StatusSnapshot.Parse(
                "{\"queue\":[" +
                "{\"id\":\"a\",\"title\":\"t\",\"artist\":\"x\"," +
                "\"duration_ms\":185000}," +
                "{\"id\":\"b\",\"title\":\"u\",\"artist\":\"y\"}," +
                "{\"id\":\"c\",\"title\":\"v\",\"artist\":\"z\"," +
                "\"duration_ms\":0}]}");
            Assert.NotNull(s);
            Assert.Equal(185000, s!.Queue[0].DurationMs);
            Assert.Null(s.Queue[1].DurationMs);
            Assert.Equal(0, s.Queue[2].DurationMs);
            Assert.Equal("3:05", TrackDuration.FormatMs(
                s.Queue[0].DurationMs));
            Assert.Equal("--:--", TrackDuration.FormatMs(
                s.Queue[1].DurationMs));
            Assert.Equal("0:00", TrackDuration.FormatMs(
                s.Queue[2].DurationMs));
        }

        private static StatusSnapshot Snap(
            double? durationMs, long version = 7)
        {
            var s = new StatusSnapshot
            {
                BootId = "boot-a",
                QueueVersion = version,
                QueueName = "q",
            };
            s.Queue.Add(new QueueItem
            {
                Id = "a", Title = "t", Artist = "x",
                DurationMs = durationMs,
            });
            return s;
        }

        [Fact]
        public void RowsSignatureIncludesDuration()
        {
            // same daemon version, duration learned late:
            // signature must move so the row repaints
            Assert.NotEqual(
                QueueGate.RowsSignature(Snap(null)),
                QueueGate.RowsSignature(Snap(185000)));
            // unknown vs real zero are different rows
            Assert.NotEqual(
                QueueGate.RowsSignature(Snap(null)),
                QueueGate.RowsSignature(Snap(0)));
            // identical contents stay identical (no rebuild
            // churn on every poll)
            Assert.Equal(
                QueueGate.RowsSignature(Snap(185000)),
                QueueGate.RowsSignature(Snap(185000)));
            Assert.Equal(
                QueueGate.RowsSignature(Snap(null)),
                QueueGate.RowsSignature(Snap(null)));
        }
    }
}
