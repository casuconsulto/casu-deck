using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;
using CasuDeck.Contracts;
using Laplaya.Core;
using Laplaya.Core.Hub;

namespace CasuDeck.LaKeys
{
    // win32 seam, injectable so registration lifecycle
    // (order, partial refusal, swap) is testable without
    // owning real chords on the test machine.
    public interface IHotkeyRegistrar
    {
        bool Register(IntPtr hwnd, int id, uint modifiers,
            uint virtualKey, out int win32Error);
        void Unregister(IntPtr hwnd, int id);
        // passive double-tap hook install; returns an
        // opaque handle, Zero + error on refusal.
        IntPtr InstallHook(Func<int, IntPtr, IntPtr, IntPtr> proc,
            out int win32Error);
        void RemoveHook(IntPtr hook);
        IntPtr CallNextHook(IntPtr hook, int code,
            IntPtr wParam, IntPtr lParam);
    }

    public sealed class Win32HotkeyRegistrar : IHotkeyRegistrar
    {
        private delegate IntPtr LowLevelKeyboardProc(
            int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook,
            LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk,
            int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string? name);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd,
            int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")]
        private static extern int GetMessage(out Msg msg,
            IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(
            ref Msg msg);
        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(
            ref Msg msg);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostThreadMessage(
            uint threadId, uint msg, IntPtr wParam,
            IntPtr lParam);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [StructLayout(LayoutKind.Sequential)]
        private struct Msg
        {
            public IntPtr Hwnd;
            public uint Message;
            public IntPtr WParam;
            public IntPtr LParam;
            public uint Time;
            public int X;
            public int Y;
        }

        private const uint WmQuit = 0x0012;

        // rooted for the hook's life: the delegate the
        // os calls must not be collected mid-generation.
        private LowLevelKeyboardProc? _proc;
        // the hook lives on its own thread with its own
        // message pump, never the shell ui thread: a
        // WH_KEYBOARD_LL proc runs in the installing
        // thread's queue, so installing from the ui
        // thread made every keystroke system-wide wait
        // on pet/options rendering, stalled the hook
        // chain past other apps' timing gestures
        // (muse dictation hold/double-tap ctrl read as
        // swallowed, oz dec 26 2026), and risked the
        // os silently dropping the hook on
        // LowLevelHooksTimeout -- hold/double-tap binds
        // dead with no error anywhere.
        private Thread? _hookThread;
        private uint _hookThreadId;
        private IntPtr _hookHandle = IntPtr.Zero;

        public bool Register(IntPtr hwnd, int id, uint modifiers,
            uint virtualKey, out int win32Error)
        {
            bool ok = RegisterHotKey(hwnd, id, modifiers, virtualKey);
            win32Error = ok ? 0 : Marshal.GetLastWin32Error();
            return ok;
        }

        public void Unregister(IntPtr hwnd, int id)
        {
            try { UnregisterHotKey(hwnd, id); } catch { }
        }

        public IntPtr InstallHook(
            Func<int, IntPtr, IntPtr, IntPtr> proc,
            out int win32Error)
        {
            RemoveHook(_hookHandle);
            _proc = (code, w, l) => proc(code, w, l);
            using var ready = new ManualResetEventSlim();
            int error = 0;
            _hookThread = new Thread(() =>
            {
                _hookThreadId = GetCurrentThreadId();
                _hookHandle = SetWindowsHookEx(13, _proc,
                    GetModuleHandle(null), 0);
                error = _hookHandle == IntPtr.Zero
                    ? Marshal.GetLastWin32Error() : 0;
                ready.Set();
                if (_hookHandle == IntPtr.Zero) return;
                // pump: ll hook procs are delivered
                // through this thread's queue. nothing
                // else posts here; WM_QUIT ends it.
                while (GetMessage(out var msg,
                        IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
                try { UnhookWindowsHookEx(_hookHandle); }
                catch { }
                _hookHandle = IntPtr.Zero;
            })
            {
                IsBackground = true,
                Name = "la.keys keyboard hook",
            };
            _hookThread.Start();
            ready.Wait();
            win32Error = error;
            if (_hookHandle == IntPtr.Zero)
            {
                _hookThread.Join(1000);
                _hookThread = null;
                _proc = null;
            }
            return _hookHandle;
        }

        public void RemoveHook(IntPtr hook)
        {
            if (_hookThread == null)
            {
                if (hook != IntPtr.Zero)
                    try { UnhookWindowsHookEx(hook); }
                    catch { }
                _proc = null;
                return;
            }
            // unhook happens on the hook thread after
            // its pump exits; join so a re-register
            // (capture resume, rebind) never runs two
            // hooks at once.
            try
            {
                PostThreadMessage(_hookThreadId, WmQuit,
                    IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
            _hookThread.Join(2000);
            _hookThread = null;
            _hookHandle = IntPtr.Zero;
            _proc = null;
        }

        public IntPtr CallNextHook(IntPtr hook, int code,
            IntPtr wParam, IntPtr lParam) =>
            CallNextHookEx(hook, code, wParam, lParam);
    }

    // global hotkeys via RegisterHotKey on the bar window
    // handle (moved from shell HotkeyManager, oz dec 20
    // 2026 extract). MOD_NOREPEAT so holding a key does
    // not machine-gun transport. no ctrl+win+enter bind
    // is ever registered (windows narrator).
    //
    // double-tap binds ride a passive WH_KEYBOARD_LL hook
    // that only observes. hold binds (oz dec 25 2026)
    // ride the same hook suppressing: press/release raw
    // edges dispatch, auto-repeat swallowed silent,
    // conditional esc swallowed only while armed; every
    // other event passes to CallNextHookEx untouched.
    // hook exists only while a double-tap or hold bind
    // resolves; injected events ignored. unregister
    // (capture suspend, rebind, drain/swap) first
    // dispatches synthetic releases for held keys, so a
    // consumer never sticks believing a key is down.
    //
    // swap order is the load-bearing property: every
    // (re)register unregisters ALL old chords + hook
    // before registering any new one, and module Drain
    // unregisters before the host activates the next
    // generation -- a generation can never 1409 against
    // itself or its predecessor. overlap shell handoff:
    // the new shell defers registration until the old
    // shell exits (shell-side), same as before.
    public sealed class HotkeyEngine : IDisposable
    {
        private const int WmHotkey = 0x0312;
        private const uint ModNoRepeat = 0x4000;
        private const int WmKeyDown = 0x0100;
        private const int WmKeyUp = 0x0101;
        private const int WmSysKeyDown = 0x0104;
        private const int WmSysKeyUp = 0x0105;
        private const uint LlkHfInjected = 0x10;

        [StructLayout(LayoutKind.Sequential)]
        private struct KbdLlHookStruct
        {
            public uint VkCode;
            public uint ScanCode;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        private readonly IHotkeyRegistrar _registrar;
        private readonly Action<string> _dispatch;
        private readonly Action<string> _log;
        private readonly Action<string, Exception?> _logError;
        private readonly Dictionary<int, HotkeyBindDescriptor>
            _byId = new Dictionary<int, HotkeyBindDescriptor>();
        private IntPtr _hwnd;
        private HwndSource? _source;
        private IntPtr _hook = IntPtr.Zero;
        private DoubleTapDetector? _detector;
        private PressReleaseDetector? _pressRelease;
        private ModalChordMachine? _modal;
        private System.Threading.Timer? _modalTimer;
        private readonly Action<string?>? _notifyArmed;

        public HotkeyEngine(IHotkeyRegistrar registrar,
            Action<string> dispatch, Action<string> log,
            Action<string, Exception?> logError,
            Action<string?>? notifyArmed = null)
        {
            _registrar = registrar;
            _dispatch = dispatch;
            _log = log;
            _logError = logError;
            _notifyArmed = notifyArmed;
        }

        public int RegisteredCount { get; private set; }
        public int TotalCount { get; private set; }

        // attach the WM_HOTKEY wndproc to the bar handle.
        // idempotent per handle; a new handle (shell
        // restart in-process) re-attaches cleanly.
        public void Attach(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || hwnd == _hwnd) return;
            Detach();
            _hwnd = hwnd;
            _source = HwndSource.FromHwnd(hwnd);
            _source?.AddHook(WndProc);
        }

        private void Detach()
        {
            try { _source?.RemoveHook(WndProc); } catch { }
            _source = null;
        }

        public HotkeyRegistrationReport RegisterAll(
            IReadOnlyList<HotkeyBindDescriptor> binds,
            int doubleTapMs = DoubleTapDetector.DefaultWindowMs,
            int modalTimeoutMs =
                ModalChordMachine.DefaultTimeoutMs)
        {
            // unregister-before-register, always: rebind,
            // capture resume, and generation swap all take
            // this path, so no chord is ever held twice.
            UnregisterAll();
            var failures = new List<string>();
            int id = 1;
            int logicalOk = 0;
            var doubleBinds = new List<KeybindDef>();
            var holdBinds = new List<KeybindDef>();
            var modalBinds = new List<KeybindDef>();
            foreach (var bind in binds)
            {
                var def = ToDef(bind);
                if (ModalKind.IsPrefix(bind.Kind) ||
                    Keybinds.IsSequence(bind.Display))
                {
                    modalBinds.Add(def);
                    continue;
                }
                if (bind.DoubleTap)
                {
                    doubleBinds.Add(def);
                    continue;
                }
                if (bind.Hold)
                {
                    holdBinds.Add(def);
                    continue;
                }
                var combos = Keybinds.RegistrationCombos(def);
                int took = 0;
                int lastErr = 0;
                foreach (var combo in combos)
                {
                    uint mods = (uint)combo.Modifiers | ModNoRepeat;
                    if (_registrar.Register(_hwnd, id, mods,
                            (uint)combo.VirtualKey, out lastErr))
                    {
                        _byId[id] = bind;
                        took++;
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
                    _log("hotkey: " + bind.Display + " (" +
                        bind.Label + ") registered " + took + "/" +
                        combos.Count + " press-order combos, last " +
                        "win32 error " + lastErr);
                }
                else
                {
                    var known = Keybinds.KnownWindowsCombo(
                        def.Modifiers, def.VirtualKey);
                    var msg = bind.Display + " (" + bind.Label +
                        ") could not register, win32 error " +
                        lastErr + (known != null
                            ? " -- " + known
                            : " -- another app may own it");
                    failures.Add(msg);
                    _log("hotkey: " + msg);
                }
            }
            if (modalBinds.Count > 0)
            {
                var tree = ModalTree.Build(modalBinds);
                foreach (var error in tree.Errors)
                {
                    failures.Add(error);
                    _log("hotkey: " + error);
                }
                if (!tree.IsEmpty)
                {
                    _modal = new ModalChordMachine(tree,
                        modalTimeoutMs);
                    logicalOk += tree.LiveSlugs.Count;
                    _log("modal chords armed-ready: " +
                        tree.LiveSlugs.Count +
                        " tree bind(s), timeout " +
                        _modal.TimeoutMs + "ms");
                }
            }
            if (doubleBinds.Count > 0 || holdBinds.Count > 0 ||
                _modal != null)
            {
                _detector = doubleBinds.Count > 0
                    ? new DoubleTapDetector(
                        doubleBinds, doubleTapMs)
                    : null;
                _pressRelease = holdBinds.Count > 0
                    ? new PressReleaseDetector(holdBinds)
                    : null;
                _hook = _registrar.InstallHook(HookProc,
                    out int err);
                if (_hook == IntPtr.Zero)
                {
                    foreach (var def in doubleBinds)
                    {
                        var msg = def.Display + " (" + def.Label +
                            ") could not install the passive " +
                            "double-tap hook, win32 error " + err;
                        failures.Add(msg);
                        _log("hotkey: " + msg);
                    }
                    foreach (var def in holdBinds)
                    {
                        var msg = def.Display + " (" + def.Label +
                            ") could not install the hold " +
                            "suppress hook, win32 error " + err;
                        failures.Add(msg);
                        _log("hotkey: " + msg);
                    }
                    if (_modal != null)
                    {
                        var msg = "modal chords could not " +
                            "install the keyboard hook, " +
                            "win32 error " + err;
                        failures.Add(msg);
                        _log("hotkey: " + msg);
                        logicalOk -= modalBinds.Count;
                        if (logicalOk < 0) logicalOk = 0;
                        _modal = null;
                    }
                    _detector = null;
                    _pressRelease = null;
                }
                else
                {
                    logicalOk += doubleBinds.Count +
                        holdBinds.Count;
                    _log("keyboard hook installed: " +
                        doubleBinds.Count + " double-tap " +
                        "bind(s) passive, " +
                        holdBinds.Count + " hold bind(s) " +
                        "suppressing, " +
                        modalBinds.Count + " modal chord " +
                        "bind(s), window " +
                        doubleTapMs + "ms");
                }
            }
            RegisteredCount = logicalOk;
            TotalCount = binds.Count;
            _log("hotkeys registered: " + logicalOk + "/" +
                binds.Count + " binds (" + _byId.Count +
                " registrations)");
            return new HotkeyRegistrationReport
            {
                Registered = logicalOk,
                Total = binds.Count,
                Failures = failures.ToArray(),
            };
        }

        public void UnregisterAll()
        {
            // modal tree disarms first: no armed state
            // or indicator survives capture suspend,
            // rebind, drain/swap, dispose.
            if (_modal != null)
            {
                var disarmed = _modal.Disarm();
                if (disarmed.IndicatorChanged)
                    NotifyArmed(null);
                _modal = null;
            }
            _modalTimer?.Dispose();
            _modalTimer = null;
            // synthetic releases BEFORE unhook: capture
            // suspend / rebind / drain mid-hold must not
            // strand the consumer in a held state.
            if (_pressRelease != null)
                foreach (var action in
                    _pressRelease.ReleaseAll())
                {
                    try { _dispatch(action); }
                    catch (Exception ex)
                    {
                        _logError("hold synthetic " +
                            "release " + action, ex);
                    }
                }
            foreach (var id in _byId.Keys)
                _registrar.Unregister(_hwnd, id);
            _byId.Clear();
            if (_hook != IntPtr.Zero)
            {
                _registrar.RemoveHook(_hook);
                _hook = IntPtr.Zero;
            }
            _detector = null;
            _pressRelease = null;
            RegisteredCount = 0;
        }

        // conditional esc arming by bind slug; false =
        // no such hold bind registered (named by caller).
        public bool SetEscArmed(string slug, bool armed) =>
            _pressRelease?.SetEscArmed(slug, armed) ??
            false;

        // conditional enter arming by bind slug;
        // false = no such hold bind registered.
        public bool SetEnterArmed(string slug,
            bool armed) =>
            _pressRelease?.SetEnterArmed(slug, armed) ??
            false;

        // test seam: feed one hook event without the os.
        internal IntPtr FeedHookForTest(int msg, int vk,
            uint time, bool injected = false)
        {
            bool down = msg == WmKeyDown || msg == WmSysKeyDown;
            bool up = msg == WmKeyUp || msg == WmSysKeyUp;
            if ((down || up) && !injected)
            {
                if (_pressRelease != null)
                {
                    var r = _pressRelease.Feed(vk, down, time);
                    foreach (var action in r.Dispatch)
                        _dispatch(action);
                    if (r.Swallow) return (IntPtr)1;
                }
                if (_modal != null &&
                    FeedModal(vk, down, time))
                    return (IntPtr)1;
                if (_detector != null)
                    foreach (var bind in _detector.Feed(
                        vk, down, time))
                        _dispatch(bind.Action);
            }
            return IntPtr.Zero;
        }

        private IntPtr HookProc(int nCode, IntPtr wParam,
            IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 &&
                    (_detector != null ||
                     _pressRelease != null ||
                     _modal != null))
                {
                    int msg = wParam.ToInt32();
                    bool down = msg == WmKeyDown ||
                        msg == WmSysKeyDown;
                    bool up = msg == WmKeyUp || msg == WmSysKeyUp;
                    if (down || up)
                    {
                        var data = Marshal.PtrToStructure<
                            KbdLlHookStruct>(lParam);
                        if ((data.Flags & LlkHfInjected) == 0)
                        {
                            // hold lane first: a swallowed
                            // key never reaches double-tap
                            // detection or the foreground.
                            if (_pressRelease != null)
                            {
                                var r = _pressRelease.Feed(
                                    (int)data.VkCode, down,
                                    data.Time);
                                foreach (var action in
                                    r.Dispatch)
                                {
                                    try { _dispatch(action); }
                                    catch (Exception ex)
                                    {
                                        _logError("hold " +
                                            action, ex);
                                    }
                                }
                                if (r.Swallow)
                                    return (IntPtr)1;
                            }
                            // modal lane next: armed
                            // steps are consumed before
                            // double-tap detection.
                            if (_modal != null &&
                                FeedModal((int)data.VkCode,
                                    down,
                                    Environment.TickCount64))
                                return (IntPtr)1;
                            if (_detector != null)
                                foreach (var bind in
                                    _detector.Feed(
                                        (int)data.VkCode, down,
                                        data.Time))
                                {
                                    try
                                    {
                                        _dispatch(bind.Action);
                                    }
                                    catch (Exception ex)
                                    {
                                        _logError("double-tap " +
                                            bind.Slug, ex);
                                    }
                                }
                        }
                    }
                }
            }
            catch (Exception ex)
            { _logError("keyboard hook", ex); }
            return _registrar.CallNextHook(_hook, nCode,
                wParam, lParam);
        }

        // one modal-lane event; true = swallowed.
        // dispatch + indicator callbacks run on the
        // hook thread; the shell queues both onto
        // the ui thread, so the hook never blocks.
        private bool FeedModal(int vk, bool down, long time)
        {
            if (_modal == null) return false;
            var r = _modal.Feed(vk, down, time);
            foreach (var action in r.Dispatch)
            {
                try { _dispatch(action); }
                catch (Exception ex)
                { _logError("modal chord " + action, ex); }
            }
            if (r.Note != null) _log(r.Note);
            if (r.IndicatorChanged)
                NotifyArmed(r.Indicator);
            ArmModalTimer();
            return r.Swallow;
        }

        private void NotifyArmed(string? indicator)
        {
            try { _notifyArmed?.Invoke(indicator); }
            catch (Exception ex)
            { _logError("modal indicator", ex); }
        }

        // timeout sweep so the indicator clears with
        // no next key. one timer, re-armed per step.
        private void ArmModalTimer()
        {
            _modalTimer?.Dispose();
            _modalTimer = null;
            if (_modal == null || !_modal.Armed) return;
            var machine = _modal;
            _modalTimer = new System.Threading.Timer(_ =>
            {
                if (_modal != machine) return;
                var r = machine.Tick(
                    Environment.TickCount64);
                if (r.Note != null) _log(r.Note);
                if (r.IndicatorChanged)
                    NotifyArmed(r.Indicator);
            }, null, machine.TimeoutMs + 50,
                System.Threading.Timeout.Infinite);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg,
            IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmHotkey && _byId.TryGetValue(
                    wParam.ToInt32(), out var bind))
            {
                handled = true;
                try { _dispatch(bind.Action); }
                catch (Exception ex)
                { _logError("hotkey " + bind.Slug, ex); }
            }
            return IntPtr.Zero;
        }

        private static KeybindDef ToDef(
            HotkeyBindDescriptor bind) => new KeybindDef
        {
            Slug = bind.Slug,
            Action = bind.Action,
            Label = bind.Label,
            Display = bind.Display,
            Modifiers = (HotkeyModifiers)bind.Modifiers,
            VirtualKey = bind.VirtualKey,
            DoubleTap = bind.DoubleTap,
            Hold = bind.Hold,
            Kind = string.IsNullOrEmpty(bind.Kind)
                ? ModalKind.Command : bind.Kind,
        };

        public void Dispose()
        {
            UnregisterAll();
            Detach();
            _hwnd = IntPtr.Zero;
        }
    }
}
