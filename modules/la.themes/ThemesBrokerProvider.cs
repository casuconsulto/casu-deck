using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.Contracts;

namespace CasuDeck.LaThemes
{
    // la.themes as broker provider (oz jan 1
    // 2027 core-extraction step 6): the catalogue
    // lives in this module now, so shell options/
    // accent/font consumers and la.pet's palette
    // feature reach it as the themes.catalogue
    // capability (contracts ThemesContracts.cs),
    // never as a reference. registration in
    // ThemesModule.Initialize; methods are pure
    // catalogue reads, callable from Initialize
    // onward (cutover matches before Activate).
    public static class ThemesBrokerProvider
    {
        public static IDisposable Register(
            IBrokerSession broker) =>
            broker.Provide(
                new BrokerProvideDescriptor
                {
                    Capability =
                        ThemesCapabilities.Catalogue,
                    Version =
                        ThemesCapabilities.Version,
                    Methods = new[]
                    {
                        Method(
                            ThemesCapabilities
                                .IdsDescriptor(),
                            _ => Ids()),
                        Method(
                            ThemesCapabilities
                                .ResolveDescriptor(),
                            raw => Resolve(
                                raw as string)),
                        Method(
                            ThemesCapabilities
                                .PetFeatureDescriptor(),
                            raw => PetFeature(
                                raw as string)),
                        Method(
                            ThemesCapabilities
                                .FontFamiliesDescriptor(),
                            _ => FontFamilies()),
                        Method(
                            ThemesCapabilities
                                .AccentDescriptor(),
                            raw => Accent(
                                (ThemeAccentRequest)
                                    raw!)),
                    },
                });

        private static BrokerProviderMethod Method(
            BrokerMethodDescriptor descriptor,
            Func<object?, object?> sync) =>
            new BrokerProviderMethod
            {
                Descriptor = descriptor,
                Sync = sync,
            };

        public static List<string> Ids() =>
            ThemeCatalogue.All.Select(t => t.Id)
                .ToList();

        public static string Resolve(string? raw) =>
            (ThemeCatalogue.Find(raw) ??
             ThemeCatalogue.Default).Id;

        // unknown theme = hub default's feature;
        // a theme with no pet row falls through
        // to the default's, then full/rainbow --
        // the pre-move PetTheme.FeatureFor rule.
        public static ThemePetFeatureDto PetFeature(
            string? themeId)
        {
            var feature =
                ThemeCatalogue.Find(themeId)?.Pet ??
                ThemeCatalogue.Default.Pet;
            if (feature == null)
                return new ThemePetFeatureDto
                {
                    Glyphs = "",
                    Color = "rainbow",
                };
            return new ThemePetFeatureDto
            {
                Glyphs = feature.Glyphs,
                Color = feature.Color,
                Hue = feature.Hue,
                Hue2 = feature.Hue2,
                Dim = feature.Dim,
                Bg = feature.Bg,
                Shades = new List<string>(
                    feature.Shades),
            };
        }

        public static List<string> FontFamilies() =>
            ThemeCatalogue.Fonts
                .Select(f => f.Family).ToList();

        public static ThemeAccentResult Accent(
            ThemeAccentRequest request) =>
            new ThemeAccentResult
            {
                Apply = ThemeTokens.AccentToApply(
                    request.LastApplied,
                    request.IniValue) ?? "",
            };
    }
}
