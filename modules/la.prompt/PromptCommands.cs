using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPrompt
{
    // la.prompt commands (oz dec 20 2026 continue
    // extractions, sequence after la.palette):
    // declared by the module (core-extraction step 3: descriptors persist host-side) so the id stays
    // reserved + bindable when the module
    // generation is down (dispatch then names the
    // dead module, never a silent dead double-alt);
    // the loaded la.prompt generation registers
    // this same descriptor and owns dispatch. the
    // id keeps its historical hub.prompt spelling
    // -- bar-button ini rows and the router-prompt
    // keybind slug point at it, and the interface
    // manifest still declares hub.prompt /
    // hub.prompt.dispatch / hub.prompt.close as
    // surface functions -- while the palette group
    // owner is prompt. title/description/keywords
    // mirror the manifest function so the palette
    // entry does not change when the module takes
    // the registry slot over from the manifest-
    // generated entry (CommandRegistry.Compose:
    // module registration wins the id, manifest
    // entry serves only while the module is down,
    // dispatch naming the failure either way).
    public static class PromptCommands
    {
        public static IReadOnlyList<CommandDef> All
            { get; } = new[]
        {
            new CommandDef
            {
                Id = "hub.prompt",
                Module = "prompt",
                Title = "prompt",
                Description =
                    "freeform prompt dispatch element",
                Action = "prompt",
                Keywords =
                    "ask harness agent dispatch " +
                    "freeform prompt router",
            },
        };
    }
}
