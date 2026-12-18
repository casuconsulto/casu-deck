using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Laplaya.Core
{
    // structured json viewer model (oz dec 16 23:09 cst:
    // daemon status/config/audit/library dumped as one raw
    // json wall in options -- "what is this, why is this
    // like this"). pure parse/tree/filter/pretty here; the
    // window renders expanders. large arrays/objects start
    // collapsed with counts, never a wall by default.
    public sealed class JsonViewNode
    {
        public string Key { get; set; } = "";
        public string Kind { get; set; } = ""; // object|array|string|number|bool|null|text
        public string Value { get; set; } = "";
        public List<JsonViewNode> Children { get; set; } = new List<JsonViewNode>();
        public bool StartExpanded { get; set; }

        public string Summary => Kind switch
        {
            "object" => Children.Count + " fields",
            "array" => Children.Count + " items",
            _ => Value,
        };

        public string Label => Key == "" ? Summary
            : Children.Count > 0 ? Key + "  ·  " + Summary
            : Key + ": " + Value;

        // graphical tree row parts (oz dec 18 15:04 cst):
        // kind glyph is a non-color shape cue, key and
        // value/summary render as separate columns.
        public string Glyph => Kind switch
        {
            "object" => "{}",
            "array" => "[]",
            "string" => "\u201c\u201d",
            "number" => "#",
            "bool" => Value == "true" ? "\u2713" : "\u00d7",
            "null" => "\u2205",
            _ => "\u00b6",
        };
        public string KeyText => Key;
        public string ValueText => Children.Count > 0
            ? Summary
            : Kind == "text" ? "" : Value;
    }

    public static class JsonView
    {
        public const int CollapseThreshold = 8;

        // status text = plain lines + json blob lines (driver
        // verbs). each becomes a section: plain -> text node,
        // json object -> named sections per top-level key
        // (config/status/player/audit_tail/library...), so
        // audit and library are collapsed counts, not walls.
        public static List<JsonViewNode> Sections(string text)
        {
            var sections = new List<JsonViewNode>();
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var line = raw.Trim();
                if (line == "") continue;
                var node = TryParse(line);
                if (node == null)
                {
                    sections.Add(new JsonViewNode
                    { Key = line, Kind = "text", Value = "" });
                    continue;
                }
                if (node.Kind == "object" && node.Children.Count > 0)
                {
                    foreach (var child in node.Children)
                    {
                        child.StartExpanded =
                            child.Children.Count > 0 &&
                            child.Children.Count <= CollapseThreshold &&
                            child.Kind == "object";
                        sections.Add(child);
                    }
                }
                else sections.Add(node);
            }
            return sections;
        }

        public static JsonViewNode? TryParse(string text)
        {
            var t = (text ?? "").Trim();
            if (!t.StartsWith("{") && !t.StartsWith("[")) return null;
            try
            {
                using var doc = JsonDocument.Parse(t);
                return FromElement("", doc.RootElement, 0);
            }
            catch { return null; }
        }

        private static JsonViewNode FromElement(
            string key, JsonElement el, int depth)
        {
            var node = new JsonViewNode { Key = key };
            switch (el.ValueKind)
            {
                case JsonValueKind.Object:
                    node.Kind = "object";
                    foreach (var p in el.EnumerateObject())
                        node.Children.Add(
                            FromElement(p.Name, p.Value, depth + 1));
                    break;
                case JsonValueKind.Array:
                    node.Kind = "array";
                    int i = 0;
                    foreach (var item in el.EnumerateArray())
                        node.Children.Add(FromElement(
                            "[" + i++ + "]", item, depth + 1));
                    break;
                case JsonValueKind.String:
                    node.Kind = "string";
                    node.Value = el.GetString() ?? "";
                    break;
                case JsonValueKind.Number:
                    node.Kind = "number";
                    node.Value = el.GetRawText();
                    break;
                case JsonValueKind.True:
                case JsonValueKind.False:
                    node.Kind = "bool";
                    node.Value = el.GetBoolean() ? "true" : "false";
                    break;
                default:
                    node.Kind = "null";
                    node.Value = "null";
                    break;
            }
            node.StartExpanded = depth < 1 &&
                node.Children.Count <= CollapseThreshold;
            return node;
        }

        // filter: keep nodes matching query in key/value, or
        // with a matching descendant (ancestors stay, expanded).
        public static List<JsonViewNode> Filter(
            IEnumerable<JsonViewNode> nodes, string query)
        {
            var q = (query ?? "").Trim();
            if (q == "") return nodes.ToList();
            var kept = new List<JsonViewNode>();
            foreach (var n in nodes)
            {
                var hit = FilterNode(n, q);
                if (hit != null) kept.Add(hit);
            }
            return kept;
        }

        private static JsonViewNode? FilterNode(JsonViewNode n, string q)
        {
            bool self = n.Key.IndexOf(q,
                    StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.Value.IndexOf(q,
                    StringComparison.OrdinalIgnoreCase) >= 0;
            var kids = new List<JsonViewNode>();
            foreach (var c in n.Children)
            {
                var hit = FilterNode(c, q);
                if (hit != null) kids.Add(hit);
            }
            if (!self && kids.Count == 0) return null;
            return new JsonViewNode
            {
                Key = n.Key, Kind = n.Kind, Value = n.Value,
                Children = self ? n.Children : kids,
                StartExpanded = true,
            };
        }

        // expand/collapse every container in place
        // (daemon status tree toolbar). returns the same
        // nodes so the window can rebind; StartExpanded
        // is the container style's binding source.
        public static List<JsonViewNode> SetExpanded(
            IEnumerable<JsonViewNode> nodes, bool expanded)
        {
            var list = nodes.ToList();
            foreach (var n in list) SetExpandedNode(n, expanded);
            return list;
        }

        private static void SetExpandedNode(
            JsonViewNode node, bool expanded)
        {
            if (node.Children.Count > 0)
                node.StartExpanded = expanded;
            foreach (var c in node.Children)
                SetExpandedNode(c, expanded);
        }

        // pretty print for copy: 2-space indent, json lines
        // reindented, plain lines kept.
        public static string Pretty(string text)
        {
            var sb = new StringBuilder();
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var line = raw.Trim();
                if (line == "") continue;
                if ((line.StartsWith("{") || line.StartsWith("[")))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        sb.AppendLine(JsonSerializer.Serialize(
                            doc.RootElement,
                            new JsonSerializerOptions
                            { WriteIndented = true }));
                        continue;
                    }
                    catch { /* fall through raw */ }
                }
                sb.AppendLine(line);
            }
            return sb.ToString().TrimEnd();
        }

        // one-line summary for log rows carrying json, so the
        // tail shows shape+counts instead of the wall.
        public static string Summarize(string text)
        {
            var node = TryParse(text);
            if (node == null) return text;
            if (node.Kind == "array")
                return "json array · " + node.Children.Count + " items";
            var parts = node.Children.Take(6).Select(c =>
                c.Children.Count > 0
                    ? c.Key + " (" + c.Summary + ")"
                    : c.Key + "=" + Truncate(c.Value, 24));
            var more = node.Children.Count > 6
                ? " · +" + (node.Children.Count - 6) + " more" : "";
            return "json · " + string.Join(" · ", parts) + more;
        }

        private static string Truncate(string s, int max) =>
            s.Length <= max ? s : s.Substring(0, max - 1) + "…";
    }
}
