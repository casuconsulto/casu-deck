using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace Laplaya.Core.Cast
{
    // la.cast commands (docs/la-cast.md slice 1): roku tv
    // control from the palette. youtube/launch/remote/
    // input open the cast window (they need text or a
    // key grid); volume/mute/power fire straight at the
    // daemon lane. declared module commands since the
    // la.cast extraction (dec 20 2026): the module
    // registers these ids/actions verbatim, dispatch
    // routes to its generation, absent generation is a
    // named failure (bar chip/button + palette rows
    // survive module-down). cast owner cast, legacy
    // cast.* ids + cast-* actions preserved.
    public static class CastCommands
    {
        private static CommandDef C(string id, string title,
            string description, string action,
            string keywords = "") =>
            new CommandDef
            {
                Id = "cast." + id,
                Module = "cast",
                Title = title,
                Description = description,
                Action = action,
                Keywords = keywords,
            };

        public static IReadOnlyList<CommandDef> All { get; } =
            new[]
        {
            // general popout, like irc/queue (oz dec 18):
            // one palette/bar entry opens the whole module
            C("open", "cast (la.cast tv)",
                "open the la.cast popout: youtube, " +
                "channels, remote, inputs, volume",
                "cast-open",
                "cast tv roku popout module remote youtube"),
            C("pair", "cast: find / associate tv",
                "discover the tv (ssdp, then subnet " +
                "scan), or enter its ip manually",
                "cast-pair",
                "tv roku pair associate find connect ip"),
            C("send", "cast: current song to tv",
                "cast the current song to the tv " +
                "(specific songs: right-click in library)",
                "cast-send",
                "tv roku song library music cast finder"),
            C("stream", "cast: station stream to tv",
                "cast the pls/radio stream to the tv " +
                "(media assistant live, dlna fallback)",
                "cast-stream",
                "tv roku station radio pls stream cast"),
            C("playlist", "cast: queue/playlist to tv",
                "cast the queue from current track " +
                "(chained on media assistant, dlna " +
                "container otherwise)",
                "cast-playlist",
                "tv roku playlist queue cast"),
            C("mode", "cast: cast mode",
                "playback lives on the tv; transport " +
                "controls the tv (chip cycles " +
                "direct/stream/cast)",
                "cast-mode",
                "tv roku cast mode playback"),
            C("youtube", "cast: youtube on tv",
                "youtube omnibox: search, or paste a url/id",
                "cast-youtube",
                "tv roku video cast youtube"),
            C("search", "cast: search youtube",
                "browse youtube results with thumbnails, " +
                "click one to cast it",
                "cast-search",
                "tv roku youtube search browse cast"),
            C("launch", "cast: launch channel on tv",
                "open a roku channel by name",
                "cast-launch",
                "tv roku channel app cast launch"),
            C("remote", "cast: tv remote",
                "d-pad, ok, back, home, transport",
                "cast-remote",
                "tv roku remote dpad cast"),
            C("input", "cast: tv input",
                "switch tv input: hdmi1-4, tuner, av",
                "cast-input",
                "tv roku hdmi input cast"),
            C("volume-up", "cast: tv volume up",
                "raise the tv volume", "cast-volume-up",
                "tv roku volume cast"),
            C("volume-down", "cast: tv volume down",
                "lower the tv volume", "cast-volume-down",
                "tv roku volume cast"),
            C("mute", "cast: tv mute",
                "toggle tv mute", "cast-mute",
                "tv roku mute volume cast"),
            C("power", "cast: tv power",
                "toggle tv power", "cast-power",
                "tv roku power cast"),
        };
    }
}
