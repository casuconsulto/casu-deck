using System;
using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    // press/release suppress binds (oz dec 25 2026 go:
    // caps hold, repeat suppression, swallow, double-tap
    // raw edges, esc conditional, capture suspend
    // unregister, swap). spec hold-<key> or
    // ctrl+hold-<key>; la.keys owns the low-level hook,
    // this pure state machine decides dispatch + swallow.
    //
    // raw edges: first press dispatches the bind action,
    // release dispatches action+"-release"; every edge
    // reaches the consumer, so a gesture machine there
    // (la.logos caps tap/hold/double-tap) sees exactly
    // what the old module-owned hook saw. auto-repeat
    // downs dispatch nothing and are swallowed like the
    // press. the key itself never reaches the foreground
    // app while the bind matches (caps never flips).
    //
    // modifier gate: the held set at press must equal the
    // bind's modifiers (terminal modifier excluded, same
    // rule as double-tap). a mismatched press passes
    // through untracked -- ctrl+caps stays ctrl+caps when
    // the bind is bare hold-capslock.
    //
    // esc conditional: esc is swallowed + dispatched as
    // action+"-esc" only while armed. armed = the hold
    // key is currently down, or the consumer armed it
    // through the host seam (la.logos take running after
    // a toggle tap, caps already up). unarmed esc passes
    // untouched. esc repeat swallowed, esc release
    // swallowed iff its press was.
    //
    // enter conditional (contract v18): bare enter is
    // swallowed + dispatched as action+"-enter" only
    // while the consumer armed it through the host
    // seam (la.logos take recording: enter = end +
    // send). hold key down alone never arms enter --
    // a gesture still pending must not eat the user's
    // enter -- and modified enter (shift/ctrl/alt/win
    // held) always passes untouched. first press only:
    // arming mid-press or releasing a modifier
    // mid-press never turns a passed enter into a
    // dispatched one. repeat swallowed iff its press
    // was; release likewise.
    //
    // stuck-key safety: ReleaseAll() returns synthetic
    // release dispatches for every key currently held;
    // la.keys calls it before unhooking on capture
    // suspend, rebind, drain/swap, dispose -- a consumer
    // can never be left believing caps is still down.
    public sealed class PressReleaseDetector
    {
        public sealed class Result
        {
            public List<string> Dispatch { get; } =
                new List<string>();
            public bool Swallow { get; set; }
        }

        private sealed class Bind
        {
            public KeybindDef Def = null!;
            public bool Down;
            public bool EscArmedByConsumer;
            public bool EnterArmedByConsumer;
        }

        private readonly List<Bind> _binds =
            new List<Bind>();
        private readonly HashSet<int> _down =
            new HashSet<int>();
        private bool _escSwallowed;
        private bool _enterSwallowed;

        public PressReleaseDetector(
            IEnumerable<KeybindDef> binds)
        {
            foreach (var b in binds)
                if (b.Hold)
                    _binds.Add(new Bind { Def = b });
        }

        public int Count => _binds.Count;

        public bool AnyDown
        {
            get
            {
                foreach (var b in _binds)
                    if (b.Down) return true;
                return false;
            }
        }

        // consumer arming for conditional esc, by bind
        // slug (the command id the ini override sits on).
        // unknown slug = false, named by caller.
        public bool SetEscArmed(string slug, bool armed)
        {
            foreach (var b in _binds)
                if (string.Equals(b.Def.Slug, slug,
                        StringComparison.OrdinalIgnoreCase))
                {
                    b.EscArmedByConsumer = armed;
                    return true;
                }
            return false;
        }

        // consumer arming for conditional enter, by
        // bind slug. unknown slug = false, named by
        // caller.
        public bool SetEnterArmed(string slug, bool armed)
        {
            foreach (var b in _binds)
                if (string.Equals(b.Def.Slug, slug,
                        StringComparison.OrdinalIgnoreCase))
                {
                    b.EnterArmedByConsumer = armed;
                    return true;
                }
            return false;
        }

        public List<string> ReleaseAll()
        {
            var dispatch = new List<string>();
            foreach (var b in _binds)
            {
                if (!b.Down) continue;
                b.Down = false;
                dispatch.Add(b.Def.Action + "-release");
            }
            _escSwallowed = false;
            _enterSwallowed = false;
            return dispatch;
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

        private static HotkeyModifiers RequiredHeld(
            KeybindDef bind)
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

        public Result Feed(int virtualKey, bool isDown,
            long timeMs)
        {
            var result = new Result();
            int vk = DoubleTapDetector
                .NormalizeVirtualKey(virtualKey);
            bool repeat = isDown && _down.Contains(vk);
            if (isDown) _down.Add(vk);
            else _down.Remove(vk);

            // conditional esc first: an esc bind of its
            // own (hold-esc) still wins below if declared.
            if (vk == 0x1B && !HasBindFor(0x1B))
            {
                if (isDown)
                {
                    if (_escSwallowed)
                    {
                        result.Swallow = true;
                        return result;
                    }
                    foreach (var b in _binds)
                    {
                        if (!b.Down &&
                            !b.EscArmedByConsumer)
                            continue;
                        _escSwallowed = true;
                        result.Swallow = true;
                        result.Dispatch.Add(
                            b.Def.Action + "-esc");
                    }
                    return result;
                }
                if (_escSwallowed)
                {
                    _escSwallowed = false;
                    result.Swallow = true;
                }
                return result;
            }

            // conditional enter: an enter bind of its
            // own (hold-enter) still wins below if
            // declared. consumer-armed only, bare only,
            // first press only (see header).
            if (vk == 0x0D && !HasBindFor(0x0D))
            {
                if (isDown)
                {
                    if (_enterSwallowed)
                    {
                        result.Swallow = true;
                        return result;
                    }
                    if (!repeat &&
                        HeldModifiers() ==
                            HotkeyModifiers.None)
                        foreach (var b in _binds)
                        {
                            if (!b.EnterArmedByConsumer)
                                continue;
                            _enterSwallowed = true;
                            result.Swallow = true;
                            result.Dispatch.Add(
                                b.Def.Action + "-enter");
                        }
                    return result;
                }
                if (_enterSwallowed)
                {
                    _enterSwallowed = false;
                    result.Swallow = true;
                }
                return result;
            }

            foreach (var b in _binds)
            {
                if (b.Def.VirtualKey != vk) continue;
                if (isDown)
                {
                    if (b.Down)
                    {
                        // auto-repeat: swallowed, silent.
                        result.Swallow = true;
                        continue;
                    }
                    var held = HeldModifiers();
                    switch (vk)
                    {
                        case 0x11: held &= ~HotkeyModifiers.Ctrl; break;
                        case 0x12: held &= ~HotkeyModifiers.Alt; break;
                        case 0x10: held &= ~HotkeyModifiers.Shift; break;
                        case 0x5B: held &= ~HotkeyModifiers.Win; break;
                    }
                    if (held != RequiredHeld(b.Def))
                        continue; // passes through untracked
                    b.Down = true;
                    result.Swallow = true;
                    result.Dispatch.Add(b.Def.Action);
                }
                else if (b.Down)
                {
                    b.Down = false;
                    result.Swallow = true;
                    result.Dispatch.Add(
                        b.Def.Action + "-release");
                }
            }
            return result;
        }

        private bool HasBindFor(int vk)
        {
            foreach (var b in _binds)
                if (b.Def.VirtualKey == vk) return true;
            return false;
        }
    }
}
