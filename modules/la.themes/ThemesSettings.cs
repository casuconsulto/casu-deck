using System;
using System.Collections.Generic;
using CasuDeck.Contracts;
using Laplaya.Core;

namespace CasuDeck.LaThemes
{
    // la.themes config declaration (oz jan 1
    // 2027 core-extraction step 6, contract
    // v25): the theme keys live in shared [ui]
    // beside shell rows (anchor, appbar, font,
    // ...), so la.themes claims its six keys by
    // name inside the section -- the partial
    // claim v25 exists for. rows transcribed
    // exactly from the static registry they
    // replace (label/group/kind/default/help/
    // choices/apply), so options + config-set
    // render identically and the persisted
    // declared-settings table keeps them
    // resolving while the generation is down.
    // the module resolves the values itself
    // from [ui] ini; core keeps no theme rows.
    public static class ThemesSettings
    {
        public static readonly string[] ClaimedKeys =
        {
            "theme", "palette", "palettes",
            "font_lock", "motion", "accent",
        };

        public static IReadOnlyList<
            ModuleConfigSectionDescriptor> Sections
        { get; } = new[]
        {
            new ModuleConfigSectionDescriptor
            {
                Section = "ui",
                Keys = ClaimedKeys,
            },
        };

        public static IReadOnlyList<
            ModuleSettingsRowDescriptor> Rows
        { get; } = new[]
        {
            Row("theme", "theme", "text", "hub",
                "named theme from the site catalogue " +
                "(hub, paper, vhs, terminal, ...); " +
                "palette command hub.theme picks live"),
            Row("palette", "theme palette", "text",
                "",
                "sub-theme palette id where the theme " +
                "has palettes (terminal/bbs/phosphor)"),
            Row("font_lock", "font lock", "bool",
                "false",
                "on: [ui] font wins in every theme; " +
                "off: body font follows the theme's " +
                "preferred bundled face"),
            new ModuleSettingsRowDescriptor
            {
                Section = "ui",
                Key = "motion",
                Label = "theme motion",
                Group = "appearance",
                Kind = "enum",
                Default = "auto",
                Help = "theme-enter/ambient material; " +
                    "auto follows the system animation " +
                    "setting (reduced-motion), off = " +
                    "stillness",
                Choices = new[] { "auto", "on", "off" },
                Apply = "live",
            },
            Row("palettes", "theme palettes", "text",
                "",
                "per-theme palette memory " +
                "(theme=palette,...), managed by " +
                "hub.theme; site cookie shape"),
            Row("accent", "accent color override",
                "text", "",
                "hex override; empty = theme positive " +
                "token"),
        };

        private static ModuleSettingsRowDescriptor Row(
            string key, string label, string kind,
            string def, string help) =>
            new ModuleSettingsRowDescriptor
            {
                Section = "ui",
                Key = key,
                Label = label,
                Group = "appearance",
                Kind = kind,
                Default = def,
                Help = help,
                Apply = "live",
            };

        // module-side resolution of the claimed
        // keys from raw [ui] values, preserving
        // the pre-move core resolver rules exactly:
        // theme default hub, font_lock bool parse,
        // motion normalized auto|on|off. shell
        // facts (ui font chains, restore switch)
        // still ride ThemesConfigSnapshot.
        public sealed class Resolved
        {
            public string Theme { get; init; } = "hub";
            public string Palette { get; init; } = "";
            public string Palettes { get; init; } = "";
            public string Accent { get; init; } = "";
            public string Motion { get; init; } =
                "auto";
            public bool FontLock { get; init; }
        }

        public static Resolved Resolve(
            Func<string, string?> uiValue)
        {
            string Get(string key, string fallback)
            {
                var v = uiValue(key);
                return string.IsNullOrEmpty(v)
                    ? fallback : v!;
            }
            return new Resolved
            {
                Theme = Get("theme", "hub"),
                Palette = Get("palette", ""),
                Palettes = Get("palettes", ""),
                Accent = Get("accent", ""),
                Motion = ThemeMaterial.NormalizeMotion(
                    uiValue("motion")),
                FontLock = IniValues.Bool(
                    uiValue("font_lock"), false),
            };
        }

    }
}
