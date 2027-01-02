using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;
using Laplaya.Core.Hub.Modules;
using LaplayaWpf.Services;

namespace LaplayaWpf
{
    // declared surfaces shell side (contract v20,
    // surfaces spec slices 1-2): the shell is also a
    // surface provider under shell. -- its tray items
    // and bar segments declare through the same
    // registry as module surfaces, so ordering,
    // collapse, and the badge claim have one
    // mechanism. the bar itself is an allocator host:
    // shell segments (grip, station, transport,
    // now-playing, downloads, status, volume), module
    // appbar segments, status chips as trailing
    // cells, and action buttons as the actions zone
    // are all cells the BarAllocator places in zones,
    // in user order over declared priority,
    // collapsing through declared steps into an
    // overflow affordance that names what is hidden.
    // nothing is clipped and no panel position is
    // hardcoded. module absence collapses its
    // surfaces and the bar reflows: chips hide,
    // segments withdraw, tray items and the badge
    // claim release.
    public partial class MainWindow
    {
        private IDisposable? _surfacesSub;
        private List<SurfaceDescriptor>?
            _shellSurfaces;
        private bool _downloadsActive;
        private string _downloadsStep = "full";
        private string _statusSegmentText = "";
        private bool _statusSegmentError;
        private bool _stationIconOnly;
        private string _stationMode = "";
        private bool _renderingBar;
        private double _lastBarLength = -1;
        private bool _lastBarVertical;
        private List<BarCell> _barCells =
            new List<BarCell>();
        private List<BarCell> _barPlaced =
            new List<BarCell>();
        private List<BarCell> _barOverflow =
            new List<BarCell>();
        private List<string>? _dragOrder;
        private readonly Dictionary<string, Border>
            _cellWrappers =
            new Dictionary<string, Border>(
                StringComparer.OrdinalIgnoreCase);
        // module segment content, one instance per
        // generation (a control belongs to one host;
        // never reparented between hosts)
        private readonly Dictionary<string,
            FrameworkElement> _segmentContent =
            new Dictionary<string, FrameworkElement>(
                StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string>
            _segmentContentFailed =
            new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string>
            _segmentShown = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string>
            _segmentStepShown =
            new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string>
            _overlayInertLogged =
            new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
        private DispatcherTimer? _fullscreenTimer;
        private bool _fullscreen;
        private bool _fullscreenNeeded;
        // last cell per module segment key, so
        // OnHidden fires even when the segment is
        // excluded from the current render
        // (fullscreen/orientation/inactive)
        private readonly Dictionary<string, BarCell>
            _segmentCellsByKey =
            new Dictionary<string, BarCell>(
                StringComparer.OrdinalIgnoreCase);
        private Button? _overflowBtn;
        private int _approvalsPending;

        // one allocator cell: a declared segment, a
        // chip, or an action button, with the content
        // the shell renders and the input the
        // allocator places.
        private sealed class BarCell
        {
            public string Id = "";
            public string ModuleId = "shell";
            public int Generation;
            public SurfaceDescriptor? Surface;
            public FrameworkElement Content = null!;
            public Border Wrapper = null!;
            public BarSegmentInput Input = null!;
            public Action<string>? ApplyStep;
            public Action? Invoke;
            public string OverflowLabel = "";
            public bool Draggable = true;
            public string? CommandId;
            public string Step = "full";
        }

        // shell declarations: tray items (slice 1)
        // plus bar segments (slice 2). segment
        // factories return the xaml panels; the
        // allocator owns where they sit. priorities
        // order within the zone; collapse ranks (in
        // the cell builder) order what gives way
        // first when the bar narrows: action buttons,
        // then chips, status, downloads, volume,
        // station, transport, now-playing, with
        // approvals pinned and the grip never out.
        private List<SurfaceDescriptor>
            ShellSurfaceDeclarations()
        {
            if (_shellSurfaces != null)
                return _shellSurfaces;
            SurfaceDescriptor Item(string id,
                string title, int priority,
                Action invoke,
                Func<bool>? isChecked = null,
                bool separatorBefore = false,
                Func<string?>? liveTitle = null) =>
                new SurfaceDescriptor
                {
                    Id = id,
                    Kind = SurfaceKinds.TrayItem,
                    Title = title,
                    Priority = priority,
                    OnInvoke = invoke,
                    IsChecked = isChecked,
                    LiveTitle = liveTitle,
                    SeparatorBefore = separatorBefore,
                };
            SurfaceDescriptor Ctx(string id,
                string title, int priority,
                Action? invoke = null,
                Func<bool>? isChecked = null,
                bool separatorBefore = false,
                Func<string?>? liveTitle = null,
                SurfaceDescriptor[]? children = null) =>
                new SurfaceDescriptor
                {
                    Id = id,
                    Kind =
                        SurfaceKinds.ContextMenuItem,
                    Title = title,
                    Priority = priority,
                    OnInvoke = invoke,
                    IsChecked = isChecked,
                    LiveTitle = liveTitle,
                    SeparatorBefore = separatorBefore,
                    Children = children ??
                        Array.Empty<SurfaceDescriptor>(),
                };
            SurfaceDescriptor Segment(string id,
                string title, string zone, int priority,
                Func<object> factory,
                string visibility = "always",
                bool flexible = false,
                bool truncatable = false,
                params string[] steps) =>
                new SurfaceDescriptor
                {
                    Id = id,
                    Kind = SurfaceKinds.AppbarSegment,
                    Title = title,
                    Zone = zone,
                    Priority = priority,
                    Visibility = visibility,
                    Flexible = flexible,
                    Truncatable = truncatable,
                    CollapseSteps = steps,
                    CreateSurface = factory,
                };
            _shellSurfaces = new List<SurfaceDescriptor>
            {
                Segment("shell.grip", "grip",
                    "leading", 0, () => Grip,
                    steps: new[] { "full" }),
                Segment("shell.station", "station",
                    "leading", 10, () => StationPanel,
                    steps: new[]
                    {
                        "full", "icon", "hidden",
                    }),
                Segment("shell.transport", "transport",
                    "leading", 20,
                    () => TransportPanel,
                    steps: new[]
                    {
                        "full", "compact", "icon",
                        "hidden",
                    }),
                Segment("shell.now-playing",
                    "now playing", "primary", 10,
                    () => InfoPanel,
                    flexible: true, truncatable: true,
                    steps: new[]
                    {
                        "full", "compact", "icon",
                        "hidden",
                    }),
                Segment("shell.downloads", "downloads",
                    "primary", 20,
                    () => DownloadBarsPanel,
                    visibility: "when-active",
                    steps: new[]
                    {
                        "full", "compact", "hidden",
                    }),
                Segment("shell.status", "status",
                    "primary", 30, () => StatusPanel,
                    visibility: "on-demand",
                    truncatable: true,
                    steps: new[]
                    {
                        "full", "compact", "hidden",
                    }),
                Segment("shell.volume", "volume",
                    "trailing", 0, () => VolumePanel,
                    steps: new[]
                    {
                        "full", "compact", "icon",
                        "hidden",
                    }),
                // tray priorities leave the module
                // slots where they always sat: logs 110
                // (la.logia), approvals 120
                // (la.approvals, badge claim), irc 140
                // (la.irc), pet 150 (la.pet),
                // screenshots 160/170 (la.screenshots)
                // -- menu content and order identical to
                // the hardcoded table this replaces,
                // built from declarations.
                Item("shell.show-hide",
                    "show / hide bar", 10, ToggleBar),
                Item("shell.search", "search tracks",
                    20, ShowSearch),
                Item("shell.queue", "queue slideout",
                    30, ShowQueue),
                Item("shell.library",
                    "library browser", 40, ShowLibrary),
                Item("shell.pond", "retention-pond",
                    50, ShowPond),
                Item("shell.eq", "eq", 60, ShowEq),
                Item("shell.keybinds", "keybinds", 70,
                    ToggleCheatSheet),
                Item("shell.options", "options", 80,
                    () => ShowOptions()),
                Item("shell.auth",
                    "auth / re-pair device", 85,
                    () => _ = Guard(
                        PairDeviceAuthAsync)),
                Item("shell.updates",
                    "check for updates", 90,
                    () => _ = Guard(
                        () => CheckForUpdatesAsync())),
                // oz dec 25 2026: half-applied update
                // says "restart casu-deck to finish"
                // -- the tray must offer that restart,
                // not just quit/kill.
                Item("shell.restart",
                    "restart casu-deck (finish update)",
                    100, () => _ = Guard(
                        () => RestartDeckAsync())),
                Item("shell.audit",
                    "mcp audit + views", 130,
                    ToggleAudit),
                Item("shell.appbar",
                    "appbar strip (reserve space)", 180,
                    () => _ = Guard(() =>
                        ApplyAppbarAsync(!_appbar)),
                    isChecked: () => _appbar),
                // one dynamic entry (oz dec 28
                // 2026): start daemon when stopped,
                // stop daemon when started, checked
                // while online -- the supervisor
                // tray toggle's shape and words.
                Item("shell.daemon-toggle",
                    "start / stop daemon", 190,
                    () => _ = Guard(
                        DaemonToggleAsync),
                    isChecked: () => _daemonOnline,
                    separatorBefore: true,
                    liveTitle: () =>
                        TrayMenuAllocator
                            .DaemonToggleText(
                                _daemonOnline)),
                Item("shell.daemon-status",
                    "daemon status", 210,
                    () => _ = Guard(
                        DaemonStatusAsync)),
                Item("shell.quit", "quit (ui only)",
                    220, Quit, separatorBefore: true),
                Item("shell.kill", "kill player", 230,
                    () => _ = Guard(KillPlayerAsync)),
                // bar context menu declarations
                // (surfaces slice 6, jan 1 2027):
                // same declared-contribution seam
                // as tray, own [context-menu]
                // order/hidden/pinned prefs. module
                // context-menu-item surfaces join
                // here by declaration, no shell edit.
                Ctx("shell.ctx.search",
                    "search tracks", 10, ShowSearch),
                Ctx("shell.ctx.queue",
                    "queue slideout", 20, ShowQueue),
                Ctx("shell.ctx.playlists",
                    "playlists (in library)", 30,
                    ShowPlaylists),
                Ctx("shell.ctx.library",
                    "library browser", 40, ShowLibrary),
                Ctx("shell.ctx.pond",
                    "retention-pond", 50, ShowPond),
                Ctx("shell.ctx.eq", "eq", 60, ShowEq),
                Ctx("shell.ctx.keybinds", "keybinds",
                    70, ToggleCheatSheet),
                Ctx("shell.ctx.options", "options", 80,
                    () => ShowOptions()),
                Ctx("shell.ctx.auth",
                    "auth / re-pair device", 85,
                    () => _ = Guard(
                        PairDeviceAuthAsync)),
                Ctx("shell.ctx.logs", "logs", 90,
                    ShowLogs),
                Ctx("shell.ctx.audit",
                    "mcp audit + views", 100,
                    ToggleAudit),
                Ctx("shell.ctx.anchor", "anchor", 110,
                    separatorBefore: true,
                    children: new[]
                    {
                        "bottom-right",
                        "bottom-center", "bottom-left",
                        "top-right", "top-center",
                        "top-left", "right-center",
                        "left-center",
                    }.Select(a => Ctx(
                        "shell.ctx.anchor." + a, a, 0,
                        () => _ = Guard(() =>
                            ApplyAnchorAsync(a))))
                        .ToArray()),
                Ctx("shell.ctx.appbar",
                    "appbar strip (reserve space)",
                    120,
                    () => _ = Guard(() =>
                        ApplyAppbarAsync(!_appbar)),
                    isChecked: () => _appbar),
                Ctx("shell.ctx.daemon-toggle",
                    "start / stop daemon", 130,
                    () => _ = Guard(
                        DaemonToggleAsync),
                    isChecked: () => _daemonOnline,
                    liveTitle: () =>
                        TrayMenuAllocator
                            .DaemonToggleText(
                                _daemonOnline)),
                Ctx("shell.ctx.daemon-status",
                    "daemon status", 140,
                    () => _ = Guard(
                        DaemonStatusAsync)),
                Ctx("shell.ctx.hide", "hide bar", 150,
                    HideBar, separatorBefore: true),
                Ctx("shell.ctx.quit", "quit (ui only)",
                    160, Quit),
                Ctx("shell.ctx.kill", "kill player",
                    170,
                    () => _ = Guard(KillPlayerAsync)),
            };
            return _shellSurfaces;
        }

        // called from InitModules once the host
        // exists: shell declarations in, render
        // subscription on. surface changes marshal
        // to the ui thread; the registry callback
        // itself never blocks the swap. before this,
        // the bar renders shell segments from the
        // local declarations (shell visible before
        // modules load, dec 26 crash-loop rule).
        private void InitSurfaces()
        {
            if (_moduleHost == null) return;
            _moduleHost.DeclareShellSurfaces(
                ShellSurfaceDeclarations());
            _surfacesSub = _moduleHost
                .SubscribeSurfaces(() =>
                    Dispatcher.BeginInvoke(new Action(
                        () =>
                        {
                            RenderBar();
                            SyncTrayBadge();
                        })));
            RenderBar();
            SyncTrayBadge();
        }

        // ---- allocator rendering ----

        private double BarLength() => _vertical
            ? (BarGrid.ActualHeight > 0
                ? BarGrid.ActualHeight
                : Math.Max(0, Height - 2))
            : (BarGrid.ActualWidth > 0
                ? BarGrid.ActualWidth
                : Math.Max(0, Width - 2));

        private double OverflowSize() =>
            _vertical ? 34 : 40;

        // render the whole bar from declarations:
        // build cells, allocate, place wrappers,
        // apply collapse forms, fire lifecycle
        // callbacks. idempotent and cheap enough for
        // every surface/status/layout change; content
        // instances persist across renders.
        private void RenderBar()
        {
            // xaml not loaded yet (size change during
            // InitializeComponent): segment panels do
            // not exist; the first layout renders
            if (_renderingBar || Grip == null) return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(
                    new Action(RenderBar));
                return;
            }
            _renderingBar = true;
            try
            {
                if (!BarGrid.AllowDrop)
                {
                    BarGrid.AllowDrop = true;
                    BarGrid.DragOver += BarCellDragOver;
                    BarGrid.Drop += BarCellDrop;
                }
                _barCells = BuildBarCells();
                var userOrder = _dragOrder ??
                    _services.Config.BarSegmentOrder;
                var alloc = BarAllocator.Allocate(
                    _barCells.Select(c => c.Input),
                    userOrder, BarLength(),
                    OverflowSize());
                var byId = _barCells.ToDictionary(
                    c => c.Id,
                    StringComparer.OrdinalIgnoreCase);
                _barPlaced = alloc.Placed.Select(p =>
                {
                    var cell = byId[p.Input.Id];
                    cell.Step = p.StepName;
                    return cell;
                }).ToList();
                _barOverflow = alloc.Overflow
                    .Select(p =>
                    {
                        var cell = byId[p.Input.Id];
                        cell.Step = p.StepName;
                        return cell;
                    }).ToList();
                PlaceBarCells(alloc);
                foreach (var cell in _barPlaced)
                    ApplyCellStep(cell, shown: true);
                foreach (var cell in _barOverflow)
                    ApplyCellStep(cell, shown: false);
                FireSegmentLifecycle();
                UpdateOverflowButton();
                SyncFullscreenPoll();
                _lastBarLength = BarLength();
                _lastBarVertical = _vertical;
            }
            catch (Exception ex)
            {
                _services.Log.Error("bar render", ex);
            }
            finally { _renderingBar = false; }
        }

