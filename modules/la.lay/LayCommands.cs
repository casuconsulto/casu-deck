using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaLay
{
    // la.lay commands (oz dec 25 2026 la.lay spec):
    // declared by the module (core-extraction step 3: descriptors persist host-side) so the ids stay reserved
    // + bindable when the module generation is down
    // (dispatch then names the dead module); the
    // loaded la.lay generation registers these same
    // descriptors and owns dispatch. palette group
    // owner is lay. lay.toggle's default chord
    // ctrl+alt+win+t lives in the Keybinds defaults
    // table (l is library), rebindable like every
    // command.
    //
    // one lay.<tenant> command per registered tenant
    // is GENERATED from the overlay element snapshot
    // (Generated below), never declared by la.lay
    // code: a new tenant gets its command with zero
    // la.lay changes, and the command leaves the
    // registry when the tenant drains -- the
    // extension test in command form. generated
    // actions are lay-tenant:<module-id>, routed by
    // the shell to the la.lay generation (summon
    // landed on that tenant).
    public static class LayCommands
    {
        public const string TenantActionPrefix =
            "lay-tenant:";

        public static IReadOnlyList<CommandDef>
            All { get; } = new[]
        {
            new CommandDef
            {
                Id = "lay.toggle",
                Module = "lay",
                Title = "lay overlay",
                Description =
                    "summon / dismiss the la.lay " +
                    "overlay over a borderless game " +
                    "(lands on the last tenant used)",
                Action = "lay-toggle",
                Keywords =
                    "lay overlay summon dismiss game " +
                    "tenant pane",
            },
            new CommandDef
            {
                Id = "lay.next-tenant",
                Module = "lay",
                Title = "lay next tenant",
                Description =
                    "switch the la.lay overlay to " +
                    "the next tenant element",
                Action = "lay-next-tenant",
                Keywords =
                    "lay overlay next tenant tab " +
                    "switch",
            },
            new CommandDef
            {
                Id = "lay.prev-tenant",
                Module = "lay",
                Title = "lay previous tenant",
                Description =
                    "switch the la.lay overlay to " +
                    "the previous tenant element",
                Action = "lay-prev-tenant",
                Keywords =
                    "lay overlay previous tenant " +
                    "tab switch",
            },
            // pinning (oz dec 26 2026 device
            // feedback: no obvious way to pin):
            // pin toggle for the shown element,
            // unpin-all as the escape hatch. the
            // pane header button is the obvious
            // surface; these make it palette +
            // bindable too.
            new CommandDef
            {
                Id = "lay.pin-toggle",
                Module = "lay",
                Title = "lay pin toggle",
                Description =
                    "pin / unpin the shown la.lay " +
                    "element (pinned stays visible " +
                    "click-through after dismiss)",
                Action = "lay-pin-toggle",
                Keywords =
                    "lay overlay pin unpin pinned " +
                    "element",
            },
            new CommandDef
            {
                Id = "lay.unpin-all",
                Module = "lay",
                Title = "lay unpin all",
                Description =
                    "unpin every pinned la.lay " +
                    "element",
                Action = "lay-unpin-all",
                Keywords =
                    "lay overlay unpin all pinned " +
                    "clear",
            },
        };

        // tenant short name: la.irc -> irc. element
        // ids and generated command ids key off it.
        public static string TenantShort(
            string moduleId)
        {
            var dot = moduleId.LastIndexOf('.');
            return dot >= 0
                ? moduleId.Substring(dot + 1)
                : moduleId;
        }

        public static bool TryParseTenantAction(
            string action, out string moduleId)
        {
            moduleId = "";
            if (!action.StartsWith(
                    TenantActionPrefix,
                    StringComparison.OrdinalIgnoreCase))
                return false;
            moduleId = action.Substring(
                TenantActionPrefix.Length);
            return moduleId != "";
        }

        // generated lay.<tenant> commands from the
        // element snapshot: one per tenant (not per
        // element -- summon lands on the tenant, its
        // first element in registration order).
        // deterministic tenant order so palette rows
        // and bindable defs never shuffle between
        // compositions of the same snapshot.
        public static List<CommandDef> Generated(
            IReadOnlyList<OverlayElementSnapshot>
                snapshot)
        {
            var commands = new List<CommandDef>();
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var entry in snapshot
                         .OrderBy(e =>
                             e.TenantModuleId,
                             StringComparer
                                 .OrdinalIgnoreCase))
            {
                if (!seen.Add(entry.TenantModuleId))
                    continue;
                var shortName = TenantShort(
                    entry.TenantModuleId);
                commands.Add(new CommandDef
                {
                    Id = "lay." + shortName,
                    Module = "lay",
                    Title = "lay: " +
                        entry.Element.Title,
                    Description =
                        "summon the la.lay overlay " +
                        "on " + entry.TenantModuleId +
                        " (" + entry.Element.Id + ")",
                    Action = TenantActionPrefix +
                        entry.TenantModuleId,
                    Keywords =
                        "lay overlay summon " +
                        shortName + " " +
                        entry.Element.Id,
                });
            }
            return commands;
        }
    }
}
