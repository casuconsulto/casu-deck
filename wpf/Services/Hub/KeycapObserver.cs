using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using CasuDeck.Contracts;

namespace LaplayaWpf.Services
{
    // shell keycap observer (oz dec 19 2026 keyboard
    // transform; docs/la-pet.md privacy hard lines).
    // this is the keybinds-module-to-be seam: the
    // shell owns key observation, modules only ever
    // receive KeycapEvent render hints through
    // contracts, generation-scoped.
    //
    // mechanism: raw input (WM_INPUT +
    // RIDEV_INPUTSINK), chosen over extending the
    // double-tap WH_KEYBOARD_LL hook:
    // - an ll hook sits synchronously in the system
    //   input chain: every keystroke waits for our
    //   callback, a slow callback delays typing
    //   everywhere, windows silently removes hooks
    //   past LowLevelHooksTimeout, and the shape can
    //   suppress keys -- highest keylogger
    //   resemblance, av/edr bait.
    // - raw input is a post-dispatch notification on
    //   our own window queue: it cannot delay, alter,
    //   or swallow input; worst failure is we miss
    //   events and typing is untouched. registration
    //   is explicit and removable the moment the
    //   last subscriber leaves.
    // - perf: one wm_input per key event, only while
    //   subscribed (pet opt-in, default off); parse
    //   is a fixed struct read into a reused buffer.
    // still global key identity -- said plainly. the
    // privacy shape is in what never happens: no
    // buffer, history, log, persistence, or
    // transmission of key data in this class or its
    // consumers; identity forwards to light one
    // keycap that frame and is dropped. log lines
    // here are subscribe/unsubscribe/gate counts
    // only, never key data (audit test scans this
    // file + consumers for the forbidden shapes).
    //
    // gates, in order, before forwarding:
    // - no subscribers: not even registered.
    // - passkey ceremony (UiThread.CeremonyActive):
    //   forwarding stops before the picker opens;
    //   subscribers are notified to end key-driven
    //   forms. secure desktop (uac/logon) never
    //   reaches raw input at all.
    // - password field, best-effort + imperfect:
    //   classic win32 password edits (es_password
    //   style / password class) are excluded;
    //   browser/custom-rendered fields expose no
    //   reliable cross-app signal and are NOT
    //   reliably excluded. named in settings help
    //   + spec, not hidden.
    // - injected/synthetic events (no device handle)
    //   dropped best-effort, same stance as the
    //   double-tap hook's llkhf_injected ignore.
    public sealed class KeycapObserver : IDisposable
    {
        private const int WmInput = 0x00FF;
        private const uint RidInput = 0x10000003;
        private const uint RidevInputSink = 0x00000100;
        private const uint RidevRemove = 0x00000001;
        private const ushort UsagePageGeneric = 0x01;
        private const ushort UsageKeyboard = 0x06;
        private const ushort RiKeyBreak = 0x01;
        private const ushort RiKeyE0 = 0x02;
        private const int GwlStyle = -16;
        private const long EsPassword = 0x0020;

