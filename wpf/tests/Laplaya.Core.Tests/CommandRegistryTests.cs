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
    [Collection("declared-commands")]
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
                "now-playing-insert",
                "cache-pin", "cache-unpin",
                "search", "queue", "library", "library-refresh", "pond", "eq",
                "options", "fonts", "debug", "logs", "approve-top", "veto-top",
                "other-focus-top", "audit", "approvals", "bar", "cheatsheet",
                "daemon", "kill", "palette", "prompt",
                "hub-update", "hub-restart", "hub-restart-shell",
                "auth-open", "auth-pair", "auth-status",
                "auth-revoke",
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
                "pet-click-through",
                "pet-preview", "pet-preview-window",
                "module-list", "module-reload", "module-rollback",
                "cast-volume-down", "cast-mute", "cast-power",
                "theme-picker",
            };

        // live registry shape when la.palette +
        // la.search + la.themes are loaded: their
        // commands are declared in-module (step 3)
        // and registered by the generations;
        // Default() alone is the module-down shape.
        // synthetic descriptors stand in for the
        // module sets here (real ones pinned in
        // Laplaya.Wpf.Tests); titles/keywords mirror
        // the modules so search ranking pins hold.
        private static CommandDef Declared(string id,
            string module, string title,
            string action, string keywords = "",
            string description = "") =>
            new CommandDef
            {
                Id = id, Module = module,
                Title = title, Action = action,
                Keywords = keywords,
                Description = description,
            };

        private static CommandRegistry LiveRegistry() =>
            CommandRegistry.DefaultWithModules(new[]
            {
                Declared("hub.palette", "palette",
                    "command palette", "palette",
                    "commands fuzzy launcher",
                    "type to find and run any command"),
                Declared("player.search", "search",
                    "search tracks", "search", "find",
                    "find tracks and playlists"),
                Declared("hub.theme", "themes",
                    "theme picker", "theme-picker",
                    "theme appearance reskin colors",
                    "all 24 site themes, live apply"),
                Declared("hub.theme.set.hub", "themes",
                    "theme: hub", "theme-set:hub",
                    "theme appearance hub"),
            });


        [Fact]
        public void EveryKeybindActionIsRegistered()
        {
            // registered, or declared by a module
            // (la.irc ctrl+alt+win+i): the chord
            // resolves either way, and dispatch names
            // the dead module when its generation is
            // down instead of silently doing nothing.
            // core pins the mechanism with synthetic
            // declarations for the non-code actions;
            // Laplaya.Wpf.Tests proves every real
            // module declares its share.
            var code = CommandRegistry.Default()
                .Commands.Select(c => c.Action)
                .ToHashSet();
            var moduleActions = Keybinds.Defaults
                // modal prefix nodes dispatch nothing
                .Where(b => !ModalKind.IsPrefix(b.Kind))
                .Select(b => b.Action)
                .Where(a => !code.Contains(a))
                .Distinct().ToList();
            Assert.NotEmpty(moduleActions);
            try
            {
                DeclaredCommands.Register(
                    "la.synthetic-keybinds",
                    moduleActions.Select(a =>
                        Declared("synthetic." + a,
                            "synthetic", a, a)));
                var actions = code.Concat(
                    CommandRegistry
                        .DeclaredModuleCommands
                        .Select(c => c.Action))
                    .ToHashSet();
                foreach (var bind in Keybinds.Defaults
                    .Where(b => !ModalKind.IsPrefix(b.Kind)))
                    Assert.Contains(bind.Action,
                        actions);
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        [Fact]
        public void EveryRegisteredActionIsDispatchable()
        {
            foreach (var c in CommandRegistry.Default().Commands)
                Assert.True(Dispatchable.Contains(c.Action) ||
                    c.Action.StartsWith("theme-set:"),
                    c.Action);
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
            var registry = LiveRegistry();
            Assert.Equal("player.search",
                registry.Search("srch")[0].Command.Id);
            Assert.Equal("hub.audit",
                registry.Search("audit trail")[0].Command.Id);
            Assert.Equal("hub.palette",
                registry.Search("command palette")[0].Command.Id);
            Assert.Empty(registry.Search("zzzzqqqq"));
        }

        // oz dec 25 2026: palette search "hub
        // update" matched only pet click-through
        // by subsequence -- no hub update command
        // existed. exact title ranks first now;
        // hub.restart beside it.
        [Fact]
        public void PaletteHubUpdateAndRestartRankFirst()
        {
            var registry = LiveRegistry();
            var update = registry.Search("hub update");
            Assert.Equal("hub.update",
                update[0].Command.Id);
            var pet = update.FirstOrDefault(e =>
                e.Command.Id == "pet.click-through");
            if (pet != null)
                Assert.True(
                    update[0].Score > pet.Score,
                    "exact title must beat " +
                    "subsequence");
            Assert.Equal("hub.update",
                registry.Search("hub.update")[0]
                    .Command.Id);
            Assert.Equal("hub.restart",
                registry.Search("hub restart")[0]
                    .Command.Id);
            Assert.Equal("hub.restart",
                registry.Search("restart")[0]
                    .Command.Id);
            // shell-only restart beside it (oz dec 26
            // 2026), searchable by slug
            Assert.Equal("hub.restart-shell",
                registry.Search("hub.restart-shell")[0]
                    .Command.Id);
        }

        // oz dec 18 2026 14:56 cst: kept pressing
        // ctrl+alt+win+p expecting the palette, got daemon
        // status in settings. palette search by keybind
        // names the chord's owner.
        // oz dec 20 2026 14:53 cst: palette search showed
        // pet, other owner, pet again halfway down. grouped
        // by owner default on; off = pure relevance.
        [Fact]
        public void PaletteSearchGroupsByOwnerNoInterleave()
        {
            var registry = CommandRegistry.Default();
            foreach (var q in new[] { "e", "s", "pet", "" })
            {
                var owners = registry.Search(q)
                    .Select(e => e.Command.Module).ToList();
                var seen = new HashSet<string>();
                string? prev = null;
                foreach (var owner in owners)
                {
                    if (owner != prev)
                    {
                        Assert.DoesNotContain(owner, seen);
                        seen.Add(owner);
                        prev = owner;
                    }
                }
            }
            // group order = best match first, relevance
            // inside group, scores untouched
            // pet commands are la.pet-declared since
            // core-extraction step 2; grouping is the
            // registry's behaviour, so synthetic pet-
            // module defs stand in for the module set
            var grouped = CommandRegistry
                .DefaultWithModules(new[]
                {
                    new CommandDef
                    {
                        Id = "pet.toggle",
                        Module = "pet",
                        Title = "pet (la.pet)",
                        Description =
                            "show / hide the pet",
                        Action = "pet-toggle",
                        Keywords = "pet overlay",
                    },
                    new CommandDef
                    {
                        Id = "pet.poke",
                        Module = "pet",
                        Title = "pet: poke",
                        Description = "poke the pet",
                        Action = "pet-poke",
                        Keywords = "pet poke",
                    },
                })
                .Search("pet");
            // best match leads its group first
            // ("module reload (la.pet)" ties pet titles
            // on substring tier, either may lead)
            Assert.Equal(grouped.Max(e => e.Score),
                grouped[0].Score);
            Assert.Contains(grouped,
                e => e.Command.Module == "pet");
            foreach (var g in grouped.GroupBy(
                         e => e.Command.Module))
                Assert.Equal(
                    g.OrderByDescending(e => e.Score)
                        .Select(e => e.Command.Id),
                    g.Select(e => e.Command.Id));
            // toggle off: pure relevance, may interleave
            var flat = registry.Search("e", null, false);
            Assert.Equal(
                flat.OrderByDescending(e => e.Score)
                    .ThenBy(e => e.Command.Title,
                        StringComparer.OrdinalIgnoreCase)
                    .Select(e => e.Command.Id),
                flat.Select(e => e.Command.Id));
        }

        // oz dec 20 2026 14:54 cst screenshot: query
        // "theme" -> veto/queue/approve/prompt, no theme
        // command visible. no theme command exists yet
        // (themes spec only); theme-adjacent settings
        // (options accent, fonts) must top incidental
        // t-h-e-m-e title letters.
        [Fact]
        public void PaletteSearchThemeTopsIncidentalLetters()
        {
            var registry = LiveRegistry();
            var top = registry.Search("theme")
                .Take(3).Select(e => e.Command.Id).ToList();
            // theme commands exist now (dec 20 build):
            // they legitimately top the list
            Assert.Contains("hub.theme", top);
            Assert.DoesNotContain("hub.veto-top", top);
            Assert.DoesNotContain("hub.approve-top", top);
            // exact/substring title beats description
            // substring beats scattered subsequence
            var custom = new CommandRegistry();
            custom.Register(new CommandDef
            {
                Id = "hub.theme", Module = "hub",
                Title = "theme", Action = "x",
            });
            custom.Register(new CommandDef
            {
                Id = "hub.other", Module = "hub",
                Title = "the me thing", Action = "y",
                Description = "theme stuff",
            });
            custom.Register(new CommandDef
            {
                Id = "hub.scatter", Module = "hub",
                Title = "the merry elephant",
                Action = "z",
            });
            Assert.Equal(
                new[] { "hub.theme", "hub.other",
                        "hub.scatter" },
                custom.Search("theme", null, false)
                    .Select(e => e.Command.Id));
        }

        [Fact]
        public void PaletteSearchByKeybindChordAndKey()
        {
            var registry = LiveRegistry();
            var binds = registry.ResolveBinds(null).Binds;
            // exact chord, separators interchangeable
            Assert.Equal("hub.daemon",
                registry.Search("win+/ p p", binds)
                    [0].Command.Id);
            Assert.Equal("hub.daemon",
                registry.Search("win / p p", binds)
                    [0].Command.Id);
            // sequence suffix + bare key token
            Assert.Equal("hub.daemon",
                registry.Search("p p", binds)[0].Command.Id);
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
                registry.Search("win+/ p p"));
        }

        [Fact]
        public void PaletteSearchUnboundAndOverrideBinds()
        {
            var registry = LiveRegistry();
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
            var registry = LiveRegistry();
            var binds = Keybinds.Resolve(null).Binds;
            var entries = registry.Search("", binds);
            Assert.Equal(registry.Commands.Count, entries.Count);
            var palette = entries.Single(
                e => e.Command.Id == "hub.palette");
            Assert.Contains("win+/ c", palette.KeybindDisplay);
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
            Assert.Contains("win+/ p right",
                next.KeybindDisplay);
        }

        [Fact]
        public void PaletteKeybindIsModalAndNotNarrator()
        {
            var bind = Keybinds.Defaults.Single(
                b => b.Slug == "sem-palette");
            Assert.Equal("win+/ c", bind.Display);
            Assert.False(Keybinds.IsNarratorCombo(
                bind.Modifiers, bind.VirtualKey));
        }

        [Fact]
        public void PaletteCommandDeclaredModuleDownShape()
        {
            // la.palette declared (dec 20 2026
            // extraction): hub.palette id + chords
            // stay bindable/reserved when the
            // generation is down, owner palette.
            // synthetic declared sets stand in for
            // la.palette/la.themes (step 3)
            DeclaredCommands.Register("la.palette",
                new[]
                {
                    Declared("hub.palette", "palette",
                        "command palette", "palette"),
                });
            DeclaredCommands.Register("la.themes",
                new[]
                {
                    Declared("hub.theme", "themes",
                        "theme picker",
                        "theme-picker"),
                });
            try
            {
            Assert.Contains(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Id == "hub.palette" &&
                     c.Action == "palette" &&
                     c.Module == "palette");
            Assert.DoesNotContain(
                CommandRegistry.Default().Commands,
                c => c.Id == "hub.palette");
            Assert.Contains("hub.palette",
                CommandRegistry.ReservedCommandIds);
            var binds = CommandRegistry.Default()
                .ResolveBinds(null).Binds;
            Assert.Contains(binds, b =>
                b.Slug == "router-palette" &&
                b.Display == "ctrl+alt+win+/");
            Assert.Contains(binds, b =>
                b.Slug == "sem-palette" &&
                b.Display == "win+/ c");
            // theme commands are la.themes declared
            // data (dec 20 2026 extraction): hub.*
            // ids survive module-down, palette
            // group owner is themes
            Assert.Contains(
                CommandRegistry
                    .DeclaredModuleCommands,
                c => c.Id == "hub.theme" &&
                     c.Action == "theme-picker" &&
                     c.Module == "themes");
            Assert.DoesNotContain(
                CommandRegistry.Default().Commands,
                c => c.Id == "hub.theme");
            Assert.Contains(LiveRegistry().Commands,
                c => c.Id == "hub.theme" &&
                     c.Module == "themes");
            }
            finally
            {
                DeclaredCommands.Clear();
            }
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
            Assert.Equal("win+/ c", fallback.Display);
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
            var entries = LiveRegistry().Search("",
                Keybinds.Resolve(null).Binds);
            var palette = entries.Single(
                e => e.Command.Id == "hub.palette");
            Assert.Contains("ctrl+alt+win+/",
                palette.KeybindDisplay);
            Assert.Contains("win+/ c",
                palette.KeybindDisplay);
            // hub.prompt bind joins by action "prompt"
            // (double-alt) the same way
            Assert.Equal("double-alt", Keybinds.Resolve(null).Binds
                .Single(b => b.Action == "prompt").Display);
        }

        [Fact]
        public void PromptCommandModuleWinsManifestServesDown()
        {
            // la.prompt extraction (dec 20 2026): the
            // manifest still declares hub.prompt as a
            // surface function; while the module is
            // down its generated entry serves the
            // registry (owner hub, dispatch names the
            // dead module), and the loaded module
            // registration wins the same id exactly
            // once (owner prompt) -- never a duplicate.
            // synthetic declared set stands in for
            // la.prompt (step 3)
            DeclaredCommands.Register("la.prompt",
                new[]
                {
                    Declared("hub.prompt", "prompt",
                        "prompt", "prompt"),
                });
            try
            {
            var down = CommandRegistry.Default()
                .Commands.Single(
                    c => c.Id == "hub.prompt");
            Assert.Equal("hub", down.Module);
            Assert.Equal("prompt", down.Action);
            var live = CommandRegistry
                .DefaultWithModules(
                    CommandRegistry
                        .DeclaredModuleCommands)
                .Commands.Where(
                    c => c.Id == "hub.prompt")
                .ToList();
            var prompt = Assert.Single(live);
            Assert.Equal("prompt", prompt.Module);
            Assert.Equal("prompt", prompt.Action);
            Assert.Equal("prompt", prompt.Title);
            // declared data keeps the bar button +
            // router-prompt slug meaningful module-down
            Assert.Contains(
                CommandRegistry.DeclaredModuleCommands,
                c => c.Id == "hub.prompt" &&
                     c.Module == "prompt");
            Assert.DoesNotContain("hub.prompt",
                CommandRegistry.ReservedCommandIds);
            Assert.DoesNotContain("prompt",
                CommandRegistry.ModuleReservedActions);
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        [Fact]
        public void PromptClaimableColdStartNoDeclaredTable()
        {
            // snapshot 534 on device (dec 28 2026):
            // first run of the declared-table build,
            // no declared-commands.json yet, and
            // la.prompt failed to load -- hub.prompt
            // collided with the manifest entry it is
            // supposed to win, so it could never
            // declare itself. the claimable exception
            // must hold with an empty declared table.
            DeclaredCommands.Clear();
            var parsed = ManifestParser.Parse(
                BundledManifests.PromptJson(),
                "embedded:" +
                BundledManifests.PromptFile,
                CommandRegistry.ManifestActions,
                CommandRegistry.ReservedCommandIds);
            Assert.True(parsed.Ok,
                string.Join("; ", parsed.Errors));
            var manifestCommands =
                parsed.Manifest!.Commands();
            Assert.Contains(manifestCommands,
                c => c.Id == "hub.prompt");
            Assert.DoesNotContain("hub.prompt",
                CommandRegistry
                    .ReservedIdsForModuleLoad(
                        manifestCommands));
            Assert.DoesNotContain("prompt",
                CommandRegistry
                    .ReservedActionsForModuleLoad(
                        manifestCommands));
            // shell code ids stay reserved regardless
            Assert.Contains(
                CommandRegistry.CodeCommands[0].Id,
                CommandRegistry
                    .ReservedIdsForModuleLoad(
                        manifestCommands));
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
