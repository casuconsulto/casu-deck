using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaLay
{
    // la.lay entry (oz dec 25 2026 spec,
    // docs/la-lay.md slice 1): generalized
    // overlay layer hosting tenant elements over
    // borderless games. this module owns the
    // pane window, summon/dismiss, focus
    // handoff, tenant tab switcher, and
    // per-element geometry/opacity persistence.
    // it owns no tenant content: surfaces come
    // from the shell-aggregated element snapshot
    // (contract v17), cached per (tenant,
    // generation, element) and removed when the
    // snapshot drops them.
    //
    // states: closed (window hidden, nothing
    // takes focus or clicks), summoned (pane
    // visible, focus in the tenant),
    // hidden-for-exclusive (pane summoned but
    // an exclusive-fullscreen app owns the
    // screen; restores without stealing
    // focus). clicking outside the pane exits
    // overlay mode (oz dec 25 2026 device
    // feedback): the click reaches the game,
    // focus loss dismisses, no mouse hook.
    // pinning is slice 2, canvas slice 3; the
    // element contract already carries both,
    // and dismiss ends overlay mode only -- a
    // pinned layer survives it.
    //
    // swap: snapshot carries last tenant +
    // summoned state; draining hides the pane and
    // drops the subscription only -- tenants and
    // their sessions are untouched. fallback:
    // bundled artifact + host last-good; module
    // absent = named dispatch failure, declared
    // commands survive. own channel/version.
    public sealed class LayModule : ICasuModule
    {
        public string Id => "la.lay";
        public string Version =>
            typeof(LayModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: la.lay speaks v17;
        // a shell contract bump must not silently
        // re-version it
        public int ContractVersion => 17;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = LayCommands.All
            .Select(c =>
                new ModuleCommandDescriptor
                {
                    Id = c.Id,
                    Module = c.Module,
                    Title = c.Title,
                    Description = c.Description,
                    Action = c.Action,
                    Keywords = c.Keywords,
                }).ToList();

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } =
            OptionsRegistry.All
                .Where(o => o.Section == "lay")
                .Select(o =>
                    new ModuleSettingsRowDescriptor
                    {
                        Section = o.Section,
                        Key = o.Key,
                        Label = o.Label,
                        Group = o.Group,
                        Kind = o.Kind.ToString()
                            .ToLowerInvariant(),
                        Default = o.Default,
                        Help = o.Help,
                        Min = o.Min,
                        Max = o.Max,
                        Step = o.Step,
                        Choices = o.Choices,
                    }).ToList();

        private IModuleHostContext? _host;
        private LayWindow? _window;
        private IModuleWindowHandle? _windowHandle;
        private IDisposable? _subscription;
        private bool _drained;
        private IReadOnlyList<OverlayElementSnapshot>
            _elements =
            Array.Empty<OverlayElementSnapshot>();
        private readonly Dictionary<string,
            UIElement> _surfaces =
            new Dictionary<string, UIElement>();
        private string _lastTenant = "";
        private string _currentTenant = "";
        private bool _summoned;
        // pane has held activation since summon:
        // arms the focus-loss poll for states
        // where no Deactivated will fire again
        // (exclusive restore, ceremony end)
        private bool _focusArmed;
        private bool _hiddenForExclusive;
        private bool _restoreSummoned;
        private IntPtr _preSummonForeground =
            IntPtr.Zero;
        private LayGeometry? _geometry;
        private string _geometryElementId = "";
        private (double L, double T, double W,
            double H) _workArea;
        private bool _applyingGeometry;
        private DispatcherTimer? _exclusiveTimer;
        private DispatcherTimer? _persistTimer;

        // test seams: foreground capture/return and
        // the notification-state probe cross to
        // user32/shell32; tests substitute them.
        internal Func<IntPtr> ForegroundProbe
            { get; set; } = GetForegroundWindow;
        internal Action<IntPtr> FocusReturn
            { get; set; } = hwnd =>
                SetForegroundWindow(hwnd);
        internal Func<int> NotificationStateProbe
            { get; set; } = QueryNotificationState;
        internal Func<IntPtr, bool> IsWindowProbe
            { get; set; } = hwnd => IsWindow(hwnd);
        // foreground classification for the
        // focus-loss verdict: owner chain and
        // process identity distinguish tenant /
        // deck windows from the game
        internal Func<IntPtr, IntPtr> OwnerProbe
            { get; set; } = hwnd =>
                GetWindow(hwnd, GwOwner);
        internal Func<IntPtr, bool>
            SameProcessProbe { get; set; } =
                IsOwnProcessWindow;
        internal IReadOnlyList<OverlayElementSnapshot>
            Elements => _elements;
        internal string LastTenant => _lastTenant;
        internal string CurrentTenant =>
            _currentTenant;
        internal bool Summoned => _summoned;
        internal bool HiddenForExclusive =>
            _hiddenForExclusive;
        internal LayWindow? Window => _window;
        internal int HostedSurfaceCount =>
            _surfaces.Count;

        public void Initialize(
            IModuleHostContext host)
        {
            _host = host;
            var window = new LayWindow();
            _window = window;
            window.TenantChosen += tenant =>
            {
                if (_summoned)
                    ShowTenant(tenant,
                        focus: true);
            };
            window.EscapePressed += () =>
                Dismiss(returnFocus: true);
            window.CloseChosen += () =>
                Dismiss(returnFocus: true);
            window.Deactivated += (_, _) =>
                OnWindowDeactivated();
            window.Activated += (_, _) =>
                _focusArmed = true;
            window.Closing += (_, e) =>
            {
                // alt+f4 / system close is a
                // dismiss, never a dead generation
                // with a closed window; Drain sets
                // _drained first and closes for real
                if (!_drained)
                {
                    e.Cancel = true;
                    Dismiss(returnFocus: true);
                }
            };
            window.LocationChanged += (_, _) =>
                ScheduleGeometryPersist();
            window.SizeChanged += (_, _) =>
                ScheduleGeometryPersist();
            bool pinned = host.GetIniValue(
                "windows", "topmost.lay")?.Trim()
                != "0";
            _windowHandle = host.RegisterWindow(
                window,
                new ModuleWindowDescriptor
                {
                    Key = "lay",
                    Title = "casu-deck la.lay",
                    DefaultPinned = pinned,
                    // user-summoned over borderless
                    // games: the shell fullscreen
                    // probe cannot tell borderless
                    // from exclusive and would hide
                    // the pane over the exact games
                    // it exists for. exclusive is
                    // probed via notification state
                    // (LayState.HideForExclusive);
                    // ceremony drop still clears
                    // topmost via the shell.
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            if (_lastTenant == "")
                _lastTenant = _host.GetIniValue(
                    "lay", "last_tenant")?.Trim()
                    ?? "";
            _elements = _host.GetOverlayElements();
            _subscription =
                _host.SubscribeOverlayElements(
                    OnElementsChanged);
            _host.Log("la.lay active: " +
                _elements.Count +
                " overlay element(s) [" +
                string.Join(", ", _elements.Select(
                    e => e.Element.Id + " (" +
                        e.TenantModuleId + " gen " +
                        e.Generation + ")")) + "]");
            // generation swap while summoned: the
            // snapshot said so, reopen on the same
            // tenant with focus (the user was
            // typing in it)
            if (_restoreSummoned)
            {
                _restoreSummoned = false;
                Summon(_currentTenant);
            }
        }

        // snapshot membership changed (tenant
        // cutover/drain/rollback). may fire on the
        // swap-driving thread; surface work
        // marshals to the window dispatcher.
        private void OnElementsChanged(
            IReadOnlyList<OverlayElementSnapshot>
                snapshot)
        {
            _elements = snapshot;
            _host?.Log("la.lay elements: " +
                snapshot.Count + " [" +
                string.Join(", ", snapshot.Select(
                    e => e.Element.Id)) + "]");
            var window = _window;
            if (window == null || _drained) return;
            if (window.Dispatcher.CheckAccess())
                ReconcileSurfaces();
            else
                window.Dispatcher.BeginInvoke(
                    new Action(ReconcileSurfaces));
        }

        // drop surfaces the snapshot no longer
        // carries (tenant drained or swapped);
        // never invoke a removed generation's
        // lifecycle callbacks. if the shown tenant
        // went away under a summoned pane, fall
        // back to another tenant or the empty
        // state; a same-tenant generation swap
        // rebuilds the surface in place.
        private void ReconcileSurfaces()
        {
            if (_drained || _window == null)
                return;
            var live = new HashSet<string>(
                _elements.Select(
                    LayState.SurfaceKey));
            foreach (var key in _surfaces.Keys
                     .Where(k => !live.Contains(k))
                     .ToList())
            {
                if (ReferenceEquals(
                        _window.HostedSurface,
                        _surfaces[key]))
                    _window.SetSurface(null);
                _surfaces.Remove(key);
            }
            if (!_summoned) return;
            var current = LayState.FirstElement(
                _elements, _currentTenant);
            if (current == null)
            {
                string fallback =
                    LayState.ResolveTenant(
                        _elements, null,
                        _lastTenant);
                ShowTenant(fallback, focus: true);
            }
            else if (_window.HostedSurface == null)
            {
                // generation swap under the pane:
                // new generation hears summoned
                ShowTenant(_currentTenant,
                    focus: true, forceNotify: true);
            }
            else
            {
                RefreshTabs();
            }
        }

        public void OnConfigChanged()
        {
            // [lay] default_opacity is live
            if (_summoned && _window != null &&
                _geometry != null)
                _window.SetPaneOpacity(
                    ResolvedOpacity(_geometry));
        }

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.lay generation not active");
            if (LayCommands.TryParseTenantAction(
                    action, out var tenant))
            {
                if (LayState.FirstElement(
                        _elements, tenant) == null)
                    throw new
                        InvalidOperationException(
                        "la.lay tenant " + tenant +
                        " has no registered overlay " +
                        "element (module down or not " +
                        "yet a tenant)");
                if (_summoned &&
                    string.Equals(_currentTenant,
                        tenant,
                        StringComparison
                            .OrdinalIgnoreCase))
                    FocusPane();
                else if (_summoned)
                    ShowTenant(tenant, focus: true);
                else
                    Summon(tenant);
                return null;
            }
            switch (action)
            {
                case "lay-toggle":
                    if (_summoned)
                        Dismiss(returnFocus: true);
                    else
                        Summon(null);
                    return null;
                case "lay-next-tenant":
                case "lay-prev-tenant":
                    if (!_summoned)
                    {
                        Summon(null);
                        return null;
                    }
                    ShowTenant(
                        LayState.CycleTenant(
                            _elements,
                            _currentTenant,
                            action ==
                                "lay-next-tenant"
                                ? 1
                                : -1),
                        focus: true);
                    return null;
                default:
                    throw new
                        InvalidOperationException(
                        "unknown la.lay action " +
                        action);
            }
        }

        // ---- summon / dismiss ----

        internal void Summon(string? tenant)
        {
            if (_host == null || _window == null ||
                _drained)
                return;
            if (!_summoned)
            {
                var fg = ForegroundProbe();
                var own = new System.Windows
                    .Interop.WindowInteropHelper(
                        _window).Handle;
                if (fg != IntPtr.Zero && fg != own)
                    _preSummonForeground = fg;
                _summoned = true;
                _focusArmed = false;
                _hiddenForExclusive = false;
            }
            string target = LayState.ResolveTenant(
                _elements, tenant, _lastTenant);
            ShowTenant(target, focus: true,
                forceNotify: true);
            StartExclusiveProbe();
        }

        // show one tenant's first element in the
        // pane ("" = empty state). fires the
        // outgoing element's OnDismissed and the
        // incoming OnSummoned, lands focus via the
        // tenant callback when asked.
        private void ShowTenant(string tenant,
            bool focus, bool forceNotify = false)
        {
            if (_host == null || _window == null)
                return;
            var outgoing = _currentTenant == ""
                ? null
                : LayState.FirstElement(_elements,
                    _currentTenant);
            bool switching = !string.Equals(
                _currentTenant, tenant,
                StringComparison.OrdinalIgnoreCase);
            if (switching && outgoing != null)
            {
                PersistGeometry();
                SafeCallback(
                    outgoing.Element.OnDismissed,
                    outgoing.Element.Id +
                    " OnDismissed");
            }
            _currentTenant = tenant;
            var entry = tenant == ""
                ? null
                : LayState.FirstElement(_elements,
                    tenant);
            RefreshTabs();
            if (entry == null)
            {
                _window.SetSurface(null);
                ApplyGeometry(null);
            }
            else
            {
                _window.SetSurface(
                    EnsureSurface(entry));
                ApplyGeometry(entry);
                if (tenant != "")
                    RememberTenant(tenant);
            }
            if (!_hiddenForExclusive)
            {
                _window.Show();
                if (focus)
                    FocusPane(entry);
            }
            if (entry != null &&
                (switching || forceNotify))
                SafeCallback(
                    entry.Element.OnSummoned,
                    entry.Element.Id +
                    " OnSummoned");
        }

        private void FocusPane(
            OverlayElementSnapshot? entry = null)
        {
            if (_window == null) return;
            _window.Activate();
            _host?.BringWindowToFront(_window,
                "lay");
            entry ??= LayState.FirstElement(
                _elements, _currentTenant);
            if (entry != null)
                SafeCallback(entry.Element.Focus,
                    entry.Element.Id + " Focus");
        }

        internal void Dismiss(bool returnFocus)
        {
            if (!_summoned || _window == null)
                return;
            PersistGeometry();
            var entry = LayState.FirstElement(
                _elements, _currentTenant);
            if (entry != null)
                SafeCallback(
                    entry.Element.OnDismissed,
                    entry.Element.Id +
                    " OnDismissed");
            _summoned = false;
            _focusArmed = false;
            _hiddenForExclusive = false;
            StopExclusiveProbe();
            _window.Hide();
            if (returnFocus &&
                _preSummonForeground !=
                    IntPtr.Zero &&
                IsWindowProbe(
                    _preSummonForeground))
                FocusReturn(
                    _preSummonForeground);
            _preSummonForeground = IntPtr.Zero;
        }

        // focus loss dismisses (oz dec 25 2026):
        // deactivation is only a hint -- alt-tab
        // switcher and summon handoff pass through
        // transient foregrounds -- so the verdict
        // runs deferred, against the foreground
        // that actually settled. self-inflicted
        // changes never reach it: summon/tab/
        // drag/resize keep activation in this
        // window, tenant popups are in-surface,
        // tenant child windows and dialogs are
        // owned-by-pane or same-process, passkey
        // is covered by the host ceremony flag
        // (LayState.FocusLossDismisses).
        private void OnWindowDeactivated()
        {
            if (!_summoned || _drained ||
                _window == null)
                return;
            _window.Dispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new Action(CheckFocusLoss));
        }

        // deferred focus-loss verdict; internal
        // so tests drive it without a desktop.
        // dismiss ends overlay mode only -- a
        // pinned layer (slice 2) is not touched
        // here or in Dismiss. focus is already
        // where the user clicked: never yanked
        // back to the pre-summon window.
        internal void CheckFocusLoss()
        {
            if (_window == null || _drained)
                return;
            var fg = ForegroundProbe();
            var own = new System.Windows.Interop
                .WindowInteropHelper(_window)
                .Handle;
            bool ownedByPane = false;
            if (fg != IntPtr.Zero &&
                own != IntPtr.Zero &&
                fg != own)
            {
                var cursor = fg;
                for (int i = 0; i < 16 &&
                     cursor != IntPtr.Zero; i++)
                {
                    cursor = OwnerProbe(cursor);
                    if (cursor == own)
                    {
                        ownedByPane = true;
                        break;
                    }
                }
            }
            if (!LayState.FocusLossDismisses(
                    _summoned,
                    _hiddenForExclusive,
                    _host?.CeremonyActive ?? false,
                    fg != IntPtr.Zero,
                    fg == own,
                    ownedByPane,
                    fg != IntPtr.Zero &&
                        SameProcessProbe(fg)))
                return;
            _host?.Log("la.lay dismiss: " +
                "focus left the overlay");
            Dismiss(returnFocus: false);
        }

        private void RememberTenant(string tenant)
        {
            if (string.Equals(_lastTenant, tenant,
                    StringComparison
                        .OrdinalIgnoreCase))
                return;
            _lastTenant = tenant;
            if (_host == null) return;
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "lay",
                    Key = "last_tenant",
                    Value = tenant,
                },
            });
        }

        private void RefreshTabs()
        {
            if (_window == null) return;
            var tenants = LayState.Tenants(
                _elements)
                .Select(t => (t,
                    LayCommands.TenantShort(t)))
                .ToList();
            _window.SetTabs(tenants,
                _currentTenant);
        }

        // surface cache: one instance per
        // (tenant, generation, element), created
        // lazily on first show. factory failure is
        // named in the pane, never a silent blank.
        private UIElement? EnsureSurface(
            OverlayElementSnapshot entry)
        {
            string key = LayState.SurfaceKey(entry);
            if (_surfaces.TryGetValue(key,
                    out var cached))
                return cached;
            try
            {
                var created = entry.Element
                    .CreateSurface?.Invoke();
                if (created is not UIElement surface)
                {
                    _host?.LogError(
                        "la.lay element " +
                        entry.Element.Id +
                        " factory returned " +
                        (created?.GetType().Name ??
                         "null") +
                        ", not a ui element", null);
                    return ErrorSurface(
                        entry.Element.Id +
                        " could not be hosted.");
                }
                _surfaces[key] = surface;
                return surface;
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.lay element " +
                    entry.Element.Id +
                    " surface factory failed", ex);
                return ErrorSurface(
                    entry.Element.Id +
                    " failed to open: " +
                    ex.Message);
            }
        }

        private static UIElement ErrorSurface(
            string text)
        {
            var block = new System.Windows
                .Controls.TextBlock
            {
                Text = text,
                Margin = new Thickness(16),
                TextWrapping =
                    TextWrapping.Wrap,
            };
            block.SetResourceReference(
                System.Windows.Controls.TextBlock
                    .ForegroundProperty, "Muted");
            return block;
        }

        private void SafeCallback(Action? callback,
            string what)
        {
            if (callback == null) return;
            try { callback(); }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.lay tenant callback " +
                    what + " failed", ex);
            }
        }

        // ---- geometry / opacity ----

        private void ApplyGeometry(
            OverlayElementSnapshot? entry)
        {
            if (_host == null || _window == null)
                return;
            _workArea = ForegroundWorkArea();
            if (entry == null)
            {
                _geometry = null;
                _geometryElementId = "";
                _applyingGeometry = true;
                try
                {
                    _window.Width = 520;
                    _window.Height = 320;
                    _window.Left = _workArea.L +
                        (_workArea.W -
                         _window.Width) / 2;
                    _window.Top = _workArea.T +
                        (_workArea.H -
                         _window.Height) / 2;
                    _window.SetPaneOpacity(
                        DefaultOpacity());
                }
                finally
                {
                    _applyingGeometry = false;
                }
                return;
            }
            string section = LayGeometry
                .SectionFor(entry.Element.Id);
            _geometry = LayGeometry.Resolve(
                entry.Element,
                key => _host.GetIniValue(
                    section, key));
            _geometryElementId = entry.Element.Id;
            var (left, top, width, height) =
                _geometry.Place(_workArea.L,
                    _workArea.T, _workArea.W,
                    _workArea.H);
            _applyingGeometry = true;
            try
            {
                _window.Width = width;
                _window.Height = height;
                _window.Left = left;
                _window.Top = top;
                _window.SetPaneOpacity(
                    ResolvedOpacity(_geometry));
            }
            finally
            {
                _applyingGeometry = false;
            }
        }

        private double DefaultOpacity()
        {
            var raw = _host?.GetIniValue("lay",
                "default_opacity");
            return raw != null &&
                double.TryParse(raw,
                    System.Globalization
                        .NumberStyles.Float,
                    System.Globalization
                        .CultureInfo
                        .InvariantCulture,
                    out var v)
                ? LayGeometry.ClampOpacity(v)
                : 0.92;
        }

        private double ResolvedOpacity(
            LayGeometry geometry) =>
            geometry.Opacity ?? DefaultOpacity();

        private void ScheduleGeometryPersist()
        {
            if (!_summoned || _applyingGeometry ||
                _window == null)
                return;
            _persistTimer ??=
                new DispatcherTimer
                {
                    Interval = TimeSpan
                        .FromMilliseconds(600),
                };
            _persistTimer.Stop();
            _persistTimer.Tick -=
                PersistTimerTick;
            _persistTimer.Tick +=
                PersistTimerTick;
            _persistTimer.Start();
        }

        private void PersistTimerTick(
            object? sender, EventArgs e)
        {
            _persistTimer?.Stop();
            PersistGeometry();
        }

        // drag/resize while summoned writes the
        // same ini keys summon reads. offset is
        // recomputed against the element's anchor
        // and the work area it was placed in.
        internal void PersistGeometry()
        {
            if (_host == null || _window == null ||
                _geometry == null ||
                _geometryElementId == "" ||
                !_summoned)
                return;
            _geometry.CaptureRect(_window.Left,
                _window.Top, _window.Width,
                _window.Height, _workArea.L,
                _workArea.T, _workArea.W,
                _workArea.H);
            _ = _host.SetIniValuesAsync(
                _geometry.IniWrites(
                    _geometryElementId));
        }

        // work area of the display the
        // pre-summon foreground window is on
        // (spec: pane anchors to the focused
        // window's display), in dips. mixed-dpi
        // multi-monitor is a named open edge;
        // uniform scaling converts exactly.
        private (double L, double T, double W,
            double H) ForegroundWorkArea()
        {
            try
            {
                var fg = _preSummonForeground !=
                        IntPtr.Zero
                    ? _preSummonForeground
                    : ForegroundProbe();
                if (fg != IntPtr.Zero)
                {
                    var mon = MonitorFromWindow(fg,
                        MonitorDefaultToNearest);
                    var info = new MonitorInfo
                    {
                        Size = Marshal.SizeOf<
                            MonitorInfo>(),
                    };
                    if (mon != IntPtr.Zero &&
                        GetMonitorInfo(mon, ref info))
                    {
                        double scale = DpiScale(fg);
                        return (
                            info.Work.Left / scale,
                            info.Work.Top / scale,
                            (info.Work.Right -
                             info.Work.Left) / scale,
                            (info.Work.Bottom -
                             info.Work.Top) / scale);
                    }
                }
            }
            catch
            {
                // probe failure: primary work area
            }
            var area = SystemParameters.WorkArea;
            return (area.Left, area.Top,
                area.Width, area.Height);
        }

        private double DpiScale(IntPtr hwnd)
        {
            try
            {
                uint dpi = GetDpiForWindow(hwnd);
                if (dpi > 0) return dpi / 96.0;
            }
            catch
            {
                // pre-win10 path below
            }
            var source = _window == null
                ? null
                : PresentationSource.FromVisual(
                    _window);
            return source?.CompositionTarget
                ?.TransformToDevice.M11 ?? 1.0;
        }

        // ---- exclusive fullscreen ----

        private void StartExclusiveProbe()
        {
            _exclusiveTimer ??=
                new DispatcherTimer
                {
                    Interval =
                        TimeSpan.FromSeconds(1),
                };
            _exclusiveTimer.Tick -=
                ExclusiveTimerTick;
            _exclusiveTimer.Tick +=
                ExclusiveTimerTick;
            _exclusiveTimer.Start();
            TickExclusiveProbe();
        }

        private void StopExclusiveProbe() =>
            _exclusiveTimer?.Stop();

        private void ExclusiveTimerTick(
            object? sender, EventArgs e) =>
            TickExclusiveProbe();

        // exclusive app owns the screen: hide the
        // pane without dismissing (no lifecycle
        // churn, no focus steal on restore; the
        // focus-loss verdict exempts this state
        // so the hide cannot dismiss itself).
        // borderless never triggers this.
        internal void TickExclusiveProbe()
        {
            if (!_summoned || _window == null)
                return;
            bool hide = LayState.HideForExclusive(
                NotificationStateProbe());
            if (hide && !_hiddenForExclusive)
            {
                _hiddenForExclusive = true;
                // restore must not dismiss itself:
                // foreground is the game when
                // exclusive ends, so the poll stays
                // disarmed until the pane holds
                // focus again (click it, then
                // click-outside works as usual)
                _focusArmed = false;
                _window.Hide();
                _host?.Log("la.lay hidden: " +
                    "exclusive fullscreen");
            }
            else if (!hide && _hiddenForExclusive)
            {
                _hiddenForExclusive = false;
                _window.Show();
                _host?.Log("la.lay restored " +
                    "after exclusive fullscreen");
            }
            // ceremony-ended panes can be visible
            // without activation, so no
            // Deactivated fires when the user then
            // clicks the game; the 1s tick polls
            // the same verdict, armed only after
            // the pane has held focus once and
            // disarmed across exclusive hide
            if (_summoned && _focusArmed &&
                !_hiddenForExclusive &&
                _window.IsVisible &&
                !_window.IsActive)
                CheckFocusLoss();
        }

        // ---- snapshot / drain ----

        public string? CaptureSnapshot()
        {
            if (_lastTenant == "" && !_summoned)
                return null;
            var obj = new System.Text.Json.Nodes
                .JsonObject
            {
                ["last_tenant"] = _lastTenant,
                ["current_tenant"] =
                    _currentTenant,
                ["summoned"] = _summoned,
            };
            return obj.ToJsonString();
        }

        public void RestoreSnapshot(
            string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(
                    snapshotJson))
                return;
            try
            {
                var obj = System.Text.Json.Nodes
                    .JsonNode.Parse(snapshotJson)
                    as System.Text.Json.Nodes
                        .JsonObject;
                _lastTenant = obj?["last_tenant"]
                    ?.GetValue<string>() ?? "";
                _currentTenant =
                    obj?["current_tenant"]
                        ?.GetValue<string>() ?? "";
                _restoreSummoned =
                    obj?["summoned"]
                        ?.GetValue<bool>() ?? false;
            }
            catch
            {
                _lastTenant = "";
                _currentTenant = "";
                _restoreSummoned = false;
                _host?.Log("la.lay snapshot " +
                    "unreadable; fresh start");
            }
        }

        public void Drain()
        {
            if (_drained) return;
            // persist + lifecycle before the flag:
            // tenants hear dismissed, their
            // sessions are untouched either way
            if (_summoned)
            {
                PersistGeometry();
                var entry = LayState.FirstElement(
                    _elements, _currentTenant);
                if (entry != null)
                    SafeCallback(
                        entry.Element.OnDismissed,
                        entry.Element.Id +
                        " OnDismissed");
                _summoned = false;
            }
            _drained = true;
            StopExclusiveProbe();
            _persistTimer?.Stop();
            _subscription?.Dispose();
            _subscription = null;
            _window?.Hide();
            _window?.Close();
            _windowHandle?.Dispose();
            _windowHandle = null;
            _surfaces.Clear();
        }

        public void Dispose() => Drain();

        // ---- native probes ----

        private const uint MonitorDefaultToNearest
            = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential,
            CharSet = CharSet.Auto)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public uint Flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr
            GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool
            SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(
            IntPtr hWnd);

        private const uint GwOwner = 4;

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(
            IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        private static extern uint
            GetWindowThreadProcessId(
                IntPtr hWnd, out uint processId);

        private static bool IsOwnProcessWindow(
            IntPtr hwnd)
        {
            try
            {
                GetWindowThreadProcessId(hwnd,
                    out uint pid);
                return pid != 0 &&
                    pid == (uint)System.Diagnostics
                        .Process.GetCurrentProcess()
                        .Id;
            }
            catch
            {
                return false;
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr
            MonitorFromWindow(IntPtr hwnd,
                uint flags);

        [DllImport("user32.dll",
            CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(
            IntPtr hMonitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(
            IntPtr hwnd);

        [DllImport("shell32.dll")]
        private static extern int
            SHQueryUserNotificationState(
                out int state);

        private static int QueryNotificationState()
        {
            try
            {
                return SHQueryUserNotificationState(
                        out int state) == 0
                    ? state
                    : 0;
            }
            catch
            {
                return 0; // fail open
            }
        }
    }
}
