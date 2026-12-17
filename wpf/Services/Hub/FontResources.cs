using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // shell side of deck fonts (oz dec 16 23:03 cst):
    // chain -> FontFamily with bundled families resolved
    // from the Fonts/ pack folder, live resource swap so
    // DynamicResource setters repaint without restart,
    // and the system monospace enumeration the options
    // selector lists beside the bundled pair.
    public static class FontResources
    {
        public static FontFamily Family(string? chain,
            string defaultChain)
        {
            var source = DeckFonts.ResolveSource(chain,
                defaultChain);
            try
            {
                return new FontFamily(
                    new Uri("pack://application:,,,/"),
                    source);
            }
            catch
            {
                return new FontFamily(source);
            }
        }

        public static void Apply(string bodyChain,
            string emphasisChain)
        {
            var res = Application.Current.Resources;
            res["FontMono"] = Family(bodyChain,
                DeckFonts.DefaultBody);
            res["FontEmphasis"] = Family(emphasisChain,
                DeckFonts.DefaultEmphasis);
        }

        private static List<string>? _systemMono;

        // monospace = equal advance for narrow/wide probe
        // glyphs in the family's first typeface. cached;
        // enumeration is options-open work, not startup.
        public static IReadOnlyList<string> SystemMonospace()
        {
            if (_systemMono != null) return _systemMono;
            var list = new List<string>();
            foreach (var family in Fonts.SystemFontFamilies)
            {
                try
                {
                    if (IsMonospace(family))
                        list.Add(family.Source);
                }
                catch { /* unreadable family: skip */ }
            }
            _systemMono = list;
            return list;
        }

        private static bool IsMonospace(FontFamily family)
        {
            foreach (var typeface in family.GetTypefaces())
            {
                if (!typeface.TryGetGlyphTypeface(out var gt))
                    continue;
                double? advance = null;
                foreach (var ch in "iWm.")
                {
                    if (!gt.CharacterToGlyphMap.TryGetValue(
                            ch, out var glyph))
                        return false;
                    var w = gt.AdvanceWidths[glyph];
                    if (advance == null) advance = w;
                    else if (Math.Abs(w - advance.Value) > 0.001)
                        return false;
                }
                return true;
            }
            return false;
        }
    }
}
