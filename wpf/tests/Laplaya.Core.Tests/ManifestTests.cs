using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // manifest contract tests (casu-deck phase 1 proof, oz
    // dec 15 2026): whole-manifest validation, last-good swap,
    // state by object id, generated commands, safety caps.
    // renderer + watcher are wpf-side; these pin the model
    // both sides of the seam agree on.
    [Collection("declared-commands")]
    public class ManifestTests
    {
        private static ManifestLoadResult Parse(string json) =>
            ManifestParser.Parse(json, "test.manifest.json",
                CommandRegistry.ManifestActions,
                CommandRegistry.ReservedCommandIds);

        private static string Mutate(string from, string to)
        {
            var json = BundledManifests.PromptJson();
            Assert.Contains(from, json);
            return json.Replace(from, to);
        }

        [Fact]
        public void BundledPromptManifestParsesAndGeneratesCommand()
        {
            var result = Parse(BundledManifests.PromptJson());
            Assert.True(result.Ok, string.Join("; ", result.Errors));
            var manifest = result.Manifest!;
            Assert.Equal("hub", manifest.Module);
            Assert.Equal("hub.prompt", manifest.SurfaceId);
            var commands = manifest.Commands();
            var prompt = Assert.Single(commands);
            Assert.Equal("hub.prompt", prompt.Id);
            Assert.Equal("prompt", prompt.Action);
            Assert.Equal("hub", prompt.Module);
            // surface-local handlers stay out of the palette
            Assert.DoesNotContain(commands,
                c => c.Id == "hub.prompt.dispatch");
            // registry carries it beside code commands, once
            var registry = CommandRegistry.Default();
            Assert.Single(registry.Commands,
                c => c.Id == "hub.prompt");
            Assert.Equal("hub.prompt",
                registry.Search("freeform prompt")[0].Command.Id);
        }

        [Fact]
        public void UnknownKeyRejectsWholeManifest()
        {
            var result = Parse(Mutate("\"module\": \"hub\"",
                "\"module\": \"hub\", \"script\": \"evil()\""));
            Assert.False(result.Ok);
            Assert.Contains(result.Errors,
                e => e.Contains("unknown key \"script\""));
        }

        [Fact]
        public void UnboundFunctionActionRejects()
        {
            var result = Parse(Mutate("\"action\": \"prompt\"",
                "\"action\": \"launch-missiles\""));
            Assert.False(result.Ok);
            Assert.Contains(result.Errors,
                e => e.Contains("unregistered action"));
        }

        [Fact]
        public void DanglingCouplingRejects()
        {
            var result = Parse(Mutate(
                "\"onClick\": \"hub.prompt.dispatch\"",
                "\"onClick\": \"hub.prompt.nope\""));
            Assert.False(result.Ok);
            Assert.Contains(result.Errors,
                e => e.Contains("undeclared function"));
        }

        [Fact]
        public void UnknownObjectTypeAndStatePathReject()
        {
            Assert.False(Parse(Mutate("\"type\": \"field\"",
                "\"type\": \"webview\"")).Ok);
            Assert.False(Parse(Mutate(
                "\"bind\": \"hub.manifest.source\"",
                "\"bind\": \"hub.token\"")).Ok);
            // enabledWhen must be a boolean path, not any path
            Assert.False(Parse(Mutate(
                "\"enabledWhen\": \"hub.prompt.has-text\"",
                "\"enabledWhen\": \"status.player.title\"")).Ok);
        }

        [Fact]
        public void DuplicateIdsAndReservedCommandReject()
        {
            Assert.False(Parse(Mutate("\"id\": \"dispatch\"",
                "\"id\": \"close\"")).Ok);
            // claiming a declared module command id
            // rejects (step 3: reserved ids derive
            // from the declared table; synthetic
            // la.palette set stands in)
            DeclaredCommands.Register("la.palette",
                new[]
                {
                    new CommandDef
                    {
                        Id = "hub.palette",
                        Module = "palette",
                        Title = "command palette",
                        Action = "palette",
                        LegacyId = true,
                    },
                });
            try
            {
                var result = Parse(Mutate(
                    "\"id\": \"hub.prompt\",",
                    "\"id\": \"hub.palette\","));
                Assert.False(result.Ok);
                Assert.Contains(result.Errors,
                    e => e.Contains("collides"));
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        [Fact]
        public void CapsRejectOversizeAndDeepTrees()
        {
            var big = "{\"schema\":\"" + ManifestCatalog.Schema +
                "\",\"pad\":\"" + new string('x',
                ManifestCatalog.MaxBytes) + "\"}";
            var result = Parse(big);
            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.Contains("cap"));

            // nested stacks past depth cap
            var inner = "{\"id\":\"leaf\",\"type\":\"text\"," +
                "\"text\":\"x\"}";
            for (int i = 0; i < ManifestCatalog.MaxDepth + 2; i++)
                inner = "{\"id\":\"s" + i + "\",\"type\":\"stack\"," +
                    "\"orientation\":\"column\",\"children\":[" +
                    inner + "]}";
            var deep = "{\"schema\":\"" + ManifestCatalog.Schema +
                "\",\"module\":\"hub\",\"surface\":{\"id\":" +
                "\"hub.deep\",\"title\":\"deep\",\"root\":" + inner +
                "},\"functions\":[]}";
            Assert.False(Parse(deep).Ok);
        }

        [Fact]
        public void SlotKeepsLastGoodOnInvalidAndSwapsOnValid()
        {
            var initial = Parse(BundledManifests.PromptJson()).Manifest!;
            var slot = new ManifestSlot(initial);
            int generation = slot.Generation;

            var bad = slot.TrySwap("{ not json", "edit.manifest.json",
                CommandRegistry.ManifestActions,
                CommandRegistry.ReservedCommandIds);
            Assert.False(bad.Ok);
            Assert.Same(initial, slot.Current);      // last good up
            Assert.Equal(generation, slot.Generation);
            Assert.Contains("invalid json", slot.LastError);

            var edited = Mutate("\"text\": \"prompt\"",
                "\"text\": \"prompt, edited\"");
            var good = slot.TrySwap(edited, "edit.manifest.json",
                CommandRegistry.ManifestActions,
                CommandRegistry.ReservedCommandIds);
            Assert.True(good.Ok, string.Join("; ", good.Errors));
            Assert.NotSame(initial, slot.Current);
            Assert.Equal(generation + 1, slot.Generation);
            Assert.Equal("", slot.LastError);
            Assert.Contains(slot.Current.Root.Walk(),
                o => o.Text == "prompt, edited");
        }

        [Fact]
        public void SlotRejectsForeignSurfaceIdentity()
        {
            var slot = new ManifestSlot(
                Parse(BundledManifests.PromptJson()).Manifest!);
            // mutate only the surface id occurrence (the one
            // after "surface"), leaving function ids intact
            var json = BundledManifests.PromptJson();
            int surfaceAt = json.IndexOf("\"surface\"",
                StringComparison.Ordinal);
            int idAt = json.IndexOf("\"hub.prompt\"", surfaceAt,
                StringComparison.Ordinal);
            Assert.True(surfaceAt >= 0 && idAt > surfaceAt);
            var foreign = json.Substring(0, idAt) +
                "\"hub.other\"" +
                json.Substring(idAt + "\"hub.prompt\"".Length);
            var result = slot.TrySwap(foreign, "edit.manifest.json",
                CommandRegistry.ManifestActions,
                CommandRegistry.ReservedCommandIds);
            Assert.False(result.Ok);
            Assert.Equal("hub.prompt", slot.Current.SurfaceId);
        }

        [Fact]
        public void StateSurvivesByObjectIdRenamedIdStartsFresh()
        {
            var store = new ManifestStateStore();
            store.Put("hub", "prompt-text", new ManifestObjectState
            {
                Text = "half-typed thought",
                SelectionStart = 4,
                Focused = true,
            });
            var kept = store.Get("hub", "prompt-text");
            Assert.NotNull(kept);
            Assert.Equal("half-typed thought", kept!.Text);
            Assert.Equal(4, kept.SelectionStart);
            Assert.True(kept.Focused);
            // renamed id = new object, no guessing
            Assert.Null(store.Get("hub", "prompt-field"));
            Assert.Null(store.Get("player", "prompt-text"));
        }

        // prompt field sizing (oz dec 16 2026): starts ~2
        // lines, grows to 8, never a fixed giant textarea;
        // sizing is manifest data + renderer math, in core
        [Fact]
        public void PromptFieldDeclaresLineSizing()
        {
            var manifest = Parse(BundledManifests.PromptJson())
                .Manifest!;
            var field = manifest.Root.Walk()
                .Single(o => o.Id == "prompt-text");
            Assert.True(field.Multiline);
            Assert.False(field.Grow);
            Assert.Equal(2, field.MinLines);
            Assert.Equal(8, field.MaxLines);
            Assert.Equal(2,
                ManifestFieldSizing.EffectiveMinLines(field));
            Assert.Equal(8,
                ManifestFieldSizing.EffectiveMaxLines(field));
            double two = ManifestFieldSizing.HeightForLines(2);
            double eight = ManifestFieldSizing.HeightForLines(8);
            Assert.True(two > 30 && two < 60,
                "2-line height sane: " + two);
            Assert.True(eight > two && eight < 180,
                "8-line cap sane: " + eight);
        }

        [Fact]
        public void FieldSizingDefaultsAndValidation()
        {
            var bare = new ManifestObject { Type = "field" };
            Assert.Equal(2,
                ManifestFieldSizing.EffectiveMinLines(bare));
            Assert.Equal(8,
                ManifestFieldSizing.EffectiveMaxLines(bare));
            // max below min rejects whole manifest
            var bad = Parse(Mutate("\"minLines\": 2",
                "\"minLines\": 9"));
            Assert.False(bad.Ok);
            Assert.Contains(bad.Errors,
                e => e.Contains("minLines/maxLines"));
        }

        [Fact]
        public void ReloadedFunctionsRegenerateRegistryAtomically()
        {
            DeclaredCommands.Register("la.options",
                new[]
                {
                    new CommandDef { Id = "hub.options",
                        Module = "options", Title = "options",
                        Action = "options" },
                });
            DeclaredCommands.Register("la.palette",
                new[]
                {
                    new CommandDef { Id = "hub.palette",
                        Module = "palette", Title = "command palette",
                        Action = "palette" },
                });
            try
            {
            var slot = new ManifestSlot(
                Parse(BundledManifests.PromptJson()).Manifest!);
            var edited = Mutate("\"title\": \"prompt\"",
                "\"title\": \"prompt the deck\"");
            Assert.True(slot.TrySwap(edited, "edit.manifest.json",
                CommandRegistry.ManifestActions,
                CommandRegistry.ReservedCommandIds).Ok);
            var registry = CommandRegistry.WithManifest(slot.Current);
            var prompt = registry.Commands.Single(
                c => c.Id == "hub.prompt");
            Assert.Equal("prompt the deck", prompt.Title);
            // code commands untouched by the swap
            // (hub.palette/hub.options are declared
            // module data now, not code commands;
            // bar fallback + reserved ids carry them
            // module-down)
            Assert.DoesNotContain(registry.Commands,
                c => c.Id == "hub.options");
            Assert.Contains(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Id == "hub.options" &&
                     c.Module == "options");
            Assert.Contains("hub.options",
                CommandRegistry.ReservedCommandIds);
            Assert.DoesNotContain(registry.Commands,
                c => c.Id == "hub.palette");
            Assert.Contains(registry.Commands,
                c => c.Module == "player");
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }
    }
}

