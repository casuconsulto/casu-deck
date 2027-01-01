using System;
using CasuDeck.Contracts;

namespace CasuDeck.LaPet
{
    // pet palette following theme (not-yets slice dec
    // 20 2026): glyph_palette=theme resolves to the
    // active deck theme's feature row (generated from
    // themes pet.js FEATURES, served by la.themes
    // through themes.catalogue since step 6) -- ramp
    // + colour mode.
    // manual palette/custom wins over the theme ramp;
    // colour still follows the theme. that precedence
    // is web parity (pet.js paletteRamp + colorFor)
    // and is labeled in the options row. theme change
    // reaches the module as an ini config change, so
    // re-palette is live without a generation swap.
    public static class PetTheme
    {
        // themes.catalogue consumer session, set
        // by PetModule.Initialize (step 6: the
        // catalogue lives in la.themes, reached
        // through la.broker pet-feature only --
        // partial want, never a reference).
        // absence = full/rainbow fallback below.
        private static IBrokerSession? _broker;

        public static void SetBroker(
            IBrokerSession? broker) =>
            _broker = broker;

        public static void ClearBroker(
            IBrokerSession? broker)
        {
            if (ReferenceEquals(_broker, broker))
                _broker = null;
        }

        public static ThemePetFeatureDto FeatureFor(
            string? themeId)
        {
            var feature = ThemesCapabilities
                .PetFeature(_broker, themeId ?? "");
            if (feature == null)
                return new ThemePetFeatureDto
                {
                    Glyphs = PetPalettes.Full,
                    Color = "rainbow",
                };
            if (feature.Glyphs == "")
                feature.Glyphs = PetPalettes.Full;
            return feature;
        }

        public static string Ramp(PetSettings settings,
            string? themeId)
        {
            var feature = FeatureFor(themeId);
            var themeRamp = feature.Glyphs == ""
                ? PetPalettes.Full : feature.Glyphs;
            return PetPalettes.Ramp(settings, themeRamp);
        }

        // web colorFor, pure: returns hsl (hue degrees,
        // sat/light 0..1) or a fixed shade/ink hex.
        // battery saturation/brightness and audio hue
        // shift arrive as multipliers from the renderer.
        public sealed class PetColor
        {
            public double Hue;
            public double Sat;
            public double Light;
            public string? Hex;
            public double Alpha = 1;
        }

        public static PetColor ColorFor(
            ThemePetFeatureDto feature, double gx, double gy,
            double cols, double density, double time,
            double saturation, double brightness,
            double hueShift)
        {
            var dim = feature.Dim * brightness;
            switch (feature.Color)
            {
                case "rainbow":
                case "pastel":
                {
                    var pastel = feature.Color == "pastel";
                    var hue = gx / Math.Max(1, cols) * 300 +
                        gy / Math.Max(1, cols) * 140 +
                        time * 0.7 + hueShift;
                    return new PetColor
                    {
                        Hue = hue,
                        Sat = (pastel ? 0.70 : 1.0) *
                            saturation,
                        Light = (pastel ? 0.72
                            : 0.52 + density * 0.22) * dim,
                    };
                }
                case "bands":
                    return new PetColor
                    {
                        Hue = Math.Floor(gy / 6) * 47 +
                            time * 0.4 + hueShift,
                        Sat = 0.90 * saturation,
                        Light = (0.55 + density * 0.20) *
                            brightness,
                    };
                case "shades":
                {
                    if (feature.Shades.Count == 0)
                        break;
                    var idx = Math.Min(
                        feature.Shades.Count - 1,
                        Math.Max(1, 1 + (int)Math.Floor(
                            Math.Max(0, density - 0.3) /
                            0.7 * (feature.Shades.Count - 1))));
                    return new PetColor
                    {
                        Hex = feature.Shades[idx],
                    };
                }
                case "ink":
                    return new PetColor
                    {
                        Hex = "#2b241c",
                        Alpha = Math.Round(
                            (0.55 + density * 0.45) * 10)
                            / 10,
                    };
                case "duo":
                {
                    var lightGround = feature.Bg is
                        "#f2f2ee" or "#fdf3d8" or "#c0c0c0";
                    return new PetColor
                    {
                        Hue = (density > 0.62
                            ? feature.Hue ?? 0
                            : feature.Hue2 ?? 0) + hueShift,
                        Sat = 0.85 * saturation,
                        Light = (lightGround
                            ? 0.32 + density * 0.18
                            : 0.52 + density * 0.22) * dim,
                    };
                }
            }
            // hue (and fallback)
            return new PetColor
            {
                Hue = (feature.Hue ?? 120) + hueShift,
                Sat = 0.95 * saturation,
                Light = (0.48 + density * 0.30) * dim,
            };
        }
    }
}
