using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // always-on-top per window (oz dec 16 2026, defaults
    // reversed dec 18 2026 13:00 cst): only irc/prompt/
    // palette default Topmost=true (core WindowTopmost),
    // with a per-window
    // pin toggle in its chrome, persisted in ini
    // [windows] topmost.<key>=1|0, state visible on the
    // button (pinned/unpinned). hub.pin palette command /
    // bindable keybind toggles the active window.
    // inventory: palette, prompt, irc slide-out,
    // ansi popout, approvals, dialogue cards, agent views,
    // audit, logs, options, cheatsheet, search, library,
    // pond, eq, visualizer. ghost snap preview is
    // hit-test-invisible plumbing, always topmost, no
    // toggle. visualizer fullscreen keeps its pin state
    // (default pinned like everything else now).
    //
    // geometry (hot-swap slice 1, dec 16 2026): singleton
    // surfaces (core WindowGeometry.ShouldPersist) also
    // persist [windows] size.<key>/pos.<key> here, applied
    // synchronously at Attach (before Show, clamped to the
    // work area) and saved debounced on move/resize +
    // on Closing. the ui snapshot still overrides for
    // windows open at capture -- it is the exact-session
    // record; ini geometry is the durable default under it
    // for first-open-after-restart. excluded keys and why:
    // core WindowGeometry header.
    public static class WindowPin
    {
        private sealed class Entry
        {
            public string Key = "";
            public IniStore? Ini;
            public Button? Button;
            public bool ReserveSpace;
            public bool ShowButton = true;
            public bool Geometry;
            public DispatcherTimer? SaveTimer;
            public string LastSavedGeometry = "";
        }

        private static readonly Dictionary<Window, Entry>
            Entries = new Dictionary<Window, Entry>();

        // reserveSpace (default): every deck window's
        // header close sits top-right, so the pin gets
        // its own measured layout column instead of
        // overlaying header controls (oz dec 16 2026:
        // pin over "close (esc)" in prompt, ansi viewer,
        // options -- button overflow is no bueno; audit
        // found every attach site has a top-right close).
        // reserveSpace=false only for a window proven to
        // have no top-right header controls.
        // showButton=false: pinned-by-nature windows (the
        // la.playa bar, appbar/tab-strip mode -- oz dec 16
        // 2026: pin button doesn't need to be there). no
        // button injected, ini topmost.<key> ignored (a
        // stale unpinned value must not strand it), and
        // Toggle/ToggleActive skip it; SetPinned still
        // works so config (ui always_on_top) stays the
        // bar's authority.
        // iniWins=false (la.palette explicit pin,
        // contract v6): defaultPinned is the
        // authoritative intent for this attach
        // (snapshot handoff); the async ini
        // re-read below is skipped so a lagging
        // ini write cannot override the handoff.
        // toggles still persist.
        public static void Attach(Window window, IniStore? ini,
            string key, bool? defaultPinned = null,
            bool reserveSpace = true, bool showButton = true,
            bool iniWins = true)
        {
            if (Entries.ContainsKey(window)) return;
            var entry = new Entry
            {
                Key = key, Ini = ini,
                ReserveSpace = reserveSpace,
                ShowButton = showButton,
            };
            Entries[window] = entry;
            window.Topmost = defaultPinned ??
                WindowTopmost.DefaultPinned(key);
            entry.Geometry = ini != null && showButton &&
                WindowGeometry.ShouldPersist(key);
            if (entry.Geometry)
            {
                // apply before Show so first open lands in
                // place, not center-then-jump; cached ini
                // section, no io on the ui thread
                ApplySavedGeometry(window, entry);
                window.SizeChanged += (_, _) =>
                    ScheduleGeometrySave(window, entry);
                window.LocationChanged += (_, _) =>
                    ScheduleGeometrySave(window, entry);
                window.Closing += (_, _) =>
                    SaveGeometry(window, entry);
            }
            if (showButton)
                window.Loaded += (_, _) => InjectButton(window,
                    entry);
            window.Closed += (_, _) =>
            {
                entry.SaveTimer?.Stop();
                Entries.Remove(window);
            };
            if (ini != null && showButton && iniWins)
            {
                _ = LoadAsync(window, entry,
                    window.Topmost);
            }
        }

        private static void ApplySavedGeometry(
            Window window, Entry entry)
        {
            try
            {
                var values = entry.Ini!
                    .SectionValuesCached("windows");
                values.TryGetValue("size." + entry.Key,
                    out var sizeRaw);
                values.TryGetValue("pos." + entry.Key,
                    out var posRaw);
                var geom = WindowGeometry.Parse(
                    sizeRaw, posRaw);
                if (geom.IsEmpty) return;
                var work = SystemParameters.WorkArea;
                var clamped = WindowGeometry.Clamp(geom,
                    work.Left, work.Top,
                    work.Width, work.Height,
                    window.MinWidth, window.MinHeight,
                    window.MaxWidth, window.MaxHeight,
                    window.Width, window.Height);
                if (clamped.HasSize)
                {
                    window.Width = clamped.Width!.Value;
                    window.Height = clamped.Height!.Value;
                }
                if (clamped.HasPos)
                {
                    window.WindowStartupLocation =
                        WindowStartupLocation.Manual;
                    window.Left = clamped.Left!.Value;
                    window.Top = clamped.Top!.Value;
                }
                entry.LastSavedGeometry =
                    GeometrySignature(window);
            }
            catch { /* xaml geometry stands */ }
        }

        private static string GeometrySignature(
            Window window)
        {
            var (left, top, width, height) =
                NormalBounds(window);
            if (width <= 0 || height <= 0) return "";
            return WindowGeometry.FormatSize(width, height) +
                "@" + WindowGeometry.FormatPos(left, top);
        }

        // windowed bounds: maximized/minimized geometry is
        // the screen/taskbar slot, not where oz left the
        // window; RestoreBounds is the windowed truth
        private static (double Left, double Top,
            double Width, double Height) NormalBounds(
            Window window)
        {
            if (window.WindowState != WindowState.Normal)
            {
                var b = window.RestoreBounds;
                return (b.Left, b.Top, b.Width, b.Height);
            }
            return (window.Left, window.Top,
                window.Width, window.Height);
        }

        private static void ScheduleGeometrySave(
            Window window, Entry entry)
        {
            // drag/resize fires continuously; write once
            // the geometry settles
            entry.SaveTimer ??= new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(750),
            };
            entry.SaveTimer.Stop();
            entry.SaveTimer.Tick -= OnSaveTimerTick;
            entry.SaveTimer.Tick += OnSaveTimerTick;
            entry.SaveTimer.Tag = (window, entry);
            entry.SaveTimer.Start();
        }

        private static void OnSaveTimerTick(
            object? sender, EventArgs e)
        {
            if (sender is DispatcherTimer timer &&
                timer.Tag is ValueTuple<Window, Entry> pair)
            {
                timer.Stop();
                SaveGeometry(pair.Item1, pair.Item2);
            }
        }

        private static void SaveGeometry(Window window,
            Entry entry)
        {
            if (entry.Ini == null) return;
            var (left, top, width, height) =
                NormalBounds(window);
            if (double.IsNaN(left) || double.IsNaN(top) ||
                double.IsNaN(width) ||
                double.IsNaN(height) ||
                width <= 0 || height <= 0)
                return;
            var signature = WindowGeometry.FormatSize(
                    width, height) + "@" +
                WindowGeometry.FormatPos(left, top);
            if (signature == entry.LastSavedGeometry)
                return;
            entry.LastSavedGeometry = signature;
            _ = entry.Ini.SetManyAsync(
                new (string, string, string?)[]
                {
                    ("windows", "size." + entry.Key,
                        WindowGeometry.FormatSize(
                            width, height)),
                    ("windows", "pos." + entry.Key,
                        WindowGeometry.FormatPos(
                            left, top)),
                });
        }

        private static async System.Threading.Tasks.Task
            LoadAsync(Window window, Entry entry,
                bool defaultPinned)
        {
            try
            {
                var values = await entry.Ini!
                    .SectionValuesAsync("windows");
                if (values.TryGetValue(
                        "topmost." + entry.Key, out var v))
                {
                    bool pinned = v.Trim() != "0";
                    _ = window.Dispatcher.BeginInvoke(new Action(
                        () => SetPinned(window, pinned,
                            persist: false)));
                }
            }
            catch { /* default stands */ }
        }

        // generation drain detach (la.irc extraction):
        // a module window that was never shown never
        // raises Closed, so the Closed cleanup above
        // never runs and Entries would root the
        // collectible generation forever (gen 3 zombie,
        // dec 20 2026). the shell module context calls
        // this at drain for every window it pinned.
        public static void Detach(Window window)
        {
            if (Entries.TryGetValue(window, out var entry))
            {
                entry.SaveTimer?.Stop();
                Entries.Remove(window);
            }
        }

        public static bool IsPinned(Window window) =>
            window.Topmost;

        public static void Toggle(Window window)
        {
            if (Entries.TryGetValue(window, out var entry)
                && !entry.ShowButton)
                return; // pinned by nature, no toggle
            SetPinned(window, !window.Topmost, persist: true);
        }

        // hub.pin: toggle whichever deck window is active
        public static bool ToggleActive()
        {
            foreach (Window w in Application.Current.Windows)
            {
                if (w.IsActive
                    && Entries.TryGetValue(w, out var entry)
                    && entry.ShowButton)
                {
                    Toggle(w);
                    return true;
                }
            }
            return false;
        }

        public static void SetPinned(Window window,
            bool pinned, bool persist)
        {
            window.Topmost = pinned;
            // module windows: pin intent lives in
            // the shell registry too (its poll
            // reasserts Topmost from intent), so a
            // pin-button toggle must move intent
            // or the poll undoes the toggle within
            // a second (la.palette/irc default-
            // pinned surfaces). ceremony drop sets
            // Topmost directly, never through
            // here, so intent survives it.
            ModuleWindowRegistry.Shared
                ?.SyncPinned(window, pinned);
            if (Entries.TryGetValue(window, out var entry))
            {
                RefreshButton(entry, pinned);
                if (persist && entry.Ini != null)
                    _ = entry.Ini.SetAsync("windows",
                        "topmost." + entry.Key,
                        pinned ? "1" : "0");
            }
        }

        private static void RefreshButton(Entry entry,
            bool pinned)
        {
            if (entry.Button == null) return;
            entry.Button.Content = pinned ? "pinned" : "pin";
            entry.Button.Opacity = pinned ? 1.0 : 0.55;
            entry.Button.ToolTip = pinned
                ? "always on top — click to unpin"
                : "not always on top — click to pin";
        }

        private static void InjectButton(Window window,
            Entry entry)
        {
            if (entry.Button != null) return;
            var button = new Button
            {
                FontSize = 9,
                Padding = new Thickness(6, 1, 6, 1),
                MinHeight = 18,
                HorizontalAlignment =
                    HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                // reserved-space windows: pin owns the
                // top-right corner, content shrinks left
                // of it. overlay windows: sit left of the
                // usual close x in headers.
                Margin = entry.ReserveSpace
                    ? new Thickness(0, 2, 4, 0)
                    : new Thickness(0, 2, 52, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            try
            {
                button.Style = (Style)window.FindResource(
                    "ChipButton");
            }
            catch { /* unstyled fallback */ }
            button.Click += (_, _) => Toggle(window);
            entry.Button = button;
            RefreshButton(entry, window.Topmost);

            // overlay into the root grid (Border > Grid in
            // every deck window); span all rows/cols so it
            // floats in the chrome corner
            // unwrap hosted surfaces (la.irc extraction:
            // window > UserControl > Border > Grid);
            // pin still lands in the surface root grid
            // so reserve/header geometry is unchanged
            object? pinContent = window.Content;
            while (pinContent is
                       System.Windows.Controls
                           .ContentControl cc &&
                   cc.Content != null &&
                   !(cc.Content is Grid))
                pinContent = cc.Content;
            Grid? grid = null;
            if (pinContent is Border border &&
                border.Child is Grid g)
                grid = g;
            else if (pinContent is Grid gg)
                grid = gg;
            if (grid == null) return;
            if (entry.ReserveSpace)
            {
                // reserve the pin's own measured column
                // (oz dec 16 22:50 cst: ansi viewer pin
                // overlapped close at narrow widths; fixed
                // 62 was a guess). content shrinks left of
                // pin+close, no overlap any width.
                // measure the wider "pinned" label even
                // when currently unpinned, or toggling pin
                // on grows the button into the close
                var content = button.Content;
                button.Content = "pinned";
                button.Measure(new Size(
                    double.PositiveInfinity,
                    double.PositiveInfinity));
                button.Content = content;
                double reserve = Math.Max(62,
                    button.DesiredSize.Width + 12);
                var m = grid.Margin;
                grid.Margin = new Thickness(m.Left, m.Top,
                    m.Right + reserve, m.Bottom);
                // the pin is a grid child, so shrinking
                // the grid shifted the pin left onto the
                // close it was reserving space from (ci
                // 140/141 overlap). negative right margin
                // puts it back in the reserved strip
                // between grid edge and window edge;
                // grid does not clip by default.
                button.Margin = new Thickness(0, 2,
                    4 - reserve, 0);
            }
            Grid.SetRowSpan(button,
                Math.Max(1, grid.RowDefinitions.Count));
            Grid.SetColumnSpan(button,
                Math.Max(1, grid.ColumnDefinitions.Count));
            Panel.SetZIndex(button, 999);
            grid.Children.Add(button);
        }
    }
}
