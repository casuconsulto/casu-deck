using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Hub;

namespace CasuDeck.LaThemes
{
    // theme material (not-yets slice dec 20 2026):
    // texture/overlay kinds + animation slots rendered
    // from the generated definitions, never hand-copied.
    // pure spec logic here; la.themes turns a tile
    // spec into a DrawingBrush and runs the storyboards.
    // a theme is partial only where material genuinely
    // is not rendered (living effects); declared-none
    // texture is complete, not partial.
    public enum TextureShape
    {
        None,
        Dots,       // halftone
        Scanlines,  // horizontal lines
        Grid,       // both axes (+ grid-floor overlay)
        Ruled,      // notebook lines, wide spacing
        Paper,      // fine cross grain
        Tracking,   // vhs band + scanlines
    }

    public sealed class TextureTile
    {
        public TextureShape Shape { get; set; }
        public double TilePx { get; set; } = 6;
        // pattern ink alpha 0..0.6, from definition
        // intensity (site uses it as overlay opacity)
        public double Alpha { get; set; }
        public string Kind { get; set; } = "";
    }

    public static class ThemeMaterial
    {
        public static TextureShape ShapeFor(string? kind) =>
            (kind ?? "").Trim().ToLowerInvariant() switch
            {
                "halftone" => TextureShape.Dots,
                "scanlines" => TextureShape.Scanlines,
                "grid" => TextureShape.Grid,
                "grid-floor" => TextureShape.Grid,
                "ruled" => TextureShape.Ruled,
                "paper" => TextureShape.Paper,
                "tracking" => TextureShape.Tracking,
                _ => TextureShape.None,
            };

        // effective tile: texture wins; living renders
        // its declared resting kind; texture none/empty
        // falls back to a declared overlay kind (frame
        // has no tile shape and stays unrendered --
        // c64 declares grid texture under its frame, so
        // no theme loses its material to that).
        public static TextureTile Tile(ThemeDef theme)
        {
            var kind = theme.TextureKind;
            var intensity = theme.TextureIntensity;
            if (kind == "living")
                kind = theme.TextureResting == ""
                    ? "halftone" : theme.TextureResting;
            if (ShapeFor(kind) == TextureShape.None &&
                ShapeFor(theme.OverlayKind) !=
                    TextureShape.None)
            {
                kind = theme.OverlayKind;
                intensity = Math.Max(intensity,
                    theme.OverlayIntensity);
            }
            var scale = theme.TextureScalePx > 0
                ? theme.TextureScalePx : 6;
            return new TextureTile
            {
                Shape = ShapeFor(kind),
                Kind = kind,
                TilePx = Math.Max(2, Math.Min(64, scale)),
                Alpha = Math.Max(0,
                    Math.Min(0.6, intensity)),
            };
        }

        // honest picker label: "" where material is
        // real. living effects (pockets/ripples/...)
        // are the one unrendered tier; resting texture
        // + theme-enter render, so the label names
        // exactly what is pending, never "texture".
        public static string PartialLabel(ThemeDef theme)
        {
            if (theme.TextureKind == "living" &&
                theme.TextureEffects != "")
                return "partial: living effects pending";
            return "";
        }

        // [ui] motion=auto|on|off; auto follows the
        // system animation setting (reduced-motion).
        // motion material never runs when this is false.
        public static bool MotionAllowed(string? iniMotion,
            bool systemAnimation) =>
            (iniMotion ?? "auto").Trim().ToLowerInvariant()
                switch
            {
                "off" or "0" or "false" or "no" => false,
                "on" or "1" or "true" or "yes" => true,
                _ => systemAnimation,
            };

        public static string NormalizeMotion(string? raw) =>
            (raw ?? "").Trim().ToLowerInvariant() switch
            {
                "off" or "0" or "false" or "no" => "off",
                "on" or "1" or "true" or "yes" => "on",
                _ => "auto",
            };

