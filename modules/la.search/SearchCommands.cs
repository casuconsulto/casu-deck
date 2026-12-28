using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace CasuDeck.LaSearch
{
    // la.search commands (oz dec 20 2026 continue
    // extractions, sequence after la.screenshots):
    // declared by the module (core-extraction step 3: descriptors persist host-side) so the id stays
    // reserved + bindable when the module
    // generation is down (dispatch then names the
    // dead module, never a silent dead chord/bar
    // button/palette row/tray entry); the loaded
    // la.search generation registers this same
    // descriptor and owns dispatch. the id keeps
    // its historical player.* spelling -- the
    // bar-button ini rows and the sem-search
    // keybind slug point at it -- while the
    // palette group owner is search.
    // title/description/keywords are the
    // compiled-in player entry verbatim, so the
    // palette does not change when the module
    // takes the registry slot over.
    public static class SearchCommands
    {
        public static IReadOnlyList<CommandDef> All
            { get; } = new[]
        {
            new CommandDef
            {
                Id = "player.search",
                Module = "search",
                Title = "search tracks",
                Description =
                    "find tracks and playlists",
                Action = "search",
                Keywords = "find",
            },
        };
    }
}
