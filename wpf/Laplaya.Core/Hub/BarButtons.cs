using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Hub
{
    // customizable bar buttons (oz dec 16 22:53 cst): the
    // action cluster on the main bar is a csv of registry
    // command ids ([bar] buttons=...), not compiled-in
    // buttons. every registry command is eligible; unknown
    // ids are ignored + warned, never a crash. this is the
    // first slice of full interface customization -- the
    // eventual shape is manifest-described surfaces (see
    // docs/hub.md), buttons are just the first surface
    // whose contents became data.
    public static class BarButtons
    {
        // historic action cluster + approvals always present
        // (oz: approvals button on the main thing, not only
        // a badge that appears when pending)
        public static readonly string[] Defaults =
        {
            "hub.approvals",
            "player.search",
            "player.library",
            "player.queue",
            "player.eq",
            "cast.remote",
            "hub.options",
            "hub.bar",
        };

        // short bar labels for the defaults; other commands
        // derive from their registry title/id
        private static readonly Dictionary<string, string>
            ShortLabels = new Dictionary<string, string>
            {
                ["hub.approvals"] = "approvals",
                ["player.search"] = "find",
                ["player.library"] = "lib",
                ["player.queue"] = "list",
                ["player.eq"] = "eq",
                ["hub.options"] = "⚙",
                ["hub.bar"] = "–",
                ["hub.irc"] = "irc",
                ["hub.palette"] = "⌘",
                ["hub.prompt"] = "prompt",
                ["hub.logs"] = "logs",
                ["hub.audit"] = "audit",
                ["hub.screenshots"] = "shots",
                ["player.pond"] = "pond",
                ["cast.remote"] = "tv",
                ["player.viz"] = "viz",
            };

        public sealed class Result
        {
            public List<string> Ids { get; } =
                new List<string>();
            public List<string> Warnings { get; } =
                new List<string>();
        }

        // raw null = key absent -> defaults. raw "" / "none"
        // = explicitly no buttons. csv ids trimmed, deduped,
        // order preserved; unknown ids dropped + warned.
        public static Result Parse(string? raw,
            IReadOnlyCollection<string> knownIds)
        {
            var result = new Result();
            if (raw == null)
            {
                result.Ids.AddRange(Defaults);
                return result;
            }
            var known = new HashSet<string>(knownIds,
                StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var part in raw.Split(','))
            {
                var id = part.Trim();
                if (id == "" ||
                    id.Equals("none",
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!known.Contains(id))
                {
                    result.Warnings.Add(
                        "[bar] buttons: unknown command id '" +
                        id + "' ignored");
                    continue;
                }
                if (seen.Add(id)) result.Ids.Add(id);
            }
            return result;
        }

        public static string Label(CommandDef cmd)
        {
            if (ShortLabels.TryGetValue(cmd.Id, out var s))
                return s;
            // id suffix, e.g. player.viz-spectrum -> spectrum
            var suffix = cmd.Id;
            var dot = suffix.LastIndexOf('.');
            if (dot >= 0) suffix = suffix.Substring(dot + 1);
            var dash = suffix.LastIndexOf('-');
            if (dash >= 0 && dash + 1 < suffix.Length)
                suffix = suffix.Substring(dash + 1);
            return suffix;
        }

        // drag reorder (oz dec 16 23:08 cst): move id to
        // target index in a copy; unknown id / same index
        // = unchanged copy. index clamped.
        public static List<string> Move(
            IReadOnlyList<string> ids, string id, int toIndex)
        {
            var list = new List<string>(ids);
            var from = list.FindIndex(x => string.Equals(
                x, id, StringComparison.OrdinalIgnoreCase));
            if (from < 0) return list;
            var item = list[from];
            list.RemoveAt(from);
            var to = Math.Max(0, Math.Min(toIndex, list.Count));
            list.Insert(to, item);
            return list;
        }

        // options list order (oz dec 16 23:36 cst): enabled
        // bubble to top in bar order; disabled below,
        // alphabetical by id so they're findable. unknown
        // enabled ids dropped, dupes collapsed.
        public static List<string> OptionsOrder(
            IReadOnlyList<string> allIds,
            IReadOnlyList<string> enabledIds)
        {
            var known = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var id in allIds)
                if (!known.ContainsKey(id)) known[id] = id;
            var enabled = new List<string>();
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var id in enabledIds)
                if (known.TryGetValue(id, out var canon) &&
                    seen.Add(canon)) enabled.Add(canon);
            var disabled = known.Values
                .Where(id => !seen.Contains(id))
                .OrderBy(id => id,
                    StringComparer.OrdinalIgnoreCase);
            return enabled.Concat(disabled).ToList();
        }

        // toggle: enabling appends to end of enabled (bar)
        // order; disabling removes. copy, input untouched.
        public static List<string> SetEnabled(
            IReadOnlyList<string> enabledIds, string id,
            bool enable)
        {
            var list = enabledIds.Where(x => !string.Equals(
                x, id, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (enable) list.Add(id);
            return list;
        }

        public static string ToCsv(IEnumerable<string> ids) =>
            string.Join(",", ids);
    }
}
