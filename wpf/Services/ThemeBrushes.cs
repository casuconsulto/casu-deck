using System;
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
    // module's. (frozen-halftone fix dec 21 2026, fresh tile brush)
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
                SetBrush(res, kv.Key, kv.Value,
                    opaque: kv.Key is "Bg" or
                        "Panel" or "Panel2");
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
            if (res["HalftoneBrush"] is DrawingBrush hb &&
                hb.Drawing is GeometryDrawing gd)
            {
                // never mutate the xaml freezables,
                // cloned or not (ci dec 21 2026:
                // brush-clone and drawing-clone both
                // still threw read-only on the
                // GeometryDrawing -- a cloned
                // freezable tree re-seals through
                // the resource dictionary). build a
                // fresh tile brush with the same
                // tile shape and slot it by key,
                // exactly like SetBrush replaces a
                // frozen solid brush.
                res["HalftoneBrush"] =
                    new DrawingBrush
                    {
                        TileMode = hb.TileMode,
                        Viewport = hb.Viewport,
                        ViewportUnits =
                            hb.ViewportUnits,
                        Viewbox = hb.Viewbox,
                        ViewboxUnits = hb.ViewboxUnits,
                        Stretch = hb.Stretch,
                        AlignmentX = hb.AlignmentX,
                        AlignmentY = hb.AlignmentY,
                        Drawing = new GeometryDrawing
                        {
                            Brush =
                                new SolidColorBrush(
                                    Parse(
                                        halftoneTintHex)),
                            Geometry = gd.Geometry,
                            Pen = gd.Pen,
                        },
                    };
            }
        }

        // structure token resources the shared
        // styles bind by DynamicResource
        // (Theme.xaml ThemeRadius*/ThemeBorder):
        // a theme apply re-shapes controls, not
        // just re-colors them. pill radius
        // (999px in definitions) clamps to a
        // sane control radius; border clamps
        // 1..4 so a definition can thicken
        // chrome without breaking layout.
        public static void ApplyStructure(
            double radiusCardPx,
            double radiusControlPx,
            double radiusSheetPx,
            double borderWidthPx)
        {
            var res = Application.Current.Resources;
            static double ClampRadius(double v) =>
                Math.Max(0, Math.Min(24, v));
            res["ThemeRadiusCard"] =
                new CornerRadius(
                    ClampRadius(radiusCardPx));
            res["ThemeRadiusControl"] =
                new CornerRadius(
                    ClampRadius(radiusControlPx));
            res["ThemeRadiusSheet"] =
                new CornerRadius(
                    ClampRadius(radiusSheetPx));
            res["ThemeBorderWidth"] =
                new Thickness(Math.Max(1,
                    Math.Min(4, borderWidthPx)));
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
            string hex, bool opaque = false)
        {
            var color = Parse(hex);
            // chrome grounding (oz dec 21 2026
            // appbar suddenly transparent): no
            // definition carries a chrome-
            // transparency token and every
            // background/surface token is opaque
            // hex, so transparency is accidental,
            // never a theme move -- ground
            // brushes are forced opaque here.
            if (opaque)
                color = Color.FromRgb(color.R,
                    color.G, color.B);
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
