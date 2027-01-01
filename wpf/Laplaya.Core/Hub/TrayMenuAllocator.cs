using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Hub
{
    // customizable tray menu (oz dec 28 2026): the
    // tray is customizable exactly like the appbar.
    // every item a module (or the shell, or the
    // supervisor) exposes as a tray-item surface can
    // be reordered, hidden, and pinned by the user;
    // declared priority is only the default order.
    //
    // pure model, no ui: the shell tray and the
    // supervisor tray are two renderers of this one
    // arrangement, fed the same declared items and
    // the same persisted prefs ([tray] in ini), so
    // customizing one customizes the menu, not a
    // renderer. prefs key on surface id and survive
    // module absence: a returning item re-enters
    // where the user left it, hidden stays hidden,
    // pinned stays pinned.
    //
    // pin means: pinned block first, separator,
    // then the rest. hide means withdrawn from the
    // menu; the surface, its command, and its badge
    // claim are untouched. unhideable items (quit,
    // supervisor lifecycle, the badge claim) ignore
    // the hidden list -- the menu must always offer
    // a way out and approvals must stay visible.
    public sealed class TrayItemInput
    {
        public string Id { get; set; } = "";
        public string ModuleId { get; set; } = "";
        public int Priority { get; set; }
        public bool SeparatorBefore { get; set; }
        public bool Unhideable { get; set; }

        public TrayItemInput Clone() => new TrayItemInput
        {
            Id = Id,
            ModuleId = ModuleId,
            Priority = Priority,
            SeparatorBefore = SeparatorBefore,
            Unhideable = Unhideable,
        };
    }

    public sealed class TrayPrefs
    {
        // user order, csv surface ids ([tray]
        // item_order). beats declared priority;
        // unmoved items keep their declared place
        // relative to moved neighbors, as on the bar.
        public List<string> Order { get; set; } =
            new List<string>();
        // withdrawn from the menu ([tray]
        // hidden_items), unhideable excepted.
        public List<string> Hidden { get; set; } =
            new List<string>();
        // pinned block at the top ([tray]
        // pinned_items).
        public List<string> Pinned { get; set; } =
            new List<string>();

        public static TrayPrefs Parse(
            string? order, string? hidden,
            string? pinned) => new TrayPrefs
            {
                Order = BarAllocator.ParseOrder(order),
                Hidden = BarAllocator.ParseOrder(hidden),
                Pinned = BarAllocator.ParseOrder(pinned),
            };
    }

    public static class TrayMenuAllocator
    {
        // the one dynamic daemon entry (oz dec 28
        // 2026): start when stopped, stop when
        // started -- never separate start and stop
        // rows. same words the supervisor tray
        // toggle uses, so both renderers name the
        // same action the same way.
        public static string DaemonToggleText(
            bool daemonOnline) =>
            daemonOnline
                ? "stop daemon"
                : "start daemon";

        // arrange declared items under user prefs.
        // returns clones with SeparatorBefore
        // resolved for the final menu: never before
        // the first item, always between the pinned
        // block and the rest, declared separators
        // preserved elsewhere.
        public static List<TrayItemInput> Arrange(
            IEnumerable<TrayItemInput> items,
            TrayPrefs? prefs)
        {
            prefs ??= new TrayPrefs();
            var hidden = IdSet(prefs.Hidden);
            var pinned = IdSet(prefs.Pinned);
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var visible = new List<TrayItemInput>();
            foreach (var item in items)
            {
                if (item.Id == "" ||
                    !seen.Add(item.Id))
                    continue;
                if (!item.Unhideable &&
                    hidden.Contains(item.Id))
                    continue;
                visible.Add(item.Clone());
            }
            var pinBlock = OrderBlock(
                visible.Where(i =>
                    pinned.Contains(i.Id)).ToList(),
                prefs.Order);
            var rest = OrderBlock(
                visible.Where(i =>
                    !pinned.Contains(i.Id)).ToList(),
                prefs.Order);
            var result = new List<TrayItemInput>();
            result.AddRange(pinBlock);
            result.AddRange(rest);
            for (int i = 0; i < result.Count; i++)
            {
                if (i == 0)
                    result[i].SeparatorBefore = false;
                else if (pinBlock.Count > 0 &&
                         i == pinBlock.Count)
                    result[i].SeparatorBefore = true;
            }
            return result;
        }

        // one block's order: user order beats
        // declared priority; an item the user never
        // moved inserts after the neighbors declared
        // before it (the bar rule, one zone).
        private static List<TrayItemInput> OrderBlock(
            List<TrayItemInput> block,
            IReadOnlyList<string> userOrder)
        {
            var declared = block
                .OrderBy(i => i.Priority)
                .ThenBy(i => i.ModuleId,
                    StringComparer.OrdinalIgnoreCase)
                .ThenBy(i => i.Id,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (userOrder.Count == 0) return declared;
            var userIndex =
                new Dictionary<string, int>(
                    StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < userOrder.Count; i++)
                if (!userIndex.ContainsKey(userOrder[i]))
                    userIndex[userOrder[i]] = i;
            var moved = declared
                .Where(i => userIndex.ContainsKey(i.Id))
                .OrderBy(i => userIndex[i.Id])
                .ToList();
            if (moved.Count == 0) return declared;
            var merged =
                new List<TrayItemInput>(moved);
            foreach (var item in declared.Where(i =>
                         !userIndex.ContainsKey(i.Id)))
            {
                int at = 0;
                for (int i = 0; i < merged.Count; i++)
                    if (DeclaredBefore(merged[i], item))
                        at = i + 1;
                merged.Insert(at, item);
            }
            return merged;
        }

        private static bool DeclaredBefore(
            TrayItemInput a, TrayItemInput b)
        {
            if (a.Priority != b.Priority)
                return a.Priority < b.Priority;
            int byModule = string.Compare(a.ModuleId,
                b.ModuleId,
                StringComparison.OrdinalIgnoreCase);
            if (byModule != 0) return byModule < 0;
            return string.Compare(a.Id, b.Id,
                StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static HashSet<string> IdSet(
            IEnumerable<string> ids) =>
            new HashSet<string>(ids,
                StringComparer.OrdinalIgnoreCase);

        // the items the hidden list may never
        // withdraw, by surface id: quit paths and
        // supervisor lifecycle. the badge claim is
        // marked unhideable by the caller, who knows
        // who holds it. dispatch table, not a switch:
        // new lifecycle items join by declaration.
        public static readonly HashSet<string>
            UnhideableIds = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {
                "shell.quit",
                "shell.kill",
                "shell.ctx.quit",
                "shell.ctx.kill",
                "supervisor.status",
                "supervisor.toggle-shell",
                "supervisor.toggle-daemon",
                "supervisor.restart-shell",
                "supervisor.restart-daemon",
                "supervisor.quit",
            };

        public static bool IsUnhideable(string id) =>
            UnhideableIds.Contains(id ?? "");
    }
}
