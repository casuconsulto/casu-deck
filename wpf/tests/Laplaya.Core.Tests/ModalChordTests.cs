using System.Collections.Generic;
using System.Linq;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // modal chords (oz 2027-01-01): win+/ prefix
    // tree replaces the semantic family; nested
    // prefixes, modal-prefix/mode-prefix/command
    // semantics, esc/timeout, local shadows defaults.
    public class ModalChordTests
    {
        private const int Win = 0x5B;
        private const int Slash = 0xBF;
        private const int Esc = 0x1B;

        private static ModalChordMachine Machine(
            int timeoutMs = 3000)
        {
            var resolved = Keybinds.Resolve(null);
            Assert.Empty(resolved.Errors);
            var tree = ModalTree.Build(resolved.Binds);
            Assert.Empty(tree.Errors);
            return new ModalChordMachine(tree, timeoutMs);
        }

        private static ModalChordMachine.Result Arm(
            ModalChordMachine m, long t = 0)
        {
            m.Feed(Win, true, t);
            var r = m.Feed(Slash, true, t);
            m.Feed(Slash, false, t);
            m.Feed(Win, false, t);
            return r;
        }

        private static ModalChordMachine.Result Tap(
            ModalChordMachine m, int vk, long t)
        {
            var r = m.Feed(vk, true, t);
            m.Feed(vk, false, t);
            return r;
        }

        [Fact]
        public void SequenceParse()
        {
            Assert.True(Keybinds.TryParseSequence(
                "win+/ p shift+f", out var steps,
                out var display));
            Assert.Equal("win+/ p shift+f", display);
            Assert.Equal(3, steps.Count);
            Assert.Equal(HotkeyModifiers.Win,
                steps[0].Modifiers);
            Assert.Equal(Slash, steps[0].VirtualKey);
            Assert.Equal(HotkeyModifiers.None,
                steps[1].Modifiers);
            Assert.Equal(HotkeyModifiers.Shift,
                steps[2].Modifiers);
            // root must be a chord, esc reserved,
            // double/hold steps refused
            Assert.False(Keybinds.TryParseSequence(
                "f g", out _, out _));
            Assert.False(Keybinds.TryParseSequence(
                "win+/ esc", out _, out _));
            Assert.False(Keybinds.TryParseSequence(
                "win+/ double-f", out _, out _));
            Assert.False(Keybinds.TryParseSequence(
                "win+/ banana", out _, out _));
            Assert.True(Keybinds.IsSequence("win+/ f"));
            Assert.False(Keybinds.IsSequence("win+/"));
        }

        [Fact]
        public void DefaultsTreeAndPreservedBinds()
        {
            var bySlug = Keybinds.Defaults
                .ToDictionary(d => d.Slug);
            // preserved unchanged
            Assert.Equal("ctrl+alt+win+/",
                bySlug["router-palette"].Display);
            Assert.Equal("ctrl+win+kp6",
                bySlug["next"].Display);
            Assert.Equal("ctrl+win+kp5",
                bySlug["toggle"].Display);
            Assert.Equal("ctrl+alt+kp.",
                bySlug["mute"].Display);
            Assert.Equal("double-alt",
                bySlug["router-prompt"].Display);
            // no semantic chord defaults remain
            Assert.DoesNotContain(Keybinds.Defaults, d =>
                d.Display.StartsWith("ctrl+alt+win+") &&
                d.Slug != "router-palette");
            // tree kinds named
            Assert.Equal(ModalKind.ModalPrefix,
                bySlug["modal-prefix"].Kind);
            Assert.Equal("win+/", bySlug["modal-prefix"].Display);
            Assert.Equal(ModalKind.ModePrefix,
                bySlug["mode-player"].Kind);
            Assert.Equal(ModalKind.ModePrefix,
                bySlug["mode-approvals"].Kind);
            Assert.Equal(ModalKind.ModalPrefix,
                bySlug["modal-volume"].Kind);
            Assert.Equal("win+/ a y",
                bySlug["sem-approve"].Display);
            // win+/ conflict named, palette chord clean
            Assert.Contains("IME reconversion",
                Keybinds.KnownWindowsCombo(
                    HotkeyModifiers.Win, Slash));
            Assert.Null(Keybinds.KnownWindowsCombo(
                HotkeyModifiers.Ctrl |
                HotkeyModifiers.Alt |
                HotkeyModifiers.Win, Slash));
            // default resolve + tree: zero errors
            var resolved = Keybinds.Resolve(null);
            Assert.Empty(resolved.Errors);
            Assert.Equal(Keybinds.Defaults.Count,
                resolved.Binds.Count);
        }

        [Fact]
        public void ArmDispatchDisarm()
        {
            var m = Machine();
            var armed = Arm(m);
            Assert.True(armed.Swallow);
            Assert.True(m.Armed);
            Assert.Contains("win+/",
                armed.Indicator);
            Assert.Contains("f search", armed.Indicator);
            var fired = Tap(m, 'F', 100);
            Assert.Equal(new[] { "search" }, fired.Dispatch);
            Assert.True(fired.Swallow);
            Assert.False(m.Armed); // modal one-shot
            Assert.True(fired.IndicatorChanged);
            Assert.Null(fired.Indicator);
        }

        [Fact]
        public void ModeStaysModalInModeReturns()
        {
            var m = Machine();
            Arm(m);
            var mode = Tap(m, 'P', 100);
            Assert.True(m.Armed);
            Assert.Contains("player (mode)",
                mode.Indicator);
            // sticky: two transport commands, still armed
            Assert.Equal(new[] { "next" },
                Tap(m, 0x27, 200).Dispatch);
            Assert.True(m.Armed);
            Assert.Equal(new[] { "next" },
                Tap(m, 0x27, 300).Dispatch);
            Assert.True(m.Armed);
            // nested modal-prefix volume: fires once,
            // returns to player mode armed
            Tap(m, 'V', 400);
            var vol = Tap(m, 0x26, 500);
            Assert.Equal(new[] { "volume-up" },
                vol.Dispatch);
            Assert.True(m.Armed);
            Assert.Contains("player (mode)",
                vol.Indicator);
            // esc pops mode to root, esc closes
            Tap(m, Esc, 600);
            Assert.True(m.Armed);
            var closed = Tap(m, Esc, 700);
            Assert.False(m.Armed);
            Assert.Null(closed.Indicator);
        }

        [Fact]
        public void EscAtRootAndUnknownAndTimeout()
        {
            var m = Machine();
            Arm(m);
            Tap(m, Esc, 100);
            Assert.False(m.Armed);

            Arm(m, 1000);
            var unknown = Tap(m, 'Z', 1100);
            Assert.True(unknown.Swallow);
            Assert.Empty(unknown.Dispatch);
            Assert.False(m.Armed);
            Assert.Contains("unknown step z",
                unknown.Note);

            Arm(m, 2000);
            // late key after timeout: not consumed
            var late = m.Feed('F', true, 2000 + 3001);
            Assert.False(late.Swallow);
            Assert.Empty(late.Dispatch);
            Assert.False(m.Armed);
            m.Feed('F', false, 6000);

            Arm(m, 10000);
            var tick = m.Tick(10000 + 3001);
            Assert.True(tick.IndicatorChanged);
            Assert.Null(tick.Indicator);
            Assert.False(m.Armed);
        }

        [Fact]
        public void RepeatFiresOnce()
        {
            var m = Machine();
            Arm(m);
            Tap(m, 'P', 100);
            var first = m.Feed(0x27, true, 200);
            var repeat = m.Feed(0x27, true, 250);
            Assert.Single(first.Dispatch);
            Assert.Empty(repeat.Dispatch);
            Assert.True(repeat.Swallow);
            m.Feed(0x27, false, 300);
        }

        [Fact]
        public void TreeConflictsNamed()
        {
            KeybindDef Bind(string slug, string kind,
                string display, string action = "x") =>
                new KeybindDef
                {
                    Slug = slug, Kind = kind,
                    Display = display, Action = action,
                    Label = slug,
                };
            var tree = ModalTree.Build(new[]
            {
                Bind("root", ModalKind.ModalPrefix, "win+/"),
                Bind("a", ModalKind.Command, "win+/ f"),
                Bind("b", ModalKind.Command, "win+/ f"),
                Bind("c", ModalKind.Command, "win+/ f g"),
                Bind("empty", ModalKind.ModePrefix,
                    "win+/ e"),
            });
            Assert.Contains(tree.Errors, e =>
                e.Contains("b") && e.Contains("duplicates"));
            Assert.Contains(tree.Errors, e =>
                e.Contains("command or a prefix"));
            Assert.Contains(tree.Errors, e =>
                e.Contains("empty") &&
                e.Contains("no commands"));
            Assert.Contains("a", tree.LiveSlugs);
            Assert.DoesNotContain("empty", tree.LiveSlugs);
        }

        [Fact]
        public void MigrationStripsOldDefaultKeepsCustom()
        {
            var ini = IniDocument.Parse(
                "[keys]\nsem-search=ctrl+alt+win+f\n" +
                "sem-library=ctrl+alt+l\n" +
                "sem-irc=win+/ shift+i\n");
            var notes = Keybinds.MigrateSemanticBinds(ini);
            Assert.Single(notes);
            Assert.Contains("win+/ f", notes[0]);
            var values = ini.SectionValues("keys");
            Assert.False(values.ContainsKey("sem-search"));
            // local custom binds untouched
            Assert.Equal("ctrl+alt+l", values["sem-library"]);
            Assert.Equal("win+/ shift+i", values["sem-irc"]);
            Assert.Empty(Keybinds.MigrateSemanticBinds(ini));
        }

        [Fact]
        public void LocalCustomShadowsModalDefault()
        {
            // custom chord on a sem slug: literal, the
            // modal default for that slug does not fire
            var resolved = Keybinds.Resolve(
                new Dictionary<string, string>
                {
                    ["sem-search"] = "ctrl+alt+f",
                });
            Assert.Empty(resolved.Errors);
            var search = resolved.Binds.Single(
                b => b.Slug == "sem-search");
            Assert.Equal("ctrl+alt+f", search.Display);
            Assert.True(search.FromOverride);
            // rest of the tree stands
            Assert.Contains(resolved.Binds, b =>
                b.Slug == "modal-prefix");
        }

        [Fact]
        public void LocalChordOnRootStandsTreeDown()
        {
            // a local custom bind claiming win+/ wins;
            // modal defaults never steal it
            var resolved = Keybinds.Resolve(
                new Dictionary<string, string>
                {
                    ["next"] = "win+/",
                });
            Assert.Contains(resolved.Errors, e =>
                e.Contains("shadowed by local bind next") &&
                e.Contains("stood down"));
            Assert.Equal("win+/", resolved.Binds.Single(
                b => b.Slug == "next").Display);
            Assert.DoesNotContain(resolved.Binds, b =>
                ModalKind.IsPrefix(b.Kind) ||
                Keybinds.IsSequence(b.Display));
            // preserved palette bind untouched
            Assert.Contains(resolved.Binds, b =>
                b.Slug == "router-palette" &&
                b.Display == "ctrl+alt+win+/");
        }

        [Fact]
        public void RebindPrefixRebasesChildren()
        {
            var resolved = Keybinds.Resolve(
                new Dictionary<string, string>
                {
                    ["modal-prefix"] = "ctrl+alt+win+b",
                    ["sem-irc"] = "win+/ shift+i",
                });
            Assert.Empty(resolved.Errors);
            var bySlug = resolved.Binds
                .ToDictionary(b => b.Slug);
            Assert.Equal("ctrl+alt+win+b f",
                bySlug["sem-search"].Display);
            Assert.Equal("ctrl+alt+win+b p",
                bySlug["mode-player"].Display);
            Assert.Equal("ctrl+alt+win+b p v up",
                bySlug["sem-volume-up-modal"].Display);
            // own override: literal, never rebased
            Assert.Equal("win+/ shift+i",
                bySlug["sem-irc"].Display);
        }

        [Fact]
        public void ConfigurableSequenceLeaf()
        {
            var resolved = Keybinds.Resolve(
                new Dictionary<string, string>
                {
                    ["sem-search"] = "win+/ z z",
                });
            Assert.Empty(resolved.Errors);
            Assert.Equal("win+/ z z", resolved.Binds
                .Single(b => b.Slug == "sem-search")
                .Display);
        }
    }
}
