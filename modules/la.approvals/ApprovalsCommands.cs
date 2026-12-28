using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace CasuDeck.LaApprovals
{
    // la.approvals commands (oz dec 20 2026 continue
    // extractions, sequence after la.irc): declared
    // here as data so ids stay reserved + bindable
    // when the module generation is down (dispatch
    // then names the dead module, never a silent
    // dead ctrl+alt+win+s/y/n/u); the loaded
    // la.approvals generation registers these same
    // descriptors and owns dispatch. ids keep their
    // historical hub.* spelling -- bar-button ini
    // rows and keybind slugs point at them -- while
    // the palette group owner is approvals. audit
    // stays a hub command: the readout spans views
    // + audit tail, not only approvals.
    public static class ApprovalsCommands
    {
        private static CommandDef C(string id, string title,
            string description, string action,
            string keywords = "") =>
            new CommandDef
            {
                Id = "hub." + id,
                Module = "approvals",
                Title = title,
                Description = description,
                Action = action,
                Keywords = keywords,
            };

        public static IReadOnlyList<CommandDef> All
            { get; } = new[]
        {
            C("approvals", "approvals queue",
                "pending approvals + history lookback (api ledger + local audit)",
                "approvals", "sign-off queue veto approve pending history audit ledger lookback"),
            // action ids keep their historical names
            // (binds in oz's ini point at them);
            // semantics are visible-only since dec 16
            // 2026 -- see ApprovalsQueue guard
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
        };
    }
}
