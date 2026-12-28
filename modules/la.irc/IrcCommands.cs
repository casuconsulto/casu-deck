using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace CasuDeck.LaIrc
{
    // la.irc commands (oz dec 20 2026 continue
    // extractions): declared by the module (core-extraction step 3: descriptors persist host-side) so ids stay
    // reserved + bindable when the module generation
    // is down (dispatch then names the dead module,
    // never a silent dead chord); the loaded la.irc
    // generation registers these same descriptors
    // and owns dispatch. ids keep their historical
    // hub.irc* spelling -- bar-button ini rows and
    // keybind slugs point at them -- while the
    // palette group owner is irc.
    public static class IrcCommands
    {
        private static CommandDef C(string id, string title,
            string description, string action,
            string keywords = "") =>
            new CommandDef
            {
                Id = "hub." + id,
                Module = "irc",
                Title = title,
                Description = description,
                Action = action,
                Keywords = keywords,
            };

        public static IReadOnlyList<CommandDef> All
            { get; } = new[]
        {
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
        };
    }
}
