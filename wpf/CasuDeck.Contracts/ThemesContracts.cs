using System;
using System.Collections.Generic;

namespace CasuDeck.Contracts
{
    // la.themes broker capability (contract v25,
    // oz jan 1 2027 core-extraction step 6): the
    // theme catalogue/material domain moved out
    // of Laplaya.Core into modules/la.themes, so
    // the consumers that used to read core theme
    // types -- shell options combo + accent
    // live-reload + bundled font families, and
    // la.pet's per-theme palette feature -- now
    // declare wants and call through la.broker.
    // neither side references the other; these
    // DTOs and method descriptors are the whole
    // shared surface, built by both sides so
    // signatures cannot drift.
    //
    // absence is a value, named: with no themes
    // generation providing themes.catalogue, the
    // options combo has no ids to offer (pick
    // already named-fails module-down), current
    // theme reads as the raw [ui] theme value,
    // pet falls back to the full/rainbow
    // feature, and the shell accent seam applies
    // the transcribed pre-move decision so an
    // external accent edit never depends on the
    // picker generation being loaded -- the
    // logia/screenshots shell-seam precedent.

    // per-theme pet feature row (glyph ramp +
    // colour mode), provider-composed from the
    // catalogue; unknown theme = hub default's
    // feature, catalogue parity.
    public sealed class ThemePetFeatureDto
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

    // accent live-reload decision ask: last
    // applied value + raw [ui] accent now.
    public sealed class ThemeAccentRequest
    {
        public string LastApplied { get; set; } = "";
        public string IniValue { get; set; } = "";
    }

    public sealed class ThemeAccentResult
    {
        // normalized accent to apply; "" = no-op
        // (unchanged, invalid, or removed)
        public string Apply { get; set; } = "";
    }

    public static class ThemesCapabilities
    {
        public const string Catalogue =
            "themes.catalogue";
        public const int Version = 1;

        public const string IdsMethod = "ids";
        public const string ResolveMethod = "resolve";
        public const string PetFeatureMethod =
            "pet-feature";
        public const string FontFamiliesMethod =
            "font-families";
        public const string AccentMethod =
            "accent-decision";

        public static BrokerMethodDescriptor
            IdsDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = IdsMethod,
                Kind = BrokerMethodKind.Sync,
                InputType = null,
                OutputType = typeof(List<string>),
            };

        // raw [ui] theme value -> catalogue id
        // (unknown/empty = hub default)
        public static BrokerMethodDescriptor
            ResolveDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = ResolveMethod,
                Kind = BrokerMethodKind.Sync,
                InputType = typeof(string),
                OutputType = typeof(string),
            };

        public static BrokerMethodDescriptor
            PetFeatureDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = PetFeatureMethod,
                Kind = BrokerMethodKind.Sync,
                InputType = typeof(string),
                OutputType =
                    typeof(ThemePetFeatureDto),
            };

        // bundled theme font families, catalogue
        // order (shell registers them into
        // DeckFonts so ./Fonts/#Family resolution
        // keeps working module-up)
        public static BrokerMethodDescriptor
            FontFamiliesDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = FontFamiliesMethod,
                Kind = BrokerMethodKind.Sync,
                InputType = null,
                OutputType = typeof(List<string>),
            };

        public static BrokerMethodDescriptor
            AccentDescriptor() =>
            new BrokerMethodDescriptor
            {
                Name = AccentMethod,
                Kind = BrokerMethodKind.Sync,
                InputType = typeof(ThemeAccentRequest),
                OutputType = typeof(ThemeAccentResult),
            };

        public static BrokerMethodDescriptor[]
            AllDescriptors() => new[]
            {
                IdsDescriptor(),
                ResolveDescriptor(),
                PetFeatureDescriptor(),
                FontFamiliesDescriptor(),
                AccentDescriptor(),
            };

        // consumer declaration: want, degrade.
        // partial method sets are declarable --
        // pet wants pet-feature only, shell wants
        // the rest; neither pretends whole.
        public static BrokerConsumeDescriptor Want(
            IReadOnlyList<BrokerMethodDescriptor>
                expected,
            Action<BrokerDelivery>? onDelivery)
        {
            var receivers =
                new List<BrokerReceiverMethod>
                {
                    new BrokerReceiverMethod
                    {
                        Name = "on-delivery",
                        Kinds =
                            BrokerDeliveryKinds.All,
                        Handler = onDelivery ??
                            (_ => { }),
                    },
                };
            return new BrokerConsumeDescriptor
            {
                Capability = Catalogue,
                MinVersion = Version,
                MaxVersion = Version,
                Kind = BrokerNeedKind.Want,
                Absence =
                    BrokerAbsenceBehavior.Degrade,
                ExpectedMethods = expected,
                Receivers = receivers,
            };
        }

        public static BrokerConsumeDescriptor
            WantShell(
                Action<BrokerDelivery>? onDelivery) =>
            Want(new[]
                {
                    IdsDescriptor(),
                    ResolveDescriptor(),
                    FontFamiliesDescriptor(),
                    AccentDescriptor(),
                }, onDelivery);

        public static BrokerConsumeDescriptor
            WantPetFeature(
                Action<BrokerDelivery>? onDelivery) =>
            Want(new[] { PetFeatureDescriptor() },
                onDelivery);

        // consumer call helpers: null = absent or
        // provider failure, caller applies its
        // named fallback.
        public static List<string>? Ids(
            IBrokerSession? broker) =>
            Call<List<string>>(broker, IdsMethod,
                null);

        public static string? Resolve(
            IBrokerSession? broker, string raw) =>
            Call<string>(broker, ResolveMethod, raw);

        public static ThemePetFeatureDto? PetFeature(
            IBrokerSession? broker, string themeId) =>
            Call<ThemePetFeatureDto>(broker,
                PetFeatureMethod, themeId);

        public static List<string>? FontFamilies(
            IBrokerSession? broker) =>
            Call<List<string>>(broker,
                FontFamiliesMethod, null);

        public static ThemeAccentResult? Accent(
            IBrokerSession? broker,
            ThemeAccentRequest request) =>
            Call<ThemeAccentResult>(broker,
                AccentMethod, request);

        private static T? Call<T>(
            IBrokerSession? broker, string method,
            object? input) where T : class
        {
            if (broker == null) return null;
            var call = broker.Invoke(Catalogue,
                method, input);
            return call.Delivered &&
                call.Value is T value
                ? value
                : null;
        }
    }
}
