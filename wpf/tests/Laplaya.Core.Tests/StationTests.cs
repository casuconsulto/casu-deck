using Laplaya.Core;
using Laplaya.Core.Player;
using Xunit;

namespace Laplaya.Core.Tests
{
    // station announcer contract, display half (oz dec 17 2026
    // 00:51 cst): stream mode subtitle shows the announcing /
    // crossfading phase + next track; direct mode renders the
    // existing subtitle (empty station line = caller fallback).
    public class StationTests
    {
        [Fact]
        public void DirectModeHasNoStationLine()
        {
            Assert.Equal("", StationDisplay.Subtitle(
                "direct", new StationSnapshot { Phase = "playing" },
                "oz", "0:42 / 3:00"));
            Assert.Equal("", StationDisplay.Subtitle(
                "", null, "oz", ""));
            Assert.Equal("📡 direct", StationDisplay.ChipText("direct"));
            Assert.Equal("next", StationDisplay.NextTooltip("direct"));
        }

        [Fact]
        public void StreamSubtitleShowsPhaseAndNext()
        {
            var announcing = new StationSnapshot
            {
                Phase = "announcing",
                Label = "announcing -- up next: B Song -- oz " +
                        "· now: A Song -- oz",
                NextTitle = "B Song",
                NextArtist = "oz",
            };
            Assert.True(announcing.Switching);
            var line = StationDisplay.Subtitle(
                "stream", announcing, "oz", "0:42 / 3:00");
            Assert.Contains("announcing", line);
            Assert.Contains("B Song", line);
            Assert.Contains("0:42 / 3:00", line);

            // label absent (older daemon): derive from phase/next
            var xf = new StationSnapshot
            {
                Phase = "crossfading",
                NextTitle = "B Song",
                NextArtist = "oz",
            };
            Assert.Contains("crossfading to B Song — oz",
                StationDisplay.Subtitle("stream", xf, "oz", ""));

            Assert.Equal("📡 stream", StationDisplay.ChipText("stream"));
            Assert.Contains("ask the station",
                StationDisplay.NextTooltip("stream"));
            Assert.Contains("queue intent",
                StationDisplay.ChipTooltip("stream"));
        }

        [Fact]
        public void StreamWaitingAndErrorAreHonest()
        {
            Assert.Contains("waiting for the station",
                StationDisplay.Subtitle("stream", null, "", ""));
            var err = new StationSnapshot
            {
                Phase = "unknown",
                Label = "off air -- oz is not playing",
                Error = "station poll http 404 (radio.json)",
            };
            Assert.Contains("404",
                StationDisplay.Subtitle("stream", err, "", ""));
        }

        [Fact]
        public void StatusParsesModeAndStation()
        {
            var s = StatusSnapshot.Parse(
                "{\"ok\":true,\"title\":\"A Song\",\"artist\":\"oz\"," +
                "\"mode\":\"stream\",\"station\":{\"phase\":" +
                "\"announcing\",\"label\":\"announcing -- up next: " +
                "B Song\",\"current\":{\"title\":\"A Song\"," +
                "\"artist\":\"oz\"},\"next\":{\"title\":\"B Song\"," +
                "\"artist\":\"oz\"},\"pending_action\":\"next\"}}");
            Assert.NotNull(s);
            Assert.Equal("stream", s!.Mode);
            Assert.NotNull(s.Station);
            Assert.Equal("announcing", s.Station!.Phase);
            Assert.True(s.Station.Switching);
            Assert.Equal("B Song", s.Station.NextTitle);
            Assert.Equal("next", s.Station.PendingAction);

            // older daemon: no mode/station = direct, null station
            var old = StatusSnapshot.Parse(
                "{\"ok\":true,\"title\":\"A Song\"}");
            Assert.Equal("", old!.Mode);
            Assert.Null(old.Station);
        }

        [Fact]
        public void StationModeArgsNormalize()
        {
            Assert.Equal("stream",
                Protocol.StationModeArgs("stream")["mode"]!
                    .GetValue<string>());
            Assert.Equal("direct",
                Protocol.StationModeArgs("bogus")["mode"]!
                    .GetValue<string>());
        }
    }
}
