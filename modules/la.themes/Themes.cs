using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace CasuDeck.LaThemes
{
    // theme catalogue (oz dec 20 2026: palette search
    // "theme" found nothing -- themes were spec-only).
    // definitions generated from the site catalogue
    // (themes/themes/<id>.json) by deploy/sync-themes.py
    // into modules/la.themes/themes.generated.json,
    // embedded in la.themes; never hand-copy a theme into deck code.
    // one animation slot (theme-enter/ambient/hover/
    // press/open/focus/select) from the definition:
    // name/duration/easing/intensity. the deck renders
    // theme-enter + ambient generically (ThemeMaterial);
    // other slots are carried for parity, not invented.
    public sealed class ThemeAnim
    {
        public string Name { get; set; } = "";
        public double DurationMs { get; set; }
        public string Easing { get; set; } = "";
        public double Intensity { get; set; } = 1;
        public int Iteration { get; set; } = 1;
    }

    // pet feature row from themes pet.js FEATURES,
    // generated into the catalogue: per-theme glyph ramp
    // + colour mode (rainbow/hue/duo/shades/bands/
    // pastel/ink). manual glyph_palette wins over the
    // ramp; colour always follows the theme (web parity).
    public sealed class PetThemeFeature
    {
        public string Glyphs { get; set; } = "";
        public string Color { get; set; } = "rainbow";
        public double? Hue { get; set; }
        public double? Hue2 { get; set; }
        public double Dim { get; set; } = 1;
        public string Bg { get; set; } = "";
        public List<string> Shades { get; set; } =
            new List<string>();
    }

    // bundled theme font face from fonts/manifest.json:
    // slug -> family; files are the subset woff2 names,
    // converted to ttf in wpf/Fonts by
    // deploy/sync-theme-fonts.py (wpf cannot load woff2).
    public sealed class ThemeFont
    {
        public string Slug { get; set; } = "";
        public string Family { get; set; } = "";
        public List<string> Files { get; set; } =
            new List<string>();
    }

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
        // texture/overlay material (not-yets slice):
        // kind/intensity/scale from structure; living
        // carries resting kind + named effects (the
        // resting material renders, living effects are
        // the honest partial label).
        public string TextureKind { get; set; } = "";
        public double TextureIntensity { get; set; }
        public double TextureScalePx { get; set; }
        public string TextureResting { get; set; } = "";
        public string TextureEffects { get; set; } = "";
        public string OverlayKind { get; set; } = "";
        public double OverlayIntensity { get; set; }
        public string Marker { get; set; } = "";
        // structure tokens (oz dec 21 2026:
        // themes are reskins, palettes sub-themes):
        // radius/borderWidth carried by every
        // generated definition; shadow/density/
        // chrome-transparency are NOT in the
        // definitions -- named gaps, never
        // invented values. selection/focus ride
        // highlight/onHighlight colors, typography
        // rides FontPreferred + font_lock/manual
        // escape hatch.
        public double RadiusCardPx { get; set; } = 6;
        public double RadiusControlPx { get; set; } = 4;
        public double RadiusSheetPx { get; set; } = 6;
        public double BorderWidthPx { get; set; } = 1;
        public Dictionary<string, ThemeAnim> Animation
        { get; set; } = new Dictionary<string, ThemeAnim>();
        public PetThemeFeature? Pet { get; set; }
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
        private static IReadOnlyList<ThemeFont>? _fonts;
        public static IReadOnlyList<ThemeDef> All =>
            _all ??= Load();
        public static IReadOnlyList<ThemeFont> Fonts =>
            _fonts ??= LoadFonts();

        // preferred slug -> bundled family; "system"
        // has no file (site stack Arial/Helvetica),
        // unknown slug = null (caller keeps its chain).
        public static string? FontFamilyForSlug(
            string? slug)
        {
            var s = (slug ?? "").Trim().ToLowerInvariant();
            if (s == "system")
                return "Segoe UI, Arial, sans-serif";
            return Fonts.FirstOrDefault(f => f.Slug == s)
                ?.Family;
        }

        private static IReadOnlyList<ThemeFont> LoadFonts()
        {
            var asm = typeof(ThemeCatalogue).Assembly;
            using var stream = asm.GetManifestResourceStream(
                "CasuDeck.LaThemes.themes.generated.json")
                ?? throw new InvalidOperationException(
                    "embedded themes.generated.json missing");
            using var reader = new StreamReader(stream);
            return ParseFonts(reader.ReadToEnd());
        }

        public static IReadOnlyList<ThemeFont> ParseFonts(
            string json)
        {
            using var doc = JsonDocument.Parse(json);
            var list = new List<ThemeFont>();
            if (!doc.RootElement.TryGetProperty("fonts",
                    out var fonts))
                return list;
            foreach (var el in fonts.EnumerateArray())
            {
                var f = new ThemeFont
                {
                    Slug = el.GetProperty("slug")
                        .GetString() ?? "",
                    Family = el.GetProperty("family")
                        .GetString() ?? "",
                };
                if (el.TryGetProperty("files", out var files))
                    foreach (var file in files
                                 .EnumerateArray())
                        f.Files.Add(file.GetString() ?? "");
                list.Add(f);
            }
            return list;
        }

        public static ThemeDef? Find(string? id) =>
            All.FirstOrDefault(t => t.Id ==
                (id ?? "").Trim().ToLowerInvariant());

        public static ThemeDef Default =>
            Find("hub") ?? All[0];

        private static IReadOnlyList<ThemeDef> Load()
        {
            var asm = typeof(ThemeCatalogue).Assembly;
            using var stream = asm.GetManifestResourceStream(
                "CasuDeck.LaThemes.themes.generated.json")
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
                    double Num(JsonElement e, string k) =>
                        e.TryGetProperty(k, out var v) &&
                        v.ValueKind == JsonValueKind.Number
                            ? v.GetDouble() : 0;
                    string Str(JsonElement e, string k) =>
                        e.TryGetProperty(k, out var v) &&
                        v.ValueKind == JsonValueKind.String
                            ? v.GetString()! : "";
                    if (st.TryGetProperty("texture",
                            out var tex) &&
                        tex.ValueKind ==
                            JsonValueKind.Object)
                    {
                        t.TextureKind = Str(tex, "kind");
                        t.TextureIntensity =
                            Num(tex, "intensity");
                        t.TextureScalePx = ParsePx(
                            Str(tex, "scale"));
                        t.TextureResting =
                            Str(tex, "resting");
                        t.TextureEffects =
                            Str(tex, "effects");
                    }
                    if (st.TryGetProperty("overlay",
                            out var ovl) &&
                        ovl.ValueKind ==
                            JsonValueKind.Object)
                    {
                        t.OverlayKind = Str(ovl, "kind");
                        t.OverlayIntensity =
                            Num(ovl, "intensity");
                    }
                    if (st.TryGetProperty("radius",
                            out var rad) &&
                        rad.ValueKind ==
                            JsonValueKind.Object)
                    {
                        t.RadiusCardPx = ParsePx(
                            Str(rad, "card"));
                        t.RadiusControlPx = ParsePx(
                            Str(rad, "control"));
                        t.RadiusSheetPx = ParsePx(
                            Str(rad, "sheet"));
                    }
                    t.BorderWidthPx = ParsePx(
                        Str(st, "borderWidth"));
                    if (st.TryGetProperty("marker",
                            out var mk))
                        t.Marker = mk.GetString() ?? "";
                }
                if (el.TryGetProperty("animation",
                        out var anim))
                    foreach (var slot in anim
                                 .EnumerateObject())
                    {
                        var a = slot.Value;
                        string AS(string k) =>
                            a.TryGetProperty(k, out var v) &&
                            v.ValueKind ==
                                JsonValueKind.String
                                ? v.GetString()! : "";
                        t.Animation[slot.Name] =
                            new ThemeAnim
                            {
                                Name = AS("name"),
                                DurationMs = ParseDurationMs(
                                    AS("duration")),
                                Easing = AS("easing"),
                                Intensity =
                                    a.TryGetProperty(
                                        "intensity",
                                        out var inten) &&
                                    inten.ValueKind ==
                                        JsonValueKind.Number
                                        ? inten.GetDouble()
                                        : 1,
                                Iteration =
                                    a.TryGetProperty(
                                        "iteration",
                                        out var iter) &&
                                    iter.ValueKind ==
                                        JsonValueKind.Number
                                        ? iter.GetInt32()
                                        : 1,
                            };
                    }
                if (el.TryGetProperty("pet", out var pet))
                {
                    string PS(string k) =>
                        pet.TryGetProperty(k, out var v) &&
                        v.ValueKind == JsonValueKind.String
                            ? v.GetString()! : "";
                    double? PN(string k) =>
                        pet.TryGetProperty(k, out var v) &&
                        v.ValueKind == JsonValueKind.Number
                            ? v.GetDouble() : null;
                    var feature = new PetThemeFeature
                    {
                        Glyphs = PS("glyphs"),
                        Color = PS("color") == ""
                            ? "rainbow" : PS("color"),
                        Hue = PN("hue"),
                        Hue2 = PN("hue2"),
                        Dim = PN("dim") ?? 1,
                        Bg = PS("bg"),
                    };
                    if (pet.TryGetProperty("shades",
                            out var shades))
                        foreach (var shade in shades
                                     .EnumerateArray())
                            feature.Shades.Add(
                                shade.GetString() ?? "");
                    t.Pet = feature;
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

        // "6px" -> 6; ""/junk -> 0 (caller defaults)
        public static double ParsePx(string? raw)
        {
            var text = (raw ?? "").Trim()
                .Replace("px", "");
            return double.TryParse(text,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo
                    .InvariantCulture, out var v)
                ? v : 0;
        }

        // "700ms" -> 700, "7s" -> 7000, junk -> 0
        public static double ParseDurationMs(string? raw)
        {
            var text = (raw ?? "").Trim().ToLowerInvariant();
            var factor = 1.0;
            if (text.EndsWith("ms"))
                text = text.Substring(0, text.Length - 2);
            else if (text.EndsWith("s"))
            {
                factor = 1000;
                text = text.Substring(0, text.Length - 1);
            }
            return double.TryParse(text,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo
                    .InvariantCulture, out var v)
                ? v * factor : 0;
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

// publish realign: selective ci carried shell from snapshot 346 after the failed first run; shell+module must publish atomically (pet references core PetTheme).

// publish realign: la.themes channel build 28 landed ahead of the
// v13 shell snapshot (ci 397-402 failed, 403 module-only); core
// touch rebuilds shell+modules atomically so snapshot carries
// contracts v13 + bundled la.themes together.
// publish realign retry: ci 405 snapshot died on concurrent la.pet
// CS0149 (fixed ci 406 module-channel); core touch again so the
// v13 shell+la.themes snapshot actually publishes.
