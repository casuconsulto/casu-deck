using System;
using System.Globalization;

namespace Laplaya.Core.Player
{
    // per-track runtime display (oz dec 21 2026 01:00 cst:
    // queue rows show each track's runtime). one formatter
    // shared by the queue rows and the now-playing readout
    // (MainWindow.FormatTime delegates here) so m:ss /
    // h:mm:ss never drift between surfaces.
    //
    // unknown is honest: a missing duration (catalog
    // duration_ms absent -- m3u entries, station tracks the
    // server did not time, older daemons that never send
    // queue duration_ms) renders "--:--", never "0:00".
    // a real zero (duration_ms present and 0) renders
    // "0:00" -- present-but-zero is data, absent is not.
    // negative / NaN / infinite values are corrupt data,
    // treated as unknown rather than clamped into a lie.
    public static class TrackDuration
    {
        public const string Unknown = "--:--";

        // catalog units: duration_ms (Track.DurationMs,
        // QueueItem.DurationMs). null = unknown.
        public static string FormatMs(double? durationMs)
        {
            if (!durationMs.HasValue) return Unknown;
            return FormatSeconds(durationMs.Value / 1000.0,
                unknownOnInvalid: true);
        }

        // seconds units (status position/duration). the
        // now-playing path passes plain doubles where 0 is
        // a real position, so invalid clamps to 0 there;
        // the nullable queue path above opts into unknown.
        public static string FormatSeconds(double seconds) =>
            FormatSeconds(seconds, unknownOnInvalid: false);

        private static string FormatSeconds(double seconds,
            bool unknownOnInvalid)
        {
            if (double.IsNaN(seconds) ||
                double.IsInfinity(seconds) || seconds < 0)
                return unknownOnInvalid ? Unknown : "0:00";
            // floor to whole seconds: 59.9s is still in its
            // 59th second; rounding would show 1:00 early
            // and a 3599.9s track as 1:00:00.
            var t = TimeSpan.FromSeconds(Math.Floor(seconds));
            return t.TotalHours >= 1
                ? t.ToString(@"h\:mm\:ss",
                    CultureInfo.InvariantCulture)
                : t.ToString(@"m\:ss",
                    CultureInfo.InvariantCulture);
        }
    }
}
