using System;
using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    public enum CaptureOutcome
    {
        Pending,    // still listening; Preview/Note say where it stands
        Captured,   // Spec is a normalized bind spec
        Cancelled,  // bare esc
        Cleared,    // bare backspace/delete: clear the override
        Rejected,   // narrator combo; session reset, keep listening
    }

    public sealed class CaptureResult
    {
        public CaptureOutcome Outcome { get; set; }
        public string Spec { get; set; } = "";
        public string Preview { get; set; } = "";
        public string Note { get; set; } = "";
    }

    // keybind capture (oz dec 16 2026 ~01:29 cst: "it would
    // be helpful if it could capture actual key presses
    // rather than me having to type in the things"). pure
    // state machine fed normalized vk down/up events by the
    // options window; the gesture grammar mirrors the bind
    // types the registry can hold:
    //   chord           ctrl+alt+f        (press, release)
    //   modifier-only   win+alt           (press both, release)
    //   double-tap      double-alt        (tap, tap again)
    //   held double-tap ctrl+double-f     (ctrl held, tap f twice)
    //   hold            hold-capslock     (bare key held past
    //                   the window; press/release suppress
    //                   bind, oz dec 25 2026)
    // a tap release arms a candidate for the double-tap
    // window: a second press of the same key with the same
    // held set completes the double-tap; if the window
    // expires (Tick), the armed chord commits instead --
    // bare keys have no chord to commit, so they expire
    // with a hint and capture keeps listening. bare esc
    // cancels, bare backspace/delete clears the override.
    // ctrl+win+enter is rejected on the spot (narrator);
    // known windows chords capture with their note attached.
    public sealed class KeyCaptureSession
    {
        private readonly int _windowMs;
        private readonly HashSet<int> _down = new HashSet<int>();

        // in-progress press of the candidate terminal key
        private int _pressVk = -1;
        private HotkeyModifiers _pressHeld;
        private long _pressDownAt;
        private bool _pressClean;

        // armed first tap awaiting a second press / expiry
        private bool _armed;
        private int _armedVk;
        private HotkeyModifiers _armedHeld;
        private long _armedAt;
        private string? _armedCommit; // chord spec on expiry, null = bare

        public KeyCaptureSession(int windowMs)
        {
            _windowMs = DoubleTapDetector.ClampWindowMs(windowMs);
        }

        public int WindowMs => _windowMs;

        public string Preview
        {
            get
            {
                if (_armed)
                {
                    var dbl = DoubleSpec(_armedHeld, _armedVk);
                    return _armedCommit != null
                        ? _armedCommit + " … (tap again for " + dbl + ")"
                        : KeyName(_armedVk) + " … (tap again for " +
                          dbl + ")";
                }
                var held = HeldModifiers();
                if (_pressVk >= 0 && !IsModifierVk(_pressVk))
                    return Keybinds.FormatDisplay(_pressHeld,
                        KeyName(_pressVk));
                if (held != HotkeyModifiers.None)
                    return Keybinds.FormatDisplay(held, "…");
                return "press keys… (esc cancels, backspace clears)";
            }
        }

        public CaptureResult Feed(int virtualKey, bool isDown, long timeMs)
        {
            int vk = DoubleTapDetector.NormalizeVirtualKey(virtualKey);
            return isDown ? FeedDown(vk, timeMs) : FeedUp(vk, timeMs);
        }

        // expiry check; the ui ticks this while listening so
        // an armed chord commits without another keypress
        public CaptureResult Tick(long timeMs)
        {
            if (_armed && timeMs - _armedAt > _windowMs)
            {
                var commit = _armedCommit;
                var vk = _armedVk;
                ClearArmed();
                if (commit != null)
                    return Captured(commit);
                return Pending(KeyName(vk) +
                    " alone is not a bind; double-tap it, hold " +
                    "it for a hold bind, or hold a modifier " +
                    "(ctrl/alt/win/shift) with it");
            }
            return Pending("");
        }

        private CaptureResult FeedDown(int vk, long timeMs)
        {
            if (!_down.Add(vk)) return Pending(""); // auto-repeat
            var heldExcl = HeldModifiers() & ~ModifierOf(vk);

            if (vk == 0x1B && heldExcl == HotkeyModifiers.None)
                return new CaptureResult
                    { Outcome = CaptureOutcome.Cancelled };
            if ((vk == 0x08 || vk == 0x2E) &&
                heldExcl == HotkeyModifiers.None)
                return new CaptureResult
                    { Outcome = CaptureOutcome.Cleared };

            if (!Keybinds.TryKeyDisplay(vk, out _))
            {
                _pressClean = false;
                return Pending("unsupported key (vk 0x" +
                    vk.ToString("X2") + "); type that one manually, " +
                    "or esc to cancel");
            }

            // second press completing an armed double-tap?
            if (_armed && vk == _armedVk && heldExcl == _armedHeld &&
                timeMs - _armedAt <= _windowMs)
            {
                var spec = DoubleSpec(_armedHeld, _armedVk);
                ClearArmed();
                return Captured(spec);
            }
            if (_armed)
            {
                // a different key: commit the armed chord if
                // there is one, else drop the bare candidate
                // and start fresh with this press
                if (_armedCommit != null)
                {
                    var commit = _armedCommit;
                    ClearArmed();
                    return Captured(commit);
                }
                ClearArmed();
            }

            if (_pressVk >= 0 && _pressVk != vk &&
                IsModifierVk(_pressVk))
            {
                // modifier stack building, then the terminal
                // key: latest press is the terminal, the held
                // modifiers are the held set
                _pressVk = vk;
                _pressHeld = heldExcl;
                _pressDownAt = timeMs;
                _pressClean = true;
            }
            else if (_pressVk >= 0 && _pressVk != vk)
                _pressClean = false; // two terminal keys: not a chord
            else if (!IsModifierVk(vk) || _pressVk < 0)
            {
                // terminal candidate: an ordinary key, or the
                // latest modifier (win then alt -> alt is the
                // terminal of win+alt, win the held set)
                _pressVk = vk;
                _pressHeld = heldExcl;
                _pressDownAt = timeMs;
                _pressClean = true;
            }
            return Pending("");
        }

        private CaptureResult FeedUp(int vk, long timeMs)
        {
            _down.Remove(vk);
            if (vk != _pressVk) return Pending("");
            var held = _pressHeld;
            var clean = _pressClean;
            var duration = timeMs - _pressDownAt;
            _pressVk = -1;
            if (!clean) return Pending("");

            string? commit = null;
            if (held != HotkeyModifiers.None)
            {
                commit = Keybinds.FormatDisplay(held, KeyName(vk));
                if (!Keybinds.TryParse(commit, out var mods,
                        out var parsedVk, out var normalized,
                        out var doubleTap) || doubleTap)
                    return Pending(""); // unrepresentable; keep listening
                commit = normalized;
                if (Keybinds.IsNarratorCombo(mods, parsedVk))
                {
                    ClearArmed();
                    return new CaptureResult
                    {
                        Outcome = CaptureOutcome.Rejected,
                        Preview = Preview,
                        Note = commit + " is ctrl+win+enter " +
                            "(windows narrator), retired; " +
                            "press something else",
                    };
                }
            }
            if (duration > _windowMs)
            {
                // a hold is not a tap: chord commits now;
                // bare key held past the window commits a
                // hold bind (hold-capslock, oz dec 25
                // 2026) -- the gesture is the spec.
                return commit != null
                    ? Captured(commit)
                    : Captured("hold-" + KeyName(vk));
            }
            _armed = true;
            _armedVk = vk;
            _armedHeld = held;
            _armedAt = timeMs;
            _armedCommit = commit;
            return Pending("");
        }

        private CaptureResult Pending(string note) => new CaptureResult
        {
            Outcome = CaptureOutcome.Pending,
            Preview = Preview,
            Note = note,
        };

        private CaptureResult Captured(string spec)
        {
            var note = "";
            if (Keybinds.TryParse(spec, out var mods, out var vk,
                    out _, out var doubleTap) && !doubleTap)
                note = Keybinds.KnownWindowsCombo(mods, vk) ?? "";
            return new CaptureResult
            {
                Outcome = CaptureOutcome.Captured,
                Spec = spec,
                Preview = spec,
                Note = note,
            };
        }

        private void ClearArmed()
        {
            _armed = false;
            _armedCommit = null;
        }

        private string DoubleSpec(HotkeyModifiers held, int vk) =>
            Keybinds.FormatDisplay(held, "double-" + KeyName(vk));

        private static string KeyName(int vk) =>
            Keybinds.TryKeyDisplay(vk, out var display)
                ? display : "vk" + vk.ToString("X2");

        private HotkeyModifiers HeldModifiers()
        {
            var mods = HotkeyModifiers.None;
            if (_down.Contains(0x11)) mods |= HotkeyModifiers.Ctrl;
            if (_down.Contains(0x12)) mods |= HotkeyModifiers.Alt;
            if (_down.Contains(0x10)) mods |= HotkeyModifiers.Shift;
            if (_down.Contains(0x5B)) mods |= HotkeyModifiers.Win;
            return mods;
        }

        private static HotkeyModifiers ModifierOf(int vk)
        {
            switch (vk)
            {
                case 0x11: return HotkeyModifiers.Ctrl;
                case 0x12: return HotkeyModifiers.Alt;
                case 0x10: return HotkeyModifiers.Shift;
                case 0x5B: return HotkeyModifiers.Win;
                default: return HotkeyModifiers.None;
            }
        }

        private static bool IsModifierVk(int vk) =>
            ModifierOf(vk) != HotkeyModifiers.None;
    }

    // conflict check for a captured/typed spec against the
    // other rows: exact duplicate (same normalized spec on
    // another slug -- RegisterHotKey would refuse the
    // second, Resolve drops a duplicate double-tap) and
    // chord/double-tap overlap on the same mods+key (both
    // fire). named, never silent; the editor warns at
    // capture time and blocks save on exact duplicates.
    public static class CaptureConflicts
    {
        public static List<string> Check(string spec, string ownSlug,
            IEnumerable<(string Slug, string Spec)> others)
        {
            var notes = new List<string>();
            // modal sequences conflict only on exact
            // sequence equality; a chord equal to a
            // sequence root is the local-shadow case
            // resolution names, not a capture block.
            if (Keybinds.IsSequence(spec))
            {
                if (!Keybinds.TryParseSequence(spec,
                        out _, out var seqNorm))
                    return notes;
                foreach (var (slug, otherSpec) in others)
                {
                    if (string.Equals(slug, ownSlug,
                            StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (Keybinds.TryParseSequence(otherSpec,
                            out _, out var otherNorm) &&
                        otherNorm == seqNorm)
                        notes.Add(seqNorm + " duplicates " +
                            slug + " (" + otherNorm + ")");
                }
                return notes;
            }
            if (!Keybinds.TryParse(spec, out var mods, out var vk,
                    out var normalized, out var doubleTap,
                    out var hold))
                return notes;
            foreach (var (slug, otherSpec) in others)
            {
                if (string.Equals(slug, ownSlug,
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!Keybinds.TryParse(otherSpec, out var oMods,
                        out var oVk, out var oNormalized, out var oDouble,
                        out var oHold))
                    continue;
                if (oMods != mods || oVk != vk) continue;
                if (oDouble == doubleTap && oHold == hold)
                    notes.Add(normalized + " duplicates " + slug +
                        " (" + oNormalized + ")");
                else if (hold || oHold)
                    notes.Add(normalized + " overlaps " + slug +
                        " (" + oNormalized + "); the hold bind " +
                        "swallows the key, the other will not fire");
                else
                    notes.Add(normalized + " overlaps " + slug +
                        " (" + oNormalized + "); both will fire");
            }
            return notes;
        }

        public static bool IsExactDuplicate(string note) =>
            note.Contains(" duplicates ");
    }
}
