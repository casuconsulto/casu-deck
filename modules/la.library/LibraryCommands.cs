using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace CasuDeck.LaLibrary
{
    // la.library commands (oz dec 20 2026 continue
    // extractions, sequence after la.options):
    // declared by the module (core-extraction step 3: descriptors persist host-side) so the ids stay
    // reserved + bindable when the module
    // generation is down (dispatch then names the
    // dead module, never a silent dead chord/bar
    // button/palette row); the loaded la.library
    // generation registers these same descriptors
    // and owns dispatch. the ids keep their
    // historical player.* spelling -- bar-button
    // ini rows and the sem-library keybind slug
    // point at them -- while the palette group
    // owner is library. titles/descriptions/
    // keywords are the compiled-in player entries
    // verbatim, so the palette does not change
    // when the module takes the registry slots
    // over. the playlists tab entry is not a
    // palette command (it never was): the queue
    // slideout / bar menu route the internal
    // library-playlists action to the module.
    public static class LibraryCommands
    {
        public static IReadOnlyList<CommandDef> All
            { get; } = new[]
        {
            new CommandDef
            {
                Id = "player.library",
                Module = "library",
                Title = "library browser",
                Description =
                    "artists, playlists, build queue",
                Action = "library",
                Keywords = "browse playlists",
            },
            new CommandDef
            {
                Id = "player.library-refresh",
                Module = "library",
                Title = "recheck library",
                Description =
                    "fetch newly ingested tracks now",
                Action = "library-refresh",
                Keywords =
                    "refresh reload resync new " +
                    "tracks ingest",
            },
        };
    }
}