        private void PlaceBarCells(
            BarAllocation alloc)
        {
            BarGrid.Children.Clear();
            BarGrid.ColumnDefinitions.Clear();
            BarGrid.RowDefinitions.Clear();
            var sizes = alloc.Placed
                .Select(p => p.Size).ToList();
            if (_barOverflow.Count > 0)
                sizes.Add(OverflowSize());
            if (!_vertical)
            {
                foreach (var size in sizes)
                    BarGrid.ColumnDefinitions.Add(
                        new ColumnDefinition
                        {
                            Width = new GridLength(
                                Math.Max(0, size)),
                        });
                // unallocated slack (every flexible
                // cell capped) parks at the end
                BarGrid.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(1,
                            GridUnitType.Star),
                    });
                BarGrid.RowDefinitions.Add(
                    new RowDefinition
                    {
                        Height = new GridLength(1,
                            GridUnitType.Star),
                    });
                for (int i = 0; i < _barPlaced.Count;
                     i++)
                {
                    Grid.SetColumn(
                        _barPlaced[i].Wrapper, i);
                    Grid.SetRow(_barPlaced[i].Wrapper,
                        0);
                    BarGrid.Children.Add(
                        _barPlaced[i].Wrapper);
                }
                if (_barOverflow.Count > 0)
                {
                    var btn = OverflowButton();
                    Grid.SetColumn(btn,
                        _barPlaced.Count);
                    Grid.SetRow(btn, 0);
                    BarGrid.Children.Add(btn);
                }
            }
            else
            {
                BarGrid.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(1,
                            GridUnitType.Star),
                    });
                foreach (var size in sizes)
                    BarGrid.RowDefinitions.Add(
                        new RowDefinition
                        {
                            Height = new GridLength(
                                Math.Max(0, size)),
                        });
                BarGrid.RowDefinitions.Add(
                    new RowDefinition
                    {
                        Height = new GridLength(1,
                            GridUnitType.Star),
                    });
                for (int i = 0; i < _barPlaced.Count;
                     i++)
                {
                    Grid.SetColumn(
                        _barPlaced[i].Wrapper, 0);
                    Grid.SetRow(_barPlaced[i].Wrapper,
                        i);
                    BarGrid.Children.Add(
                        _barPlaced[i].Wrapper);
                }
                if (_barOverflow.Count > 0)
                {
                    var btn = OverflowButton();
                    Grid.SetColumn(btn, 0);
                    Grid.SetRow(btn, _barPlaced.Count);
                    BarGrid.Children.Add(btn);
                }
            }
        }

        private List<BarCell> BuildBarCells()
        {
            var cells = new List<BarCell>();
            var snap = _moduleHost?.SurfacesSnapshot();
            // fullscreen poll need comes from the
            // declarations, not the placed cells: a
            // fullscreen-hidden segment is excluded
            // from cells, and deriving need from cells
            // would stop the poll and unhide it
            _fullscreenNeeded = snap != null &&
                snap.Segments.Concat(snap.Chips).Any(
                    e => e.Surface.HidePolicy ==
                             "on-fullscreen" ||
                         e.Surface.HidePolicy ==
                             "on-fullscreen-or-overlay");
            var segments = snap?.Segments ??
                ShellSurfaceDeclarations()
                    .Where(s => s.Kind ==
                        SurfaceKinds.AppbarSegment)
                    .Select(s =>
                        new SurfaceSnapshotEntry
                        {
                            ModuleId = "shell",
                            Generation = 0,
                            Surface = s,
                        }).ToList();
            foreach (var entry in segments)
            {
                var cell = SegmentCell(entry);
                if (cell != null) cells.Add(cell);
            }
            if (snap != null)
                foreach (var entry in snap.Chips)
                {
                    var cell = ChipCell(entry);
                    if (cell != null) cells.Add(cell);
                }
            cells.AddRange(ActionButtonCells());
            foreach (var cell in cells)
                AttachWrapper(cell);
            return cells;
        }

        private BarCell? SegmentCell(
            SurfaceSnapshotEntry entry)
        {
            var surface = entry.Surface;
            bool shell = entry.Generation == 0;
            // orientation-restricted segments collapse
            // in the other orientation rather than
            // rendering wrong
            if (surface.Orientation == "horizontal" &&
                _vertical) return null;
            if (surface.Orientation == "vertical" &&
                !_vertical) return null;
            if (shell && surface.Id ==
                    "shell.downloads" &&
                !_downloadsActive) return null;
            if (shell && surface.Id == "shell.status" &&
                _statusSegmentText == "") return null;
            if (!shell &&
                surface.Visibility != "always" &&
                !entry.Active) return null;
            if (SurfaceHidePolicy.NamesOverlay(
                    surface.HidePolicy) &&
                _overlayInertLogged.Add(surface.Id))
                _services.Log.Write(
                    "surface " + surface.Id +
                    " hide policy " +
                    surface.HidePolicy +
                    ": on-overlay half inert until " +
                    "surfaces slice 4 (la.lay summon " +
                    "broadcast); on-fullscreen half " +
                    "honored");
            if (SurfaceHidePolicy.ShouldHide(
                    surface.HidePolicy, _fullscreen,
                    overlaySummoned: false))
                return null;
            var content = SegmentContent(entry);
            if (content == null) return null;
            var cell = new BarCell
            {
                Id = surface.Id,
                ModuleId = entry.ModuleId,
                Generation = entry.Generation,
                Surface = surface,
                Content = content,
                OverflowLabel = surface.Title,
                Draggable = surface.Id != "shell.grip",
                ApplyStep = shell
                    ? step => ApplyShellStep(
                        surface.Id, step)
                    : null,
                Invoke = ShellSegmentInvoke(surface.Id),
            };
            cell.Input = shell
                ? ShellSegmentInput(surface, content)
                : ModuleSegmentInput(entry, content);
            return cell;
        }

        private FrameworkElement? SegmentContent(
            SurfaceSnapshotEntry entry)
        {
            var surface = entry.Surface;
            if (entry.Generation == 0)
                return surface.CreateSurface?.Invoke()
                    as FrameworkElement;
            var key = entry.ModuleId + "|" +
                entry.Generation + "|" + surface.Id;
            if (_segmentContent.TryGetValue(key,
                    out var cached))
                return cached;
            if (_segmentContentFailed.Contains(key))
                return null;
            try
            {
                var created = surface.CreateSurface
                    ?.Invoke();
                if (created is FrameworkElement fe)
                {
                    _segmentContent[key] = fe;
                    return fe;
                }
                _segmentContentFailed.Add(key);
                _services.Log.Write(
                    "surface " + surface.Id + " (" +
                    entry.ModuleId + " gen " +
                    entry.Generation +
                    ") CreateSurface returned " +
                    (created == null
                        ? "null"
                        : created.GetType().Name) +
                    ", not a wpf control; segment " +
                    "collapsed");
                return null;
            }
            catch (Exception ex)
            {
                // a surface callback that throws is
                // named and the surface collapses; it
                // never takes the host down
                _segmentContentFailed.Add(key);
                _services.Log.Error(
                    "surface " + surface.Id + " (" +
                    entry.ModuleId + " gen " +
                    entry.Generation +
                    ") CreateSurface", ex);
                return null;
            }
        }

        private double MeasureLongAxis(
            FrameworkElement content)
        {
            content.Measure(new Size(
                double.PositiveInfinity,
                double.PositiveInfinity));
            var desired = content.DesiredSize;
            var margin = content.Margin;
            return _vertical
                ? desired.Height + margin.Top +
                  margin.Bottom
                : desired.Width + margin.Left +
                  margin.Right;
        }

        private static BarSegmentStep Step(
            string name, double size,
            double floor = -1) =>
            new BarSegmentStep
            {
                Name = name, Size = size, Floor = floor,
            };

        // shell segment sizes: measured full forms
        // where content decides, declared compact/
        // icon forms, declared floors for the
        // flexible now-playing (it truncates; the
        // floor is where collapse starts, not where
        // the title stops ellipsizing).
        private BarSegmentInput ShellSegmentInput(
            SurfaceDescriptor surface,
            FrameworkElement content)
        {
            var input = new BarSegmentInput
            {
                Id = surface.Id,
                ModuleId = "shell",
                Zone = surface.Zone,
                Priority = surface.Priority,
                Flexible = surface.Flexible,
            };
            // measure the full form: a collapsed form
            // left applied by the last render would
            // measure as the full size and the
            // allocator would never restore it. the
            // chosen step re-applies after allocation.
            ApplyShellStep(surface.Id, "full");
            double measured = MeasureLongAxis(content);
            switch (surface.Id)
            {
                case "shell.grip":
                    input.CollapseRank = 0;
                    input.NeverOverflow = true;
                    input.Steps.Add(Step("full", 14));
                    break;
                case "shell.station":
                    input.CollapseRank = 35;
                    input.Steps.Add(Step("full",
                        measured));
                    if (!_vertical)
                        input.Steps.Add(Step("icon",
                            40));
                    input.Steps.Add(Step("hidden", 0));
                    break;
                case "shell.transport":
                    input.CollapseRank = 25;
                    input.Steps.Add(Step("full",
                        measured));
                    if (_vertical)
                        input.Steps.Add(Step("compact",
                            48));
                    else
                        input.Steps.Add(Step("icon",
                            54));
                    input.Steps.Add(Step("hidden", 0));
                    break;
                case "shell.now-playing":
                    input.CollapseRank = 15;
                    // uncapped flexible: size 0 takes
                    // the slack, floor is the collapse
                    // trigger
                    input.Steps.Add(Step("full", 0,
                        _vertical ? 56 : 30));
                    input.Steps.Add(Step("compact", 0,
                        _vertical ? 40 : 24));
                    input.Steps.Add(Step("icon",
                        _vertical ? 28 : 24));
                    input.Steps.Add(Step("hidden", 0));
                    break;
                case "shell.downloads":
                    input.CollapseRank = 45;
                    input.Steps.Add(Step("full",
                        _vertical ? 56 : 170));
                    input.Steps.Add(Step("compact",
                        _vertical ? 32 : 110));
                    input.Steps.Add(Step("hidden", 0));
                    break;
                case "shell.status":
                    input.CollapseRank = 55;
                    input.Steps.Add(Step("full",
                        _vertical ? 46 : 190));
                    input.Steps.Add(Step("compact",
                        _vertical ? 30 : 110));
                    input.Steps.Add(Step("hidden", 0));
                    break;
                case "shell.volume":
                    input.CollapseRank = 40;
                    input.Steps.Add(Step("full",
                        measured));
                    input.Steps.Add(Step("compact",
                        _vertical ? 100 : 100));
                    input.Steps.Add(Step("icon",
                        _vertical ? 42 : 56));
                    input.Steps.Add(Step("hidden", 0));
                    break;
                default:
                    input.Steps.Add(Step("full",
                        measured));
                    input.Steps.Add(Step("hidden", 0));
                    break;
            }
            return input;
        }

        private BarSegmentInput ModuleSegmentInput(
            SurfaceSnapshotEntry entry,
            FrameworkElement content)
        {
            var surface = entry.Surface;
            double min = _vertical
                ? surface.MinHeight : surface.MinWidth;
            double preferred = _vertical
                ? surface.PreferredHeight
                : surface.PreferredWidth;
            double measured = MeasureLongAxis(content);
            double full = preferred > 0
                ? preferred
                : Math.Max(min, measured);
            var input = new BarSegmentInput
            {
                Id = surface.Id,
                ModuleId = entry.ModuleId,
                Zone = surface.Zone,
                Priority = surface.Priority,
                Flexible = surface.Flexible,
            };
            var steps = surface.CollapseSteps.Length >
                        0
                ? surface.CollapseSteps
                : new[] { "full", "hidden" };
            foreach (var name in steps)
                input.Steps.Add(name switch
                {
                    "full" => surface.Flexible
                        // preferred caps growth (0 =
                        // uncapped); min is the floor
                        ? Step("full", preferred,
                            min > 0 ? min : 32)
                        : Step("full", full),
                    "compact" => Step("compact",
                        Math.Max(min, full * 0.6)),
                    "icon" => Step("icon",
                        Math.Max(min,
                            Math.Min(full, 40))),
                    _ => Step("hidden", 0),
                });
            return input;
        }

        private BarCell? ChipCell(
            SurfaceSnapshotEntry entry)
        {
            var surface = entry.Surface;
            if (SurfaceHidePolicy.NamesOverlay(
                    surface.HidePolicy) &&
                _overlayInertLogged.Add(surface.Id))
                _services.Log.Write(
                    "surface " + surface.Id +
                    " hide policy " +
                    surface.HidePolicy +
                    ": on-overlay half inert until " +
                    "surfaces slice 4 (la.lay summon " +
                    "broadcast); on-fullscreen half " +
                    "honored");
            if (SurfaceHidePolicy.ShouldHide(
                    surface.HidePolicy, _fullscreen,
                    overlaySummoned: false))
                return null;
            var button = new Button
            {
                Content = entry.ChipLabel,
                ToolTip = entry.ChipTooltip,
                Style = (Style)FindResource(
                    "ChipButton"),
                Margin = _vertical
                    ? new Thickness(0, 2, 0, 2)
                    : new Thickness(2, 0, 2, 0),
                VerticalAlignment =
                    VerticalAlignment.Center,
                HorizontalAlignment =
                    HorizontalAlignment.Center,
            };
            void Invoke()
            {
                if (surface.OptionsGroup != "")
                    ShowOptions(focusPet:
                        surface.OptionsGroup == "pet");
                else
                    ExecuteModuleAction(
                        surface.Action);
            }
            button.Click += (_, _) =>
            {
                if (ConsumeDragSuppress()) return;
                Invoke();
            };
            var cell = new BarCell
            {
                Id = surface.Id,
                ModuleId = entry.ModuleId,
                Generation = entry.Generation,
                Surface = surface,
                Content = button,
                OverflowLabel = entry.ChipLabel ??
                    surface.Title,
                Invoke = Invoke,
            };
            cell.Input = new BarSegmentInput
            {
                Id = surface.Id,
                ModuleId = entry.ModuleId,
                Zone = "trailing",
                // after volume, in declared chip
                // order; collapse band after segments,
                // before action buttons
                Priority = 100 + surface.Priority,
                CollapseRank = 60 +
                    surface.Priority / 10.0,
                Steps = new List<BarSegmentStep>
                {
                    Step("full",
                        MeasureLongAxis(button)),
                    Step("hidden", 0),
                },
            };
            return cell;
        }

        private Action? ShellSegmentInvoke(string id)
        {
            switch (id)
            {
                case "shell.station":
                    return () => StationToggle_Click(
                        StationToggle,
                        new RoutedEventArgs());
                case "shell.transport":
                    return () => PlayBtn_Click(
                        PlayBtn, new RoutedEventArgs());
                case "shell.now-playing":
                    return ShowQueue;
                case "shell.volume":
                    return () => MuteToggle_Click(
                        MuteToggle,
                        new RoutedEventArgs());
                case "shell.status":
                    return DismissStatusSegment;
                default:
                    return null;
            }
        }

        // collapse forms for shell segments. forms
        // hide sub-elements; the allocator already
        // sized the cell, content never half-renders.
        private void ApplyShellStep(string id,
            string step)
        {
            switch (id)
            {
                case "shell.station":
                    _stationIconOnly = step == "icon";
                    StationToggle.Content =
                        StationChipContent();
                    break;
                case "shell.transport":
                    ModeRow.Visibility =
                        step == "full"
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                    PrevBtn.Visibility =
                    NextBtn.Visibility =
                        step == "icon"
                            ? Visibility.Collapsed
                            : Visibility.Visible;
                    break;
                case "shell.now-playing":
                    TitleText.Visibility =
                        step == "icon"
                            ? Visibility.Collapsed
                            : Visibility.Visible;
                    SubtitleText.Visibility =
                        step == "full"
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                    ProgressTrack.Visibility =
                        step == "full"
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                    break;
                case "shell.downloads":
                    _downloadsStep = step;
                    ApplyDownloadsStep();
                    break;
                case "shell.volume":
                    VolumeSlider.Visibility =
                        step == "icon"
                            ? Visibility.Collapsed
                            : Visibility.Visible;
                    if (_vertical)
                        VolumeSlider.Height =
                            step == "compact" ? 48 : 96;
                    else
                        VolumeSlider.Width =
                            step == "compact" ? 40 : 80;
                    break;
            }
        }

        private string StationChipContent()
        {
            if (!_stationIconOnly)
                return Laplaya.Core.Player
                    .StationDisplay.ChipText(
                        _stationMode);
            return Laplaya.Core.Player.StationDisplay
                .IsCast(_stationMode) ? "📺" : "📡";
        }

        private void ApplyDownloadsStep()
        {
            // compact: overall bar only; the
            // per-component row is the second child
            if (DownloadBarsPanel.Children.Count > 1)
                DownloadBarsPanel.Children[1]
                    .Visibility =
                    _downloadsStep == "compact"
                        ? Visibility.Collapsed
                        : Visibility.Visible;
        }

        private void ApplyCellStep(BarCell cell,
            bool shown)
        {
            if (shown)
                cell.ApplyStep?.Invoke(cell.Step);
            // module segment callbacks: collapse form
            // changes, including into overflow
            if (cell.Generation > 0 &&
                cell.Surface?.Kind ==
                    SurfaceKinds.AppbarSegment)
            {
                var key = cell.ModuleId + "|" +
                    cell.Generation + "|" + cell.Id;
                if (!_segmentStepShown.TryGetValue(
                        key, out var last) ||
                    last != cell.Step)
                {
                    _segmentStepShown[key] = cell.Step;
                    NotifySurface(cell,
                        s => s.OnCollapseChanged
                            ?.Invoke(cell.Step),
                        "OnCollapseChanged");
                }
            }
        }

        // shown/hidden + orientation callbacks for
        // module segments, diffed against the last
        // render; withdrawn generations fire hidden
        // once and their content drops.
        private void FireSegmentLifecycle()
        {
            var shownNow = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var cell in _barCells)
                if (cell.Generation > 0 &&
                    cell.Surface?.Kind ==
                        SurfaceKinds.AppbarSegment)
                    _segmentCellsByKey[
                        cell.ModuleId + "|" +
                        cell.Generation + "|" +
                        cell.Id] = cell;
            foreach (var cell in _barPlaced)
            {
                if (cell.Generation == 0 ||
                    cell.Surface?.Kind !=
                        SurfaceKinds.AppbarSegment)
                    continue;
                var key = cell.ModuleId + "|" +
                    cell.Generation + "|" + cell.Id;
                shownNow.Add(key);
                if (!_segmentShown.Contains(key))
                {
                    NotifySurface(cell,
                        s => s.OnOrientationChanged
                            ?.Invoke(_vertical),
                        "OnOrientationChanged");
                    NotifySurface(cell,
                        s => s.OnShown?.Invoke(),
                        "OnShown");
                }
                else if (_lastBarVertical != _vertical)
                    NotifySurface(cell,
                        s => s.OnOrientationChanged
                            ?.Invoke(_vertical),
                        "OnOrientationChanged");
            }
            foreach (var key in _segmentShown
                         .Where(k => !shownNow
                             .Contains(k)).ToList())
            {
                _segmentCellsByKey.TryGetValue(key,
                    out var cell);
                if (cell != null)
                    NotifySurface(cell,
                        s => s.OnHidden?.Invoke(),
                        "OnHidden");
                _segmentShown.Remove(key);
            }
            foreach (var key in shownNow)
                _segmentShown.Add(key);
            // content of withdrawn generations drops
            // (drain already withdrew the declaration;
            // the snapshot no longer names it)
            var liveKeys = new HashSet<string>(
                _barCells
                    .Where(c => c.Generation > 0)
                    .Select(c => c.ModuleId + "|" +
                        c.Generation + "|" + c.Id),
                StringComparer.OrdinalIgnoreCase);
            foreach (var key in _segmentContent.Keys
                         .Where(k => !liveKeys
                             .Contains(k)).ToList())
            {
                _segmentContent.Remove(key);
                _segmentStepShown.Remove(key);
            }
            foreach (var key in
                     _segmentContentFailed
                         .Where(k => !liveKeys
                             .Contains(k)).ToList())
                _segmentContentFailed.Remove(key);
        }

        private void NotifySurface(BarCell cell,
            Action<SurfaceDescriptor> notify,
            string what)
        {
            if (cell.Surface == null) return;
            try { notify(cell.Surface); }
            catch (Exception ex)
            {
                _services.Log.Error(
                    "surface " + cell.Id + " (" +
                    cell.ModuleId + " gen " +
                    cell.Generation + ") " + what, ex);
            }
        }

        // ---- wrappers, drag reorder, overflow ----

        private void AttachWrapper(BarCell cell)
        {
            if (!_cellWrappers.TryGetValue(cell.Id,
                    out var wrapper))
            {
                wrapper = new Border
                {
                    Background =
                        System.Windows.Media.Brushes
                            .Transparent,
                    AllowDrop = true,
                };
                _cellWrappers[cell.Id] = wrapper;
                WireCellDrag(wrapper, cell.Id);
            }
            if (!ReferenceEquals(wrapper.Child,
                    cell.Content))
            {
                // detach from wherever the content
                // lives now: shell panels start as
                // BarGrid children in xaml, module
                // content starts parentless, reused
                // content sits in its old wrapper
                switch (cell.Content.Parent)
                {
                    case Border old:
                        old.Child = null;
                        break;
                    case Panel panel:
                        panel.Children.Remove(
                            cell.Content);
                        break;
                    case ContentControl host:
                        host.Content = null;
                        break;
                }
                wrapper.Child = cell.Content;
            }
            cell.Wrapper = wrapper;
        }

        private void WireCellDrag(Border wrapper,
            string cellId)
        {
            Point dragStart = default;
            wrapper.PreviewMouseLeftButtonDown +=
                (_, e) => dragStart =
                    e.GetPosition(null);
            wrapper.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton !=
                        MouseButtonState.Pressed ||
                    (Keyboard.Modifiers &
                        ModifierKeys.Control) == 0)
                    return;
                var cell = _barCells.FirstOrDefault(
                    c => string.Equals(c.Id, cellId,
                        StringComparison
                            .OrdinalIgnoreCase));
                if (cell == null || !cell.Draggable)
                    return;
                var pos = e.GetPosition(null);
                if (Math.Abs(pos.X - dragStart.X) <
                        5 &&
                    Math.Abs(pos.Y - dragStart.Y) < 5)
                    return;
                _barDragSuppressClick = true;
                _barDragSuppressAt = DateTime.Now;
                _dragOrder = _barPlaced
                    .Concat(_barOverflow)
                    .Select(c => c.Id).ToList();
                DragDrop.DoDragDrop(wrapper,
                    new DataObject("bar-cell", cellId),
                    DragDropEffects.Move);
                _dragOrder = null;
                RenderBar();
            };
            wrapper.PreviewMouseLeftButtonUp +=
                (_, e) =>
                {
                    if (ConsumeDragSuppress())
                        e.Handled = true;
                };
            wrapper.DragOver += BarCellDragOver;
            wrapper.Drop += BarCellDrop;
        }

        // click suppression after a ctrl+drag: the
        // click that ends the drag must not also
        // dispatch. time-boxed so a drag that
        // produced no click cannot swallow a later
        // genuine one.
        private bool ConsumeDragSuppress()
        {
            if (!_barDragSuppressClick) return false;
            _barDragSuppressClick = false;
            return DateTime.Now - _barDragSuppressAt <
                TimeSpan.FromSeconds(1);
        }

        private void BarCellDragOver(object sender,
            DragEventArgs e)
        {
            if (!e.Data.GetDataPresent("bar-cell") ||
                _dragOrder == null) return;
            var draggedId = (string)e.Data
                .GetData("bar-cell");
            var dragged = _barCells.FirstOrDefault(
                c => string.Equals(c.Id, draggedId,
                    StringComparison
                        .OrdinalIgnoreCase));
            if (dragged == null) return;
            var pos = e.GetPosition(BarGrid);
            double at = _vertical ? pos.Y : pos.X;
            // target index among placed cells, by
            // midpoint, clamped to the dragged cell's
            // zone (zones are rigid; the grip stays
            // on the edge)
            var zone = dragged.Input.Zone;
            int first = _barPlaced.FindIndex(c =>
                c.Input.Zone == zone);
            int last = _barPlaced.FindLastIndex(c =>
                c.Input.Zone == zone);
            if (first < 0) return;
            if (zone == "leading" &&
                _barPlaced.Count > 0 &&
                _barPlaced[0].Id == "shell.grip")
                first = Math.Max(first, 1);
            int target = last;
            for (int i = first; i <= last; i++)
            {
                var child = _barPlaced[i].Wrapper;
                var origin = child.TranslatePoint(
                    new Point(0, 0), BarGrid);
                var mid = _vertical
                    ? origin.Y + child.ActualHeight / 2
                    : origin.X + child.ActualWidth / 2;
                if (at < mid) { target = i; break; }
            }
            var order = _barPlaced
                .Concat(_barOverflow)
                .Select(c => c.Id).ToList();
            int from = order.FindIndex(id =>
                string.Equals(id, draggedId,
                    StringComparison
                        .OrdinalIgnoreCase));
            if (from < 0 || from == target) return;
            order.RemoveAt(from);
            order.Insert(target, draggedId);
            _dragOrder = order;
            RenderBar();
            // midpoints below read actual sizes;
            // settle layout before the next DragOver
            BarGrid.UpdateLayout();
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }

        private async void BarCellDrop(object sender,
            DragEventArgs e)
        {
            if (_dragOrder == null) return;
            var order = _dragOrder;
            _dragOrder = null;
            // segment/chip order persists by surface
            // id; action buttons keep their own csv.
            // absent ids keep their slots.
            var segmentIds = order.Where(id =>
                _barCells.Any(c => c.Id == id &&
                    c.CommandId == null)).ToList();
            var merged = BarAllocator
                .MergePersistedOrder(
                    _services.Config.BarSegmentOrder,
                    segmentIds);
            _services.Config.BarSegmentOrder = merged;
            await _services.Ini.SetAsync("bar",
                "segment_order",
                BarAllocator.OrderToCsv(merged));
            var buttonIds = order.Where(id =>
                _barCells.Any(c => c.Id == id &&
                    c.CommandId != null)).ToList();
            if (buttonIds.Count > 0 &&
                !buttonIds.SequenceEqual(
                    _services.Config.BarButtonIds,
                    StringComparer
                        .OrdinalIgnoreCase))
            {
                _services.Config.BarButtonIds =
                    buttonIds;
                await _services.Ini.SetAsync("bar",
                    "buttons",
                    BarButtons.ToCsv(buttonIds));
                RebuildBarButtons();
            }
            _services.Log.Write(
                "bar order: segment_order=" +
                BarAllocator.OrderToCsv(merged) +
                " buttons=" +
                BarButtons.ToCsv(
                    _services.Config.BarButtonIds));
        }

        private Button OverflowButton()
        {
            if (_overflowBtn == null)
            {
                _overflowBtn = new Button
                {
                    Style = (Style)FindResource(
                        "ChipButton"),
                    VerticalAlignment =
                        VerticalAlignment.Center,
                    HorizontalAlignment =
                        HorizontalAlignment.Center,
                };
                _overflowBtn.Click += (_, _) =>
                    OpenOverflowMenu();
            }
            return _overflowBtn;
        }

        private void UpdateOverflowButton()
        {
            if (_overflowBtn == null ||
                _barOverflow.Count == 0) return;
            bool approvalsHidden = _barOverflow.Any(
                c => c.Id == "hub.approvals");
            _overflowBtn.Content = approvalsHidden &&
                    _approvalsPending > 0
                ? "⚠ " + _approvalsPending + " »"
                : "»";
            _overflowBtn.ToolTip = "hidden: " +
                string.Join(", ", _barOverflow
                    .Select(c => c.OverflowLabel)) +
                " (ctrl+drag to reorder)";
            _overflowBtn.Margin = _vertical
                ? new Thickness(0, 2, 0, 2)
                : new Thickness(2, 0, 2, 0);
        }

        private void OpenOverflowMenu()
        {
            var menu = new ContextMenu();
            foreach (var cell in _barOverflow)
            {
                var label = cell.OverflowLabel;
                if (cell.Id == "hub.approvals" &&
                    _approvalsPending > 0)
                    label += " (⚠ " +
                        _approvalsPending + ")";
                var item = new MenuItem
                {
                    Header = label,
                    IsEnabled = cell.Invoke != null,
                };
                var invoke = cell.Invoke;
                if (invoke != null)
                    item.Click += (_, _) => invoke();
                menu.Items.Add(item);
            }
            menu.PlacementTarget = _overflowBtn;
            menu.IsOpen = true;
        }

        // ---- fullscreen hide policy ----

        // poll only while a placed surface declares
        // an on-fullscreen policy; shell segments
        // declare never, so the common bar pays
        // nothing. same probe as module windows.
        private void SyncFullscreenPoll()
        {
            bool needed = _fullscreenNeeded;
            if (needed && _fullscreenTimer == null)
            {
                _fullscreenTimer = new DispatcherTimer
                {
                    Interval =
                        TimeSpan.FromSeconds(1),
                };
                _fullscreenTimer.Tick += (_, _) =>
                {
                    bool fs = ForegroundIsFullscreen();
                    if (fs == _fullscreen) return;
                    _fullscreen = fs;
                    RenderBar();
                };
                _fullscreenTimer.Start();
            }
            else if (!needed &&
                     _fullscreenTimer != null)
            {
                _fullscreenTimer.Stop();
                _fullscreenTimer = null;
                if (_fullscreen)
                {
                    _fullscreen = false;
                    RenderBar();
                }
            }
        }

        // ---- shell status segment ----

        // the shell status line: update progress
        // holds it, an error flash breaks through,
        // info flash shows otherwise (the old
        // subtitle precedence, rehoused). empty =
        // segment absent, bar reflows.
        private void UpdateStatusSegment()
        {
            bool flashActive = DateTime.Now <
                    _flashUntil && _flashText != "";
            var updateLine = _updateProgress
                .SubtitleOverride(_flashIsError,
                    flashActive);
            string text;
            bool error;
            if (_modalIndicatorText != "")
            {
                // armed modal tree wins: the user is
                // mid-sequence and the next key is the
                // deck's, that state must be visible.
                text = _modalIndicatorText;
                error = false;
            }
            else if (updateLine != null)
            {
                text = updateLine;
                error = false;
            }
            else if (flashActive)
            {
                text = _flashText;
                error = _flashIsError;
            }
            else
            {
                text = "";
                error = false;
            }
            if (text == _statusSegmentText &&
                error == _statusSegmentError)
                return;
            _statusSegmentText = text;
            _statusSegmentError = error;
            StatusText.Text = text;
            StatusText.ToolTip = text;
            StatusText.Foreground =
                (System.Windows.Media.Brush)
                FindResource(error ? "Pink" : "Accent");
            RenderBar();
        }

        private void DismissStatusSegment()
        {
            _flashText = "";
            _flashUntil = DateTime.MinValue;
            UpdateStatusSegment();
        }

        private void StatusPanel_MouseLeftButtonDown(
            object sender, MouseButtonEventArgs e)
        {
            if ((Keyboard.Modifiers &
                    ModifierKeys.Alt) != 0) return;
            DismissStatusSegment();
            e.Handled = true;
        }

        // ---- tray (slice 1, unchanged shape) ----

        // tray badge chrome from the resolved
        // claim: count + nouns render on the icon
        // and tooltip; no claim clears both.
        private void SyncTrayBadge()
        {
            if (_tray == null || _moduleHost == null)
                return;
            var snap = _moduleHost.SurfacesSnapshot();
            var claim = snap.BadgeClaim;
            _tray.SetBadge(
                claim == null ? 0 : snap.BadgeCount,
                claim?.Surface.BadgeNounSingular
                    ?? "",
                claim?.Surface.BadgeNounPlural ?? "");
        }

        // tray menu model, resolved at open time
        // from the surface snapshot (shell-only
        // before modules init, so the tray works
        // during load). checked probes read live;
        // a probe that throws is named in the log
        // and the item collapses for that open.
        // the badge claim's item text carries the
        // count, as the hardcoded approvals item
        // did.
        //
        // arrangement is the user's (oz dec 28
        // 2026): TrayMenuAllocator applies [tray]
        // item_order / hidden_items / pinned_items
        // over declared priority, exactly like the
        // bar. prefs read live from ini at open, so
        // an options edit lands on the next open.
        // quit/kill and the badge claim ignore
        // hidden. while supervised, "quit casu-deck"
        // appends after the arranged entries through
        // the supervisor quit verb (declared quit/kill
        // stay shell/daemon-scoped).
        private IReadOnlyList<TrayService.MenuEntry>
            TrayMenuModel()
        {
            List<SurfaceSnapshotEntry> declared;
            SurfaceSnapshotEntry? badgeClaim = null;
            int badgeCount = 0;
            if (_moduleHost == null)
            {
                declared = ShellSurfaceDeclarations()
                    .Where(s => s.Kind ==
                        SurfaceKinds.TrayItem)
                    .Select(s =>
                        new SurfaceSnapshotEntry
                        {
                            ModuleId = "shell",
                            Surface = s,
                        }).ToList();
            }
            else
            {
                var snap =
                    _moduleHost.SurfacesSnapshot();
                declared = snap.TrayItems;
                badgeClaim = snap.BadgeClaim;
                badgeCount = snap.BadgeCount;
            }
            var byId = declared
                .GroupBy(e => e.Surface.Id,
                    StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key,
                    g => g.First(),
                    StringComparer.OrdinalIgnoreCase);
            var arranged = TrayMenuAllocator.Arrange(
                declared.Select(e => new TrayItemInput
                {
                    Id = e.Surface.Id,
                    ModuleId = e.ModuleId,
                    Priority = e.Surface.Priority,
                    SeparatorBefore =
                        e.Surface.SeparatorBefore,
                    Unhideable =
                        TrayMenuAllocator.IsUnhideable(
                            e.Surface.Id) ||
                        (badgeClaim != null &&
                         badgeClaim.Surface.Id ==
                             e.Surface.Id &&
                         badgeClaim.ModuleId ==
                             e.ModuleId),
                }),
                _services.Config.Tray);
            var entries =
                new List<TrayService.MenuEntry>();
            foreach (var item in arranged)
            {
                var resolved = TrayEntry(
                    byId[item.Id], badgeClaim,
                    badgeCount, item.SeparatorBefore);
                if (resolved != null)
                    entries.Add(resolved);
            }
            if (Laplaya.Core.SupervisorMode
                    .IsSupervised())
                entries.Add(new TrayService.MenuEntry
                {
                    Text = "quit casu-deck",
                    SeparatorBefore = true,
                    Invoke = () => _ = Guard(
                        QuitCasudeckAsync),
                });
            return entries;
        }

        // supervised tray "quit casu-deck": the
        // supervisor quit verb stops shell + daemon
        // and exits; the shell's own quit intent
        // arrives via pipe/desired translation, so
        // nothing quits locally here. verb failure
        // is named, never a silent local quit that
        // the supervisor would resurrect.
        private async Task QuitCasudeckAsync()
        {
            var ok = await Services
                .SupervisorLauncher.VerbAsync(
                    _services.ExeDir, "quit",
                    _services.Log);
            _services.Log.Write(
                "tray quit casu-deck: supervisor " +
                "quit verb " + (ok ? "queued" : "FAILED"));
            if (!ok)
                ShowError("quit casu-deck failed: " +
                    "casu-supervisor verb unreachable, " +
                    "see log");
        }

        // bar context menu, built at open from
        // declared context-menu-item surfaces
        // (shell + modules), arranged by
        // [context-menu] order/hidden/pinned --
        // customizable like appbar/tray. checked
        // and live-title probes read live; a
        // throwing probe collapses that item for
        // this open, named in log.
        private ContextMenu BuildBarContextMenu()
        {
            List<SurfaceSnapshotEntry> declared;
            if (_moduleHost == null)
                declared = ShellSurfaceDeclarations()
                    .Where(s => s.Kind ==
                        SurfaceKinds.ContextMenuItem)
                    .Select(s =>
                        new SurfaceSnapshotEntry
                        {
                            ModuleId = "shell",
                            Surface = s,
                        }).ToList();
            else
                declared = _moduleHost
                    .SurfacesSnapshot().ContextItems;
            var byId = declared
                .GroupBy(e => e.Surface.Id,
                    StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key,
                    g => g.First(),
                    StringComparer.OrdinalIgnoreCase);
            var arranged = TrayMenuAllocator.Arrange(
                declared.Select(e => new TrayItemInput
                {
                    Id = e.Surface.Id,
                    ModuleId = e.ModuleId,
                    Priority = e.Surface.Priority,
                    SeparatorBefore =
                        e.Surface.SeparatorBefore,
                    Unhideable =
                        TrayMenuAllocator.IsUnhideable(
                            e.Surface.Id),
                }),
                _services.Config.ContextMenu);
            var menu = new ContextMenu();
            foreach (var item in arranged)
            {
                var entry = byId[item.Id];
                var mi = ContextMenuEntry(entry);
                if (mi == null) continue;
                if (item.SeparatorBefore &&
                    menu.Items.Count > 0)
                    menu.Items.Add(new Separator());
                menu.Items.Add(mi);
            }
            return menu;
        }

        private MenuItem? ContextMenuEntry(
            SurfaceSnapshotEntry entry)
        {
            var surface = entry.Surface;
            bool? isChecked = null;
            if (surface.IsChecked != null)
            {
                try { isChecked = surface.IsChecked(); }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "context item " + surface.Id +
                        " checked probe", ex);
                    return null;
                }
            }
            var text = surface.Title;
            if (surface.LiveTitle != null)
            {
                try
                {
                    var live = surface.LiveTitle();
                    if (!string.IsNullOrWhiteSpace(live))
                        text = live;
                }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "context item " + surface.Id +
                        " live title probe", ex);
                    return null;
                }
            }
            var mi = new MenuItem
            {
                Header = text,
                IsCheckable = isChecked != null,
                IsChecked = isChecked ?? false,
            };
            if (surface.Children != null &&
                surface.Children.Length > 0)
            {
                foreach (var child in surface.Children)
                {
                    var childMi = ContextMenuEntry(
                        new SurfaceSnapshotEntry
                        {
                            ModuleId = entry.ModuleId,
                            Generation =
                                entry.Generation,
                            Surface = child,
                        });
                    if (childMi != null)
                        mi.Items.Add(childMi);
                }
            }
            else
            {
                var invoke = surface.OnInvoke ??
                    (() => ExecuteModuleAction(
                        surface.Action));
                mi.Click += (_, _) => invoke();
            }
            return mi;
        }

        private TrayService.MenuEntry? TrayEntry(
            SurfaceSnapshotEntry entry,
            SurfaceSnapshotEntry? badgeClaim,
            int badgeCount, bool separatorBefore)
        {
            var surface = entry.Surface;
            bool? isChecked = null;
            if (surface.IsChecked != null)
            {
                try { isChecked = surface.IsChecked(); }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "tray item " + surface.Id +
                        " checked probe", ex);
                    return null;
                }
            }
            var text = surface.Title;
            if (surface.LiveTitle != null)
            {
                try
                {
                    var live = surface.LiveTitle();
                    if (!string.IsNullOrWhiteSpace(
                            live))
                        text = live;
                }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "tray item " + surface.Id +
                        " live title probe", ex);
                    return null;
                }
            }
            if (badgeClaim != null &&
                badgeClaim.Surface.Id == surface.Id &&
                badgeClaim.ModuleId ==
                    entry.ModuleId &&
                badgeCount > 0)
                text += " (" + badgeCount +
                    " pending)";
            return new TrayService.MenuEntry
            {
                Text = text,
                Checked = isChecked,
                SeparatorBefore = separatorBefore,
                Invoke = surface.OnInvoke ??
                    (() => ExecuteModuleAction(
                        surface.Action)),
            };
        }
    }
}
