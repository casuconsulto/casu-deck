using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Hub
{
    // hub-shell commands. hub work registers here; player work
    // registers in Player/PlayerCommands.cs. parallel agents
    // never touch the same list (oz dec 15 2026).
    public static class HubCommands
    {
        private static CommandDef C(string id, string title,
            string description, string action, string keywords = "") =>
            new CommandDef
            {
                Id = "hub." + id,
                Module = "hub",
                Title = title,
                Description = description,
                Action = action,
                Keywords = keywords,
            };

        private static IReadOnlyList<CommandDef>? _all;
        public static IReadOnlyList<CommandDef> All =>
            _all ??= Build();

        private static IReadOnlyList<CommandDef> Build() =>
            Static.Concat(ThemeCommands()).ToList();

        // theme.set.<id> per catalogue theme so palette
        // search "theme" / "paper" / "vhs" lands (oz
        // dec 20 2026). generated from the catalogue,
        // never hand-listed.
        private static IEnumerable<CommandDef>
            ThemeCommands()
        {
            yield return C("theme", "theme picker",
                "all 24 site themes, live apply, " +
                "swatches + palettes", "theme-picker",
                "theme appearance reskin colors");
            foreach (var t in ThemeCatalogue.All)
                yield return C("theme.set." + t.Id,
                    "theme: " + t.Name.ToLowerInvariant(),
                    t.Description + " (" + t.Scheme +
                    (t.Palettes.Count > 0
                        ? ", " + t.Palettes.Count +
                          " palettes" : "") + ")",
                    "theme-set:" + t.Id,
                    "theme appearance " + t.Id + " " +
                    t.Origin);
        }

        private static IReadOnlyList<CommandDef> Static
            { get; } = new[]
        {
            // hub.palette is declared in
            // PaletteCommands (la.palette module,
            // dec 20 2026 extraction); theme commands
            // above stay hub-owned registry data the
            // palette surface searches.
            // hub.prompt is declared in PromptCommands
            // (la.prompt module, dec 20 2026
            // extraction); the interface manifest still
            // declares it as a surface function and
            // its generated entry serves the registry
            // only while the module is down.
            C("bar", "show / hide bar",
                "toggle the anchored bar or strip", "bar"),
            C("cheatsheet", "keybinds list",
                "every keybind, rendered from the registry",
                "cheatsheet", "keys hotkeys help"),
            // hub.options / hub.fonts / hub.debug are
            // declared in OptionsCommands (la.options
            // module, dec 20 2026 extraction).
            C("logs", "logs",
                "daemon + wpf merged live tail", "logs",
                "debug tail"),
            // hub.approvals / approve-top / veto-top /
            // other-focus-top are declared in
            // ApprovalsCommands (la.approvals module,
            // dec 20 2026 extraction); audit stays hub.
            C("audit", "mcp audit readout",
                "pending cards, agent views, audit tail", "audit",
                "mcp audit trail history"),
            C("pin", "pin / unpin window",
                "toggle always-on-top for the active deck window",
                "pin-toggle", "topmost always on top pin unpin"),
            C("daemon", "daemon status",
                "health, library, session readout", "daemon",
                "health status"),
            // hub.screenshots* are declared in
            // ScreenshotsCommands (la.screenshots
            // module, dec 20 2026 extraction).
            C("kill", "kill player",
                "wpf + daemon, no confirm", "kill",
                "quit exit stop everything"),
        };
    }
}
