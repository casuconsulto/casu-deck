using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace CasuDeck.LaToasts
{
    // la.toasts commands (oz dec 20 2026 23:55 cst
    // process toasts, final in sequence): declared
    // here as data so the id stays reserved +
    // bindable when the module generation is down
    // (dispatch then names the dead module, never
    // a silent dead palette row; approval queue/
    // badge/card visibility is untouched either
    // way); the loaded la.toasts generation
    // registers this same descriptor and owns
    // dispatch. toasts had no palette command
    // while they were shell chrome -- the stack
    // is persistent by default, so dismiss-all is
    // the one command the surface itself earns.
    // hub.* spelling matches the other extracted
    // hub surfaces; palette group owner is toasts.
    public static class ToastsCommands
    {
        public static IReadOnlyList<CommandDef> All
            { get; } = new List<CommandDef>
        {
            new CommandDef
            {
                Id = "hub.toasts.dismiss-all",
                Module = "toasts",
                Title = "dismiss all toasts",
                Description =
                    "clear the persistent toast " +
                    "stack (approvals stay in " +
                    "the queue/badge)",
                Action = "toasts-dismiss-all",
                Keywords =
                    "toast notification dismiss " +
                    "clear stack",
            },
        };
    }
}
