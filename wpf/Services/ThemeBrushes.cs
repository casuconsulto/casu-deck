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
    // module's. (frozen-halftone fix dec 21 2026)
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
            // halftone tile follows tint/accent.
            // the Theme.xaml DrawingBrush is a
            // baml-loaded freezable in a merged
            // resource dictionary: wpf freezes it
            // (SetBrush above already expects frozen
            // solid brushes), so mutating its
            // GeometryDrawing in place throws
            // "cannot set a property ... read-only
            // state" -- dec 21 2026 device: every
            // la.themes activate apply failed on
            // this line after the brushes had
            // already mutated, texture/fonts/current
            // never landed (pre-extraction boot
            // apply caught it log-only, the v13
            // activate guard finally toasted it).
            // clone before retint when frozen, and
            // slot the clone back so the next apply
            // retints the live instance.
            if (res["HalftoneBrush"] is DrawingBrush hb &&
                hb.Drawing is GeometryDrawing gd)
            {
                if (hb.IsFrozen)
                {
                    hb = (DrawingBrush)hb.Clone();
                    gd = (GeometryDrawing)hb.Drawing;
                }
                // the drawing can be frozen while
                // the brush is not (ci dec 21 2026
                // reproduced the device throw with
                // only the brush cloned: Clone shares
                // an unfrozen parent's frozen child),
                // so clone the drawing itself too
                if (gd.IsFrozen)
                {
                    gd = (GeometryDrawing)gd.Clone();
                    hb.Drawing = gd;
                }
                res["HalftoneBrush"] = hb;
                gd.Brush = new SolidColorBrush(
                    Parse(halftoneTintHex));
            }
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
