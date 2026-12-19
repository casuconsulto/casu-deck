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
                "next", "prev", "toggle", "stop", "station-mode", "shuffle",
                "repeat", "mute", "volume-up", "volume-down",
                "search", "queue", "library", "library-refresh", "pond", "eq",
                "options", "fonts", "debug", "logs", "approve-top", "veto-top",
                "other-focus-top", "audit", "approvals", "bar", "cheatsheet",
                "daemon", "kill", "palette", "prompt",
                "irc", "pin-toggle",
                "irc-next", "irc-prev", "irc-back", "irc-forward",
                "irc-unread",
                "irc-part", "irc-join", "irc-search",
                "irc-notify-cycle", "irc-notify-patterns",
                "viz", "viz-spectrum", "viz-scope",
                "viz-spectrogram", "viz-waveform", "viz-mixer",
                "viz-343",
                "screenshots", "screenshots-pause",
                "screenshots-status", "screenshots-retry",
                "cast-open", "cast-pair", "cast-send",
                "cast-stream", "cast-playlist", "cast-mode",
                "cast-youtube", "cast-search", "cast-launch",
                "cast-remote",
                "cast-input", "cast-volume-up",
                "pet-toggle", "pet-settings", "pet-poke", "pet-toy",
                "pet-preview", "pet-preview-window",
                "module-list", "module-reload", "module-rollback",
                "cast-volume-down", "cast-mute", "cast-power",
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

        // oz dec 18 2026 14:56 cst: kept pressing
        // ctrl+alt+win+p expecting the palette, got daemon
        // status in settings. palette search by keybind
        // names the chord's owner.
        [Fact]
        public void PaletteSearchByKeybindChordAndKey()
        {
            var registry = CommandRegistry.Default();
            var binds = registry.ResolveBinds(null).Binds;
            // exact chord, separators interchangeable
            Assert.Equal("hub.daemon",
                registry.Search("ctrl+alt+win+p", binds)
                    [0].Command.Id);
            Assert.Equal("hub.daemon",
                registry.Search("ctrl alt win p", binds)
                    [0].Command.Id);
            // chord suffix + bare key token
            Assert.Equal("hub.daemon",
                registry.Search("win+p", binds)[0].Command.Id);
            Assert.Equal("hub.daemon",
                registry.Search("p", binds)[0].Command.Id);
            Assert.Equal("hub.palette",
                registry.Search("ctrl+alt+win+/", binds)
                    [0].Command.Id);
            Assert.Equal("hub.palette",
                registry.Search("/", binds)[0].Command.Id);
            // bind slug is search text
            Assert.Equal("hub.daemon",
                registry.Search("sem-daemon", binds)
                    [0].Command.Id);
            // no binds passed = no keybind matches invented
            Assert.Empty(
                registry.Search("ctrl+alt+win+p"));
        }

        [Fact]
        public void PaletteSearchUnboundAndOverrideBinds()
        {
            var registry = CommandRegistry.Default();
            var binds = registry.ResolveBinds(null).Binds;
            var unbound = registry.Search("unbound", binds);
            Assert.Contains(unbound,
                e => e.Command.Id == "player.eq");
            Assert.DoesNotContain(unbound,
                e => e.Command.Id == "hub.palette");
            Assert.All(unbound,
                e => Assert.Equal("", e.KeybindDisplay));
            // overrides are the binds that actually fire,
            // so they are the binds search finds
            var overridden = registry.ResolveBinds(
                new Dictionary<string, string>
                {
                    ["player.eq"] = "ctrl+alt+e",
                }).Binds;
            Assert.Equal("player.eq",
                registry.Search("ctrl+alt+e", overridden)
                    [0].Command.Id);
            Assert.DoesNotContain(
                registry.Search("unbound", overridden),
                e => e.Command.Id == "player.eq");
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
            Assert.Contains("ctrl+alt+win+/", palette.KeybindDisplay);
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
        public void RouterPaletteSlashDefaultWithFallback()
        {
            // oz dec 15 2026 ~19:27 cst: win+space does not
            // work on his machine (shell wins input-language
            // switching); palette/router default is
            // ctrl+alt+win+/; prompt became double-alt oz
            // dec 16 2026 ~00:47 cst (win+alt was awkward)
            var router = Keybinds.Defaults.Single(
                b => b.Slug == "router-palette");
            Assert.Equal("ctrl+alt+win+/", router.Display);
            Assert.Equal(
                HotkeyModifiers.Ctrl | HotkeyModifiers.Alt |
                HotkeyModifiers.Win, router.Modifiers);
            Assert.Equal(0xBF, router.VirtualKey); // VK_OEM_2
            Assert.Null(Keybinds.KnownWindowsCombo(
                router.Modifiers, router.VirtualKey));
            // no default bind claims win+space or win+p
            Assert.DoesNotContain(Keybinds.Defaults,
                b => b.Display == "win+space");
            var prompt = Keybinds.Defaults.Single(
                b => b.Slug == "router-prompt");
            Assert.Equal("double-alt", prompt.Display);
            Assert.True(prompt.DoubleTap);
            Assert.Equal("prompt", prompt.Action);
            Assert.Equal("palette", router.Action);
            // fallback stays registered beside the router chord
            var fallback = Keybinds.Defaults.Single(
                b => b.Slug == "sem-palette");
            Assert.Equal("ctrl+alt+win+c", fallback.Display);
            Assert.Equal("palette", fallback.Action);
            // settings rows derive from the same defaults
            var rows = CommandRegistry.Default().BindableDefs();
            Assert.Equal("ctrl+alt+win+/", rows.Single(
                r => r.Slug == "router-palette").Display);
            Assert.Equal("double-alt", rows.Single(
                r => r.Slug == "router-prompt").Display);
            // win+space remains a parseable override; its
            // known-combo note names the conflict + new defaults
            Assert.True(Keybinds.TryParse("win+space",
                out var wsMods, out var wsVk, out var wsDisp));
            Assert.Equal("win+space", wsDisp);
            Assert.Contains("input-language",
                Keybinds.KnownWindowsCombo(wsMods, wsVk));
            Assert.Contains("ctrl+alt+win+/",
                Keybinds.KnownWindowsCombo(wsMods, wsVk));
            // win+alt override still carries its note
            Assert.True(Keybinds.TryParse("win+alt",
                out var waMods, out var waVk, out _));
            Assert.Contains("modifier-only",
                Keybinds.KnownWindowsCombo(waMods, waVk));
            // win+p is no longer a default, but remains a
            // parseable override with its known-combo note
            Assert.DoesNotContain(Keybinds.Defaults,
                b => b.Display == "win+p");
            Assert.True(Keybinds.TryParse("super+p",
                out var mods, out var vk, out var display));
            Assert.Equal("win+p", display);
            Assert.Contains("project/display",
                Keybinds.KnownWindowsCombo(mods, vk));
            Assert.Null(Keybinds.KnownWindowsCombo(
                HotkeyModifiers.Ctrl | HotkeyModifiers.Win, 0x50));
            // palette surface shows router chord + fallback;
            // prompt surface shows double-alt
            var entries = CommandRegistry.Default().Search("",
                Keybinds.Resolve(null).Binds);
            var palette = entries.Single(
                e => e.Command.Id == "hub.palette");
            Assert.Contains("ctrl+alt+win+/",
                palette.KeybindDisplay);
            Assert.Contains("ctrl+alt+win+c",
                palette.KeybindDisplay);
            // hub.prompt is manifest-generated at runtime; its
            // bind joins by action "prompt" the same way
            Assert.Equal("double-alt", Keybinds.Resolve(null).Binds
                .Single(b => b.Action == "prompt").Display);
        }

        [Fact]
        public void RouterOverridesPreservedAcrossDefaultChange()
        {
            // saved ini overrides keep exact meaning when
            // defaults move: an explicit win+p palette /
            // win+space prompt override stays exactly that,
            // even after the ~19:27 slash default
            var resolved = Keybinds.Resolve(
                new Dictionary<string, string>
                {
                    ["router-palette"] = "win+p",
                    ["router-prompt"] = "win+space",
                    ["sem-palette"] = "ctrl+alt+c",
                });
            Assert.Empty(resolved.Errors);
            Assert.Equal("win+p", resolved.Binds.Single(
                b => b.Slug == "router-palette").Display);
            Assert.Equal("win+space", resolved.Binds.Single(
                b => b.Slug == "router-prompt").Display);
            Assert.Equal("ctrl+alt+c", resolved.Binds.Single(
                b => b.Slug == "sem-palette").Display);
        }
        [Fact]
        public void ShortcutDisplayJoinsResolvedBinds()
        {
            // hover tooltips (oz dec 16 2026): right-aligned
            // shortcut derived from resolved binds, aliases
            // joined, unbound empty, overrides respected
            var registry = CommandRegistry.Default();
            var binds = registry.ResolveBinds(
                new Dictionary<string, string>
                {
                    ["sem-search"] = "ctrl+alt+f",
                }).Binds;
            Assert.Equal("ctrl+alt+f",
                ShortcutDisplay.ForAction(binds, "search"));
            Assert.Contains(" / ",
                ShortcutDisplay.ForAction(binds, "next"));
            Assert.Equal("",
                ShortcutDisplay.ForAction(binds, "no-such"));
            Assert.Equal("",
                ShortcutDisplay.ForAction(null, "next"));
            Assert.Contains(" / ",
                ShortcutDisplay.ForActions(binds,
                    "volume-up", "volume-down"));
        }

    }
}
