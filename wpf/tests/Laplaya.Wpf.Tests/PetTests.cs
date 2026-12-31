using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Hub;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.pet slice 1: web-parity pure logic ported from
    // themes/pet.js (battery, registry, sampling,
    // palettes, settings, motion). mirrors the web
    // test_pet.mjs behavioural pins where they exist.
    [Collection("declared-commands")]
    public class PetTests
    {
        private static Dictionary<string, double?> Vector(
            params (string, double)[] entries)
        {
            var v = new Dictionary<string, double?>();
            foreach (var d in PetBattery.Dims) v[d] = null;
            foreach (var (k, value) in entries) v[k] = value;
            return v;
        }

        [Fact]
        public void BatteryUnknownIsNeutral()
        {
            var b = PetBattery.Behavior(Vector(),
                new Dictionary<string, double>());
            Assert.Equal(0.45, b.Energy, 3);
            Assert.Equal(0.3, b.Calm, 3);
            Assert.Equal(1, b.Brightness, 3);
            Assert.Equal(1, b.Saturation, 3);
            Assert.Equal(1, b.Speed, 3);
            Assert.Equal("unknown", b.Mood);
            Assert.Equal(0, b.Confidence, 3);
        }

        [Fact]
        public void BatteryCravingGlitchesAndCapsSparkle()
        {
            var b = PetBattery.Behavior(Vector(
                ("craving", 9), ("inspiration", 9)),
                new Dictionary<string, double>());
            Assert.True(b.Glitch > 0.6);
            Assert.Equal("glitchy", b.Mood);
            var calm = PetBattery.Behavior(Vector(
                ("inspiration", 9)),
                new Dictionary<string, double>());
            Assert.True(calm.Sparkle > b.Sparkle);
        }

        [Fact]
        public void BatteryDepressionCapsEnergyAndHop()
        {
            var b = PetBattery.Behavior(Vector(
                ("depression", 9), ("contentment", 9),
                ("satisfaction", 9)),
                new Dictionary<string, double>());
            Assert.True(b.Energy <= 0.35);
            Assert.Equal(0, b.Hop, 3);
            Assert.True(b.Droop > 0.5);
        }

        [Fact]
        public void BatteryStalenessDesaturates()
        {
            var fresh = PetBattery.Behavior(
                Vector(("satisfaction", 8)),
                new Dictionary<string, double>
                    { ["satisfaction"] = 0 });
            var stale = PetBattery.Behavior(
                Vector(("satisfaction", 8)),
                new Dictionary<string, double>
                    { ["satisfaction"] = 200 });
            Assert.True(stale.Saturation <
                fresh.Saturation);
            Assert.True(stale.Freshness < fresh.Freshness);
        }

        [Fact]
        public void BatteryNormalizeLatestJsonAndMerge()
        {
            var now = DateTimeOffset.UtcNow;
            var json = "{\"latest\":{\"Cravings\":" +
                "{\"value\":7,\"timestamp\":\"" +
                now.ToString("o") + "\"}," +
                "\"Skip\":{\"value\":3,\"timestamp\":\"" +
                now.ToString("o") + "\"}}}";
            var (vector, ages) =
                PetBattery.Normalize(json, now);
            Assert.Equal(7, vector["craving"]);
            Assert.Equal(3, vector["discontent"]);
            Assert.True(ages["craving"] < 0.1);
            // malformed = all unknown, never throws
            var (bad, _) = PetBattery.Normalize(
                "not json", now);
            Assert.All(bad.Values, v => Assert.Null(v));
            // merge: later partial overwrites own dim
            var merged = PetBattery.EffectiveState(new[]
            {
                Vector(("craving", 1),
                    ("satisfaction", 5)),
                Vector(("satisfaction", 9)),
            });
            Assert.Equal(1, merged["craving"]);
            Assert.Equal(9, merged["satisfaction"]);
        }

        [Fact]
        public void RegistryIs56WithLadder()
        {
            // 38 web-ported + toy-carry + toy-catch
            // + 16 cat acts (cat-wrap slice 3,
            // cat-fall/cat-climb slice 4) +
            // 4 viz forms + keyboard-transform
            Assert.Equal(62, PetBehaviors.All.Count);
            Assert.Equal(62, PetBehaviors.All
                .Select(b => b.Id).Distinct().Count());
            Assert.Equal(0, PetBehaviors.ClickTier(0));
            Assert.Equal(1, PetBehaviors.ClickTier(4));
            Assert.Equal(6, PetBehaviors.ClickTier(100));
            Assert.NotNull(PetBehaviors.ById("flinch"));
            Assert.Equal(0.25,
                PetBehaviors.ById("explode-idle")!.Weight);
        }

        [Fact]
        public void SamplingGatesMinClicksAndZeroWeight()
        {
            var ctx = new PetSampleContext
            {
                Trigger = "click",
                Clicks = 0,
                NowMs = 1_000_000,
            };
            for (var i = 0; i < 50; i++)
            {
                var act = PetBehaviors.Sample(ctx,
                    () => i / 50.0);
                Assert.NotNull(act);
                Assert.True(act!.MinClicks <= 0);
            }
            // click pool at 0 clicks is flinch +
            // zoom-chase; zero both = empty pool
            ctx.Weights = new Dictionary<string, double>
                { ["flinch"] = 0, ["zoom-chase"] = 0 };
            Assert.Null(PetBehaviors.Sample(ctx, () => 0));
        }

        [Fact]
        public void SamplingCooldownAndExclude()
        {
            var ctx = new PetSampleContext
            {
                Trigger = "click",
                Clicks = 100,
                NowMs = 1_000_000,
                Exclude = "flinch",
            };
            ctx.LastRun = new Dictionary<string, long>
                { ["hop-burst"] = 999_999 };
            for (var i = 0; i < 100; i++)
            {
                var act = PetBehaviors.Sample(ctx,
                    () => i / 100.0);
                if (act == null) continue;
                Assert.NotEqual("flinch", act.Id);
                Assert.NotEqual("hop-burst", act.Id);
            }
        }

        [Fact]
        public void DisabledBehaviorsFollowMode()
        {
            var s = new PetSettings
                { ChaseMode = "follow" };
            var disabled =
                PetBehaviors.DisabledBehaviors(s);
            Assert.Contains("zoom-chase", disabled);
            Assert.Contains("scroll-follow", disabled);
            Assert.Contains("comet", disabled);
            s.ChaseMode = "sometimes";
            disabled = PetBehaviors.DisabledBehaviors(s);
            Assert.DoesNotContain("zoom-chase", disabled);
            s.ScrollFollow = false;
            disabled = PetBehaviors.DisabledBehaviors(s);
            Assert.Contains("scroll-follow", disabled);
        }

        [Fact]
        public void PalettesExactAndCustomSanitize()
        {
            Assert.Equal(24, PetPalettes.All.Count);
            Assert.Equal(" ░▒▓█",
                PetPalettes.All["blocks"]);
            Assert.Equal("   ~~~≈≈≋Ω",
                PetPalettes.All["wet_socks_2"]);
            Assert.Equal(95, PetPalettes.Full.Length);
            Assert.Equal(" .:-=+*#%@",
                PetPalettes.SanitizeRamp(
                    " .:-=+*#%@.. "));
            Assert.Null(PetPalettes.SanitizeRamp("x"));
            var s = new PetSettings
            {
                GlyphPalette = "custom",
                GlyphPaletteCustom = " .:-=+*#%@",
            };
            Assert.Equal(" .:-=+*#%@",
                PetPalettes.Ramp(s));
            s.GlyphPaletteCustom = "";
            Assert.Equal(PetPalettes.Full,
                PetPalettes.Ramp(s));
            Assert.Equal(0.52,
                PetPalettes.BlockDensity('▒'));
            Assert.Null(PetPalettes.BlockDensity('x'));
        }

        [Fact]
        public void RotationStaysInBand()
        {
            for (var t = 0; t < 500; t += 17)
            {
                var idx = PetPalettes.RotatedLevel(
                    " .:-=+*#%@@", 5, 3, 4, t, 100);
                Assert.InRange(idx, 0, 10);
            }
            Assert.Equal(5,
                PetPalettes.RotatedLevel(
                    " .:-=+*#%@@", 5, 3, 4, 999, 0));
        }

        [Fact]
        public void SettingsDefaultsAndLegacyMigration()
        {
            var warnings = new List<string>();
            var s = PetSettingsResolver.Resolve(
                new Dictionary<string, string>(), warnings);
            Assert.Equal("sometimes", s.ChaseMode);
            Assert.Equal(50, s.ChaseProbability);
            Assert.Equal("theme", s.GlyphPalette);
            Assert.True(s.Enabled);
            Assert.Equal("follow",
                PetSettingsResolver.NormalizeChaseMode(
                    "always"));
            Assert.Equal("sometimes",
                PetSettingsResolver.NormalizeChaseMode(
                    "probability"));
            var legacy = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                    { ["zoom_chase"] = "false" },
                warnings);
            Assert.Equal("off", legacy.ChaseMode);
            var clamped = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["chase_probability"] = "999",
                    ["glyph_palette"] = "nope",
                }, warnings);
            Assert.Equal(100, clamped.ChaseProbability);
            Assert.Equal("theme", clamped.GlyphPalette);
            Assert.NotEmpty(warnings);
        }

        [Fact]
        public void ActionWeightsRoundTrip()
        {
            var parsed = PetSettingsResolver
                .ParseActionWeights(
                    "flinch=0,nap=300,bogus=50," +
                    "wave=100,hop-burst=999");
            Assert.Equal(0, parsed["flinch"]);
            Assert.Equal(300, parsed["nap"]);
            Assert.Equal(300, parsed["hop-burst"]);
            Assert.False(parsed.ContainsKey("bogus"));
            Assert.False(parsed.ContainsKey("wave"));
            var text = PetSettingsResolver
                .FormatActionWeights(parsed);
            Assert.Equal(parsed.Count,
                PetSettingsResolver.ParseActionWeights(
                    text).Count);
        }

        [Fact]
        public void MotionHelpers()
        {
            var (x, y) = PetMotion.ChaseDesired(
                500, 400, 1000, 800, 150);
            Assert.True(Math.Abs(x - 500) > 50);
            Assert.InRange(y, 79, 721);
            Assert.Equal("rest",
                PetMotion.WanderDecision(0.3, false,
                    new BatteryParams { Droop = 1 }));
            var (nx, _, _, _) = PetMotion.FloatStep(
                0, 0, 0, 0, 500, 0, 100, 1);
            Assert.True(nx > 0 && nx < 500);
            Assert.Equal(14,
                PetMotion.ScrollThreshold(100));
            // (speed, density, frameMs, threshold)
            Assert.Equal(0, PetMotion.EmissionRate(
                3, 100, 16, 5));
            Assert.True(PetMotion.EmissionRate(
                20, 100, 16, 5) > 0);
            Assert.True(PetMotion.EmissionRate(
                20, 100, 50, 5) <
                PetMotion.EmissionRate(20, 100, 16, 5));
        }

        [Fact]
        public void ShapeMasks()
        {
            Assert.True(PetBehaviors.ShapeDensity(
                "heart", 0, 0) > 0.5);
            Assert.Equal(0, PetBehaviors.ShapeDensity(
                "heart", 1.2, 1.2));
            Assert.True(PetBehaviors.ShapeDensity(
                "moon", -0.4, 0) >
                PetBehaviors.ShapeDensity(
                    "moon", 0.5, 0));
        }

        [Fact]
        public void CommandsRegisteredAndBindable()
        {
            // pet commands live in la.pet, not core:
            // bare registry + unseeded declared
            // table carry no pet rows; the module's
            // own declaration (persisted host-side
            // since step 3) carries them.
            var bare = CommandRegistry.Default();
            Assert.DoesNotContain(bare.Commands,
                c => c.Id == "pet.toggle");
            var registry = CommandRegistry
                .DefaultWithModules(
                    CommandRegistry
                        .DeclaredModuleCommands);
            Assert.DoesNotContain(registry.Commands,
                c => c.Id == "pet.toggle");
            Assert.Contains(
                new PetModule().Commands,
                c => c.Id == "pet.toggle");
            Assert.True(
                WindowTopmost.DefaultPinned("pet"));
        }

        [Fact]
        public void ContextMenuRoutesThroughCommands()
        {
            // oz dec 19: right-click pet -> pet options.
            // every item is a pet command action, settings
            // included, so destination can move later
            var menu = PetContextMenu.Build("wander");
            var actions = menu.Select(m => m.Action)
                .ToList();
            Assert.Contains("pet-settings", actions);
            Assert.Contains("pet-preview-window", actions);
            Assert.Contains("pet-preview", actions);
            Assert.Contains("pet-poke", actions);
            Assert.Contains("pet-toy", actions);
            Assert.Contains("pet-toggle", actions);
            Assert.Contains("pet-click-through",
                actions);
            // click-through checked state rides the
            // menu (oz dec 21 2026)
            Assert.Contains(
                PetContextMenu.Build("wander",
                    clickThrough: true),
                m => m.Action == "pet-click-through" &&
                     m.Checked);
            var follow = menu.Single(
                m => m.Label == "follow mode");
            Assert.Equal(4, follow.Children.Count);
            Assert.Contains(follow.Children,
                c => c.Action == "pet-follow-wander" &&
                     c.Checked);
            Assert.Equal(1, follow.Children.Count(
                c => c.Checked));
            // every leaf action is a known command or a
            // follow-mode action the module handles
            var known = PetCommands.All
                .Select(c => c.Action).ToHashSet();
            foreach (var item in menu
                         .SelectMany(m => m.Children
                             .Append(m))
                         .Where(m => m.Action != ""))
                Assert.True(known.Contains(item.Action) ||
                    item.Action.StartsWith("pet-follow-"),
                    item.Action);
        }

        [Fact]
        public void PreviewEntriesCoverLiveRegistry()
        {
            // oz dec 19 16:19: palette sub-mode lists
            // every registry act, never a hardcoded
            // list; disabled acts labelled, previewable
            var weights = new Dictionary<string, double>
            {
                ["cat-loaf"] = 0,
                ["hop-burst"] = 250,
            };
            var entries = PetPreview.Entries(weights);
            Assert.Equal(PetBehaviors.All.Count +
                PetRegistryAdapter.Chains.Count,
                entries.Count);
            Assert.Equal(
                PetBehaviors.All.Select(b => b.Id)
                    .Concat(PetRegistryAdapter.Chains
                        .Select(c => c.Id))
                    .OrderBy(x => x),
                entries.Select(e => e.Behavior.Id)
                    .OrderBy(x => x));
            var loaf = entries.Single(
                e => e.Behavior.Id == "cat-loaf");
            Assert.True(loaf.Disabled);
            Assert.Contains("disabled",
                loaf.MultiplierLabel);
            Assert.Contains("cat", loaf.Meta);
            var hop = entries.Single(
                e => e.Behavior.Id == "hop-burst");
            Assert.Equal("editor 250%",
                hop.MultiplierLabel);
            // fuzzy like commands
            var hits = PetPreview.Search(entries,
                "ctlf");
            Assert.Contains(hits,
                e => e.Behavior.Id == "cat-loaf");
            Assert.Equal(entries.Count,
                PetPreview.Search(entries, "").Count);
            // dispatch routing parse
            Assert.True(PetPreview.TryParseAction(
                PetPreview.ActionFor("cat-loaf", false),
                out var id, out var stack));
            Assert.Equal("cat-loaf", id);
            Assert.False(stack);
            Assert.True(PetPreview.TryParseAction(
                PetPreview.ActionFor("cat-loaf", true),
                out _, out stack));
            Assert.True(stack);
            Assert.False(PetPreview.TryParseAction(
                "pet-preview-act:nope", out _, out _));
            Assert.Contains(PetCommands.All,
                c => c.Id == "pet.preview" &&
                     c.Action == "pet-preview");
            // namespaced per-act commands, generated
            Assert.Equal(PetBehaviors.All.Count,
                PetCommands.All.Count(c =>
                    c.Id.StartsWith("pet.preview.") &&
                    c.Id != "pet.preview.window"));
            Assert.Contains(PetCommands.All,
                c => c.Id == "pet.preview.cat-loaf" &&
                     c.Action ==
                         "pet-preview-act:cat-loaf");
        }

        [Fact]
        public void OptionsCoverPetGroup()
        {
            var pet = OptionsRegistry.All
                .Where(o => o.Section == "pet").ToList();
            Assert.True(pet.Count >= 20);
            Assert.Contains(pet,
                o => o.Key == "chase_mode" &&
                     o.Kind == OptionKind.Enum);
            Assert.Contains("pet",
                OptionsRegistry.Groups);
            Assert.Contains(pet,
                o => o.Key == "click_through" &&
                     o.Kind == OptionKind.Bool &&
                     o.Default == "false");
            // click_through resolves, default off
            Assert.False(PetSettingsResolver.Resolve(
                new Dictionary<string, string>())
                .ClickThrough);
            Assert.True(PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["click_through"] = "true",
                }).ClickThrough);
        }
    }
}
