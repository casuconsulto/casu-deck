using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // emoji-form + morph parameterization (oz dec
    // 31 2026 slice 6 part 1): registry validation,
    // weighted sampling with exclusions, mode/fill
    // dispatch, alpha sampling fallback, phase
    // math, sightings model, host-font probe.
    public class PetEmojiTests
    {
        private static PetEmojiEntry E(int cp,
            string cat = "animals", double w = 1,
            params string[] exclusions) => new()
            {
                Codepoint = cp,
                Category = cat,
                Weight = w,
                Exclusions = exclusions,
            };

        [Fact]
        public void RegistryEntriesValid()
        {
            var entries = PetRegistryAdapter
                .EmojiEntries;
            Assert.True(entries.Count >= 100);
            PetEmojiRegistry.Validate(entries);
            Assert.Equal(entries.Count,
                entries.Select(e => e.Codepoint)
                    .Distinct().Count());
            // cat face is in, weighted heavy
            var cat = PetEmojiRegistry.ResolvePinned(
                entries, "1F431");
            Assert.NotNull(cat);
            Assert.Equal("animals", cat!.Category);
            Assert.Same(cat, PetEmojiRegistry
                .ResolvePinned(entries, "🐱"));
            Assert.Same(cat, PetEmojiRegistry
                .ResolvePinned(entries, "U+1F431"));
            Assert.Null(PetEmojiRegistry
                .ResolvePinned(entries, "10FFFF"));
        }

        [Fact]
        public void RegistryValidationRefusesBadData()
        {
            Assert.Throws<InvalidOperationException>(
                () => PetEmojiRegistry.Validate(
                    new[] { E(0x1F431), E(0x1F431) }));
            Assert.Throws<InvalidOperationException>(
                () => PetEmojiRegistry.Validate(
                    new[] { E(0x1F431, "animals", 0) }));
            Assert.Throws<InvalidOperationException>(
                () => PetEmojiRegistry.Validate(
                    new[]
                    {
                        E(0x1F431, "animals", 1,
                            "sideways"),
                    }));
            Assert.Throws<InvalidOperationException>(
                () => PetEmojiRegistry.Validate(
                    new[]
                    {
                        E(0x1F431, "animals", 1,
                            "become", "build",
                            "mosaic"),
                    }));
            Assert.Throws<InvalidOperationException>(
                () => PetEmojiRegistry.Validate(
                    Array.Empty<PetEmojiEntry>()));
        }

        [Fact]
        public void ActParamsDeclared()
        {
            var act = PetRegistryAdapter
                .ById("emoji-form")!;
            Assert.Equal("emoji-form", act.Kind);
            var mode = act.Params.First(
                p => p.Key == "mode");
            Assert.Equal("choice", mode.Kind);
            // mosaic heaviest -- signature read
            Assert.Equal("mosaic", mode.Options
                .OrderByDescending(o => o.Weight)
                .First().Value);
            var fill = act.Params.First(
                p => p.Key == "fill");
            Assert.Equal(
                new[] { "self", "other", "glyphs" },
                fill.Options.Select(o => o.Value));
            Assert.Equal("emoji", act.Params
                .First(p => p.Key == "emoji").Kind);
            // fallback parity pre-apply
            var core = PetBehaviors
                .ById("emoji-form")!;
            Assert.Equal(act.Params.Length,
                core.Params.Length);
            Assert.Equal(act.Weight, core.Weight);
            Assert.Equal(act.CooldownMs,
                core.CooldownMs);
        }

        [Fact]
        public void SamplingWeightedAndExclusions()
        {
            var pool = new[]
            {
                E(0x1F431, "animals", 3),
                E(0x1F436, "animals", 1, "build"),
            };
            // roll lands by weight
            Assert.Equal(0x1F431, PetEmojiRegistry
                .Sample(pool, () => 0.1)!.Codepoint);
            Assert.Equal(0x1F436, PetEmojiRegistry
                .Sample(pool, () => 0.9)!.Codepoint);
            // build constraint excludes the dog
            Assert.Equal(0x1F431, PetEmojiRegistry
                .Sample(pool, () => 0.9,
                    mode: "build")!.Codepoint);
            // nothing qualifies -> null, never faked
            Assert.Null(PetEmojiRegistry.Sample(
                new[] { E(0x1F436, "animals", 1,
                    "build") },
                () => 0.5, mode: "build"));
        }

        [Fact]
        public void FillPoolCategoryMatched()
        {
            var cat = E(0x1F431, "animals");
            var pool = new[]
            {
                cat, E(0x1F436, "animals"),
                E(0x1F355, "food"),
            };
            var fill = PetEmojiRegistry.FillPool(
                pool, cat);
            Assert.Single(fill);
            Assert.Equal(0x1F436,
                fill[0].Codepoint);
        }

        [Fact]
        public void ResolveFormPinsAndSamples()
        {
            var act = PetBehaviors
                .ById("emoji-form")!;
            var entries = PetRegistryAdapter
                .EmojiEntries;
            // explicit pin wins every layer
            var form = PetEmojiResolve.Resolve(act,
                null,
                new Dictionary<string, string>
                {
                    ["emoji"] = "1F431",
                    ["mode"] = "mosaic",
                    ["fill"] = "self",
                },
                () => 0.5, entries, entries)!;
            Assert.Equal(0x1F431,
                form.Entry.Codepoint);
            Assert.Equal("mosaic", form.Mode);
            Assert.Equal("self", form.Fill);
            Assert.True(form.EmojiPinned);
            // sampled: mosaic is the heavy end of
            // the mode roll (weights 2/2/5)
            var sampled = PetEmojiResolve.Resolve(
                act, null, null, () => 0.99,
                entries, entries)!;
            Assert.Equal("mosaic", sampled.Mode);
            // unknown mode refuses loudly
            Assert.Throws<InvalidOperationException>(
                () => PetEmojiResolve.Resolve(act,
                    null,
                    new Dictionary<string, string>
                    {
                        ["mode"] = "sideways",
                    },
                    () => 0.5, entries, entries));
            // pinned emoji excluding pinned mode
            // refuses (26A1 excludes build)
            Assert.Throws<InvalidOperationException>(
                () => PetEmojiResolve.Resolve(act,
                    null,
                    new Dictionary<string, string>
                    {
                        ["emoji"] = "26A1",
                        ["mode"] = "build",
                    },
                    () => 0.5, entries, entries));
            // empty renderable pool -> null refusal
            Assert.Null(PetEmojiResolve.Resolve(act,
                null, null, () => 0.5,
                Array.Empty<PetEmojiEntry>(),
                entries));
        }

        [Fact]
        public void DispatchParseMixed()
        {
            Assert.True(PetPreview.TryParseAction(
                "pet-preview-act:emoji-form?" +
                "emoji=1F431,mode=mosaic,fill=self," +
                "hold=3000",
                out var actId, out var stack,
                out var numeric, out var strings));
            Assert.Equal("emoji-form", actId);
            Assert.False(stack);
            Assert.Equal(3000, numeric["hold"]);
            Assert.Equal("1F431", strings["emoji"]);
            Assert.Equal("mosaic", strings["mode"]);
            Assert.Equal("self", strings["fill"]);
            // digits-only codepoint reclassifies
            Assert.True(PetPreview.TryParseAction(
                "pet-preview-act:emoji-form?" +
                "emoji=2693",
                out _, out _, out numeric,
                out strings));
            Assert.Equal("2693", strings["emoji"]);
            Assert.False(numeric.ContainsKey(
                "emoji"));
        }

        [Fact]
        public void MorphTargetParam()
        {
            var heart = PetBehaviors
                .ById("glyph-heart")!;
            // unpinned holds the act's own glyph
            var values = PetActParams
                .ResolveStrings(heart, null, null,
                    () => 0.99);
            Assert.Equal("♥", values["target"]);
            // pin retargets
            values = PetActParams.ResolveStrings(
                heart, null,
                new Dictionary<string, string>
                {
                    ["target"] = "★",
                }, () => 0.5);
            Assert.Equal("★", values["target"]);
            // unknown target refuses
            Assert.Throws<InvalidOperationException>(
                () => PetActParams.ResolveStrings(
                    heart, null,
                    new Dictionary<string, string>
                    {
                        ["target"] = "☠",
                    }, () => 0.5));
            var shape = PetBehaviors
                .ById("shape-moon")!;
            Assert.Equal("moon", PetActParams
                .ResolveStrings(shape, null, null,
                    () => 0.5)["target"]);
        }

        [Fact]
        public void AlphaSamplingAndFallback()
        {
            // disc of ink on transparency
            var px = new byte[64 * 64 * 4];
            for (var y = 0; y < 64; y++)
            for (var x = 0; x < 64; x++)
            {
                var dx = x - 32;
                var dy = y - 32;
                if (dx * dx + dy * dy < 20 * 20)
                    px[(y * 64 + x) * 4 + 3] = 255;
            }
            var alpha = PetEmojiAlpha.FromBgra(
                px, 64, 64);
            Assert.True(alpha.Renderable);
            Assert.True(alpha.DensityAt(0, 0) > 0.9);
            Assert.True(alpha.DensityAt(
                -0.95, -0.95) < 0.1);
            // empty alpha: excluded, never faked
            var empty = PetEmojiAlpha.FromBgra(
                new byte[64 * 64 * 4], 64, 64);
            Assert.False(empty.Renderable);
            // solid alpha: fallback slab, excluded
            var solidPx = new byte[64 * 64 * 4];
            for (var i = 3; i < solidPx.Length;
                 i += 4)
                solidPx[i] = 255;
            Assert.False(PetEmojiAlpha.FromBgra(
                solidPx, 64, 64).Renderable);
            // tofu diff: identical grids ~0
            Assert.True(alpha.Diff(alpha) < 0.001);
            Assert.True(alpha.Diff(empty) > 0.1);
        }

        [Fact]
        public void PhaseMath()
        {
            // morph in, hold plateau, out
            Assert.Equal(0, PetEmojiPhase
                .MorphWeight(0, 2600, 4000, false));
            Assert.Equal(1, PetEmojiPhase
                .MorphWeight(0.5, 2600, 4000,
                    false));
            Assert.True(PetEmojiPhase.MorphWeight(
                0.99, 2600, 4000, false) < 0.2);
            // reduced motion: static form
            Assert.Equal(1, PetEmojiPhase
                .MorphWeight(0.01, 2600, 4000, true));
            var (assemble, dissolve) =
                PetEmojiPhase.Build(0.5, false);
            Assert.Equal(1, assemble);
            Assert.Equal(0, dissolve);
            Assert.Equal((1.0, 0.0),
                PetEmojiPhase.Build(0.1, true));
        }

        [Fact]
        public void SightingsModel()
        {
            // registry sightings model (terrarium
            // hud shape): weight 1.4 / cooldown 60s
            // entry-only lands seeable, not special
            var perHour = PetSightings.PerHour(
                PetBehaviors.All,
                PetRegistryAdapter.Chains,
                "emoji-form");
            Assert.InRange(perHour, 8, 16);
        }

        [Fact]
        public void EditorPins()
        {
            var act = PetRegistryAdapter
                .ById("emoji-form")!;
            var settings = PetBehaviorRegistry
                .SettingsFor(act,
                    new Dictionary<string, double>(),
                    new PetBehaviorOverrides());
            var mode = settings.First(
                s => s.Key == "mode");
            Assert.Equal("sampled",
                mode.Choices![0]);
            Assert.Contains("mosaic", mode.Choices);
            var emoji = settings.First(
                s => s.Key == "emoji");
            Assert.Equal("sampled",
                emoji.Choices![0]);
            Assert.Equal(
                PetRegistryAdapter.EmojiEntries
                    .Count + 1,
                emoji.Choices.Length);
            // ini pin shape parses + clamps
            var spec = PetBehaviorOverrides
                .ParamSpec("emoji-form", "mode");
            Assert.Equal((0.0, 3.0, 0.0), spec);
        }

        [Fact]
        public void HostFontProbe()
        {
            // the probe itself: cat face renders on
            // a windows host with segoe ui emoji;
            // alpha is a real silhouette. color is
            // reported, not asserted -- ci font
            // build may differ from oz's win11, the
            // device check owns color confirmation.
            var cat = PetEmojiRegistry.ResolvePinned(
                PetRegistryAdapter.EmojiEntries,
                "1F431")!;
            var render = PetEmojiBitmap.Get(cat);
            Assert.True(render.Renderable,
                render.Reason);
            Assert.NotNull(render.Image);
            Assert.True(render.Alpha.Coverage
                is > 0.05 and < 0.9);
            var pool = PetEmojiBitmap.RenderablePool(
                PetRegistryAdapter.EmojiEntries);
            Assert.True(pool.Count >=
                PetRegistryAdapter.EmojiEntries
                    .Count - 10,
                "excluded " +
                PetEmojiBitmap.ExcludedCount +
                " of " + PetRegistryAdapter
                    .EmojiEntries.Count);
        }
    }
}
