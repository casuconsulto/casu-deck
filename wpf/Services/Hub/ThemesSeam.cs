using System;
using System.Collections.Generic;
using CasuDeck.Contracts;

namespace LaplayaWpf.Services
{
    // shell seam for the la.themes catalogue
    // (oz jan 1 2027 core-extraction step 6):
    // broker call first, transcribed absence
    // fallback second -- the logia seam shape.
    // the catalogue domain lives in la.themes;
    // what stays here is only what the shell
    // must decide with the generation down:
    // options combo ids (none to offer; pick
    // already named-fails module-down), current
    // theme (raw [ui] value), and the accent
    // live-reload decision (external ini edit
    // re-applies accent without depending on
    // the picker generation). fallback rules
    // are transcribed verbatim from the pre-move
    // core ThemeTokens decision; parity is
    // pinned in Laplaya.Wpf.Tests.
    public static class ThemesSeam
    {
        public static string[] Ids(
            IBrokerSession? broker) =>
            ThemesCapabilities.Ids(broker)
                ?.ToArray() ?? Array.Empty<string>();

        public static string Resolve(
            IBrokerSession? broker, string? raw)
        {
            var resolved = ThemesCapabilities
                .Resolve(broker, raw ?? "");
            if (!string.IsNullOrEmpty(resolved))
                return resolved!;
            var value = (raw ?? "").Trim()
                .ToLowerInvariant();
            return value == "" ? "hub" : value;
        }

        // normalized accent to apply, or null for
        // no-op (unchanged, invalid, or removed --
        // removal keeps last good until restart).
        public static string? AccentToApply(
            IBrokerSession? broker,
            string? lastApplied, string? iniValue)
        {
            var result = ThemesCapabilities.Accent(
                broker, new ThemeAccentRequest
                {
                    LastApplied = lastApplied ?? "",
                    IniValue = iniValue ?? "",
                });
            if (result != null)
                return result.Apply == ""
                    ? null : result.Apply;
            if (!TryNormalizeAccent(iniValue,
                    out var next))
                return null;
            if (TryNormalizeAccent(lastApplied,
                    out var last) && last == next)
                return null;
            return next;
        }

        // transcribed from core ThemeTokens
        // (pre-move): "#7cfc9a" / "7cfc9a" /
        // "#a7cfc9a" (argb) -> normalized
        // "#rrggbb" / "#aarrggbb" lowercase;
        // anything else invalid, keep last good.
        internal static bool TryNormalizeAccent(
            string? raw, out string normalized)
        {
            normalized = "";
            var v = (raw ?? "").Trim();
            if (v.StartsWith("#",
                    StringComparison.Ordinal))
                v = v.Substring(1);
            if (v.Length != 6 && v.Length != 8)
                return false;
            foreach (var c in v)
            {
                bool hex = (c >= '0' && c <= '9') ||
                    (c >= 'a' && c <= 'f') ||
                    (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }
            normalized = "#" + v.ToLowerInvariant();
            return true;
        }

        // raw [ui] theme keys for shell surfaces
        // that read them module-down (options
        // accent/font_lock, ini watcher): the
        // section is la.themes' partial claim,
        // shell reads its keys raw exactly as
        // pre-move config resolution did.
        public static string RawUi(
            IReadOnlyDictionary<string, string> ui,
            string key, string fallback) =>
            ui.TryGetValue(key, out var value) &&
            value != ""
                ? value
                : fallback;
    }
}
