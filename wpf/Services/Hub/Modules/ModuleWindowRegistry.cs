using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // shell-owned tracking for module windows (hot-swap
    // tier 2, oz go dec 19 2026): topmost policy, the
    // passkey-ceremony topmost drop, and fullscreen
    // tracking live here, not in the module generation.
    // entries hold WeakReferences only -- a strong window
    // reference (or a forgotten callback) would pin the
    // collectible load context and zombie the generation.
    // callbacks are dropped on unregister / generation
    // drain, which the host forces.
    public sealed class ModuleWindowRegistry
    {
        // ceremony drop (UiThread) consults the shared
        // registry so registered module windows are
        // dropped explicitly, not only by enumeration
        // luck. set by MainWindow at module init.
        public static ModuleWindowRegistry? Shared
            { get; set; }

        private sealed class Entry
        {
            public string ModuleId = "";
            public int Generation;
            public WeakReference<Window> WindowRef =
                new WeakReference<Window>(null!);
            public ModuleWindowDescriptor Descriptor =
                new ModuleWindowDescriptor();
            public Action<bool>? OnFullscreenChanged;
            public bool FullscreenHidden;
            // pin intent: descriptor default, moved only
            // by explicit SetPinned. the ceremony drop and
            // lost z-order fights change Window.Topmost,
            // never this -- the poll reasserts from intent
            // (oz dec 20 2026 pet behind Dia).
            public bool Pinned;
            // last actual SetWindowPos reassert
            // (dec 21 2026 churn guard: poll
            // reasserts only on bit-lost /
            // foreground change / heartbeat)
            public DateTime LastReassertUtc =
                DateTime.MinValue;
        }

        private sealed class Handle :
            IModuleWindowHandle
        {
            private readonly ModuleWindowRegistry _owner;
            private Entry? _entry;

            public Handle(ModuleWindowRegistry owner,
                Entry entry)
            {
                _owner = owner;
                _entry = entry;
            }

            public string Key =>
                _entry?.Descriptor.Key ?? "";
            public bool IsFullscreenHidden =>
                _entry?.FullscreenHidden ?? false;

            public void SetPinned(bool pinned)
            {
                if (_entry == null) return;
                _owner.SetPinned(_entry, pinned);
            }

            public void Dispose()
            {
                if (_entry == null) return;
                _owner.Unregister(_entry);
                _entry = null;
            }
        }

        private readonly Log _log;
        private readonly List<Entry> _entries =
            new List<Entry>();
        // one 1s poll rides both jobs: fullscreen probe
        // + topmost reassert for pinned windows.
        private readonly DispatcherTimer _pollTimer;
        private bool _fullscreen;
        private IntPtr _lastForeground =
            IntPtr.Zero;
        private int _reassertCount;

        public ModuleWindowRegistry(Log log)
        {
            _log = log;
            _pollTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1),
            };
            _pollTimer.Tick += (_, _) => Poll();
        }

        public IModuleWindowHandle Register(
            string moduleId, int generation, Window window,
            ModuleWindowDescriptor descriptor,
            Action<bool>? onFullscreenChanged)
        {
            Prune();
            var entry = new Entry
            {
                ModuleId = moduleId,
                Generation = generation,
                WindowRef =
                    new WeakReference<Window>(window),
                Descriptor = descriptor,
                OnFullscreenChanged = onFullscreenChanged,
                FullscreenHidden = _fullscreen &&
                    descriptor.HideOnFullscreen,
                Pinned = descriptor.DefaultPinned,
            };
            _entries.Add(entry);
            // shell applies the topmost ask; ceremony
            // drop overrides it temporarily regardless --
            // including a window registered mid-ceremony,
            // which the drop already ran past: it starts
            // unpinned and the poll reasserts it once the
            // ceremony ends. immediate reassert covers
            // swap/handoff (new generation window shown
            // before/without waiting for the next poll).
            window.Topmost = entry.Pinned &&
                !UiThread.CeremonyActive;
            Reassert(entry, window, immediate: true);
            EnsureTimer();
            _log.Write("module window registered: " +
                moduleId + " gen " + generation + " " +
                descriptor.Key + " pinned=" +
                descriptor.DefaultPinned +
                " fullscreen-hide=" +
                descriptor.HideOnFullscreen +
                " click-through=" +
                descriptor.ClickThrough);
            return new Handle(this, entry);
        }

        private void Unregister(Entry entry)
        {
            entry.OnFullscreenChanged = null;
            _entries.Remove(entry);
            StopTimerIfIdle();
        }

        // host drain backstop: every registration of the
        // generation drops, callback included, whether
        // the module remembered or not.
        public void UnregisterGeneration(string moduleId,
            int generation)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var e = _entries[i];
                if (e.ModuleId == moduleId &&
                    e.Generation == generation)
                {
                    e.OnFullscreenChanged = null;
                    _entries.RemoveAt(i);
                }
            }
            StopTimerIfIdle();
        }

        private void SetPinned(Entry entry, bool pinned)
        {
            if (!entry.WindowRef.TryGetTarget(out var w))
                return;
            if (w.Dispatcher.CheckAccess())
                ApplyPinned(entry, w, pinned);
            else
                w.Dispatcher.BeginInvoke(new Action(
                    () => ApplyPinned(entry, w, pinned)));
        }

        // ui thread only (poll + register + SetPinned all
        // marshal here), so entry state stays single-
        // threaded. pinning during the ceremony records
        // intent but does not raise the window over the
        // picker; the poll resumes it after.
        private void ApplyPinned(Entry entry, Window w,
            bool pinned)
        {
            entry.Pinned = pinned;
            if (!pinned || UiThread.CeremonyActive)
                w.Topmost = false;
            else
            {
                w.Topmost = true;
                Reassert(entry, w, immediate: true);
            }
            EnsureTimer();
            StopTimerIfIdle();
        }

        // z-order reassert (core
        // WindowTopmost.DecideReassert): pinned +
        // visible + no ceremony + not fullscreen-
        // hidden, and z-order plausibly changed
        // (topmost bit lost / foreground changed /
        // 60s heartbeat / immediate register-pin-
        // transition) -> back to the front of the
        // topmost band, SWP_NOACTIVATE so focus
        // never moves. dec 21 2026: the poll used
        // to SetWindowPos every pinned window
        // every second unconditionally (dnd/tray
        // churn bursts while music played, pet +
        // toasts pinned); steady state now spends
        // zero. every actual reassert logs its
        // reason + running count so diagnostics
        // can prove the rate.
        private void Reassert(Entry entry, Window w,
            bool immediate = false,
            bool foregroundChanged = false)
        {
            try
            {
                var hwnd =
                    new WindowInteropHelper(w).Handle;
                bool bitSet = hwnd != IntPtr.Zero &&
                    (GetWindowLongPtr(hwnd, GwlExStyle)
                        .ToInt64() & WsExTopmost) != 0;
                double secs = entry.LastReassertUtc ==
                        DateTime.MinValue
                    ? double.MaxValue
                    : (DateTime.UtcNow -
                        entry.LastReassertUtc)
                        .TotalSeconds;
                var (action, reason) = WindowTopmost
                    .DecideReassert(entry.Pinned,
                        w.IsVisible,
                        UiThread.CeremonyActive,
                        entry.FullscreenHidden,
                        bitSet, foregroundChanged,
                        secs, immediate);
                if (action !=
                    WindowTopmostAction.Reassert)
                    return;
                if (!w.Topmost) w.Topmost = true;
                if (hwnd == IntPtr.Zero) return;
                SetWindowPos(hwnd, HwndTopmost,
                    0, 0, 0, 0,
                    WindowTopmost.ReassertFlags);
                entry.LastReassertUtc = DateTime.UtcNow;
                _reassertCount++;
                _log.Write("topmost reassert " +
                    entry.ModuleId + "/" +
                    entry.Descriptor.Key +
                    " reason=" + reason +
                    " count=" + _reassertCount);
            }
            catch (Exception ex)
            {
                _log.Error("module " + entry.ModuleId +
                    " topmost reassert", ex);
            }
        }

        private void EnsureTimer()
        {
            foreach (var e in _entries)
                if (e.Descriptor.HideOnFullscreen ||
                    e.Pinned)
                {
                    if (!_pollTimer.IsEnabled)
                        _pollTimer.Start();
                    return;
                }
        }

        // pin intent for one window, if
        // registered (la.palette snapshot
        // handoff: intent, not the ceremony-
        // dropped Topmost flag). null = not a
        // registered module window.
        public bool? PinnedIntent(Window window)
        {
            Prune();
            foreach (var e in _entries)
                if (e.WindowRef.TryGetTarget(
                        out var w) &&
                    ReferenceEquals(w, window))
                    return e.Pinned;
            return null;
        }

        // pin-button toggle on a module window
        // (shell WindowPin): move registry
        // intent with it, or the reassert poll
        // undoes an unpin within a second.
        // ApplyPinned respects the ceremony.
        public void SyncPinned(Window window,
            bool pinned)
        {
            foreach (var e in _entries.ToArray())
                if (e.WindowRef.TryGetTarget(
                        out var w) &&
                    ReferenceEquals(w, window))
                    SetPinned(e, pinned);
        }

        // live registered windows, for the ceremony
        // drop. transient strong refs only.
        public List<Window> RegisteredWindows()
        {
            Prune();
            var windows = new List<Window>();
            foreach (var e in _entries)
                if (e.WindowRef.TryGetTarget(out var w))
                    windows.Add(w);
            return windows;
        }

        public int RegisteredCount
        {
            get { Prune(); return _entries.Count; }
        }

        private void Prune()
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
                if (!_entries[i].WindowRef
                        .TryGetTarget(out _))
                {
                    _entries[i].OnFullscreenChanged = null;
                    _entries.RemoveAt(i);
                }
            StopTimerIfIdle();
        }

        private void StopTimerIfIdle()
        {
            bool any = false;
            foreach (var e in _entries)
                if (e.Descriptor.HideOnFullscreen ||
                    e.Pinned)
                    any = true;
            if (!any && _pollTimer.IsEnabled)
                _pollTimer.Stop();
        }

        // ---- fullscreen tracking (probe moved from
        // la.pet, same shape as approvals
        // respect-fullscreen): foreground window covers
        // its whole monitor, is not maximized, and is
        // not a deck window. probe failure = not
        // fullscreen (show, never silently swallow a
        // module window). the same 1s tick reasserts
        // topmost for pinned visible windows, after the
        // fullscreen callbacks so a pet just shown again
        // reasserts on the same tick. ----

        private void Poll()
        {
            Prune();
            bool fs = ForegroundIsFullscreen();
            var fg = GetForegroundWindow();
            bool foregroundChanged =
                fg != _lastForeground;
            _lastForeground = fg;
            if (fs != _fullscreen)
            {
                _fullscreen = fs;
                // transitions were silent before
                // dec 21 2026; dnd/fullscreen churn
                // needs them in diagnostics
                _log.Write("fullscreen foreground " +
                    (fs ? "entered" : "exited"));
                foreach (var e in _entries.ToArray())
                {
                    if (!e.Descriptor.HideOnFullscreen)
                        continue;
                    e.FullscreenHidden = fs;
                    try
                    {
                        e.OnFullscreenChanged?.Invoke(fs);
                    }
                    catch (Exception ex)
                    {
                        _log.Error("module " + e.ModuleId +
                            " fullscreen callback", ex);
                    }
                }
            }
            foreach (var e in _entries.ToArray())
                if (e.WindowRef.TryGetTarget(out var w))
                    Reassert(e, w,
                        foregroundChanged:
                            foregroundChanged);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll",
            EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(
            IntPtr hWnd, int nIndex);
        private const int GwlExStyle = -20;
        private const long WsExTopmost = 0x00000008;
        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int cx, int cy, uint flags);
        private static readonly IntPtr HwndTopmost =
            new IntPtr(-1);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(
            IntPtr hWnd, out NativeRect rect);
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(
            IntPtr hWnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(
            IntPtr hMon, ref NativeMonitorInfo info);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential,
            CharSet = CharSet.Auto)]
        private struct NativeMonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public uint Flags;
        }

        private static bool ForegroundIsFullscreen()
        {
            try
            {
                var fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                bool own = false;
                var app = Application.Current;
                if (app != null)
                    foreach (Window w in app.Windows)
                    {
                        var helper =
                            new WindowInteropHelper(w);
                        if (helper.Handle == fg)
                            own = true;
                    }
                if (!GetWindowRect(fg, out var rect))
                    return false;
                var mon = MonitorFromWindow(fg, 2);
                var info = new NativeMonitorInfo
                {
                    Size = Marshal.SizeOf<
                        NativeMonitorInfo>(),
                };
                if (mon == IntPtr.Zero ||
                    !GetMonitorInfo(mon, ref info))
                    return false;
                // maximized excluded (IsZoomed): a
                // maximized browser covers its monitor
                // exactly like fullscreen video does, and
                // rect-only hid the pet behind Dia
                // (oz dec 20 2026 18:11 cst). verdict in
                // core WindowTopmost, unit-tested.
                return WindowTopmost
                    .IsFullscreenForeground(
                        WindowTopmost.CoversMonitor(
                            rect.Left, rect.Top,
                            rect.Right, rect.Bottom,
                            info.Monitor.Left,
                            info.Monitor.Top,
                            info.Monitor.Right,
                            info.Monitor.Bottom),
                        IsZoomed(fg), own);
            }
            catch { return false; }
        }
    }
}
