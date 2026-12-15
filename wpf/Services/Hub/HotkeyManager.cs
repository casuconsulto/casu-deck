using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Laplaya.Core;

namespace LaplayaWpf.Services
{
    // global hotkeys via RegisterHotKey on the bar window handle.
    // MOD_NOREPEAT so holding a key does not machine-gun transport.
    // note: no ctrl+win+enter/kpenter bind is ever registered --
    // that combo is windows narrator (Keybinds.IsNarratorCombo).
    public sealed class HotkeyManager : IDisposable
    {
        private const int WmHotkey = 0x0312;
        private const uint ModNoRepeat = 0x4000;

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
        public List<string> RegisterAll(IReadOnlyList<KeybindDef> binds)
        {
            UnregisterAll();
            var failures = new List<string>();
            int id = 1;
            foreach (var bind in binds)
            {
                uint mods = (uint)bind.Modifiers | ModNoRepeat;
                if (RegisterHotKey(_hwnd, id, mods, (uint)bind.VirtualKey))
                {
                    _byId[id] = bind;
                }
                else
                {
                    int err = Marshal.GetLastWin32Error();
                    var known = Keybinds.KnownWindowsCombo(
                        bind.Modifiers, bind.VirtualKey);
                    var msg = bind.Display + " (" + bind.Label +
                        ") could not register, win32 error " + err +
                        (known != null
                            ? " -- " + known
                            : " -- another app may own it");
                    failures.Add(msg);
                    _log.Write("hotkey: " + msg);
                }
                id++;
            }
            _log.Write("hotkeys registered: " + _byId.Count + "/" + binds.Count);
            return failures;
        }

        public void UnregisterAll()
        {
            foreach (var id in _byId.Keys)
            {
                try { UnregisterHotKey(_hwnd, id); } catch { }
            }
            _byId.Clear();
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