        // steps(n, end) easing -> discrete settle steps;
        // 0 = smooth. glyph-settle/tracking-settle are
        // stepped by definition, not by deck invention.
        public static int EasingSteps(string? easing)
        {
            var text = (easing ?? "").Trim()
                .ToLowerInvariant();
            if (!text.StartsWith("steps(")) return 0;
            var inner = text.Substring(6)
                .Split(',')[0].Trim();
            return int.TryParse(inner, out var n) && n > 0
                ? n : 0;
        }

        public static ThemeAnim? Slot(ThemeDef theme,
            string slot) =>
            theme.Animation.TryGetValue(slot, out var anim)
                ? anim : null;

        // body font chain for a theme: font_lock wins
        // (the configured [ui] font chain is the locked
        // font, cookie fontLock parity); unlocked, the
        // theme's preferred slug becomes primary over
        // the configured tail so fallbacks survive.
        // unknown/unbundled slug keeps the chain as-is.
        public static string BodyFontChain(ThemeDef theme,
            bool fontLock, string? configuredChain)
        {
            var chain = string.IsNullOrWhiteSpace(
                    configuredChain)
                ? DeckFonts.DefaultBody : configuredChain!;
            if (fontLock) return chain;
            var family = ThemeCatalogue
                .FontFamilyForSlug(theme.FontPreferred);
            if (family == null) return chain;
            return DeckFonts.WithPrimary(chain, family,
                DeckFonts.DefaultBody);
        }
    }

    // site preference shape (themes CONTRACT.md cookie
    // v1): {v, theme, random, palettes{theme:palette},
    // font, fontLock}. verified dec 20 2026: no
    // preference endpoint exists in casu-mcp (routes are
    // relay/local/deck-cards/card-bus/approvals) -- the
    // cookie is the only counterpart and the deck cannot
    // read a browser cookie, so transport sync is a
    // named not-yet, not an invented service. the deck
    // side speaks the documented shape: palettes are
    // remembered per theme, merge is last-writer by
    // updatedAt (deck extension field; site readers
    // ignore unknown fields per contract v1 rules --
    // unknown v is never overwritten).
    public sealed class ThemePreference
    {
        public int V { get; set; } = 1;
        public string? Theme { get; set; }
        public bool Random { get; set; }
        public Dictionary<string, string> Palettes
        { get; set; } = new Dictionary<string, string>();
        // stored only when locked (contract rule)
        public string? Font { get; set; }
        public bool FontLock { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }

        public string PaletteFor(string themeId) =>
            Palettes.TryGetValue(themeId, out var p)
                ? p : "";

        // explicit pick: record theme + its palette,
        // stamp the writer time. palette "" clears the
        // theme's remembered palette.
        public void RecordPick(string themeId,
            string paletteId, DateTimeOffset now)
        {
            Theme = themeId;
            Random = false;
            if (paletteId == "") Palettes.Remove(themeId);
            else Palettes[themeId] = paletteId;
            UpdatedAt = now;
        }

        // last-writer-wins merge with the winning side
        // labeled; tie keeps local (no churn). a newer
        // contract version is never merged over.
        public static (ThemePreference Winner, string Source)
            Merge(ThemePreference local,
                ThemePreference? remote)
        {
            if (remote == null || remote.V != 1)
                return (local, "local");
            return remote.UpdatedAt > local.UpdatedAt
                ? (remote, "remote")
                : (local, "local");
        }

        // ini [ui] palettes=terminal=solarized-dark,
        // bbs=amber -- per-theme palette memory.
        public static string EncodePalettes(
            IReadOnlyDictionary<string, string> palettes) =>
            string.Join(",", palettes
                .Where(kv => kv.Key != "" && kv.Value != "")
                .OrderBy(kv => kv.Key)
                .Select(kv => kv.Key + "=" + kv.Value));

        public static Dictionary<string, string>
            DecodePalettes(string? raw)
        {
            var map = new Dictionary<string, string>();
            foreach (var part in (raw ?? "").Split(','))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0) continue;
                var key = part.Substring(0, eq).Trim()
                    .ToLowerInvariant();
                var value = part.Substring(eq + 1).Trim();
                if (key != "" && value != "")
                    map[key] = value;
            }
            return map;
        }
    }
}
