using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // desktop adapter over the shared pet registry
    // (oz dec 21 2026; themes PET-REGISTRY.md):
    // vendored pet-registry.json embedded in la.pet,
    // kind/cat + invented + dur-range + movement
    // translation, core entries overwritten from the
    // registry at module init. the sha pin is the
    // sync gate: re-vendoring from themes updates
    // the copy and this pin in the same commit, so
    // a registry diff with no adapter regen (the
    // drift this exists to kill) cannot land quiet.
    public class PetRegistryAdapterTests
    {
        [Fact]
        public void VendoredRegistryPinnedAndComplete()
        {
            Assert.Equal(
                "29702f468c19842e18bb0cbcbaa19be1f" +
                "760f24115fe158d2f8ffbfc585ae2c7",
                PetRegistryAdapter.SourceSha256);
            var all = PetRegistryAdapter.All;
            Assert.Equal(69, all.Count);
            Assert.Equal(69, all.Select(b => b.Id)
                .Distinct().Count());
            // formerly desktop-only acts; web parity
            // closed dec 31 2026 (oz parity ruling),
            // registry platforms now web+desktop
            foreach (var id in new[]
                {
                    "toy-carry", "viz-spectrum",
                    "viz-scope", "viz-spectrogram",
                    "viz-waveform",
                    "keyboard-transform", "cat-perch",
                    "examine-content", "cat-wrap",
                    "emoji-form",
                })
                Assert.NotNull(
                    PetRegistryAdapter.ById(id));
        }

        [Fact]
        public void CatKindMapping()
        {
            var expect = new Dictionary<string,
                string>
            {
                ["cat-rub-cursor"] = "cat-rub",
                ["cat-poke-cursor"] = "cat-poke",
                ["cat-curious"] = "cat-curious",
                ["cat-knead"] = "cat-knead",
                ["cat-loaf"] = "cat-loaf",
                ["cat-stretch"] = "cat-stretch",
                ["cat-tail-flick"] = "cat-flick",
                ["cat-zoomies"] = "cat-zoomies",
                ["cat-stare"] = "cat-stare",
                ["bat-toy"] = "cat-knock",
                ["cat-sleep-curl"] = "cat-curl",
                ["cat-bat-cursor"] = "cat-bat",
                ["cat-ear-twitch"] = "cat-ear",
                ["cat-perch"] = "cat-perch",
                ["cat-wrap"] = "cat-wrap",
            };
            foreach (var (id, kind) in expect)
                Assert.Equal(kind,
                    PetRegistryAdapter.ById(id)!.Kind);
        }

        [Fact]
        public void InventedTranslation()
        {
            // tacitus six + desktop-invented both
            // land Invented true; absent stays false
            foreach (var id in new[]
                {
                    "echo-ghost", "melt-reform",
                    "constellation", "comet", "yawn",
                    "hiccup", "cat-loaf", "toy-carry",
                    "viz-waveform",
                    "keyboard-transform", "cat-perch",
                    "examine-content",
                })
                Assert.True(PetRegistryAdapter
                    .ById(id)!.Invented, id);
            foreach (var id in new[]
                {
                    "flinch", "hop-burst", "spin",
                    "explode-idle",
                })
                Assert.False(PetRegistryAdapter
                    .ById(id)!.Invented, id);
        }

        [Fact]
        public void DurRangesFromData()
        {
            var expect = new Dictionary<string,
                (int, int)>
            {
                ["nap"] = (15000, 40000),
                ["cat-loaf"] = (12000, 45000),
                ["cat-sleep-curl"] = (20000, 60000),
                ["cat-perch"] = (18000, 60000),
                ["examine-content"] = (10000, 20000),
            };
            foreach (var (id, range) in expect)
            {
                var b = PetRegistryAdapter.ById(id)!;
                Assert.Equal(range,
                    (b.DurMinMs, b.DurMaxMs));
                // core DurRange reads the data range
                Assert.Equal(range,
                    PetBehaviors.DurRange(b));
            }
            // unranged acts keep 0/0 -> 0.7-1.4x dur
            var hop = PetRegistryAdapter
                .ById("hop-burst")!;
            Assert.Equal((0, 0),
                (hop.DurMinMs, hop.DurMaxMs));
        }

        [Fact]
        public void MovementToyScrollIgnored()
        {
            // web declarations desktop geometry owns:
            // ignored, not a behaviour change
            foreach (var id in new[]
                {
                    "toy-fling", "hub-toy-showoff",
                    "toy-catch", "scroll-follow",
                })
                Assert.Equal(PetMovement.Stay,
                    PetRegistryAdapter.ById(id)!
                        .Movement);
            // kept where desktop already moves so
            Assert.Equal(PetMovement.ApproachToy,
                PetRegistryAdapter.ById("toy-carry")!
                    .Movement);
            Assert.Equal(PetMovement.ApproachToy,
                PetRegistryAdapter
                    .ById("bat-toy")!.Movement);
            Assert.Equal(PetMovement.ApproachCursor,
                PetRegistryAdapter.ById("zoom-chase")!
                    .Movement);
            Assert.Equal(PetMovement.ArcCursor,
                PetRegistryAdapter
                    .ById("cat-rub-cursor")!.Movement);
        }

        [Fact]
        public void CoreCoveredAndSynced()
        {
            var line = PetRegistryAdapter
                .ApplyToRegistry();
            Assert.Contains("69 desktop acts", line);
            Assert.Contains("core fully covered",
                line);
            // adapter = core 59 + perch/examine
            var extra = PetRegistryAdapter.All
                .Select(b => b.Id)
                .Except(PetBehaviors.All
                    .Select(b => b.Id))
                .OrderBy(id => id).ToArray();
            Assert.Equal(new[]
                {
                    "cat-perch", "examine-content",
                }, extra);
            // every core entry now carries registry
            // values field for field
            foreach (var core in PetBehaviors.All)
            {
                var reg = PetRegistryAdapter
                    .ById(core.Id)!;
                Assert.Equal(reg.Kind, core.Kind);
                Assert.Equal(reg.Triggers,
                    core.Triggers);
                Assert.Equal(reg.MinClicks,
                    core.MinClicks);
                Assert.Equal(reg.Weight, core.Weight);
                Assert.Equal(reg.CooldownMs,
                    core.CooldownMs);
                Assert.Equal(reg.DurMs, core.DurMs);
                Assert.Equal(reg.DurMinMs,
                    core.DurMinMs);
                Assert.Equal(reg.DurMaxMs,
                    core.DurMaxMs);
                Assert.Equal(reg.Invented,
                    core.Invented);
                Assert.Equal(reg.Form, core.Form);
                Assert.Equal(reg.Movement,
                    core.Movement);
                Assert.Equal(reg.OutOfCage,
                    core.OutOfCage);
                Assert.Equal(reg.Glyph, core.Glyph);
                Assert.Equal(reg.Shape, core.Shape);
                Assert.Equal(reg.Pages, core.Pages);
            }
            // registry window list is the adapter
            Assert.Equal(69, PetBehaviorOverrides
                .AllBehaviors.Count);
            // perch/examine objects are adapter acts
            Assert.Same(PetRegistryAdapter
                .ById("cat-perch"), PetPerch.Behavior);
            Assert.Same(PetRegistryAdapter
                .ById("examine-content"),
                PetExamine.Behavior);
        }

        [Fact]
        public void AliasesResolve()
        {
            Assert.Equal("cat-rub-cursor",
                PetRegistryAdapter.Resolve(
                    "rub-against-cursor")!.Id);
            Assert.Equal("cat-sleep-curl",
                PetRegistryAdapter.Resolve(
                    "sleep-curl")!.Id);
            Assert.Null(PetRegistryAdapter.Resolve(
                "no-such-act"));
        }

        private static string Registry(string acts,
            int form = 1) =>
            "{\"form\":" + form +
            ",\"name\":\"pet-registry\",\"acts\":[" +
            acts + "]}";

        private static string Act(string extra) =>
            "{\"id\":\"x\",\"kind\":\"hop\"," +
            "\"triggers\":[\"idle\"],\"minClicks\":0," +
            "\"weight\":1,\"cooldownMs\":0," +
            "\"durMs\":1000,\"form\":\"any\"," +
            "\"movement\":\"stay\",\"affinity\":{}," +
            "\"platforms\":[\"desktop\"]" + extra +
            "}";

        [Fact]
        public void ParserRefusesDrift()
        {
            // unknown cat / invented / movement,
            // bad dur range, duplicate id, form bump:
            // loud refusal, never a silently wrong pet
            Assert.Throws<InvalidOperationException>(
                () => PetRegistryAdapter.ParseActs(
                    Registry(Act(",\"cat\":\"nope\"")
                        .Replace("\"kind\":\"hop\"",
                            "\"kind\":\"cat\""))));
            Assert.Throws<InvalidOperationException>(
                () => PetRegistryAdapter.ParseActs(
                    Registry(Act(
                        ",\"invented\":\"oz\""))));
            Assert.Throws<InvalidOperationException>(
                () => PetRegistryAdapter.ParseActs(
                    Registry(Act("").Replace(
                        "\"movement\":\"stay\"",
                        "\"movement\":\"teleport\""))));
            Assert.Throws<InvalidOperationException>(
                () => PetRegistryAdapter.ParseActs(
                    Registry(Act(
                        ",\"durMinMs\":5000"))));
            Assert.Throws<InvalidOperationException>(
                () => PetRegistryAdapter.ParseActs(
                    Registry(Act("") + "," +
                        Act(""))));
            Assert.Throws<InvalidOperationException>(
                () => PetRegistryAdapter.ParseActs(
                    Registry(Act(""), form: 2)));
            // web-only act filtered, not faked
            var acts = PetRegistryAdapter.ParseActs(
                Registry(Act("") + "," +
                    Act("").Replace("\"id\":\"x\"",
                            "\"id\":\"web-only\"")
                        .Replace("\"desktop\"",
                            "\"web\"")));
            Assert.Single(acts);
        }

        [Fact]
        public void BatToyParamsFromRegistry()
        {
            var bat = PetRegistryAdapter
                .ById("bat-toy")!;
            Assert.Equal("cat-knock", bat.Kind);
            Assert.Equal(3, bat.Params.Length);
            Assert.Equal("strength",
                bat.Params[0].Key);
            Assert.Equal(100, bat.Params[0].Max);
            Assert.Equal("angle",
                bat.Params[1].Kind);
            // legacy ids resolve via aliases
            Assert.Equal("bat-toy",
                PetRegistryAdapter.Resolve(
                    "cat-knock-toy")!.Id);
            Assert.Equal("bat-toy",
                PetRegistryAdapter.Resolve(
                    "knock-toy")!.Id);
            // fatter bat-cursor tuning from data
            var cursor = PetRegistryAdapter
                .ById("cat-bat-cursor")!;
            Assert.Equal(3.0, cursor.Weight);
            Assert.Equal(45000,
                cursor.CooldownMs);
        }

        [Fact]
        public void BadParamRefusesLoad()
        {
            Assert.Throws<InvalidOperationException>(
                () => PetRegistryAdapter.ParseActs(
                    Registry(Act(
                        ",\"params\":[{\"key\":" +
                        "\"k\",\"kind\":" +
                        "\"quaternion\"," +
                        "\"min\":0,\"max\":1," +
                        "\"default\":0}]"))));
        }
    }
}
