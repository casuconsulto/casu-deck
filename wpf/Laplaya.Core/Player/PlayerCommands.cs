using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace Laplaya.Core.Player
{
    // player-module commands. adding a player button/command =
    // one line here + its dispatch case; hub files untouched,
    // so player work never waits on hub work (oz dec 15 2026).
    public static class PlayerCommands
    {
        private static CommandDef C(string id, string title,
            string description, string action, string keywords = "") =>
            new CommandDef
            {
                Id = "player." + id,
                Module = "player",
                Title = title,
                Description = description,
                Action = action,
                Keywords = keywords,
            };

        public static IReadOnlyList<CommandDef> All { get; } = new[]
        {
            C("toggle", "play / pause", "toggle playback",
                "toggle", "transport"),
            C("next", "next track", "skip forward", "next",
                "transport skip"),
            C("prev", "previous track", "skip back", "prev",
                "transport"),
            C("stop", "stop", "stop playback", "stop", "transport"),
            C("station-mode", "stream / direct mode",
                "toggle station controller vs local playback",
                "station-mode", "radio stream direct station"),
            C("shuffle", "shuffle", "toggle shuffle", "shuffle"),
            C("repeat", "repeat", "cycle repeat off/all/one",
                "repeat", "loop"),
            C("mute", "mute", "toggle mute", "mute", "volume"),
            C("now-playing-insert", "insert now playing",
                "insert title — artist + link at the cursor",
                "now-playing-insert",
                "np now playing insert share link cursor paste"),
            C("cache-pin", "pin / download track",
                "download current track, keep it offline " +
                "(never evicted)", "cache-pin",
                "cache pin download offline keep"),
            C("cache-unpin", "unpin track",
                "return current track to the auto cache " +
                "(evictable)", "cache-unpin",
                "cache unpin remove download"),
            C("volume-up", "volume up", "raise volume",
                "volume-up"),
            C("volume-down", "volume down", "lower volume",
                "volume-down"),
            // player.search is declared in
            // SearchCommands (la.search module,
            // dec 20 2026 extraction); id keeps
            // player.* spelling.
            C("queue", "queue slideout", "show / hide the queue",
                "queue", "up next"),
            // player.library / player.library-refresh
            // are declared in LibraryCommands
            // (la.library module, dec 20 2026
            // extraction); ids keep player.* spelling.
            C("pond", "retention-pond",
                "ingest queue, add url, library counts", "pond",
                "add download ingest"),
            C("eq", "equalizer",
                "parametric + graphic eq, live post-eq spectrum",
                "eq", "bands filters sound spectrum"),
            // visualizers (oz dec 15 2026): each mode its own
            // window, panel = all four, any fullscreen (f11)
            C("viz", "visualizer panel",
                "spectrum + scope + spectrogram + waveform",
                "viz", "visualizer viz panel fullscreen"),
            C("viz-spectrum", "visualizer: spectrum",
                "post-eq bars, pre-eq line, peak hold",
                "viz-spectrum", "visualizer fft frequencies"),
            C("viz-scope", "visualizer: oscilloscope",
                "stereo post-eq trace, triggered",
                "viz-scope", "visualizer oscilloscope waveform trace"),
            C("viz-spectrogram", "visualizer: spectrogram",
                "scrolling post-eq spectrogram",
                "viz-spectrogram", "visualizer spectrogram waterfall"),
            C("viz-waveform", "visualizer: waveform",
                "post-eq peaks, last ~340ms",
                "viz-waveform", "visualizer waveform peaks"),
            C("viz-mixer", "visualizer: mixer readout",
                "deck gains, volume, rms/peak meters",
                "viz-mixer", "visualizer mixer meters levels trackist"),
            C("viz-343", "visualizer: 343 engine",
                "343 infinity engine embed",
                "viz-343", "visualizer 343 glitch embed"),
        };
    }
}
