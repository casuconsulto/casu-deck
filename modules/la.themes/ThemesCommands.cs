using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Hub;

namespace CasuDeck.LaThemes
{
    // la.themes commands (oz dec 20 2026 23:55 cst
    // process themes, sequence after la.search):
    // declared by the module (core-extraction step 3: descriptors persist host-side) so the ids stay
    // reserved + bindable when the module
    // generation is down (dispatch then names the
    // dead module, never a silent dead palette
    // row/options button; the current theme keeps
    // rendering on the shell brush dictionary);
    // the loaded la.themes generation registers
    // these same descriptors and owns dispatch.
    // ids keep their historical hub.* spelling --
    // bar-button ini rows and palette history
    // point at them -- while the palette group
    // owner is themes. theme.set.<id> per
    // catalogue theme so palette search "theme" /
    // "paper" / "vhs" lands (oz dec 20 2026);
    // generated from the catalogue, never
    // hand-listed. titles/descriptions/keywords
    // are the compiled-in hub entries verbatim,
    // so the palette does not change when the
    // module takes the registry slot over.
    public static class ThemesCommands
    {
        private static IReadOnlyList<CommandDef>? _all;
        public static IReadOnlyList<CommandDef> All =>
            _all ??= Build();

        private static IReadOnlyList<CommandDef>
            Build()
        {
            var list = new List<CommandDef>
            {
                new CommandDef
                {
                    Id = "hub.theme",
                    Module = "themes",
                    Title = "theme picker",
                    Description =
                        "all 24 site themes, live " +
                        "apply, swatches + palettes",
                    Action = "theme-picker",
                    Keywords =
                        "theme appearance reskin " +
                        "colors",
                },
            };
            list.AddRange(ThemeCatalogue.All.Select(
                t => new CommandDef
                {
                    Id = "hub.theme.set." + t.Id,
                    Module = "themes",
                    Title = "theme: " +
                        t.Name.ToLowerInvariant(),
                    Description = t.Description +
                        " (" + t.Scheme +
                        (t.Palettes.Count > 0
                            ? ", " + t.Palettes.Count +
                              " palettes" : "") + ")",
                    Action = "theme-set:" + t.Id,
                    Keywords = "theme appearance " +
                        t.Id + " " + t.Origin,
                }));
            return list;
        }
    }
}
