using System;
using System.Collections.Generic;
using System.Text;

namespace Laplaya.Core
{
    // ini document that preserves comments/order/unknown keys on
    // write, mirroring the go daemon's WriteINI semantics (replace
    // first occurrence in the section, drop duplicates, append
    // section/key when missing). the real laplaya-remote.ini is
    // shared with the daemon, so clobbering it is not an option.
    public sealed class IniDocument
    {
        private readonly List<string> _lines = new List<string>();

        private IniDocument() { }

        public static IniDocument Parse(string? text)
        {
            var doc = new IniDocument();
            if (string.IsNullOrEmpty(text)) return doc;
            foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                doc._lines.Add(raw);
            // drop trailing blank lines; ToString re-adds one newline
            while (doc._lines.Count > 0 && doc._lines[doc._lines.Count - 1].Trim() == "")
                doc._lines.RemoveAt(doc._lines.Count - 1);
            return doc;
        }

        private static bool TrySection(string line, out string section)
        {
            section = "";
            var t = line.Trim();
            if (t.Length >= 2 && t[0] == '[' && t[t.Length - 1] == ']')
            {
                section = t.Substring(1, t.Length - 2).Trim();
                return true;
            }
            return false;
        }

        private static bool TryKeyValue(string line, out string key, out string value)
        {
            key = ""; value = "";
            var t = line.Trim();
            if (t == "" || t[0] == ';' || t[0] == '#') return false;
            int eq = t.IndexOf('=');
            if (eq < 0) return false;
            key = t.Substring(0, eq).Trim();
            value = t.Substring(eq + 1).Trim();
            return key != "";
        }

        private static bool Eq(string a, string b) =>
            string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        public string Get(string section, string key, string fallback = "")
        {
            string current = "";
            foreach (var line in _lines)
            {
                if (TrySection(line, out var s)) { current = s; continue; }
                if (Eq(current, section) && TryKeyValue(line, out var k, out var v) && Eq(k, key))
                    return v;
            }
            return fallback;
        }

        public bool Has(string section, string key) => Get(section, key, "\0missing") != "\0missing";

        // all key=value pairs in a section (later duplicates win,
        // keys lower-cased: keybind slugs etc. are case-insensitive)
        public Dictionary<string, string> SectionValues(string section)
        {
            var outMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string current = "";
            foreach (var line in _lines)
            {
                if (TrySection(line, out var s)) { current = s; continue; }
                if (Eq(current, section) && TryKeyValue(line, out var k, out var v))
                    outMap[k.ToLowerInvariant()] = v;
            }
            return outMap;
        }

        public void Set(string section, string key, string value)
        {
            var outLines = new List<string>();
            string current = "";
            bool done = false;
            foreach (var line in _lines)
            {
                if (TrySection(line, out var s))
                {
                    if (Eq(current, section) && !done)
                    {
                        outLines.Add(key + "=" + value);
                        done = true;
                    }
                    current = s;
                    outLines.Add(line);
                    continue;
                }
                if (Eq(current, section) && TryKeyValue(line, out var k, out _) && Eq(k, key))
                {
                    if (!done)
                    {
                        outLines.Add(key + "=" + value);
                        done = true;
                    }
                    continue; // drop duplicates
                }
                outLines.Add(line);
            }
            if (!done)
            {
                if (!Eq(current, section)) outLines.Add("[" + section + "]");
                outLines.Add(key + "=" + value);
            }
            _lines.Clear();
            _lines.AddRange(outLines);
        }

        public void Remove(string section, string key)
        {
            var outLines = new List<string>();
            string current = "";
            foreach (var line in _lines)
            {
                if (TrySection(line, out var s)) { current = s; outLines.Add(line); continue; }
                if (Eq(current, section) && TryKeyValue(line, out var k, out _) && Eq(k, key))
                    continue;
                outLines.Add(line);
            }
            _lines.Clear();
            _lines.AddRange(outLines);
        }

        public override string ToString()
        {
            if (_lines.Count == 0) return "";
            var sb = new StringBuilder();
            foreach (var line in _lines) sb.Append(line).Append('\n');
            return sb.ToString();
        }
    }

    public static class IniValues
    {
        // tolerant numeric parse: "205 ; ghostlier" -> 205, "0.8" -> 0.8.
        // the go parser does not strip inline comments, so values in
        // the wild are clean; this only forgives hand-edited ones.
        public static bool TryInt(string? raw, out int value)
        {
            value = 0;
            var tok = FirstToken(raw);
            return tok != null && int.TryParse(tok,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        public static bool TryDouble(string? raw, out double value)
        {
            value = 0;
            var tok = FirstToken(raw);
            return tok != null && double.TryParse(tok,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        public static bool Bool(string? raw, bool fallback)
        {
            var tok = FirstToken(raw);
            if (tok == null) return fallback;
            switch (tok.ToLowerInvariant())
            {
                case "1": case "true": case "yes": case "on": return true;
                case "0": case "false": case "no": case "off": return false;
                default: return fallback;
            }
        }

        private static string? FirstToken(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var t = raw.Trim();
            int cut = t.Length;
            for (int i = 0; i < t.Length; i++)
            {
                if (char.IsWhiteSpace(t[i]) || t[i] == ';' || t[i] == '#') { cut = i; break; }
            }
            return t.Substring(0, cut);
        }
    }
}
