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
            C("shuffle", "shuffle", "toggle shuffle", "shuffle"),
            C("repeat", "repeat", "cycle repeat off/all/one",
                "repeat", "loop"),
            C("mute", "mute", "toggle mute", "mute", "volume"),
            C("volume-up", "volume up", "raise volume",
                "volume-up"),
            C("volume-down", "volume down", "lower volume",
                "volume-down"),
            C("search", "search tracks",
                "find tracks and playlists", "search", "find"),
            C("queue", "queue slideout", "show / hide the queue",
                "queue", "up next"),
            C("library", "library browser",
                "artists, playlists, build queue", "library",
                "browse playlists"),
            C("pond", "retention-pond",
                "ingest queue, add url, library counts", "pond",
                "add download ingest"),
            C("eq", "equalizer",
                "parametric + graphic eq", "eq",
                "bands filters sound"),
        };
    }
}
