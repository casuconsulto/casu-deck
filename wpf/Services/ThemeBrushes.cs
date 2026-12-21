using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace LaplayaWpf.Services
{
    // shell lending for la.themes (contract v13,
    // oz dec 20 2026 23:55 cst): the Application
    // resource dictionary is shell-owned -- every
    // window already references these brush
    // instances, and Theme.xaml compiled defaults
    // are the ground a module-down deck renders
    // on. the la.themes generation computes token
    // -> brush-key values through core and asks
    // here to mutate the shared instances, so
    // StaticResource and DynamicResource alike
    // re-skin live. no catalogue, picker, or
    // material logic lives here; that is the
    // module's.
    public static class ThemeBrushes
    {
        public static void Apply(
            IReadOnlyDictionary<string, string>
                brushes,
            string? accentHex,
            string halftoneTintHex)
        {
            var res = Application.Current.Resources;
            foreach (var kv in brushes)
                SetBrush(res, kv.Key, kv.Value);
            if (accentHex != null)
                SetBrush(res, "Accent", accentHex);
            // halftone tile follows tint/accent
            if (res["HalftoneBrush"] is DrawingBrush hb &&
                hb.Drawing is GeometryDrawing gd)
                gd.Brush = new SolidColorBrush(
                    Parse(halftoneTintHex));
        }

        public static void SetTextureBrush(
            object brush)
        {
            // module-built framework DrawingBrush;
            // overlays reference it by key, so the
            // slot swap re-tiles every open window
            // and survives the generation that
            // built it.
            Application.Current.Resources[
                "ThemeTextureBrush"] = brush;
        }

        public static void SetBrush(
            ResourceDictionary res, string key,
            string hex)
        {
            var color = Parse(hex);
            if (res[key] is SolidColorBrush brush &&
                !brush.IsFrozen)
                brush.Color = color;
            else
                res[key] = new SolidColorBrush(color);
        }

        public static Color Parse(string hex) =>
            (Color)ColorConverter
                .ConvertFromString(hex);
    }
}
