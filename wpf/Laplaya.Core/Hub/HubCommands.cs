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

        // getter, not initializer: Static below
        // must exist before All reads it (static
        // initializer order is declaration order;
        // ci 397 mass-failed on the null)
        public static IReadOnlyList<CommandDef> All =>
            Static;

        private static IReadOnlyList<CommandDef> Static
            { get; } = new[]
        {
            // hub.palette is declared in
            // PaletteCommands (la.palette module,
            // dec 20 2026 extraction). hub.theme /
            // hub.theme.set.<id> are declared in
            // ThemesCommands (la.themes module,
            // dec 20 2026 extraction); ids keep
            // hub.* spelling.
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
            // oz dec 25 2026: palette search
            // "hub update" matched only pet
            // click-through by subsequence -- no
            // hub update command existed. title is
            // the exact query so it ranks first.
            C("update", "hub update",
                "check the edge release and apply " +
                "the update (same flow as tray " +
                "check for updates)",
                "hub-update",
                "check for updates upgrade edge " +
                "release version"),
            C("restart", "hub restart",
                "restart casu-deck (shell + daemon) " +
                "into the installed build; finishes " +
                "a half-applied update",
                "hub-restart",
                "restart relaunch finish update " +
                "tray quit"),
            C("restart-shell", "hub restart shell",
                "restart the shell only into the " +
                "installed build; daemon untouched " +
                "(finishes a shell-only update)",
                "hub-restart-shell",
                "restart shell only relaunch ui " +
                "finish update daemon untouched"),
            // in-deck device auth (jan 1 2027):
            // deck-auth.exe beside the shell owns
            // the credential; no cli for oz, no
            // token in the shell. revoke forgets
            // locally, server revoke finishes on
            // the account page step-up.
            C("auth", "device auth",
                "pairing status, pair, revoke " +
                "for this device", "auth-open",
                "auth pair device login revoke " +
                "account sign in"),
            C("auth.pair", "pair device",
                "start pairing and open the " +
                "account page to finish",
                "auth-pair",
                "auth pair device login revoke " +
                "account sign in"),
            C("auth.status", "auth status",
                "device pairing status readout",
                "auth-status",
                "auth pair device login revoke " +
                "status account"),
            C("auth.revoke", "revoke device auth",
                "forget the local credential, " +
                "finish server revoke on the " +
                "account page", "auth-revoke",
                "auth pair device login revoke " +
                "forget account"),
            C("kill", "kill player",
                "wpf + daemon, no confirm", "kill",
                "quit exit stop everything"),
        };
    }
}
