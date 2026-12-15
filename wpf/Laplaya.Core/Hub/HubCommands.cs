using System.Collections.Generic;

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

        public static IReadOnlyList<CommandDef> All { get; } = new[]
        {
            C("palette", "command palette",
                "type to find and run any command", "palette",
                "commands fuzzy launcher"),
            // hub.prompt is declared in
            // manifests/hub-prompt.manifest.json and generated
            // into the registry from there (manifest proof
            // surface, oz dec 15 2026) -- not hand-registered.
            C("bar", "show / hide bar",
                "toggle the anchored bar or strip", "bar"),
            C("cheatsheet", "keybinds list",
                "every keybind, rendered from the registry",
                "cheatsheet", "keys hotkeys help"),
            C("options", "settings / options",
                "auth, anchors, keybinds, updates", "options",
                "config preferences"),
            C("logs", "logs",
                "daemon + wpf merged live tail", "logs",
                "debug tail"),
            C("audit", "mcp audit readout",
                "pending cards, agent views, audit tail", "audit",
                "approvals sign-off mcp audit trail"),
            C("approve-top", "approve top mcp card",
                "yes on the top pending approval card",
                "approve-top", "yes sign-off"),
            C("veto-top", "veto top mcp card",
                "no on the top pending approval card", "veto-top",
                "reject sign-off"),
            C("other-focus-top", "other on top mcp card",
                "focus the other-text field on the top card",
                "other-focus-top", "yes and no but instead"),
            C("daemon", "daemon status",
                "health, library, session readout", "daemon",
                "health status"),
            C("kill", "kill player",
                "wpf + daemon, no confirm", "kill",
                "quit exit stop everything"),
        };
    }
}
