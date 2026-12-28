using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.pet cat behaviours (oz dec 19 14:46 cst:
    // pet mostly cat, glitch cat; dog toy features
    // stay). registry entries editor-weighted with
    // battery affinity + cooldowns, transforms
    // compose under the act stack, sleep curl is
    // exclusive like nap, idle pool ungated. shell
    // movement (run up to cursor/toy, poke sparkle
    // visual only) is in PetWindow.
    public class PetCatTests
    {
        private static readonly string[] CatIds =
        {
            "cat-rub-cursor", "cat-poke-cursor",
            "cat-curious", "cat-knead", "cat-loaf",
            "cat-stretch", "cat-tail-flick",
            "cat-zoomies", "cat-stare",
            "bat-toy", "cat-sleep-curl",
        };

        [Fact]
        public void CatRegistryEntries()
        {
            // registry values, not compiled fallback
            _ = PetBehaviorOverrides.AllBehaviors;
            foreach (var id in CatIds)
            {
                var entry = PetBehaviors.ById(id);
                Assert.NotNull(entry);
                Assert.True(entry!.Invented);
                Assert.StartsWith("cat-", entry.Kind);
                Assert.Contains("idle", entry.Triggers);
                // visibility budget (oz dec 28):
                // rarity by weight, cooldowns are
                // anti-repeat only, never huge
                Assert.InRange(entry.Weight, 0.5, 2.5);
                Assert.True(entry.CooldownMs <= 60000,
                    id + " cooldown too long");
                Assert.InRange(entry.DurMs, 1000, 8000);
                Assert.NotEmpty(entry.Affinity);
            }
            // cursor trio oz named first
            Assert.Equal("cat-rub",
                PetBehaviors.ById("cat-rub-cursor")!
                    .Kind);
            Assert.Equal("cat-poke",
                PetBehaviors.ById("cat-poke-cursor")!
                    .Kind);
            Assert.Equal("cat-curious",
                PetBehaviors.ById("cat-curious")!.Kind);
        }

        [Fact]
        public void CatActsSampleIdleUngatedEditorZero()
        {
            // idle pool at clicks=0 includes cat acts
            // (autonomous ungating, oz ruling)
            var seen = new HashSet<string>();
            for (var i = 0; i < 2000; i++)
            {
                var act = PetBehaviors.Sample(
                    new PetSampleContext
                    {
                        Trigger = "idle", Clicks = 0,
                        Page = "hub",
                        IgnoreMinClicks = true,
                        NowMs = 10_000_000,
                    }, () => i / 2000.0);
                if (act != null &&
                    CatIds.Contains(act.Id))
                    seen.Add(act.Id);
            }
            Assert.True(seen.Count >= 8,
                "only saw " + string.Join(",", seen));
            // editor 0 disables a cat act exactly
            var weights = PetSettingsResolver
                .ParseActionWeights(
                    "cat-rub-cursor=0,cat-loaf=250");
            Assert.Equal(0, weights["cat-rub-cursor"]);
            for (var i = 0; i < 1000; i++)
            {
                var act = PetBehaviors.Sample(
                    new PetSampleContext
                    {
                        Trigger = "idle", Clicks = 0,
                        Page = "hub",
                        IgnoreMinClicks = true,
                        NowMs = 10_000_000,
                        Weights = weights,
                    }, () => i / 1000.0);
                Assert.NotEqual("cat-rub-cursor",
                    act?.Id);
            }
        }

        [Fact]
        public void CatTransformsComposeAndCurlExclusive()
        {
            var stack = new PetActStack { Cap = 5 };
            var now = 1_000_000L;
            foreach (var id in CatIds)
            {
                var act = PetBehaviors.ById(id)!;
                var inst = stack.Add(act, now);
                Assert.NotNull(inst);
                // mid-act transform is finite and the
                // body never scales to nothing
                var t = PetActCompose.Compose(
                    stack.Acts, now + act.DurMs / 2,
                    150, 0, 0);
                Assert.InRange(t.Scale, 0.5, 1.5);
                Assert.True(double.IsFinite(t.OffsetX));
                Assert.True(double.IsFinite(t.OffsetY));
                Assert.True(double.IsFinite(
                    t.RotateDeg));
                stack.Remove(id);
            }
            // sleep curl owns the body like nap, and
            // forces a carry drop via the same rule
            var curl = PetBehaviors.ById(
                "cat-sleep-curl")!;
            Assert.True(PetActStack.IsExclusive(curl));
            Assert.True(
                PetToyCarry.ShouldDropFor(curl));
            var hop = PetBehaviors.ById("hop-burst")!;
            Assert.NotNull(stack.Add(hop, now));
            Assert.NotNull(stack.Add(curl, now));
            Assert.Equal(1, stack.Count);
            Assert.Null(stack.Add(hop, now));
            // other cat acts stack/compose freely
            stack.Clear();
            Assert.NotNull(stack.Add(
                PetBehaviors.ById("cat-loaf")!, now));
            Assert.NotNull(stack.Add(hop, now));
            Assert.Equal(2, stack.Count);
        }
    }
}
