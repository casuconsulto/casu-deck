using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // options registry mechanism (oz dec 16
    // 2026): validation, pattern defs, excluded
    // families. ini.example parity over static +
    // module-declared sections lives in
    // Laplaya.Wpf.Tests DeclaredModuleSettingsTests
    // (step 8: claimed sections leave this
    // registry, and core tests cannot reference
    // module assemblies to register them).
    public class OptionsRegistryTests
    {
        [Fact]
        public void EditorAndCaretDefsPresent()
        {
            var editor = OptionsRegistry.Find("ui",
                "editor_mode");
            Assert.NotNull(editor);
            Assert.Equal(OptionKind.Enum, editor!.Kind);
            Assert.Equal(
                new[] { "plain", "readline", "vim" },
                editor.Choices);
            Assert.Equal("readline", editor.Default);
            Assert.Equal(OptionApply.Live, editor.Apply);

            var caret = OptionsRegistry.Find("ui",
                "caret_style");
            Assert.NotNull(caret);
            Assert.Contains("halfblock", caret!.Choices);
            Assert.Contains("underscore", caret.Choices);
            Assert.Contains("block", caret.Choices);
            Assert.Contains("bar", caret.Choices);

            var gap = OptionsRegistry.Find("ui",
                "caret_gap_px");
            Assert.NotNull(gap);
            Assert.Equal(OptionKind.Double, gap!.Kind);
            Assert.Equal(0, gap.Min);
            Assert.Equal(24, gap.Max);
        }

        [Fact]
        public void PatternDefsAndExcludedFamilies()
        {
            // approval pattern defs cover concrete rules
            var policy = OptionsRegistry.Find("approval",
                "policy.hub.lifecycle");
            Assert.NotNull(policy);
            Assert.Equal("policy.*", policy!.Key);
            Assert.Equal(OptionKind.Text, policy.Kind);
            var surface = OptionsRegistry.Find("approval",
                "surface_policy.default");
            Assert.NotNull(surface);
            Assert.Equal("surface_policy.*", surface!.Key);
            // exact def beats the keybinds slug pattern
            var tap = OptionsRegistry.Find("keys",
                "double_tap_ms");
            Assert.NotNull(tap);
            Assert.Equal(OptionKind.Int, tap!.Kind);
            // written/state families are excluded, with
            // reasons, not silently absent
            Assert.True(OptionsRegistry.IsCovered(
                "windows", "topmost.options"));
            Assert.True(OptionsRegistry.IsCovered(
                "views", "some-view.w"));
            Assert.True(OptionsRegistry.IsCovered(
                "keys", "sem-approve"));
            Assert.Contains(OptionsRegistry.Excluded,
                e => e.Section == "audio" &&
                     e.Key == "eq_json" &&
                     e.Reason.Length > 0);
            Assert.All(OptionsRegistry.Excluded,
                e => Assert.False(
                    string.IsNullOrWhiteSpace(e.Reason)));
            // a made-up key is not covered
            Assert.False(OptionsRegistry.IsCovered(
                "ui", "no_such_knob"));
            Assert.Null(OptionsRegistry.Find(
                "approval", "policy."));
        }

        [Fact]
        public void NoDuplicatesAndDefaultsValidate()
        {
            var seen = new HashSet<string>();
            foreach (var def in OptionsRegistry.All)
            {
                Assert.True(seen.Add(
                        def.Section + "/" + def.Key),
                    "duplicate def " + def.Section + "/" +
                    def.Key);
                Assert.False(string.IsNullOrWhiteSpace(
                    def.Label));
                Assert.False(string.IsNullOrWhiteSpace(
                    def.Group));
                Assert.False(string.IsNullOrWhiteSpace(
                    def.Help));
                if (def.Kind == OptionKind.Enum)
                    Assert.NotEmpty(def.Choices);
                Assert.True(OptionsRegistry.TryValidate(
                        def, def.Default, out var norm,
                        out var err),
                    def.Section + "/" + def.Key +
                    " default '" + def.Default +
                    "' invalid: " + err);
                Assert.Equal(def.Default, norm);
            }
            Assert.Contains("editor",
                OptionsRegistry.Groups);
            Assert.Contains("approvals",
                OptionsRegistry.Groups);
            Assert.Equal(
                OptionsRegistry.Groups.Count,
                OptionsRegistry.Groups.Distinct().Count());
        }

        [Fact]
        public void ValidateBool()
        {
            var def = OptionsRegistry.Find("ui", "fade")!;
            Assert.True(OptionsRegistry.TryValidate(def,
                "1", out var n1, out _));
            Assert.Equal("true", n1);
            Assert.True(OptionsRegistry.TryValidate(def,
                " TRUE ", out var n2, out _));
            Assert.Equal("true", n2);
            Assert.True(OptionsRegistry.TryValidate(def,
                "0", out var n3, out _));
            Assert.Equal("false", n3);
            Assert.True(OptionsRegistry.TryValidate(def,
                "false", out var n4, out _));
            Assert.Equal("false", n4);
            Assert.False(OptionsRegistry.TryValidate(def,
                "yes", out _, out var err));
            Assert.NotEqual("", err);
            Assert.False(OptionsRegistry.TryValidate(def,
                "", out _, out _));
        }

        [Fact]
        public void ValidateIntAndDoubleRanges()
        {
            var strip = OptionsRegistry.Find("ui",
                "strip_width")!;
            Assert.True(OptionsRegistry.TryValidate(strip,
                "88", out var n, out _));
            Assert.Equal("88", n);
            Assert.False(OptionsRegistry.TryValidate(strip,
                "63", out _, out var err));
            Assert.Contains("64", err);
            Assert.False(OptionsRegistry.TryValidate(strip,
                "241", out _, out _));
            Assert.False(OptionsRegistry.TryValidate(strip,
                "wide", out _, out _));
            Assert.False(OptionsRegistry.TryValidate(strip,
                "88.5", out _, out _));

            var volume = OptionsRegistry.Find("state",
                "volume")!;
            Assert.True(OptionsRegistry.TryValidate(volume,
                "0.5", out var v, out _));
            Assert.Equal("0.5", v);
            Assert.False(OptionsRegistry.TryValidate(volume,
                "1.5", out _, out _));
            Assert.False(OptionsRegistry.TryValidate(volume,
                "-0.1", out _, out _));
            Assert.False(OptionsRegistry.TryValidate(volume,
                "NaN", out _, out _));

            var gap = OptionsRegistry.Find("ui",
                "caret_gap_px")!;
            Assert.True(OptionsRegistry.TryValidate(gap,
                "2.5", out var g, out _));
            Assert.Equal("2.5", g);
        }

        [Fact]
        public void ValidateEnumTextSecret()
        {
            var editor = OptionsRegistry.Find("ui",
                "editor_mode")!;
            Assert.True(OptionsRegistry.TryValidate(editor,
                "VIM", out var n, out _));
            Assert.Equal("vim", n);
            Assert.False(OptionsRegistry.TryValidate(editor,
                "emacs", out _, out var err));
            Assert.Contains("readline", err);

            var font = OptionsRegistry.Find("ui", "font")!;
            Assert.True(OptionsRegistry.TryValidate(font,
                "  Consolas, monospace  ", out var f,
                out _));
            Assert.Equal("Consolas, monospace", f);
            // present-but-empty is a signal on some text
            // keys (update_url= disables updates)
            var update = OptionsRegistry.Find("hub",
                "update_url")!;
            Assert.True(OptionsRegistry.TryValidate(update,
                "", out var u, out _));
            Assert.Equal("", u);
            Assert.Equal(OptionApply.Restart, update.Apply);

            var token = OptionsRegistry.Find("prompt",
                "token")!;
            Assert.Equal(OptionKind.Secret, token.Kind);
            Assert.True(OptionsRegistry.TryValidate(token,
                "  abc123  ", out var t, out _));
            Assert.Equal("abc123", t);
            Assert.True(OptionsRegistry.TryValidate(token,
                "", out _, out _));
        }
    }
}
