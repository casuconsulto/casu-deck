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
                "config preferences theme themes appearance accent"),
            C("fonts", "fonts",
                "body/emphasis font selector: bundled + " +
                "system monospace, live preview",
                "fonts",
                "font typeface shuretechmono bigblueterm " +
                "monospace selector theme appearance"),
            C("debug", "debug info",
                "options daemon/debug section, expanded " +
                "(hidden by default, [ui] show_debug)",
                "debug",
                "daemon status diagnostics debug"),
            C("logs", "logs",
                "daemon + wpf merged live tail", "logs",
                "debug tail"),
            C("approvals", "approvals queue",
                "pending approvals + history lookback (api ledger + local audit)",
                "approvals", "sign-off queue veto approve pending history audit ledger lookback"),
            C("irc", "irc (la.irc)",
                "bouncer slide-out: channels, dms, live messages",
                "irc", "irc bouncer hardchats chat channels"),
            // la.irc panel actions (oz dec 16 2026): palette
            // commands open the panel and act; the keybinds
            // for these are panel-local context keys, never
            // global hotkeys (ctrl+tab/alt+1..9 belong to
            // whatever app is focused elsewhere)
            C("irc-next", "irc: next conversation",
                "open la.irc, next channel/dm (wraps)",
                "irc-next", "irc channel navigate"),
            C("irc-prev", "irc: previous conversation",
                "open la.irc, previous channel/dm (wraps)",
                "irc-prev", "irc channel navigate"),
            C("irc-back", "irc: back",
                "open la.irc, back through visited conversations",
                "irc-back", "irc channel navigate history back"),
            C("irc-forward", "irc: forward",
                "open la.irc, forward through visited conversations",
                "irc-forward",
                "irc channel navigate history forward"),
            C("irc-unread", "irc: next unread",
                "open la.irc, jump to next unread (mentions first)",
                "irc-unread", "irc mention unread jump"),
            C("irc-part", "irc: part / close conversation",
                "part current channel (rejoinable) or close dm",
                "irc-part", "irc leave part close channel"),
            C("irc-join", "irc: join channel",
                "open la.irc, focus the join input",
                "irc-join", "irc join channel"),
            C("irc-search", "irc: search archive",
                "open la.irc, focus archive search",
                "irc-search", "irc search history"),
            C("irc-notify", "irc: cycle notify mode",
                "cycle notifications for current conversation: " +
                "mentions -> all -> patterns -> off",
                "irc-notify-cycle",
                "irc notifications toast mentions patterns"),
            C("irc-notify-patterns", "irc: notify patterns",
                "edit notification patterns for current " +
                "conversation + global list",
                "irc-notify-patterns",
                "irc notifications patterns editor"),
            C("audit", "mcp audit readout",
                "pending cards, agent views, audit tail", "audit",
                "mcp audit trail history"),
            // action ids keep their historical names (binds in
            // oz's ini point at them); semantics are visible-only
            // since dec 16 2026 -- see ApprovalsQueue guard
            C("approve-top", "approve visible item",
                "yes on the approval visible on screen (queue " +
                "selection or card); no-op when none is visible",
                "approve-top", "yes sign-off"),
            C("veto-top", "veto visible item",
                "no on the approval visible on screen (queue " +
                "selection or card); no-op when none is visible",
                "veto-top", "reject sign-off"),
            C("other-focus-top", "view / other on visible item",
                "focus other-text on the approval visible on screen",
                "other-focus-top", "yes and no but instead"),
            C("pin", "pin / unpin window",
                "toggle always-on-top for the active deck window",
                "pin-toggle", "topmost always on top pin unpin"),
            C("daemon", "daemon status",
                "health, library, session readout", "daemon",
                "health status"),
            // screenshot indexer (oz dec 16 2026): folder
            // screenshots auto-upload to up + index into a
            // local mirror; search copies urls, pause is
            // the privacy gate, status reports the pile
            C("screenshots", "screenshots search",
                "search indexed screenshots by ocr/" +
                "description/title; enter copies the url",
                "screenshots",
                "screenshot index search url image capture"),
            C("screenshots-pause",
                "screenshots: pause / resume",
                "toggle screenshot auto-upload pause " +
                "(persisted in ini)",
                "screenshots-pause",
                "screenshot pause resume privacy stop"),
            C("screenshots-status", "screenshots status",
                "queue counts, watching dirs, unindexed " +
                "backfill pile (report only)",
                "screenshots-status",
                "screenshot status counts backfill queue"),
            C("screenshots-retry",
                "screenshots: retry failed",
                "unpark failed screenshot pipeline rows",
                "screenshots-retry",
                "screenshot retry failed parked"),
            C("kill", "kill player",
                "wpf + daemon, no confirm", "kill",
                "quit exit stop everything"),
        };
    }
}