        [StructLayout(LayoutKind.Sequential)]
        private struct RawInputDevice
        {
            public ushort UsagePage;
            public ushort Usage;
            public uint Flags;
            public IntPtr Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RawInputHeader
        {
            public uint Type;
            public uint Size;
            public IntPtr Device;
            public IntPtr WParam;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RawKeyboard
        {
            public ushort MakeCode;
            public ushort Flags;
            public ushort Reserved;
            public ushort VKey;
            public uint Message;
            public uint ExtraInformation;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThreadInfo
        {
            public uint Size;
            public uint Flags;
            public IntPtr Active;
            public IntPtr Focus;
            public IntPtr Capture;
            public IntPtr MenuOwner;
            public IntPtr MoveSize;
            public IntPtr Caret;
            public int CaretLeft;
            public int CaretTop;
            public int CaretRight;
            public int CaretBottom;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(
            RawInputDevice[] devices, uint count,
            uint size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(
            IntPtr rawInput, uint command, IntPtr data,
            ref uint size, uint headerSize);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(
            IntPtr hwnd, out uint processId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetGUIThreadInfo(
            uint threadId, ref GuiThreadInfo info);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(
            IntPtr hwnd, System.Text.StringBuilder name,
            int max);

        [DllImport("user32.dll", EntryPoint =
            "GetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr(
            IntPtr hwnd, int index);

        private sealed class Subscription : IDisposable
        {
            private KeycapObserver? _owner;
            public Action<KeycapEvent> OnKeycap;
            public Action<bool> OnCeremonyChanged;
            public Subscription(KeycapObserver owner,
                Action<KeycapEvent> onKeycap,
                Action<bool> onCeremonyChanged)
            {
                _owner = owner;
                OnKeycap = onKeycap;
                OnCeremonyChanged = onCeremonyChanged;
            }
            public void Dispose()
            {
                _owner?.Unsubscribe(this);
                _owner = null;
            }
        }

        private readonly Log _log;
        private readonly List<Subscription> _subs = new();
        private IntPtr _hwnd;
        private HwndSource? _source;
        private Dispatcher? _dispatcher;
        private bool _registered;
        private volatile bool _ceremony;
        private bool _disposed;
        // reused parse buffer: no per-key allocation
        private IntPtr _buffer;
        private uint _bufferSize;
        // password-focus cache: focus identity +
        // verdict, rechecked at most every 200ms
        private IntPtr _pwFocus;
        private bool _pwVerdict;
        private DateTime _pwCheckedAt = DateTime.MinValue;

        public KeycapObserver(Log log)
        {
            _log = log;
            _ceremony = UiThread.CeremonyActive;
            UiThread.CeremonyChanged += OnCeremonyChanged;
        }

        public bool CeremonyActive => _ceremony;
        public int SubscriberCount => _subs.Count;
        public bool Registered => _registered;

        // bar window handle, once it exists. modules
        // may subscribe before attach (pet shows
        // during module init, before the bar handle);
        // registration applies when both are true.
        public void Attach(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero) return;
            _hwnd = hwnd;
            _source = HwndSource.FromHwnd(hwnd);
            _dispatcher = _source?.Dispatcher ??
                Application.Current?.Dispatcher;
            _source?.AddHook(WndProc);
            SyncRegistration();
        }

        public IDisposable Subscribe(
            Action<KeycapEvent> onKeycap,
            Action<bool> onCeremonyChanged)
        {
            var sub = new Subscription(this, onKeycap,
                onCeremonyChanged);
            if (_disposed) return sub;
            _subs.Add(sub);
            _log.Write("keycap observer: subscriber " +
                "added (" + _subs.Count + " total)");
            SyncRegistration();
            return sub;
        }

        private void Unsubscribe(Subscription sub)
        {
            if (!_subs.Remove(sub)) return;
            _log.Write("keycap observer: subscriber " +
                "removed (" + _subs.Count + " total)");
            SyncRegistration();
        }

        private void SyncRegistration()
        {
            var want = !_disposed && _subs.Count > 0 &&
                _hwnd != IntPtr.Zero;
            if (want == _registered) return;
            var device = new RawInputDevice
            {
                UsagePage = UsagePageGeneric,
                Usage = UsageKeyboard,
                Flags = want
                    ? RidevInputSink : RidevRemove,
                Target = want ? _hwnd : IntPtr.Zero,
            };
            var ok = RegisterRawInputDevices(
                new[] { device }, 1,
                (uint)Marshal.SizeOf<RawInputDevice>());
            if (!ok)
            {
                _log.Write("keycap observer: raw input " +
                    (want ? "register" : "unregister") +
                    " failed, win32 error " +
                    Marshal.GetLastWin32Error());
                return;
            }
            _registered = want;
            _log.Write("keycap observer: raw input " +
                (want
                    ? "registered (opt-in subscriber " +
                      "present)"
                    : "unregistered (no subscribers; " +
                      "no key observation)"));
        }

        private void OnCeremonyChanged(bool active)
        {
            // gate flips synchronously on whatever
            // thread the ceremony used; subscriber
            // notification marshals to the ui thread
            _ceremony = active;
            _log.Write("keycap observer: ceremony " +
                (active
                    ? "on, forwarding stopped"
                    : "off, forwarding resumed"));
            void Notify()
            {
                foreach (var sub in _subs.ToArray())
                {
                    try
                    {
                        sub.OnCeremonyChanged(active);
                    }
                    catch (Exception ex)
                    {
                        _log.Error("keycap ceremony " +
                            "callback", ex);
                    }
                }
            }
            if (_dispatcher != null &&
                !_dispatcher.CheckAccess())
                _dispatcher.BeginInvoke(
                    new Action(Notify));
            else
                Notify();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg,
            IntPtr wParam, IntPtr lParam,
            ref bool handled)
        {
            if (msg != WmInput) return IntPtr.Zero;
            // never handled: raw input is a copy, the
            // focused app already has the real event
            try { OnRawInput(lParam); }
            catch (Exception ex)
            {
                _log.Error("keycap observer", ex);
            }
            return IntPtr.Zero;
        }

        private void OnRawInput(IntPtr rawInput)
        {
            if (_subs.Count == 0 || _ceremony) return;
            uint size = 0;
            var headerSize =
                (uint)Marshal.SizeOf<RawInputHeader>();
            GetRawInputData(rawInput, RidInput,
                IntPtr.Zero, ref size, headerSize);
            if (size == 0) return;
            if (size > _bufferSize)
            {
                if (_buffer != IntPtr.Zero)
                    Marshal.FreeHGlobal(_buffer);
                _buffer = Marshal.AllocHGlobal((int)size);
                _bufferSize = size;
            }
            var read = size;
            if (GetRawInputData(rawInput, RidInput,
                    _buffer, ref read, headerSize) !=
                size)
                return;
            var header = Marshal.PtrToStructure<
                RawInputHeader>(_buffer);
            // type 1 = keyboard; no device = injected
            // best-effort drop; vkey 0xff = overrun
            if (header.Type != 1 ||
                header.Device == IntPtr.Zero)
                return;
            var kb = Marshal.PtrToStructure<RawKeyboard>(
                IntPtr.Add(_buffer, (int)headerSize));
            if (kb.VKey == 0xFF) return;
            if (PasswordFieldFocused()) return;
            var ev = new KeycapEvent
            {
                ScanCode = kb.MakeCode,
                Extended =
                    (kb.Flags & RiKeyE0) != 0,
                VirtualKey = kb.VKey,
                Down = (kb.Flags & RiKeyBreak) == 0,
            };
            foreach (var sub in _subs.ToArray())
            {
                try { sub.OnKeycap(ev); }
                catch (Exception ex)
                {
                    _log.Error("keycap callback", ex);
                }
            }
            // ev is dropped here; nothing retained
        }

        // best-effort, imperfect (see class note):
        // classic password edits only.
        private bool PasswordFieldFocused()
        {
            try
            {
                var now = DateTime.UtcNow;
                var fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                var thread = GetWindowThreadProcessId(
                    fg, out _);
                var info = new GuiThreadInfo
                {
                    Size = (uint)Marshal.SizeOf<
                        GuiThreadInfo>(),
                };
                if (!GetGUIThreadInfo(thread, ref info) ||
                    info.Focus == IntPtr.Zero)
                    return false;
                if (info.Focus == _pwFocus &&
                    (now - _pwCheckedAt)
                        .TotalMilliseconds < 200)
                    return _pwVerdict;
                var wasSuppressed = _pwVerdict &&
                    _pwFocus != IntPtr.Zero;
                _pwFocus = info.Focus;
                _pwCheckedAt = now;
                var style = GetWindowLongPtr(info.Focus,
                    GwlStyle).ToInt64();
                var name = new System.Text.StringBuilder(
                    128);
                GetClassName(info.Focus, name,
                    name.Capacity);
                var cls = name.ToString();
                _pwVerdict =
                    cls.IndexOf("password",
                        StringComparison
                            .OrdinalIgnoreCase) >= 0 ||
                    (cls.IndexOf("edit",
                         StringComparison
                             .OrdinalIgnoreCase) >= 0 &&
                     (style & EsPassword) != 0);
                if (_pwVerdict && !wasSuppressed)
                    _log.Write("keycap observer: " +
                        "password field focused, " +
                        "forwarding suppressed");
                return _pwVerdict;
            }
            catch { return false; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UiThread.CeremonyChanged -=
                OnCeremonyChanged;
            _subs.Clear();
            SyncRegistration();
            try { _source?.RemoveHook(WndProc); }
            catch { }
            if (_buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
                _bufferSize = 0;
            }
        }
    }
}
