using System.Linq;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // deck fonts (oz dec 16 23:03 cst): shuretechmono
    // body, bigblueterm emphasis, selector chains
    public class FontTests
    {
        [Fact]
        public void DefaultsAreBundledPair()
        {
            Assert.StartsWith(DeckFonts.BodyFamily,
                DeckFonts.DefaultBody);
            Assert.StartsWith(DeckFonts.EmphasisFamily,
                DeckFonts.DefaultEmphasis);
            Assert.Contains("ShureTechMono",
                DeckFonts.BodyFamily);
            Assert.Contains("BigBlueTerm",
                DeckFonts.EmphasisFamily);
        }

        [Fact]
        public void ResolveRewritesBundledToPackFolder()
        {
            var src = DeckFonts.ResolveSource(
                DeckFonts.DefaultBody, DeckFonts.DefaultBody);
            Assert.StartsWith(
                "./Fonts/#ShureTechMono Nerd Font Mono,",
                src);
            Assert.Contains("Consolas", src);
            var emph = DeckFonts.ResolveSource("",
                DeckFonts.DefaultEmphasis);
            Assert.StartsWith(
                "./Fonts/#BigBlueTerm437 Nerd Font Mono,",
                emph);
        }

        [Fact]
        public void ResolvePassesSystemFamiliesThrough()
        {
            var src = DeckFonts.ResolveSource(
                "Consolas, monospace",
                DeckFonts.DefaultBody);
            Assert.Equal("Consolas, monospace", src);
        }

        [Fact]
        public void WithPrimaryKeepsTailAndMonoGuarantee()
        {
            var chain = DeckFonts.WithPrimary(
                DeckFonts.DefaultBody, "Consolas",
                DeckFonts.DefaultBody);
            Assert.StartsWith("Consolas,", chain);
            Assert.Contains(DeckFonts.BodyFamily, chain);
            Assert.EndsWith("monospace", chain);
            // picking the current primary is stable
            Assert.Equal(DeckFonts.DefaultBody,
                DeckFonts.WithPrimary(
                    DeckFonts.DefaultBody,
                    DeckFonts.BodyFamily,
                    DeckFonts.DefaultBody));
        }

        [Fact]
        public void SelectorBundledFirstThenSystemSorted()
        {
            var list = DeckFonts.SelectorList(new[]
            {
                "Consolas", "cascadia mono", "Consolas",
                DeckFonts.BodyFamily, "",
            });
            Assert.Equal(DeckFonts.BodyFamily, list[0]);
            Assert.Equal(DeckFonts.EmphasisFamily, list[1]);
            // registered theme faces bundled after
            // the body/emphasis pair (catalogue in
            // la.themes since step 6, families
            // register via themes.catalogue), then
            // system monospace sorted at the tail
            foreach (var family in DeckFonts.Bundled)
                Assert.Contains(family, list);
            Assert.Equal(
                new[] { "cascadia mono", "Consolas" },
                list.Skip(list.Count - 2).ToArray());
        }

        [Fact]
        public void ParseChainDedupesAndTrims()
        {
            Assert.Equal(new[] { "Consolas", "monospace" },
                DeckFonts.ParseChain(
                    " Consolas,, consolas , monospace ")
                    .ToArray());
        }
    }
}
