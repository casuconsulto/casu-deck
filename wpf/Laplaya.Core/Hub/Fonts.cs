using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Hub
{
    // deck fonts (oz dec 16 23:03 cst): shuretechmono
    // (nerd font patch of share tech mono -- oz spelling,
    // the family inside the file) is the body font for
    // la.irc and the whole deck; bigblueterm carries
    // bold/emphasis (headings, nicks, group headers).
    // both bundled as wpf resources, licenses in Fonts/.
    // config is a fallback chain per role ([ui] font /
    // font_emphasis); the selector swaps the primary and
    // keeps the tail. pure string logic here so it tests
    // without wpf; the shell turns a chain into a
    // FontFamily via ResolveSource.
    public static class DeckFonts
    {
        public const string BodyFamily =
            "ShureTechMono Nerd Font Mono";
        public const string EmphasisFamily =
            "BigBlueTerm437 Nerd Font Mono";

        public const string DefaultBody =
            BodyFamily + ", Cascadia Mono, Consolas, " +
            "monospace";
        public const string DefaultEmphasis =
            EmphasisFamily + ", " + BodyFamily +
            ", Consolas, monospace";

        // bundled families resolve from the Fonts/ pack
        // folder whether or not they are installed.
        // body/emphasis full faces plus every catalogue
        // theme face (subset ttf). the catalogue moved
        // to la.themes (core-extraction step 6), so
        // theme families register here when the
        // themes.catalogue capability delivers
        // (shell want, font-families method) -- core
        // holds the registry mechanism, never a
        // hand-copied family list. module-down, theme
        // faces resolve as system names until the
        // generation delivers; body/emphasis always
        // resolve bundled.
        private static readonly object Gate =
            new object();
        private static IReadOnlyList<string> _bundled =
            new List<string>
                { BodyFamily, EmphasisFamily };

        public static IReadOnlyList<string> Bundled
        {
            get { lock (Gate) return _bundled; }
        }

        public static void RegisterThemeFamilies(
            IEnumerable<string> families)
        {
            lock (Gate)
            {
                var list = new List<string>
                    { BodyFamily, EmphasisFamily };
                foreach (var family in families)
                    if (!string.IsNullOrWhiteSpace(
                            family) &&
                        !list.Any(b => string.Equals(b,
                            family.Trim(),
                            StringComparison
                                .OrdinalIgnoreCase)))
                        list.Add(family.Trim());
                _bundled = list;
            }
        }

        public static bool IsBundled(string family) =>
            Bundled.Any(b => string.Equals(b, family.Trim(),
                StringComparison.OrdinalIgnoreCase));

        public static List<string> ParseChain(string? chain)
        {
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (var part in (chain ?? "").Split(','))
            {
                var name = part.Trim().Trim('"', '\'');
                if (name != "" && seen.Add(name))
                    list.Add(name);
            }
            return list;
        }

        public static string Primary(string? chain,
            string fallback)
        {
            var list = ParseChain(chain);
            return list.Count > 0 ? list[0] : fallback;
        }

        // chain -> wpf FontFamily source: bundled entries
        // become ./Fonts/#Family (pack-relative, resolved
        // by the shell), system entries pass through.
        // empty chain = the role default, never blank.
        public static string ResolveSource(string? chain,
            string defaultChain)
        {
            var list = ParseChain(chain);
            if (list.Count == 0) list = ParseChain(defaultChain);
            return string.Join(", ", list.Select(name =>
                IsBundled(name)
                    ? "./Fonts/#" + Canonical(name)
                    : name));
        }

        private static string Canonical(string family) =>
            Bundled.First(b => string.Equals(b, family,
                StringComparison.OrdinalIgnoreCase));

        // selector pick: new primary, old tail kept as
        // fallbacks (minus the pick itself), monospace
        // tail guaranteed so glyphs never fall to a
        // proportional default
        public static string WithPrimary(string? chain,
            string family, string defaultChain)
        {
            var list = ParseChain(chain);
            if (list.Count == 0) list = ParseChain(defaultChain);
            var result = new List<string> { family.Trim() };
            foreach (var name in list)
                if (!string.Equals(name, family.Trim(),
                        StringComparison.OrdinalIgnoreCase))
                    result.Add(name);
            if (!result.Any(n => string.Equals(n,
                    "monospace",
                    StringComparison.OrdinalIgnoreCase)))
                result.Add("monospace");
            return string.Join(", ", result);
        }

        // selector list: bundled first (body, emphasis),
        // then system monospace families alphabetical,
        // deduped case-insensitively
        public static List<string> SelectorList(
            IEnumerable<string> systemMonospace)
        {
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (var name in Bundled)
                if (seen.Add(name)) list.Add(name);
            foreach (var name in systemMonospace
                         .Select(n => n.Trim())
                         .Where(n => n != "")
                         .OrderBy(n => n,
                             StringComparer.OrdinalIgnoreCase))
                if (seen.Add(name)) list.Add(name);
            return list;
        }
    }
}
