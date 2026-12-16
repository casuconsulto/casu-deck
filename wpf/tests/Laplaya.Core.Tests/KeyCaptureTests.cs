using System.Collections.Generic;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // keybind capture editor (oz dec 16 2026 ~01:29 cst):
    // press the keys instead of typing the spec
    public class KeyCaptureTests
    {
        private const int Ctrl = 0x11, Alt = 0x12, Shift = 0x10,
            Win = 0x5B, Esc = 0x1B, Backspace = 0x08, Enter = 0x0D,
            Space = 0x20, F = 0x46, G = 0x47, P = 0x50;

        private static KeyCaptureSession Session() =>
            new KeyCaptureSession(350);

        [Fact]
        public void ChordCommitsAfterDoubleTapWindow()
        {
            var s = Session();
            s.Feed(Ctrl, true, 0);
            s.Feed(Alt, true, 10);
            var preview = s.Feed(F, true, 20);
            Assert.Equal("ctrl+alt+f", preview.Preview);
            s.Feed(F, false, 80);
            s.Feed(Alt, false, 90);
            s.Feed(Ctrl, false, 100);
            Assert.Equal(CaptureOutcome.Pending, s.Tick(400).Outcome);
            var done = s.Tick(500);
            Assert.Equal(CaptureOutcome.Captured, done.Outcome);
            Assert.Equal("ctrl+alt+f", done.Spec);
        }

        [Fact]
        public void HeldChordDoubleTap()
        {
            var s = Session();
            s.Feed(Ctrl, true, 0);
            s.Feed(F, true, 10);
            s.Feed(F, false, 60);
            var done = s.Feed(F, true, 200); // ctrl still held
            Assert.Equal(CaptureOutcome.Captured, done.Outcome);
            Assert.Equal("ctrl+double-f", done.Spec);
        }

        [Fact]
        public void DoubleAlt()
        {
            var s = Session();
            s.Feed(Alt, true, 0);
            var armed = s.Feed(Alt, false, 60);
            Assert.Contains("double-alt", armed.Preview);
            var done = s.Feed(Alt, true, 200);
            Assert.Equal(CaptureOutcome.Captured, done.Outcome);
            Assert.Equal("double-alt", done.Spec);
        }

        [Fact]
        public void BareKeyExpiresWithHintAndKeepsListening()
        {
            var s = Session();
            s.Feed(F, true, 0);
            s.Feed(F, false, 60);
            var expired = s.Tick(500);
            Assert.Equal(CaptureOutcome.Pending, expired.Outcome);
            Assert.Contains("not a bind", expired.Note);
            // still listening: a chord after the hint captures
            s.Feed(Ctrl, true, 600);
            s.Feed(G, true, 610);
            s.Feed(G, false, 660);
            s.Feed(Ctrl, false, 670);
            Assert.Equal("ctrl+g", s.Tick(1100).Spec);
        }

        [Fact]
        public void BareDoubleTapOrdinaryKey()
        {
            var s = Session();
            s.Feed(F, true, 0);
            s.Feed(F, false, 50);
            var done = s.Feed(F, true, 150);
            Assert.Equal("double-f", done.Spec);
        }

        [Fact]
        public void ModifierOnlyChordWinAlt()
        {
            var s = Session();
            s.Feed(Win, true, 0);
            s.Feed(Alt, true, 10);
            s.Feed(Alt, false, 80);
            s.Feed(Win, false, 90);
            var done = s.Tick(500);
            Assert.Equal(CaptureOutcome.Captured, done.Outcome);
            Assert.Equal("win+alt", done.Spec);
        }

        [Fact]
        public void EscCancelsBackspaceClears()
        {
            Assert.Equal(CaptureOutcome.Cancelled,
                Session().Feed(Esc, true, 0).Outcome);
            Assert.Equal(CaptureOutcome.Cleared,
                Session().Feed(Backspace, true, 0).Outcome);
            // with a modifier they are ordinary chord keys
            var s = Session();
            s.Feed(Ctrl, true, 0);
            Assert.Equal(CaptureOutcome.Pending,
                s.Feed(Backspace, true, 10).Outcome);
        }

        [Fact]
        public void NarratorComboRejectedKeepsListening()
        {
            var s = Session();
            s.Feed(Ctrl, true, 0);
            s.Feed(Win, true, 10);
            s.Feed(Enter, true, 20);
            var rejected = s.Feed(Enter, false, 80);
            Assert.Equal(CaptureOutcome.Rejected, rejected.Outcome);
            Assert.Contains("narrator", rejected.Note);
            s.Feed(Win, false, 90);
            s.Feed(Ctrl, false, 100);
            s.Feed(Alt, true, 200);
            s.Feed(F, true, 210);
            s.Feed(F, false, 260);
            s.Feed(Alt, false, 270);
            Assert.Equal("alt+f", s.Tick(700).Spec);
        }

        [Fact]
        public void KnownWindowsComboCapturesWithNote()
        {
            var s = Session();
            s.Feed(Win, true, 0);
            s.Feed(P, true, 10);
            s.Feed(P, false, 60);
            s.Feed(Win, false, 70);
            var done = s.Tick(500);
            Assert.Equal("win+p", done.Spec);
            Assert.Contains("project/display", done.Note);
        }

        [Fact]
        public void LongHoldChordCommitsImmediately()
        {
            var s = Session();
            s.Feed(Ctrl, true, 0);
            s.Feed(F, true, 10);
            var done = s.Feed(F, false, 900); // held past window
            Assert.Equal(CaptureOutcome.Captured, done.Outcome);
            Assert.Equal("ctrl+f", done.Spec);
        }

        [Fact]
        public void AutoRepeatIgnored()
        {
            var s = Session();
            s.Feed(Alt, true, 0);
            s.Feed(Alt, true, 30); // repeat, not a second tap
            s.Feed(Alt, false, 60);
            Assert.Equal(CaptureOutcome.Pending, s.Tick(200).Outcome);
        }

        [Fact]
        public void UnsupportedKeyNamedNotCaptured()
        {
            var s = Session();
            var r = s.Feed(0xFF, true, 0);
            Assert.Equal(CaptureOutcome.Pending, r.Outcome);
            Assert.Contains("unsupported key", r.Note);
        }

        [Fact]
        public void CapturedSpecsRoundTripThroughTryParse()
        {
            foreach (var spec in new[]
            {
                "ctrl+alt+f", "double-alt", "ctrl+double-f",
                "win+alt", "ctrl+win+kp6", "ctrl+mediaplaypause",
            })
            {
                Assert.True(Keybinds.TryParse(spec, out _, out _,
                    out var normalized, out _), spec);
                Assert.Equal(spec, normalized);
            }
            // vk -> display -> parse is identity for capturable keys
            foreach (var vk in new[]
                { 0x46, 0x20, 0x66, 0x6A, 0x70, 0xB3, 0xBF, 0x12 })
            {
                Assert.True(Keybinds.TryKeyDisplay(vk, out var name));
                Assert.True(Keybinds.TryParse("ctrl+" + name,
                    out _, out var parsedVk, out _, out _));
                Assert.Equal(vk, parsedVk);
            }
        }

        [Fact]
        public void ConflictsNamedDuplicateAndOverlap()
        {
            var others = new List<(string, string)>
            {
                ("sem-search", "ctrl+alt+win+f"),
                ("router-prompt", "double-alt"),
                ("own", "ctrl+alt+f"),
            };
            var dup = CaptureConflicts.Check(
                "ctrl+alt+win+f", "own", others);
            Assert.Single(dup);
            Assert.Contains("duplicates sem-search", dup[0]);
            Assert.True(CaptureConflicts.IsExactDuplicate(dup[0]));

            var overlap = CaptureConflicts.Check(
                "alt", "own", others); // unparseable bare: no notes
            Assert.Empty(overlap);

            var both = CaptureConflicts.Check(
                "ctrl+double-f", "own",
                new List<(string, string)> { ("x", "ctrl+f") });
            Assert.Single(both);
            Assert.Contains("both will fire", both[0]);
            Assert.False(CaptureConflicts.IsExactDuplicate(both[0]));
        }
    }
}
