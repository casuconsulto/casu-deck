using System.Collections.Generic;
using System.Linq;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class KeybindTests
    {
        [Fact]
        public void DefaultsMatchAhk()
        {
            var bySlug = Keybinds.Defaults.ToDictionary(d => d.Slug, d => d.Display);
            Assert.Equal("ctrl+win+kp6", bySlug["next"]);
            Assert.Equal("ctrl+win+kp4", bySlug["previous"]);
            Assert.Equal("ctrl+win+kp5", bySlug["toggle"]);
            Assert.Equal("ctrl+win+kp0", bySlug["stop"]);
            Assert.Equal("ctrl+win+kp*", bySlug["shuffle"]);
            Assert.Equal("ctrl+win+kp+", bySlug["repeat"]);
            Assert.Equal("ctrl+alt+kp.", bySlug["mute"]);
            Assert.False(bySlug.ContainsKey("search")); // kpenter alias retired (narrator)
            Assert.Equal("ctrl+win+kp/", bySlug["bar"]);
            Assert.Equal("ctrl+win+kp-", bySlug["daemon"]);
            Assert.Equal("ctrl+alt+/", bySlug["keybinds"]);
            Assert.Equal("win+/ space", bySlug["sem-toggle"]);
            Assert.Equal("win+/ p left", bySlug["sem-previous"]);
            Assert.Equal("win+/ p right", bySlug["sem-next"]);
            Assert.Equal("win+/ p up", bySlug["sem-volume-up"]);
            Assert.Equal("win+/ p down", bySlug["sem-volume-down"]);
            Assert.Equal("win+/ p m", bySlug["sem-mute"]);
            Assert.Equal("win+/ f", bySlug["sem-search"]);
            Assert.Equal("win+/ h", bySlug["sem-bar"]);
            Assert.Equal("win+/ p p", bySlug["sem-daemon"]);
            Assert.Equal("win+/ x", bySlug["sem-kill"]);
        }

        [Fact]
        public void NoDefaultIsNarratorCombo()
        {
            // ctrl+win+enter is windows narrator; kpenter is the
            // same VK_RETURN, so no default may use it. search is
            // the modal sequence win+/ f only, kill win+/ x.
            Assert.DoesNotContain(Keybinds.Defaults,
                d => Keybinds.IsNarratorCombo(d.Modifiers, d.VirtualKey));
            var search = Keybinds.Defaults.Where(d => d.Action == "search").ToList();
            Assert.Single(search);
            Assert.Equal("win+/ f", search[0].Display);
            var kill = Keybinds.Defaults.Single(d => d.Action == "kill");
            Assert.Equal("win+/ x", kill.Display);
        }

        [Fact]
        public void NarratorSpecsDetectedInAllForms()
        {
            Assert.True(Keybinds.IsNarratorSpec("ctrl+win+kpenter"));
            Assert.True(Keybinds.IsNarratorSpec("ctrl+win+enter"));
            Assert.True(Keybinds.IsNarratorSpec("win+ctrl+return"));
            Assert.True(Keybinds.IsNarratorSpec("^#NumpadEnter"));
            Assert.True(Keybinds.IsNarratorSpec("^#Enter"));
            Assert.False(Keybinds.IsNarratorSpec("ctrl+alt+win+f"));
            Assert.False(Keybinds.IsNarratorSpec("ctrl+alt+enter"));
            Assert.False(Keybinds.IsNarratorSpec("ctrl+win+kp6"));
            Assert.False(Keybinds.IsNarratorSpec("not a bind"));
        }

        [Fact]
        public void ResolveRejectsNarratorOverride()
        {
            var result = Keybinds.Resolve(new Dictionary<string, string>
            {
                ["sem-search"] = "ctrl+win+kpenter",
                ["next"] = "^#NumpadEnter",
            });
            Assert.Equal("win+/ f",
                result.Binds.Single(b => b.Slug == "sem-search").Display);
            Assert.Equal("ctrl+win+kp6",
                result.Binds.Single(b => b.Slug == "next").Display);
            Assert.Equal(2, result.Errors.Count);
            Assert.DoesNotContain(result.Binds,
                b => Keybinds.IsNarratorCombo(b.Modifiers, b.VirtualKey));
        }

        [Fact]
        public void StripRetiredBindsMigration()
        {
            var ini = IniDocument.Parse(
                "[keys]\nsearch=ctrl+win+kpenter\n" +
                "sem-search=^#NumpadEnter\nnext=ctrl+alt+n\n" +
                "toggle=ctrl+win+enter\n[ui]\nanchor=top-left\n");
            var notes = Keybinds.StripRetiredBinds(ini);
            Assert.Equal(3, notes.Count);
            var values = ini.SectionValues("keys");
            Assert.False(values.ContainsKey("search"));
            Assert.False(values.ContainsKey("sem-search"));
            Assert.False(values.ContainsKey("toggle"));
            Assert.Equal("ctrl+alt+n", values["next"]);
            Assert.Equal("top-left", ini.Get("ui", "anchor"));
            // idempotent
            Assert.Empty(Keybinds.StripRetiredBinds(ini));
        }

        [Fact]
        public void StripRetiredBindsMovesCustomSearch()
        {
            var ini = IniDocument.Parse(
                "[keys]\nsearch=ctrl+alt+s\n");
            var notes = Keybinds.StripRetiredBinds(ini);
            Assert.Single(notes);
            var values = ini.SectionValues("keys");
            Assert.False(values.ContainsKey("search"));
            Assert.Equal("ctrl+alt+s", values["sem-search"]);
        }

        [Fact]
        public void DefaultsHaveUniqueCombos()
        {
            // plain chords unique by combo; modal binds
            // share the root step by design and are
            // unique by full sequence instead.
            var combos = Keybinds.Defaults
                .Where(d => !ModalKind.IsPrefix(d.Kind) &&
                    !Keybinds.IsSequence(d.Display))
                .Select(d => ((int)d.Modifiers, d.VirtualKey)).ToList();
            Assert.Equal(combos.Count, combos.Distinct().Count());
            var sequences = Keybinds.Defaults
                .Where(d => ModalKind.IsPrefix(d.Kind) ||
                    Keybinds.IsSequence(d.Display))
                .Select(d => d.Display).ToList();
            Assert.Equal(sequences.Count,
                sequences.Distinct().Count());
        }

        [Fact]
        public void ParseHuman()
        {
            Assert.True(Keybinds.TryParse("ctrl+win+kp6", out var mods, out var vk, out var disp));
            Assert.Equal(HotkeyModifiers.Ctrl | HotkeyModifiers.Win, mods);
            Assert.Equal(0x66, vk); // VK_NUMPAD6
            Assert.Equal("ctrl+win+kp6", disp);

            Assert.True(Keybinds.TryParse("Ctrl+Alt+Super+F", out mods, out vk, out disp));
            Assert.Equal("ctrl+alt+win+f", disp);
            Assert.Equal('F', vk);

            Assert.True(Keybinds.TryParse("ctrl+alt+/", out _, out vk, out _));
            Assert.Equal(0xBF, vk); // VK_OEM_2

            Assert.True(Keybinds.TryParse("ctrl+win+kp+", out _, out vk, out disp));
            Assert.Equal(0x6B, vk); // VK_ADD
            Assert.Equal("ctrl+win+kp+", disp);
        }

        [Fact]
        public void ParseLegacyAhk()
        {
            Assert.True(Keybinds.TryParse("^#Numpad6", out var mods, out var vk, out var disp));
            Assert.Equal(HotkeyModifiers.Ctrl | HotkeyModifiers.Win, mods);
            Assert.Equal(0x66, vk);
            Assert.Equal("ctrl+win+kp6", disp);

            Assert.True(Keybinds.TryParse("^!#Space", out _, out vk, out disp));
            Assert.Equal(0x20, vk);
            Assert.Equal("ctrl+alt+win+space", disp);

            Assert.True(Keybinds.TryParse("^!/", out _, out vk, out disp));
            Assert.Equal("ctrl+alt+/", disp);

            Assert.True(Keybinds.TryParse("^!NumpadDot", out _, out vk, out disp));
            Assert.Equal(0x6E, vk);
            Assert.Equal("ctrl+alt+kp.", disp);
        }

        [Fact]
        public void ParseModifierOnlyChords()
        {
            // win+alt (oz dec 15 2026): terminal key is itself
            // a modifier; held set is win, virtual key VK_MENU
            Assert.True(Keybinds.TryParse("win+alt",
                out var mods, out var vk, out var disp));
            Assert.Equal(HotkeyModifiers.Win, mods);
            Assert.Equal(0x12, vk); // VK_MENU
            Assert.Equal("win+alt", disp);
            Assert.True(Keybinds.TryParse("super+alt",
                out mods, out vk, out disp));
            Assert.Equal("win+alt", disp);
            // reverse spelling is the same physical chord from
            // the other press order, represented distinctly
            Assert.True(Keybinds.TryParse("alt+win",
                out mods, out vk, out disp));
            Assert.Equal(HotkeyModifiers.Alt, mods);
            Assert.Equal(0x5B, vk); // VK_LWIN
            Assert.Equal("alt+win", disp);
            // same modifier twice is not a chord; bare modifier
            // is not a bind
            Assert.False(Keybinds.TryParse("win+win",
                out _, out _, out _));
            Assert.False(Keybinds.TryParse("alt+alt",
                out _, out _, out _));
            Assert.False(Keybinds.TryParse("ctrl+alt+alt",
                out _, out _, out _));
            Assert.False(Keybinds.TryParse("alt",
                out _, out _, out _));
        }

        [Fact]
        public void RegistrationCombosCoverPressOrder()
        {
            // router-prompt is double-alt since oz dec 16
            // 2026 ~00:47 cst: no RegisterHotKey combos, the
            // passive hook lane owns it
            var prompt = Keybinds.Defaults.Single(
                b => b.Slug == "router-prompt");
            Assert.Equal("double-alt", prompt.Display);
            Assert.True(prompt.DoubleTap);
            Assert.Empty(Keybinds.RegistrationCombos(prompt));
            // win+alt as an override still expands press order
            Assert.True(Keybinds.TryParse("win+alt",
                out var waMods, out var waVk, out var waDisp));
            var combos = Keybinds.RegistrationCombos(
                new KeybindDef
                {
                    Slug = "x", Action = "prompt",
                    Display = waDisp, Modifiers = waMods,
                    VirtualKey = waVk,
                });
            // win-then-alt, alt-then-left-win, alt-then-right-win
            Assert.Equal(3, combos.Count);
            Assert.Contains((HotkeyModifiers.Win, 0x12), combos);
            Assert.Contains((HotkeyModifiers.Alt, 0x5B), combos);
            Assert.Contains((HotkeyModifiers.Alt, 0x5C), combos);
            // ordinary binds expand to exactly themselves
            var palette = Keybinds.Defaults.Single(
                b => b.Slug == "router-palette");
            var single = Keybinds.RegistrationCombos(palette);
            Assert.Single(single);
            Assert.Equal((HotkeyModifiers.Ctrl |
                HotkeyModifiers.Alt | HotkeyModifiers.Win, 0xBF),
                single[0]); // ctrl+alt+win+/ (oz dec 15 ~19:27)
            // alt+win spelling covers the same three registrations
            Assert.True(Keybinds.TryParse("alt+win",
                out var mods, out var vk, out var disp));
            var reverse = Keybinds.RegistrationCombos(
                new KeybindDef
                {
                    Slug = "x", Action = "prompt",
                    Display = disp, Modifiers = mods,
                    VirtualKey = vk,
                });
            Assert.Equal(
                combos.OrderBy(c => c.VirtualKey).ToList(),
                reverse.OrderBy(c => c.VirtualKey).ToList());
        }

        [Fact]
        public void ParseRejectsBareAndBogus()
        {
            Assert.False(Keybinds.TryParse("f", out _, out _, out _));       // no modifier
            Assert.False(Keybinds.TryParse("ctrl+banana", out _, out _, out _));
            Assert.False(Keybinds.TryParse("", out _, out _, out _));
            Assert.False(Keybinds.TryParse(null, out _, out _, out _));
            Assert.False(Keybinds.TryParse("ctrl+", out _, out _, out _));
        }

        [Fact]
        public void ResolveAppliesOverridesAndReportsBadOnes()
        {
            var result = Keybinds.Resolve(new Dictionary<string, string>
            {
                ["next"] = "ctrl+alt+n",
                ["toggle"] = "not a bind",
            });
            var next = result.Binds.Single(b => b.Slug == "next");
            Assert.Equal("ctrl+alt+n", next.Display);
            var toggle = result.Binds.Single(b => b.Slug == "toggle");
            Assert.Equal("ctrl+win+kp5", toggle.Display); // default kept
            Assert.Single(result.Errors);
            Assert.Equal(Keybinds.Defaults.Count, result.Binds.Count);
        }
    }

    public class ConfigTests
    {
        [Theory]
        [InlineData("", "", "https://tunes.casuconsulto.click", "https://api.casuconsulto.click/player")]
        [InlineData("https://api.example/player", "", "https://api.example", "https://api.example/player")]
        [InlineData("https://example.com/api", "", "https://example.com", "https://example.com/api/player")]
        [InlineData("https://example.com", "", "https://example.com", "https://example.com/api/player")]
        [InlineData("", "https://tunes.example", "https://tunes.example", "https://tunes.example/api/player")]
        [InlineData("https://api.example/player/", "https://tunes.example/",
            "https://tunes.example", "https://api.example/player")]
        public void DeriveBasesCases(string apiBase, string playerBase, string web, string api)
        {
            var (w, a) = ConfigResolver.DeriveBases(apiBase, playerBase);
            Assert.Equal(web, w);
            Assert.Equal(api, a);
        }

        [Fact]
        public void ResolveFromIniAndEnv()
        {
            var ini = IniDocument.Parse(
                "[config]\ncontrol_port=12345\ncache_dir=cache\n" +
                "[auth]\ntoken=tok\n" +
                "[ui]\nanchor=top-left\naccent=#ff2ec4\nidle_opacity=128\n" +
                "[audio]\ncrossfade_on=1\ncrossfade_secs=6.5\n" +
                "[keybinds]\nnext=ctrl+alt+n\n");
            var cfg = ConfigResolver.Resolve(ini, "/base", _ => null);
            Assert.Equal(12345, cfg.ControlPort);
            Assert.Equal("tok", cfg.Token);
            Assert.Equal("top-left", cfg.Anchor);
            Assert.Equal(128, cfg.IdleOpacity);
            Assert.True(cfg.CrossfadeOn);
            Assert.Equal(6.5, cfg.CrossfadeSecs);
            Assert.Equal("ctrl+alt+n", cfg.KeybindOverrides["next"]);
            Assert.EndsWith("cache", cfg.CacheDir);

            Assert.False(cfg.ShowDebug);
            var cfgDbg = ConfigResolver.Resolve(
                IniDocument.Parse("[ui]\nshow_debug=true\n"),
                "/base", _ => null);
            Assert.True(cfgDbg.ShowDebug);

            // env wins over ini
            var cfg2 = ConfigResolver.Resolve(ini, "/base",
                name => name == "LAPLAYA_CONTROL_PORT" ? "9999" : null);
            Assert.Equal(9999, cfg2.ControlPort);
        }

        [Fact]
        public void ResolveDefaults()
        {
            var cfg = ConfigResolver.Resolve(IniDocument.Parse(""), "/base", _ => null);
            Assert.Equal(47831, cfg.ControlPort);
            Assert.Equal("bottom-right", cfg.Anchor);
            // [ui] accent/theme are la.themes claim
            // (step 6): core config carries neither
            Assert.Equal("https://api.casuconsulto.click/player", cfg.Api);
            Assert.True(cfg.AutolaunchDaemon);
            Assert.Equal("/base", cfg.CacheDir);
            // enter sends, no send button; caret gap
            // small terminal-like (oz dec 16 23:06 cst)
            Assert.False(cfg.ComposerShowSendButton);
            Assert.Equal(2, cfg.CaretGapPx);
            // debug info hidden unless requested
            // (oz dec 16 23:37 cst)
            Assert.False(cfg.ShowDebug);
        }
    }
}
