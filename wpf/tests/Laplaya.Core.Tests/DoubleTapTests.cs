using System.Collections.Generic;
using System.Linq;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // double-tap binds (oz dec 16 2026 ~00:47 cst): prompt
    // is double-alt, double-tap is a general bind type.
    public class DoubleTapTests
    {
        private const int Alt = 0x12;
        private const int LAlt = 0xA4;
        private const int Ctrl = 0x11;
        private const int F = 0x46;

        private static KeybindDef Bind(string spec, string slug = "x")
        {
            Assert.True(Keybinds.TryParse(spec, out var mods,
                out var vk, out var disp, out var dt));
            return new KeybindDef
            {
                Slug = slug, Action = "prompt", Display = disp,
                Modifiers = mods, VirtualKey = vk, DoubleTap = dt,
            };
        }

        [Fact]
        public void ParseDoubleTapSpecs()
        {
            Assert.True(Keybinds.TryParse("double-alt",
                out var mods, out var vk, out var disp, out var dt));
            Assert.True(dt);
            Assert.Equal(HotkeyModifiers.None, mods);
            Assert.Equal(Alt, vk);
            Assert.Equal("double-alt", disp);

            Assert.True(Keybinds.TryParse("double-ctrl",
                out mods, out vk, out disp, out dt));
            Assert.Equal("double-ctrl", disp);
            Assert.Equal(Ctrl, vk);

            Assert.True(Keybinds.TryParse("ctrl+double-f",
                out mods, out vk, out disp, out dt));
            Assert.True(dt);
            Assert.Equal(HotkeyModifiers.Ctrl, mods);
            Assert.Equal(F, vk);
            Assert.Equal("ctrl+double-f", disp);

            // bare double non-modifier is allowed (passive
            // hook, keys still type); bare ordinary is not
            Assert.True(Keybinds.TryParse("double-f",
                out _, out _, out disp, out dt));
            Assert.Equal("double-f", disp);
            Assert.False(Keybinds.TryParse("f", out _, out _, out _));

            // held set cannot contain the tapped modifier
            Assert.False(Keybinds.TryParse("alt+double-alt",
                out _, out _, out _, out _));
            Assert.False(Keybinds.TryParse("double-banana",
                out _, out _, out _, out _));
            Assert.False(Keybinds.TryParse("double-",
                out _, out _, out _, out _));

            // ordinary chord parse reports not-double
            Assert.True(Keybinds.TryParse("win+alt",
                out _, out _, out disp, out dt));
            Assert.False(dt);
            Assert.Equal("win+alt", disp);
        }

        [Fact]
        public void PromptDefaultIsDoubleAlt()
        {
            var prompt = Keybinds.Defaults.Single(
                b => b.Slug == "router-prompt");
            Assert.Equal("double-alt", prompt.Display);
            Assert.True(prompt.DoubleTap);
            Assert.Empty(Keybinds.RegistrationCombos(prompt));
            // exactly one default double-tap bind, no conflicts
            var resolved = Keybinds.Resolve(null);
            Assert.Empty(resolved.Errors);
            Assert.Single(resolved.Binds, b => b.DoubleTap);
        }

        [Fact]
        public void DetectorFiresOnSecondPressWithinWindow()
        {
            var d = new DoubleTapDetector(
                new[] { Bind("double-alt") }, 350);
            Assert.Empty(d.Feed(Alt, true, 1000));
            Assert.Empty(d.Feed(Alt, false, 1080));
            var fired = d.Feed(Alt, true, 1300); // 220ms gap
            Assert.Single(fired);
            Assert.Equal("prompt", fired[0].Action);
            // release of the consumed press does not re-arm;
            // a third tap alone does not fire, fourth does
            Assert.Empty(d.Feed(Alt, false, 1380));
            Assert.Empty(d.Feed(Alt, true, 1500));
            Assert.Empty(d.Feed(Alt, false, 1560));
            Assert.Single(d.Feed(Alt, true, 1700));
        }

        [Fact]
        public void DetectorWindowAndHoldAndChordCancel()
        {
            var d = new DoubleTapDetector(
                new[] { Bind("double-alt") }, 350);
            // gap too wide
            d.Feed(Alt, true, 0); d.Feed(Alt, false, 80);
            Assert.Empty(d.Feed(Alt, true, 600));
            d.Feed(Alt, false, 680);
            // long hold is not a tap
            d.Feed(Alt, true, 1000); d.Feed(Alt, false, 1600);
            Assert.Empty(d.Feed(Alt, true, 1700));
            d.Feed(Alt, false, 1780);
            // alt+f chord use cancels the candidate
            d.Feed(Alt, true, 2000);
            d.Feed(F, true, 2050);
            d.Feed(F, false, 2100);
            d.Feed(Alt, false, 2150);
            Assert.Empty(d.Feed(Alt, true, 2250));
            d.Feed(Alt, false, 2330);
            // another key between taps spends the first tap
            d.Feed(Alt, true, 3000); d.Feed(Alt, false, 3080);
            d.Feed(F, true, 3150); d.Feed(F, false, 3200);
            Assert.Empty(d.Feed(Alt, true, 3300));
        }

        [Fact]
        public void DetectorLeftRightAndHeldSet()
        {
            // left-alt taps count as alt
            var d = new DoubleTapDetector(
                new[] { Bind("double-alt") }, 350);
            d.Feed(LAlt, true, 0); d.Feed(LAlt, false, 80);
            Assert.Single(d.Feed(LAlt, true, 200));

            // ctrl+double-f requires ctrl held for both taps;
            // bare double-f must not fire while ctrl is held
            var d2 = new DoubleTapDetector(new[]
            {
                Bind("ctrl+double-f", "a"),
                Bind("double-f", "b"),
            }, 350);
            d2.Feed(Ctrl, true, 0);
            d2.Feed(F, true, 50); d2.Feed(F, false, 120);
            var fired = d2.Feed(F, true, 250);
            Assert.Single(fired);
            Assert.Equal("a", fired[0].Slug);
            d2.Feed(F, false, 320);
            d2.Feed(Ctrl, false, 400);
            // now bare
            d2.Feed(F, true, 1000); d2.Feed(F, false, 1080);
            fired = d2.Feed(F, true, 1200);
            Assert.Single(fired);
            Assert.Equal("b", fired[0].Slug);
        }

        [Fact]
        public void DetectorAutoRepeatIgnored()
        {
            var d = new DoubleTapDetector(
                new[] { Bind("double-alt") }, 350);
            d.Feed(Alt, true, 0);
            Assert.Empty(d.Feed(Alt, true, 50)); // repeat
            d.Feed(Alt, false, 100);
            Assert.Single(d.Feed(Alt, true, 200));
        }

        [Fact]
        public void ResolveDoubleTapConflicts()
        {
            // duplicate double-tap spec: first kept, rest
            // dropped + named
            var dup = Keybinds.Resolve(new Dictionary<string, string>
            {
                ["sem-palette"] = "double-alt",
            });
            Assert.Contains(dup.Errors,
                e => e.Contains("duplicates"));
            Assert.Single(dup.Binds,
                b => b.Display == "double-alt");
            Assert.Equal("router-prompt", dup.Binds.Single(
                b => b.Display == "double-alt").Slug);

            // chord overlapping a double-tap: kept, named
            var overlap = Keybinds.Resolve(
                new Dictionary<string, string>
                {
                    ["sem-search"] = "ctrl+f",
                    ["router-prompt"] = "ctrl+double-f",
                });
            Assert.Contains(overlap.Errors,
                e => e.Contains("both will fire"));
            Assert.Contains(overlap.Binds,
                b => b.Display == "ctrl+double-f");
            Assert.Contains(overlap.Binds,
                b => b.Display == "ctrl+f");

            // win+alt override keeps exact meaning (not
            // silently converted to double-alt)
            var legacy = Keybinds.Resolve(
                new Dictionary<string, string>
                {
                    ["router-prompt"] = "win+alt",
                });
            var prompt = legacy.Binds.Single(
                b => b.Slug == "router-prompt");
            Assert.Equal("win+alt", prompt.Display);
            Assert.False(prompt.DoubleTap);
        }

        [Fact]
        public void DoubleTapMsConfig()
        {
            var ini = IniDocument.Parse(
                "[keybinds]\ndouble_tap_ms=500\n");
            var cfg = ConfigResolver.Resolve(ini, "/tmp",
                _ => null);
            Assert.Equal(500, cfg.DoubleTapMs);
            // clamped
            ini = IniDocument.Parse(
                "[keybinds]\ndouble_tap_ms=5000\n");
            cfg = ConfigResolver.Resolve(ini, "/tmp", _ => null);
            Assert.Equal(DoubleTapDetector.MaxWindowMs,
                cfg.DoubleTapMs);
            // env wins
            cfg = ConfigResolver.Resolve(ini, "/tmp",
                name => name == "LAPLAYA_DOUBLE_TAP_MS"
                    ? "200" : null);
            Assert.Equal(200, cfg.DoubleTapMs);
            // default
            cfg = ConfigResolver.Resolve(
                IniDocument.Parse(""), "/tmp", _ => null);
            Assert.Equal(DoubleTapDetector.DefaultWindowMs,
                cfg.DoubleTapMs);
            // double_tap_ms in overrides is not a slug error
            var resolved = Keybinds.Resolve(
                new Dictionary<string, string>
                {
                    ["double_tap_ms"] = "500",
                });
            Assert.Empty(resolved.Errors);
        }
    }
}
