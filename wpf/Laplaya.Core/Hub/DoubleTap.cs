using System;
using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    // double-tap detection (oz dec 16 2026 ~00:47 cst:
    // "double tapping alt is the key combination for it...
    // double tapping keys is a cool way of doing things").
    // pure state machine, fed normalized key events by the
    // shell's passive WH_KEYBOARD_LL hook (HotkeyManager);
    // the hook never suppresses a key, this only decides
    // when a gesture completed. a tap = key down + up with
    // no other key pressed in between and the required held
    // modifier set present at press time; a double-tap =
    // second press of the same key within the window after
    // the first release, same held set. firing happens on
    // the second press (down), not its release, so the
    // prompt opens while alt is still under the finger.
    // alt used as a chord modifier (alt+f) never counts:
    // the f press cancels the candidate. a long hold is not
    // a tap. triple-tap fires once; the consumed second
    // press does not seed the next gesture.
    public sealed class DoubleTapDetector
    {
        public const int DefaultWindowMs = 350;
        public const int MinWindowMs = 150;
        public const int MaxWindowMs = 1000;

        public static int ClampWindowMs(int ms) =>
            Math.Min(MaxWindowMs, Math.Max(MinWindowMs, ms));

        private sealed class Candidate
        {
            public KeybindDef Bind = null!;
            public long FirstDownAt;
            public long FirstUpAt = -1;
            public bool Clean = true;      // no other key down during press
            public bool Consumed;          // fired; waiting for release
            public bool Pressing;          // terminal key currently down as a candidate
        }

        private readonly List<Candidate> _candidates =
            new List<Candidate>();
        private readonly HashSet<int> _down = new HashSet<int>();
        private int _windowMs;

        public DoubleTapDetector(
            IEnumerable<KeybindDef> binds, int windowMs)
        {
            _windowMs = ClampWindowMs(windowMs);
            foreach (var b in binds)
                if (b.DoubleTap)
                    _candidates.Add(new Candidate { Bind = b });
        }

        public int Count => _candidates.Count;
        public int WindowMs => _windowMs;

        // left/right modifier variants collapse to the
        // generic virtual key the bind table uses; right-win
        // counts as win.
        public static int NormalizeVirtualKey(int vk)
        {
            switch (vk)
            {
                case 0xA0: case 0xA1: return 0x10; // shift
                case 0xA2: case 0xA3: return 0x11; // ctrl
                case 0xA4: case 0xA5: return 0x12; // alt
                case 0x5C: return 0x5B;            // rwin -> win
                default: return vk;
            }
        }

        private HotkeyModifiers HeldModifiers()
        {
            var mods = HotkeyModifiers.None;
            if (_down.Contains(0x11)) mods |= HotkeyModifiers.Ctrl;
            if (_down.Contains(0x12)) mods |= HotkeyModifiers.Alt;
            if (_down.Contains(0x10)) mods |= HotkeyModifiers.Shift;
            if (_down.Contains(0x5B)) mods |= HotkeyModifiers.Win;
            return mods;
        }

        // held set required by a bind: its Modifiers, with
        // the terminal key itself excluded when it is a
        // modifier (double-alt: alt is the tapped key, not
        // part of the held set; ctrl+double-alt would
        // require ctrl).
        private static HotkeyModifiers RequiredHeld(KeybindDef bind)
        {
            var mods = bind.Modifiers;
            switch (bind.VirtualKey)
            {
                case 0x11: mods &= ~HotkeyModifiers.Ctrl; break;
                case 0x12: mods &= ~HotkeyModifiers.Alt; break;
                case 0x10: mods &= ~HotkeyModifiers.Shift; break;
                case 0x5B: mods &= ~HotkeyModifiers.Win; break;
            }
            return mods;
        }

        // feed one key event; returns binds whose double-tap
        // completed on this event (usually empty, at most
        // the binds sharing the tapped key -- Resolve drops
        // exact duplicates, different held sets can coexist).
        public List<KeybindDef> Feed(int virtualKey, bool isDown,
            long timeMs)
        {
            var fired = new List<KeybindDef>();
            int vk = NormalizeVirtualKey(virtualKey);
            if (isDown)
            {
                if (!_down.Add(vk)) return fired; // auto-repeat
                foreach (var c in _candidates)
                {
                    if (c.Bind.VirtualKey == vk)
                    {
                        if (c.Consumed) continue;
                        var held = HeldModifiers();
                        // exclude the tapped modifier itself
                        var heldExcl = held;
                        switch (vk)
                        {
                            case 0x11: heldExcl &= ~HotkeyModifiers.Ctrl; break;
                            case 0x12: heldExcl &= ~HotkeyModifiers.Alt; break;
                            case 0x10: heldExcl &= ~HotkeyModifiers.Shift; break;
                            case 0x5B: heldExcl &= ~HotkeyModifiers.Win; break;
                        }
                        if (heldExcl != RequiredHeld(c.Bind))
                        {
                            c.FirstUpAt = -1;
                            c.Clean = false;
                            c.Pressing = false;
                            continue;
                        }
                        if (c.FirstUpAt >= 0 &&
                            timeMs - c.FirstUpAt <= _windowMs)
                        {
                            fired.Add(c.Bind);
                            c.Consumed = true;
                            c.FirstUpAt = -1;
                        }
                        else
                        {
                            c.FirstDownAt = timeMs;
                            c.FirstUpAt = -1;
                            c.Clean = true;
                            c.Pressing = true;
                        }
                    }
                    else
                    {
                        // another key pressed: any in-progress
                        // press is a chord, not a tap, and any
                        // armed first tap is spent
                        c.Clean = false;
                        c.FirstUpAt = -1;
                    }
                }
            }
            else
            {
                _down.Remove(vk);
                foreach (var c in _candidates)
                {
                    if (c.Bind.VirtualKey != vk) continue;
                    if (c.Consumed)
                    {
                        c.Consumed = false;
                        c.Clean = true;
                        c.Pressing = false;
                        c.FirstUpAt = -1;
                    }
                    else if (c.Pressing && c.Clean &&
                        timeMs - c.FirstDownAt <= _windowMs)
                    {
                        c.FirstUpAt = timeMs; // armed
                        c.Pressing = false;
                    }
                    else
                    {
                        c.FirstUpAt = -1; // hold, not a tap
                        c.Pressing = false;
                    }
                }
            }
            return fired;
        }
    }
}
