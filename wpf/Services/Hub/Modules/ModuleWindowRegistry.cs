using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using CasuDeck.Contracts;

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
        private readonly DispatcherTimer _fullscreenTimer;
        private bool _fullscreen;

        public ModuleWindowRegistry(Log log)
        {
            _log = log;
            _fullscreenTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1),
            };
            _fullscreenTimer.Tick += (_, _) =>
                PollFullscreen();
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
            };
            _entries.Add(entry);
            // shell applies the topmost ask; ceremony
            // drop overrides it temporarily regardless
            window.Topmost = descriptor.DefaultPinned;
            if (descriptor.HideOnFullscreen &&
                !_fullscreenTimer.IsEnabled)
                _fullscreenTimer.Start();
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
                w.Topmost = pinned;
            else
                w.Dispatcher.BeginInvoke(new Action(
                    () => w.Topmost = pinned));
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
                if (e.Descriptor.HideOnFullscreen)
                    any = true;
            if (!any && _fullscreenTimer.IsEnabled)
                _fullscreenTimer.Stop();
        }

        // ---- fullscreen tracking (probe moved from
        // la.pet, same shape as approvals
        // respect-fullscreen): foreground window covers
        // its whole monitor and is not a deck window.
        // probe failure = not fullscreen (show, never
        // silently swallow a module window). ----

        private void PollFullscreen()
        {
            Prune();
            bool fs = ForegroundIsFullscreen();
            if (fs == _fullscreen) return;
            _fullscreen = fs;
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

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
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
                var app = Application.Current;
                if (app != null)
                    foreach (Window w in app.Windows)
                    {
                        var helper =
                            new WindowInteropHelper(w);
                        if (helper.Handle == fg)
                            return false;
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
                return rect.Left <= info.Monitor.Left &&
                    rect.Top <= info.Monitor.Top &&
                    rect.Right >= info.Monitor.Right &&
                    rect.Bottom >= info.Monitor.Bottom;
            }
            catch { return false; }
        }
    }
}
