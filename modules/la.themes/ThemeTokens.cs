using System;

namespace CasuDeck.LaThemes
{
    // theme/token ini values (hot-swap slice 1): [ui]
    // accent is the one theme token the ini owns today
    // (Themes/Theme.xaml brushes are compiled; Accent is
    // the DynamicResource replaced at runtime). live
    // reload = an external ini edit re-applies the accent
    // without a restart, last-good on an invalid value.
    // pure validation/decision here (core-extraction
    // step 6: moved from core WindowGeometry.cs);
    // IniStore watches the file, App applies via
    // the shell seam / themes.catalogue broker call.
    public static class ThemeTokens
    {
        // "#7cfc9a" / "7cfc9a" / "#a7cfc9a" (argb) ->
        // normalized "#rrggbb" / "#aarrggbb" lowercase;
        // anything else = invalid, caller keeps last good.
        public static bool TryNormalizeAccent(string? raw,
            out string normalized)
        {
            normalized = "";
            var v = (raw ?? "").Trim();
            if (v.StartsWith("#", StringComparison.Ordinal))
                v = v.Substring(1);
            if (v.Length != 6 && v.Length != 8) return false;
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

        // the live-reload decision: apply only a valid,
        // actually-changed accent. returns the normalized
        // value to apply, or null for no-op (unchanged,
        // invalid, or removed -- removal keeps last good
        // until restart rather than flashing the default).
        public static string? AccentToApply(
            string? lastApplied, string? iniValue)
        {
            if (!TryNormalizeAccent(iniValue, out var next))
                return null;
            if (TryNormalizeAccent(lastApplied, out var last) &&
                last == next)
                return null;
            return next;
        }
    }
}
