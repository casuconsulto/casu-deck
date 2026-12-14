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
            Assert.Equal("ctrl+alt+win+space", bySlug["sem-toggle"]);
            Assert.Equal("ctrl+alt+win+left", bySlug["sem-previous"]);
            Assert.Equal("ctrl+alt+win+right", bySlug["sem-next"]);
            Assert.Equal("ctrl+alt+win+up", bySlug["sem-volume-up"]);
            Assert.Equal("ctrl+alt+win+down", bySlug["sem-volume-down"]);
            Assert.Equal("ctrl+alt+win+m", bySlug["sem-mute"]);
            Assert.Equal("ctrl+alt+win+f", bySlug["sem-search"]);
            Assert.Equal("ctrl+alt+win+h", bySlug["sem-bar"]);
            Assert.Equal("ctrl+alt+win+p", bySlug["sem-daemon"]);
            Assert.Equal("ctrl+alt+win+x", bySlug["sem-kill"]);
        }

        [Fact]
        public void NoDefaultIsNarratorCombo()
        {
            // ctrl+win+enter is windows narrator; kpenter is the
            // same VK_RETURN, so no default may use it. search is
            // ctrl+alt+win+f only, kill is ctrl+alt+win+x.
            Assert.DoesNotContain(Keybinds.Defaults,
                d => Keybinds.IsNarratorCombo(d.Modifiers, d.VirtualKey));
            var search = Keybinds.Defaults.Where(d => d.Action == "search").ToList();
            Assert.Single(search);
            Assert.Equal("ctrl+alt+win+f", search[0].Display);
            var kill = Keybinds.Defaults.Single(d => d.Action == "kill");
            Assert.Equal("ctrl+alt+win+x", kill.Display);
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
            Assert.Equal("ctrl+alt+win+f",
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
                "[keybinds]\nsearch=ctrl+win+kpenter\n" +
                "sem-search=^#NumpadEnter\nnext=ctrl+alt+n\n" +
                "toggle=ctrl+win+enter\n[ui]\nanchor=top-left\n");
            var notes = Keybinds.StripRetiredBinds(ini);
            Assert.Equal(3, notes.Count);
            var values = ini.SectionValues("keybinds");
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
                "[keybinds]\nsearch=ctrl+alt+s\n");
            var notes = Keybinds.StripRetiredBinds(ini);
            Assert.Single(notes);
            var values = ini.SectionValues("keybinds");
            Assert.False(values.ContainsKey("search"));
            Assert.Equal("ctrl+alt+s", values["sem-search"]);
        }

        [Fact]
        public void DefaultsHaveUniqueCombos()
        {
            var combos = Keybinds.Defaults
                .Select(d => ((int)d.Modifiers, d.VirtualKey)).ToList();
            Assert.Equal(combos.Count, combos.Distinct().Count());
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
            Assert.Equal("#ff2ec4", cfg.Accent);
            Assert.Equal(128, cfg.IdleOpacity);
            Assert.True(cfg.CrossfadeOn);
            Assert.Equal(6.5, cfg.CrossfadeSecs);
            Assert.Equal("ctrl+alt+n", cfg.KeybindOverrides["next"]);
            Assert.EndsWith("cache", cfg.CacheDir);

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
            Assert.Equal("#7cfc9a", cfg.Accent);
            Assert.Equal("https://api.casuconsulto.click/player", cfg.Api);
            Assert.True(cfg.AutolaunchDaemon);
            Assert.Equal("/base", cfg.CacheDir);
        }
    }
}
