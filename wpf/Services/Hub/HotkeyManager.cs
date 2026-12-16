using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Laplaya.Core;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // global hotkeys via RegisterHotKey on the bar window handle.
    // MOD_NOREPEAT so holding a key does not machine-gun transport.
    // note: no ctrl+win+enter/kpenter bind is ever registered --
    // that combo is windows narrator (Keybinds.IsNarratorCombo).
    //
    // double-tap binds (oz dec 16 2026, double-alt prompt)
    // cannot RegisterHotKey -- there is no chord to register.
    // they ride a passive WH_KEYBOARD_LL hook that only
    // observes: every event is passed to CallNextHookEx
    // untouched, nothing is ever suppressed or swallowed
    // (the dec 15 declined hook was one that swallowed
    // win+p/win+space before the shell; this is not that).
    // the hook exists only while at least one double-tap
    // bind is resolved, and DoubleTapDetector (pure, core)
    // decides when a gesture completed. injected events
    // (LLKHF_INJECTED, synthetic input from other tools)
    // are ignored so a script cannot fake a gesture.
    public sealed class HotkeyManager : IDisposable
    {
        private const int WmHotkey = 0x0312;
        private const uint ModNoRepeat = 0x4000;
        private const int WhKeyboardLl = 13;
        private const int WmKeyDown = 0x0100;
        private const int WmKeyUp = 0x0101;
        private const int WmSysKeyDown = 0x0104;
        private const int WmSysKeyUp = 0x0105;
        private const uint LlkHfInjected = 0x10;

        private delegate IntPtr LowLevelKeyboardProc(
            int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KbdLlHookStruct
        {
            public uint VkCode;
            public uint ScanCode;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook,
            LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk,
            int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id,
            uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private readonly IntPtr _hwnd;
        private readonly HwndSource _source;
        private readonly Action<KeybindDef> _onHotkey;
        private readonly Log _log;
        private readonly Dictionary<int, KeybindDef> _byId =
            new Dictionary<int, KeybindDef>();
        private IntPtr _hook = IntPtr.Zero;
        private LowLevelKeyboardProc? _hookProc; // rooted for the hook's life
        private DoubleTapDetector? _detector;

        public HotkeyManager(IntPtr hwnd, Action<KeybindDef> onHotkey, Log log)
        {
            _hwnd = hwnd;
            _onHotkey = onHotkey;
            _log = log;
            _source = HwndSource.FromHwnd(hwnd)
                ?? throw new InvalidOperationException("no HwndSource for bar window");
            _source.AddHook(WndProc);
        }

        // returns human-readable failures (combo taken by another
        // app, usually ahk still running: run one or the other)
        public List<string> RegisterAll(IReadOnlyList<KeybindDef> binds,
            int doubleTapMs = DoubleTapDetector.DefaultWindowMs)
        {
            UnregisterAll();
            var failures = new List<string>();
            int id = 1;
            int logicalOk = 0;
            var doubleBinds = new List<KeybindDef>();
            foreach (var bind in binds)
            {
                if (bind.DoubleTap)
                {
                    doubleBinds.Add(bind);
                    continue;
                }
                // modifier-only chords (win+alt) expand to one
                // registration per press order; the logical bind
                // counts as registered if any order took, and a
                // partial refusal is logged, not hidden. total
                // refusal is a named failure like any other.
                var combos = Keybinds.RegistrationCombos(bind);
                int took = 0;
                int lastErr = 0;
                foreach (var combo in combos)
                {
                    uint mods = (uint)combo.Modifiers | ModNoRepeat;
                    if (RegisterHotKey(_hwnd, id, mods,
                            (uint)combo.VirtualKey))
                    {
                        _byId[id] = bind;
                        took++;
                    }
                    else
                    {
                        lastErr = Marshal.GetLastWin32Error();
                    }
                    id++;
                }
                if (took == combos.Count)
                {
                    logicalOk++;
                }
                else if (took > 0)
                {
                    logicalOk++;
                    _log.Write("hotkey: " + bind.Display + " (" +
                        bind.Label + ") registered " + took + "/" +
                        combos.Count + " press-order combos, last " +
                        "win32 error " + lastErr);
                }
                else
                {
                    var known = Keybinds.KnownWindowsCombo(
                        bind.Modifiers, bind.VirtualKey);
                    var msg = bind.Display + " (" + bind.Label +
                        ") could not register, win32 error " + lastErr +
                        (known != null
                            ? " -- " + known
                            : " -- another app may own it");
                    failures.Add(msg);
                    _log.Write("hotkey: " + msg);
                }
            }
            if (doubleBinds.Count > 0)
            {
                _detector = new DoubleTapDetector(
                    doubleBinds, doubleTapMs);
                _hookProc = HookProc;
                _hook = SetWindowsHookEx(WhKeyboardLl, _hookProc,
                    GetModuleHandle(null), 0);
                if (_hook == IntPtr.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    foreach (var bind in doubleBinds)
                    {
                        var msg = bind.Display + " (" + bind.Label +
                            ") could not install the passive " +
                            "double-tap hook, win32 error " + err;
                        failures.Add(msg);
                        _log.Write("hotkey: " + msg);
                    }
                    _detector = null;
                    _hookProc = null;
                }
                else
                {
                    logicalOk += doubleBinds.Count;
                    _log.Write("double-tap hook installed: " +
                        doubleBinds.Count + " bind(s), window " +
                        _detector.WindowMs + "ms, passive " +
                        "(keys never suppressed)");
                }
            }
            _log.Write("hotkeys registered: " + logicalOk + "/" +
                binds.Count + " binds (" + _byId.Count +
                " registrations)");
            return failures;
        }

        public void UnregisterAll()
        {
            foreach (var id in _byId.Keys)
            {
                try { UnregisterHotKey(_hwnd, id); } catch { }
            }
            _byId.Clear();
            if (_hook != IntPtr.Zero)
            {
                try { UnhookWindowsHookEx(_hook); } catch { }
                _hook = IntPtr.Zero;
            }
            _hookProc = null;
            _detector = null;
        }

        // passive observation only: whatever happens here,
        // the event continues to the rest of the hook chain
        // and the focused app untouched.
        private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && _detector != null)
                {
                    int msg = wParam.ToInt32();
                    bool down = msg == WmKeyDown || msg == WmSysKeyDown;
                    bool up = msg == WmKeyUp || msg == WmSysKeyUp;
                    if (down || up)
                    {
                        var data = Marshal.PtrToStructure<
                            KbdLlHookStruct>(lParam);
                        if ((data.Flags & LlkHfInjected) == 0)
                        {
                            foreach (var bind in _detector.Feed(
                                (int)data.VkCode, down, data.Time))
                            {
                                try { _onHotkey(bind); }
                                catch (Exception ex)
                                {
                                    _log.Error(
                                        "double-tap " + bind.Slug, ex);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { _log.Error("double-tap hook", ex); }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam,
            ref bool handled)
        {
            if (msg == WmHotkey && _byId.TryGetValue(wParam.ToInt32(), out var bind))
            {
                handled = true;
                try { _onHotkey(bind); }
                catch (Exception ex) { _log.Error("hotkey " + bind.Slug, ex); }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            UnregisterAll();
            try { _source.RemoveHook(WndProc); } catch { }
        }
    }
}
