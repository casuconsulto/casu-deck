using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace CasuDeck.LaOptions
{
    // la.options commands (oz dec 20 2026 continue
    // extractions, sequence after la.prompt):
    // declared by the module (core-extraction step 3: descriptors persist host-side) so the ids stay
    // reserved + bindable when the module
    // generation is down (dispatch then names the
    // dead module, never a silent dead chord/bar
    // button); the loaded la.options generation
    // registers these same descriptors and owns
    // dispatch. the ids keep their historical
    // hub.* spelling -- bar-button ini rows and
    // the options/sem-options keybind slugs point
    // at them -- while the palette group owner is
    // options. titles/descriptions/keywords are
    // the compiled-in hub entries verbatim, so
    // the palette does not change when the module
    // takes the registry slots over.
    public static class OptionsCommands
    {
        public static IReadOnlyList<CommandDef> All
            { get; } = new[]
        {
            new CommandDef
            {
                Id = "hub.options",
                Module = "options",
                Title = "settings / options",
                Description =
                    "auth, anchors, keybinds, updates",
                Action = "options",
                Keywords =
                    "config preferences theme themes " +
                    "appearance accent",
            },
            new CommandDef
            {
                Id = "hub.settings",
                Module = "options",
                Title = "all settings",
                Description =
                    "every ini option, tabbed by " +
                    "group/module, searchable; " +
                    "deep-link options-settings:" +
                    "<group> / options-search:<q>",
                Action = "options-settings",
                Keywords =
                    "settings ini config tab group " +
                    "module search",
            },
            new CommandDef
            {
                Id = "hub.fonts",
                Module = "options",
                Title = "fonts",
                Description =
                    "body/emphasis font selector: " +
                    "bundled + system monospace, " +
                    "live preview",
                Action = "fonts",
                Keywords =
                    "font typeface shuretechmono " +
                    "bigblueterm monospace selector " +
                    "theme appearance",
            },
            new CommandDef
            {
                Id = "hub.debug",
                Module = "options",
                Title = "debug info",
                Description =
                    "options daemon/debug section, " +
                    "expanded (hidden by default, " +
                    "[ui] show_debug)",
                Action = "debug",
                Keywords =
                    "daemon status diagnostics debug",
            },
        };
    }
}
