using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace Laplaya.Core.Hub
{
    // theme catalogue (oz dec 20 2026: palette search
    // "theme" found nothing -- themes were spec-only).
    // definitions generated from the site catalogue
    // (themes/themes/<id>.json) by deploy/sync-themes.py
    // into wpf/Themes/themes.generated.json, embedded
    // here; never hand-copy a theme into deck code.
    public sealed class ThemePalette
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public Dictionary<string, string> Colors { get; set; } =
            new Dictionary<string, string>();
    }

    public sealed class ThemeDef
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string Origin { get; set; } = "";
        public string Scheme { get; set; } = "dark";
        public string FontPreferred { get; set; } = "";
        public string Texture { get; set; } = "";
        public string Marker { get; set; } = "";
        public Dictionary<string, string> Colors { get; set; } =
            new Dictionary<string, string>();
        public Dictionary<string, string>? ColorsDark { get; set; }
        public List<ThemePalette> Palettes { get; set; } =
            new List<ThemePalette>();

        // effective tokens: palette overrides theme;
        // classic auto uses colorsDark on a dark deck
        // (deck windows are dark-ground today; light
        // themes render their own light tokens).
        public Dictionary<string, string> EffectiveColors(
            string? paletteId)
        {
            var baseColors = Id == "classic" &&
                ColorsDark != null ? ColorsDark : Colors;
            var p = Palettes.FirstOrDefault(x =>
                x.Id == (paletteId ?? ""));
            if (p == null)
                return new Dictionary<string, string>(
                    baseColors);
            var merged = new Dictionary<string, string>(
                baseColors);
            foreach (var kv in p.Colors) merged[kv.Key] =
                kv.Value;
            return merged;
        }
    }

    public static class ThemeCatalogue
    {
        private static IReadOnlyList<ThemeDef>? _all;
        public static IReadOnlyList<ThemeDef> All =>
            _all ??= Load();

        public static ThemeDef? Find(string? id) =>
            All.FirstOrDefault(t => t.Id ==
                (id ?? "").Trim().ToLowerInvariant());

        public static ThemeDef Default =>
            Find("hub") ?? All[0];

        private static IReadOnlyList<ThemeDef> Load()
        {
            var asm = typeof(ThemeCatalogue).Assembly;
            using var stream = asm.GetManifestResourceStream(
                "Laplaya.Core.themes.generated.json")
                ?? throw new InvalidOperationException(
                    "embedded themes.generated.json missing");
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }

        public static IReadOnlyList<ThemeDef> Parse(
            string json)
        {
            using var doc = JsonDocument.Parse(json);
            var list = new List<ThemeDef>();
            foreach (var el in doc.RootElement
                         .GetProperty("themes")
                         .EnumerateArray())
            {
                string S(string k) => el.TryGetProperty(k,
                    out var v) && v.ValueKind ==
                    JsonValueKind.String ? v.GetString()! : "";
                Dictionary<string, string> ColorsOf(
                    JsonElement e) => e.EnumerateObject()
                    .Where(p => p.Value.ValueKind ==
                        JsonValueKind.String)
                    .ToDictionary(p => p.Name,
                        p => p.Value.GetString()!);
                var t = new ThemeDef
                {
                    Id = S("id"), Name = S("name"),
                    Description = S("description"),
                    Origin = S("origin"),
                    Scheme = S("scheme"),
                    Colors = ColorsOf(
                        el.GetProperty("colors")),
                };
                if (el.TryGetProperty("font", out var font) &&
                    font.TryGetProperty("preferred",
                        out var pref))
                    t.FontPreferred = pref.GetString() ?? "";
                if (el.TryGetProperty("colorsDark",
                        out var dark))
                    t.ColorsDark = ColorsOf(dark);
                if (el.TryGetProperty("structure",
                        out var st))
                {
                    if (st.TryGetProperty("texture",
                            out var tex))
                        t.Texture = tex.GetString() ?? "";
                    if (st.TryGetProperty("marker",
                            out var mk))
                        t.Marker = mk.GetString() ?? "";
                }
                if (el.TryGetProperty("palettes",
                        out var pals))
                    foreach (var p in pals.EnumerateArray())
                        t.Palettes.Add(new ThemePalette
                        {
                            Id = p.GetProperty("id")
                                .GetString() ?? "",
                            Name = p.TryGetProperty("name",
                                out var n)
                                ? n.GetString() ?? "" : "",
                            Colors = ColorsOf(p
                                .GetProperty("colors")),
                        });
                list.Add(t);
            }
            return list;
        }

        // token -> deck brush key. accent override (ini)
        // wins over positive for Accent, applied by
        // caller after this map.
        public static IReadOnlyDictionary<string, string>
            BrushMap(IReadOnlyDictionary<string, string> c)
        {
            string G(string k, string fb) =>
                c.TryGetValue(k, out var v) ? v : fb;
            var map = new Dictionary<string, string>
            {
                ["Bg"] = G("background", "#0a0a0c"),
                ["Panel"] = G("surface", "#121216"),
                ["Panel2"] = G("surfaceRaised", "#1a1a20"),
                ["Ink"] = G("text", "#e8e8e8"),
                ["Muted"] = G("muted", "#8a8a94"),
                ["Accent"] = G("positive", "#7cfc9a"),
                ["AccentInk"] = G("onPositive", "#06130a"),
                ["Pink"] = G("danger", "#ff2ec4"),
                ["Line"] = G("border", "#2a2a32"),
                ["Selection"] = G("highlight", "#155e75"),
                ["SelectionInk"] = G("onHighlight",
                    "#ffffff"),
                ["SelectionMuted"] = G("onHighlight",
                    "#cbd5e1"),
            };
            // selection must stay readable (dec 18 rule):
            // if highlight/onHighlight contrast < 4.5,
            // fall back to tint/text pair, then fixed.
            if (Contrast(map["Selection"],
                    map["SelectionInk"]) < 4.5)
            {
                map["Selection"] = G("tintActive",
                    map["Selection"]);
                map["SelectionInk"] = G("text", "#ffffff");
                map["SelectionMuted"] = G("muted",
                    "#cbd5e1");
            }
            if (Contrast(map["Selection"],
                    map["SelectionInk"]) < 4.5)
            {
                map["Selection"] = "#155e75";
                map["SelectionInk"] = "#ffffff";
                map["SelectionMuted"] = "#cbd5e1";
            }
            return map;
        }

        public static double Contrast(string a, string b)
        {
            double Lum(string hex)
            {
                hex = hex.TrimStart('#');
                if (hex.Length == 8) hex = hex.Substring(2);
                if (hex.Length != 6) return 0;
                double Chan(int i)
                {
                    var v = Convert.ToInt32(
                        hex.Substring(i, 2), 16) / 255.0;
                    return v <= 0.03928 ? v / 12.92
                        : Math.Pow((v + 0.055) / 1.055, 2.4);
                }
                return 0.2126 * Chan(0) + 0.7152 * Chan(2)
                    + 0.0722 * Chan(4);
            }
            var (hi, lo) = (Math.Max(Lum(a), Lum(b)),
                Math.Min(Lum(a), Lum(b)));
            return (hi + 0.05) / (lo + 0.05);
        }
    }
}

// publish realign: carried la.pet manifest stale vs computed stamp (concurrent channel publishes); core touch rebuilds shell+modules atomically.
