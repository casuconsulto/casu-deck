namespace Laplaya.Core.Player
{
    // station announcer contract, display half (oz dec 17 2026
    // 00:51 cst): in stream mode the bar is a controller +
    // display for the server station. skip sends a queue intent
    // (daemon side, station.go); the subtitle shows the
    // announcing/crossfading phase from the daemon's radio.json
    // poll, and now-playing flips only on the advertised
    // switch-complete. pure functions, tested in StationTests.
    public sealed class StationSnapshot
    {
        public string Phase { get; set; } = "";
        public string Label { get; set; } = "";
        public string CurrentTitle { get; set; } = "";
        public string CurrentArtist { get; set; } = "";
        public string NextTitle { get; set; } = "";
        public string NextArtist { get; set; } = "";
        public string PendingAction { get; set; } = "";
        public string Error { get; set; } = "";

        public bool Switching =>
            Phase == "announcing" || Phase == "crossfading";
    }

    public static class StationDisplay
    {
        public static bool IsStream(string? mode) => mode == "stream";
        public static bool IsCast(string? mode) => mode == "cast";
        // chip click cycles direct -> stream -> cast
        public static string NextMode(string? mode) =>
            mode == "direct" || mode == null || mode == ""
                ? "stream"
                : mode == "stream" ? "cast" : "direct";

        // subtitle line for stream mode; "" = not stream, caller
        // renders the direct subtitle. the daemon's label is
        // canonical (station.go stationLabel mirrors station.js);
        // phase/next are re-derived here only when label absent
        // (older daemon).
        public static string Subtitle(string? mode,
            StationSnapshot? station, string artist,
            string positionText)
        {
            if (!IsStream(mode)) return "";
            if (station == null)
                return "stream mode — waiting for the station…";
            var parts = new System.Collections.Generic.List<string>();
            if (station.Label != "")
            {
                parts.Add(station.Label);
            }
            else if (station.Switching)
            {
                var next = station.NextTitle == "" ? "…"
                    : station.NextArtist == ""
                        ? station.NextTitle
                        : station.NextTitle + " — " +
                          station.NextArtist;
                parts.Add(station.Phase == "announcing"
                    ? "announcing — up next: " + next
                    : "crossfading to " + next);
                if (artist != "") parts.Add(artist);
            }
            else
            {
                parts.Add(station.Phase == "paused"
                    ? "paused — station"
                    : "live — station");
                if (artist != "") parts.Add(artist);
            }
            if (positionText != "") parts.Add(positionText);
            if (station.Error != "") parts.Add(station.Error);
            return string.Join(" · ", parts);
        }

        public static string ChipText(string? mode) =>
            IsCast(mode) ? "📺 cast"
            : IsStream(mode) ? "📡 stream" : "📡 direct";

        public static string ChipTooltip(string? mode) =>
            IsCast(mode)
                ? "cast mode — queue plays on the tv; " +
                  "transport controls the tv. click for direct"
                : IsStream(mode)
                ? "stream mode — following the station; skip " +
                  "sends a queue intent (announce + crossfade), " +
                  "never instant. click for cast (tv)"
                : "direct mode — local queue, instant skip. " +
                  "click for stream (station controller)";

        public static string NextTooltip(string? mode) =>
            IsStream(mode)
                ? "next — ask the station (announce + crossfade)"
                : "next";

        public static string PrevTooltip(string? mode) =>
            IsStream(mode)
                ? "previous — ask the station (announce + crossfade)"
                : "previous";
    }
}
