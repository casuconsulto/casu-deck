using System;
using System.Windows;
using System.Windows.Media;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // live theme apply: mutate the shared brush
    // instances' colors so StaticResource and
    // DynamicResource references alike re-skin every
    // open window (bar/palette/options/irc/toasts)
    // without restart. accent ini override wins over
    // the theme positive token when set.
    public static class ThemeService
    {
        public static string CurrentId { get; private set; }
            = "hub";
        public static string CurrentPalette { get; private set; }
            = "";

        public static ThemeDef Apply(string? themeId,
            string? paletteId, string? accentOverride)
        {
            var theme = ThemeCatalogue.Find(themeId)
                ?? ThemeCatalogue.Default;
            var colors = theme.EffectiveColors(paletteId);
            var map = ThemeCatalogue.BrushMap(colors);
            var res = Application.Current.Resources;
            foreach (var kv in map)
                SetBrush(res, kv.Key, kv.Value);
            if (ThemeTokens.TryNormalizeAccent(
                    accentOverride, out var accent))
                SetBrush(res, "Accent", accent);
            // halftone tile follows tint/accent
            if (res["HalftoneBrush"] is DrawingBrush hb &&
                hb.Drawing is GeometryDrawing gd)
                gd.Brush = new SolidColorBrush(
                    Parse(colors.TryGetValue("tint",
                        out var tint) ? tint : "#2e4a38"));
            CurrentId = theme.Id;
            CurrentPalette = theme.Palettes.Exists(p =>
                p.Id == paletteId) ? paletteId! : "";
            return theme;
        }

        public static void SetBrush(ResourceDictionary res,
            string key, string hex)
        {
            var color = Parse(hex);
            if (res[key] is SolidColorBrush brush &&
                !brush.IsFrozen)
                brush.Color = color;
            else
                res[key] = new SolidColorBrush(color);
        }

        public static Color Parse(string hex) =>
            (Color)ColorConverter.ConvertFromString(hex);
    }
}
