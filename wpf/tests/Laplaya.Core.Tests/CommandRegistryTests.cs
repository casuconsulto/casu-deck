using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // contract tests across the hub/player seam (casu-deck
    // phase 1): the registry is the shared surface, so these
    // pin what parallel hub/player work must keep true.
    public class CommandRegistryTests
    {
        // every action the shell dispatches
        // (MainWindow.DispatchActionAsync). adding a command
        // with a new action means adding its dispatch case and
        // a line here -- that friction is the contract.
        private static readonly HashSet<string> Dispatchable =
            new HashSet<string>
            {
                "next", "prev", "toggle", "stop", "shuffle",
                "repeat", "mute", "volume-up", "volume-down",
                "search", "queue", "library", "pond", "eq",
                "options", "logs", "approve-top", "veto-top",
                "other-focus-top", "audit", "bar", "cheatsheet",
                "daemon", "kill", "palette", "prompt",
                "viz", "viz-spectrum", "viz-scope",
                "viz-spectrogram", "viz-waveform", "viz-mixer",
                "viz-343",
            };

        [Fact]
        public void EveryKeybindActionIsRegistered()
        {
            var actions = CommandRegistry.Default().Commands
                .Select(c => c.Action).ToHashSet();
            foreach (var bind in Keybinds.Defaults)
                Assert.Contains(bind.Action, actions);
        }

        [Fact]
        public void EveryRegisteredActionIsDispatchable()
        {
            foreach (var c in CommandRegistry.Default().Commands)
                Assert.Contains(c.Action, Dispatchable);
        }

        [Fact]
        public void CommandIdsAreUniqueAndModulePrefixed()
        {
            var commands = CommandRegistry.Default().Commands;
            Assert.Equal(commands.Count,
                commands.Select(c => c.Id).Distinct().Count());
            foreach (var c in commands)
                Assert.StartsWith(c.Module + ".", c.Id);
        }

        [Fact]
        public void DuplicateRegistrationThrows()
        {
            var registry = new CommandRegistry();
            var def = new CommandDef
            {
                Id = "hub.x", Module = "hub", Title = "x",
                Action = "x",
            };
            registry.Register(def);
            Assert.Throws<InvalidOperationException>(
                () => registry.Register(def));
        }

        [Fact]
        public void PaletteSearchFindsByFuzzyTitleAndKeywords()
        {
            var registry = CommandRegistry.Default();
            Assert.Equal("player.search",
                registry.Search("srch")[0].Command.Id);
            Assert.Equal("hub.audit",
                registry.Search("audit trail")[0].Command.Id);
            Assert.Equal("hub.palette",
                registry.Search("command palette")[0].Command.Id);
            Assert.Empty(registry.Search("zzzzqqqq"));
        }

        [Fact]
        public void EmptyQueryListsEverythingWithKeybindsJoined()
        {
            var registry = CommandRegistry.Default();
            var binds = Keybinds.Resolve(null).Binds;
            var entries = registry.Search("", binds);
            Assert.Equal(registry.Commands.Count, entries.Count);
            var palette = entries.Single(
                e => e.Command.Id == "hub.palette");
            Assert.Contains("ctrl+alt+win+c", palette.KeybindDisplay);
            Assert.Contains("win+p", palette.KeybindDisplay);
            var eq = entries.Single(
                e => e.Command.Id == "player.eq");
            Assert.Equal("", eq.KeybindDisplay); // unbound, honest
        }

        [Fact]
        public void SettingsRowsDeriveFromRegistryIncludingUnbound()
        {
            var registry = CommandRegistry.Default();
            var rows = registry.BindableDefs();
            // every registered command has an editable row
            foreach (var c in registry.Commands)
                Assert.Contains(rows, r => r.Action == c.Action);
            var eq = rows.Single(r => r.Slug == "player.eq");
            Assert.Equal("", eq.Display); // unbound by default
            // no override -> still unbound, defaults unchanged
            var plain = registry.ResolveBinds(null);
            Assert.DoesNotContain(plain.Binds,
                b => b.Action == "eq");
            Assert.Equal(Keybinds.Defaults.Count, plain.Binds.Count);
            // override binds it; existing slug override untouched
            var bound = registry.ResolveBinds(
                new Dictionary<string, string>
                {
                    ["player.eq"] = "ctrl+alt+e",
                    ["sem-search"] = "ctrl+alt+f",
                });
            Assert.Equal("ctrl+alt+e", bound.Binds.Single(
                b => b.Action == "eq").Display);
            Assert.Equal("ctrl+alt+f", bound.Binds.Single(
                b => b.Slug == "sem-search").Display);
        }

        [Fact]
        public void PaletteShowsEveryBindForAnAction()
        {
            var registry = CommandRegistry.Default();
            var entries = registry.Search("",
                registry.ResolveBinds(null).Binds);
            var next = entries.Single(
                e => e.Command.Id == "player.next");
            Assert.Contains("ctrl+win+kp6", next.KeybindDisplay);
            Assert.Contains("ctrl+alt+win+right",
                next.KeybindDisplay);
        }

        [Fact]
        public void PaletteKeybindIsSemanticAndNotNarrator()
        {
            var bind = Keybinds.Defaults.Single(
                b => b.Slug == "sem-palette");
            Assert.Equal("ctrl+alt+win+c", bind.Display);
            Assert.False(Keybinds.IsNarratorCombo(
                bind.Modifiers, bind.VirtualKey));
        }

        [Fact]
        public void RouterPaletteAttemptsSuperSpaceWithFallback()
        {
            var router = Keybinds.Defaults.Single(
                b => b.Slug == "router-palette");
            Assert.Equal("win+p", router.Display);
            var prompt = Keybinds.Defaults.Single(
                b => b.Slug == "router-prompt");
            Assert.Equal("win+space", prompt.Display);
            Assert.Equal("prompt", prompt.Action);
            Assert.Equal("palette", router.Action);
            // known windows chord: note names the conflict and
            // the fallback; win+p is project/display
            Assert.Contains("project/display",
                Keybinds.KnownWindowsCombo(
                    router.Modifiers, router.VirtualKey));
            Assert.Contains("input-language",
                Keybinds.KnownWindowsCombo(
                    prompt.Modifiers, prompt.VirtualKey));
            Assert.True(Keybinds.TryParse("super+p",
                out var mods, out var vk, out var display));
            Assert.Equal("win+p", display);
            Assert.Contains("palette chord",
                Keybinds.KnownWindowsCombo(mods, vk));
            Assert.Null(Keybinds.KnownWindowsCombo(
                HotkeyModifiers.Ctrl | HotkeyModifiers.Win, 0x50));
        }
    }
}
