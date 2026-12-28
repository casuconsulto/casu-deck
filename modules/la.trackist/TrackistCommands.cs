using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace CasuDeck.LaTrackist
{
    // la.trackist commands (oz dec 21 2026
    // 01:04 cst embed ask, 02:57 cst palette
    // search "trackist" matched only
    // pet-preview/themes): declared here as
    // data so the ids stay reserved +
    // bindable when the module generation is
    // down (dispatch then names the dead
    // module); the loaded la.trackist
    // generation registers these same
    // descriptors and owns dispatch. palette
    // group owner is trackist.
    //
    // trackist.open's title is exactly
    // "trackist": palette scoring puts an
    // exact title match (15000) above every
    // substring/keyword hit, so searching
    // trackist lands here first -- the
    // 02:57 failure cannot recur while this
    // descriptor exists.
    public static class TrackistCommands
    {
        public static IReadOnlyList<CommandDef>
            All { get; } = new[]
        {
            new CommandDef
            {
                Id = "trackist.open",
                Module = "trackist",
                Title = "trackist",
                Description =
                    "toggle the trackist slide-out " +
                    "(embeds " +
                    "trackist.casuconsulto.click; " +
                    "embed, not a rebuild)",
                Action = "trackist-open",
                Keywords =
                    "trackist tracker renoise " +
                    "slide-out embed song module",
            },
            new CommandDef
            {
                Id = "trackist.reload",
                Module = "trackist",
                Title = "trackist reload",
                Description =
                    "reload the trackist embed " +
                    "(opens the slide-out first " +
                    "when closed)",
                Action = "trackist-reload",
                Keywords =
                    "trackist reload refresh " +
                    "tracker embed",
            },
            new CommandDef
            {
                Id = "trackist.browser",
                Module = "trackist",
                Title = "trackist in browser",
                Description =
                    "open trackist in the default " +
                    "browser (the named fallback " +
                    "when the webview2 runtime is " +
                    "missing)",
                Action = "trackist-browser",
                Keywords =
                    "trackist browser fallback " +
                    "webview2 runtime tracker",
            },
        };
    }
}
