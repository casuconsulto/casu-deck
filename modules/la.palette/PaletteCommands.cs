using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPalette
{
    // la.palette commands (oz dec 20 2026 continue
    // extractions, sequence after la.approvals):
    // declared by the module (core-extraction step 3: descriptors persist host-side) so the id stays reserved
    // + bindable when the module generation is down
    // (dispatch then names the dead module, never a
    // silent dead ctrl+alt+win+/ or ctrl+alt+win+c);
    // the loaded la.palette generation registers
    // this same descriptor and owns dispatch. the id
    // keeps its historical hub.palette spelling --
    // bar-button ini rows and the sem-palette /
    // router-palette keybind slugs point at it --
    // while the palette group owner is palette.
    // theme commands stay hub-owned data in the
    // registry the shell lends the palette surface;
    // pet.preview stays a pet command whose dispatch
    // opens this module's preview sub-mode.
    public static class PaletteCommands
    {
        public static IReadOnlyList<CommandDef> All
            { get; } = new[]
        {
            new CommandDef
            {
                Id = "hub.palette",
                Module = "palette",
                Title = "command palette",
                Description =
                    "type to find and run any command",
                Action = "palette",
                Keywords = "commands fuzzy launcher",
            },
        };
    }
}
