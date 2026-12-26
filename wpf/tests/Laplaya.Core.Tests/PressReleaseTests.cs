using System.Collections.Generic;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // hold binds (oz dec 25 2026): press/release raw
    // edges, swallow, repeat suppression, exact modifier
    // gate, conditional esc, synthetic release.
    public sealed class PressReleaseTests
    {
        private static KeybindDef Caps() => new KeybindDef
        {
            Slug = "logos.dictate",
            Action = "logos-dictate",
            Label = "dictate",
            Display = "hold-capslock",
            Modifiers = HotkeyModifiers.None,
            VirtualKey = 0x14,
            Hold = true,
        };

        [Fact]
        public void ParseHoldSpecs()
        {
            Assert.True(Keybinds.TryParse("hold-capslock",
                out var mods, out var vk, out var display,
                out var dbl, out var hold));
            Assert.Equal(HotkeyModifiers.None, mods);
            Assert.Equal(0x14, vk);
            Assert.Equal("hold-capslock", display);
            Assert.False(dbl);
            Assert.True(hold);
            Assert.True(Keybinds.TryParse(
                "ctrl+hold-capslock", out mods, out vk,
                out display, out dbl, out hold));
            Assert.Equal(HotkeyModifiers.Ctrl, mods);
            Assert.Equal("ctrl+hold-capslock", display);
            Assert.True(hold);
        }

        [Fact]
        public void RawEdgesSwallowRepeatSuppressed()
        {
            var d = new PressReleaseDetector(
                new[] { Caps() });
            var down = d.Feed(0x14, true, 1000);
            Assert.True(down.Swallow);
            Assert.Equal(new[] { "logos-dictate" },
                down.Dispatch);
            // auto-repeat: swallowed, silent
            var repeat = d.Feed(0x14, true, 1100);
            Assert.True(repeat.Swallow);
            Assert.Empty(repeat.Dispatch);
            var up = d.Feed(0x14, false, 1500);
            Assert.True(up.Swallow);
            Assert.Equal(new[] { "logos-dictate-release" },
                up.Dispatch);
            // double-tap raw edges: second tap dispatches
            // again, gesture timing is consumer-side
            Assert.Equal(new[] { "logos-dictate" },
                d.Feed(0x14, true, 1600).Dispatch);
            Assert.Equal(new[] { "logos-dictate-release" },
                d.Feed(0x14, false, 1700).Dispatch);
        }

        [Fact]
        public void ModifierMismatchPassesThrough()
        {
            var d = new PressReleaseDetector(
                new[] { Caps() });
            d.Feed(0x11, true, 1000); // ctrl
            var caps = d.Feed(0x14, true, 1010);
            Assert.False(caps.Swallow);
            Assert.Empty(caps.Dispatch);
            var up = d.Feed(0x14, false, 1100);
            Assert.False(up.Swallow);
            Assert.Empty(up.Dispatch);
        }

        [Fact]
        public void EscConditionalOnHoldAndArm()
        {
            var d = new PressReleaseDetector(
                new[] { Caps() });
            // unarmed, caps up: esc passes
            var esc = d.Feed(0x1B, true, 1000);
            Assert.False(esc.Swallow);
            d.Feed(0x1B, false, 1050);
            // caps down: esc swallowed + dispatched
            d.Feed(0x14, true, 1100);
            esc = d.Feed(0x1B, true, 1200);
            Assert.True(esc.Swallow);
            Assert.Equal(new[] { "logos-dictate-esc" },
                esc.Dispatch);
            Assert.True(d.Feed(0x1B, true, 1250).Swallow);
            Assert.True(d.Feed(0x1B, false, 1300).Swallow);
            d.Feed(0x14, false, 1400);
            // consumer-armed (take running, caps up)
            Assert.True(d.SetEscArmed(
                "logos.dictate", true));
            esc = d.Feed(0x1B, true, 1500);
            Assert.True(esc.Swallow);
            Assert.Equal(new[] { "logos-dictate-esc" },
                esc.Dispatch);
            d.Feed(0x1B, false, 1550);
            Assert.True(d.SetEscArmed(
                "logos.dictate", false));
            Assert.False(d.Feed(0x1B, true, 1600).Swallow);
            Assert.False(d.SetEscArmed("nope", true));
        }

        [Fact]
        public void EnterConditionalOnConsumerArmOnly()
        {
            var d = new PressReleaseDetector(
                new[] { Caps() });
            // unarmed: enter passes untouched
            var enter = d.Feed(0x0D, true, 1000);
            Assert.False(enter.Swallow);
            Assert.Empty(enter.Dispatch);
            d.Feed(0x0D, false, 1050);
            // caps down alone never arms enter (unlike
            // esc): gesture pending eats no enter
            d.Feed(0x14, true, 1100);
            enter = d.Feed(0x0D, true, 1200);
            Assert.False(enter.Swallow);
            Assert.Empty(enter.Dispatch);
            d.Feed(0x0D, false, 1250);
            d.Feed(0x14, false, 1300);
            // consumer-armed (take recording): bare
            // enter swallowed + dispatched once, repeat
            // and release swallowed silent
            Assert.True(d.SetEnterArmed(
                "logos.dictate", true));
            enter = d.Feed(0x0D, true, 1400);
            Assert.True(enter.Swallow);
            Assert.Equal(new[] { "logos-dictate-enter" },
                enter.Dispatch);
            var repeat = d.Feed(0x0D, true, 1450);
            Assert.True(repeat.Swallow);
            Assert.Empty(repeat.Dispatch);
            Assert.True(d.Feed(0x0D, false, 1500).Swallow);
            // modified enter passes even while armed,
            // and releasing the modifier mid-press
            // never turns it into a dispatch
            d.Feed(0x10, true, 1600); // shift
            enter = d.Feed(0x0D, true, 1610);
            Assert.False(enter.Swallow);
            Assert.Empty(enter.Dispatch);
            d.Feed(0x10, false, 1650);
            enter = d.Feed(0x0D, true, 1660); // repeat
            Assert.False(enter.Swallow);
            Assert.Empty(enter.Dispatch);
            Assert.False(d.Feed(0x0D, false, 1700).Swallow);
            // disarm: enter is the user's again
            Assert.True(d.SetEnterArmed(
                "logos.dictate", false));
            Assert.False(d.Feed(0x0D, true, 1800).Swallow);
            d.Feed(0x0D, false, 1850);
            Assert.False(d.SetEnterArmed("nope", true));
        }

        [Fact]
        public void ReleaseAllSynthetic()
        {
            var d = new PressReleaseDetector(
                new[] { Caps() });
            Assert.Empty(d.ReleaseAll());
            d.Feed(0x14, true, 1000);
            Assert.True(d.AnyDown);
            Assert.Equal(
                new[] { "logos-dictate-release" },
                d.ReleaseAll());
            Assert.False(d.AnyDown);
            // real release after synthetic: passes, silent
            var up = d.Feed(0x14, false, 1100);
            Assert.False(up.Swallow);
            Assert.Empty(up.Dispatch);
        }

        [Fact]
        public void ResolveHoldDuplicateAndOverlapNamed()
        {
            var extra = new[]
            {
                new KeybindDef
                {
                    Slug = "logos.dictate",
                    Action = "logos-dictate",
                    Label = "dictate", Display = "",
                },
                new KeybindDef
                {
                    Slug = "other.hold",
                    Action = "other-hold",
                    Label = "other", Display = "",
                },
            };
            var overrides = new Dictionary<string, string>
            {
                ["logos.dictate"] = "hold-capslock",
                ["other.hold"] = "hold-capslock",
            };
            var result = Keybinds.Resolve(overrides, extra);
            Assert.Single(result.Binds,
                b => b.Hold);
            Assert.Contains(result.Errors,
                e => e.Contains("duplicates"));
        }

        [Fact]
        public void CaptureBareHoldCommitsHoldSpec()
        {
            var s = new KeyCaptureSession(350);
            s.Feed(0x14, true, 1000);
            var r = s.Feed(0x14, false, 1600);
            Assert.Equal(CaptureOutcome.Captured,
                r.Outcome);
            Assert.Equal("hold-capslock", r.Spec);
        }

        [Fact]
        public void IniSectionMigration()
        {
            var ini = IniDocument.Parse(
                "[keybinds]\nnext=ctrl+alt+n\n" +
                "double_tap_ms=400\n[keys]\n" +
                "next=ctrl+alt+m\n");
            var notes = Keybinds.MigrateIniSection(ini);
            Assert.Equal(2, notes.Count);
            var keys = ini.SectionValues("keys");
            Assert.Equal("ctrl+alt+m", keys["next"]);
            Assert.Equal("400", keys["double_tap_ms"]);
            Assert.Empty(ini.SectionValues("keybinds"));
            Assert.Empty(Keybinds.MigrateIniSection(ini));
        }
    }
}
