using System;
using System.Collections.Generic;
using System.Globalization;

namespace Laplaya.Core.Hub
{
    // window geometry persistence (hot-swap slice 1, dec 16
    // 2026): singleton deck windows remember size + position
    // in ini [windows] size.<key>=WxH / pos.<key>=X,Y beside
    // the existing topmost.<key> pins, so geometry lives
    // outside the process being swapped and a window first
    // opened after a restart (or closed before it) lands
    // where oz left it. the ui snapshot still wins for
    // windows that were open at capture: it is the newer,
    // exact-session record; ini geometry is the durable
    // default underneath it.
    //
    // scope is deliberately the singleton surfaces. excluded,
    // by name: bar (anchor/appbar placement owns it),
    // palette + prompt (transient, centered; prompt geometry
    // rides the ui snapshot), dialogue + view + ansi
    // (multi-instance: one key would stack every card/panel
    // on the same spot), irc (slide-out placement is
    // SlideIn's; pop-out geometry rides the snapshot),
    // visualizer (one key across modes, fullscreen resizes
    // would persist as the windowed size), screenshots (no
    // WindowPin attach site yet). pure parse/format/clamp
    // here; Hub/WindowPin.cs is the wpf shell.
    public static class WindowGeometry
    {
        private static readonly HashSet<string> PersistedKeys =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "search", "library", "pond", "eq", "cheatsheet",
                "options", "logs", "approvals", "audit",
            };

        public static bool ShouldPersist(string? key) =>
            key != null && PersistedKeys.Contains(key);

        public sealed class Geom
        {
            public double? Left;
            public double? Top;
            public double? Width;
            public double? Height;
            public bool HasSize => Width.HasValue &&
                Height.HasValue;
            public bool HasPos => Left.HasValue &&
                Top.HasValue;
            public bool IsEmpty => !HasSize && !HasPos;
        }

        // "920x620" (also "920X620", spaces forgiven).
        // non-positive / non-finite / junk = no size, the
        // window's xaml default stands; never a crash.
        public static bool TryParseSize(string? raw,
            out double width, out double height)
        {
            width = 0; height = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var parts = raw.Trim().Split(
                new[] { 'x', 'X', ',' },
                StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return false;
            if (!TryNum(parts[0], out width) ||
                !TryNum(parts[1], out height))
                return false;
            if (width <= 0 || height <= 0) return false;
            return true;
        }

        // "120,80"; negative is real (second monitor left
        // of primary), clamping decides reachability.
        public static bool TryParsePos(string? raw,
            out double left, out double top)
        {
            left = 0; top = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var parts = raw.Trim().Split(
                new[] { ',' },
                StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return false;
            return TryNum(parts[0], out left) &&
                TryNum(parts[1], out top);
        }

        public static Geom Parse(string? sizeRaw,
            string? posRaw)
        {
            var g = new Geom();
            if (TryParseSize(sizeRaw, out var w, out var h))
            {
                g.Width = w; g.Height = h;
            }
            if (TryParsePos(posRaw, out var l, out var t))
            {
                g.Left = l; g.Top = t;
            }
            return g;
        }

        // whole dips in the ini: sub-pixel drag residue is
        // noise, and a hand-edited value stays readable.
        public static string FormatSize(double width,
            double height) =>
            Round(width) + "x" + Round(height);

        public static string FormatPos(double left,
            double top) =>
            Round(left) + "," + Round(top);

        private static string Round(double v) =>
            Math.Round(v).ToString(
                CultureInfo.InvariantCulture);

        private static bool TryNum(string raw, out double v)
        {
            v = 0;
            // first token only, same forgiveness as ini
            // values elsewhere ("920 ; wide" reads 920)
            var tok = raw.Trim().Split(
                new[] { ' ', '\t', ';', '#' },
                StringSplitOptions.RemoveEmptyEntries);
            if (tok.Length == 0) return false;
            return double.TryParse(tok[0],
                NumberStyles.Float,
                CultureInfo.InvariantCulture, out v) &&
                double.IsFinite(v);
        }

        // clamp into the work area: size first (window
        // min/max, then work area), then position so the
        // whole window stays reachable -- a geometry saved
        // on another monitor layout must not strand the
        // window off-screen. absent size/pos stay absent
        // (caller keeps xaml size / centered placement);
        // pos without size clamps against the caller's
        // current size so the pair still lands reachable.
        public static Geom Clamp(Geom g,
            double workLeft, double workTop,
            double workWidth, double workHeight,
            double minWidth, double minHeight,
            double maxWidth, double maxHeight,
            double currentWidth, double currentHeight)
        {
            var r = new Geom
            {
                Left = g.Left, Top = g.Top,
                Width = g.Width, Height = g.Height,
            };
            if (workWidth <= 0 || workHeight <= 0)
                return r;
            double width = currentWidth;
            double height = currentHeight;
            if (r.HasSize)
            {
                width = ClampAxis(r.Width!.Value,
                    minWidth, maxWidth, workWidth);
                height = ClampAxis(r.Height!.Value,
                    minHeight, maxHeight, workHeight);
                r.Width = width;
                r.Height = height;
            }
            if (r.HasPos)
            {
                double w = width > 0 ? width : workWidth;
                double h = height > 0 ? height : workHeight;
                r.Left = Math.Min(
                    Math.Max(r.Left!.Value, workLeft),
                    Math.Max(workLeft,
                        workLeft + workWidth - w));
                r.Top = Math.Min(
                    Math.Max(r.Top!.Value, workTop),
                    Math.Max(workTop,
                        workTop + workHeight - h));
            }
            return r;
        }

        private static double ClampAxis(double value,
            double min, double max, double work)
        {
            double hi = work;
            if (max > 0 && double.IsFinite(max))
                hi = Math.Min(hi, max);
            double lo = min > 0 && double.IsFinite(min)
                ? min : 0;
            // min wins over work: a window narrower than
            // its own minimum is broken layout, and wpf
            // would enforce the min anyway
            if (lo > hi) hi = lo;
            return Math.Min(Math.Max(value, lo), hi);
        }
    }

    // theme/token ini values (hot-swap slice 1): [ui]
    // accent is the one theme token the ini owns today
    // (Themes/Theme.xaml brushes are compiled; Accent is
    // the DynamicResource replaced at runtime). live
    // reload = an external ini edit re-applies the accent
    // without a restart, last-good on an invalid value.
    // pure validation/decision here; IniStore watches the
    // file, App applies.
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
