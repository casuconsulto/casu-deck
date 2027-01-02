using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core;
using Laplaya.Core.Hub;
using LaplayaWpf.Hub;
using LaplayaWpf.Services;
using LaplayaWpf.Windows;

namespace LaplayaWpf
{
    // the sleek anchored bar. all io (protocol, status file, ini,
    // daemon spawn) is async off the ui thread; the bar itself
    // only ever paints.
    public partial class MainWindow : Window, IAppHost
    {
        private readonly AppServices _services;
        private TrayService? _tray;
        private PondWindow? _pondWindow;
        private string _lastDaemonMessage = "";
        private string _lastAuthState = "";
        private EqWindow? _eqWindow;
        // visualizers: one window per mode (oz dec 15 2026)
        private readonly Dictionary<string, VisualizerWindow> _vizWindows =
            new Dictionary<string, VisualizerWindow>();
        private CheatSheetWindow? _cheat;
        private ManifestService? _manifests;
        // composed whole per read (shell + manifest +
        // loaded modules); see MainWindow.Modules.cs
        public CommandRegistry Registry =>
            ComposeRegistry();
        private LogsWindow? _logsWindow;
        private GhostWindow? _ghost;
        // in-deck device auth: one window, one
        // service over deck-auth.exe beside the exe
        private DeviceAuthWindow? _deviceAuthWindow;
        private DeviceAuthService? _deviceAuth;

        private List<KeybindDef> _binds = new List<KeybindDef>();
        private List<string> _hotkeyFailures = new List<string>();
        // overlap shell handoff in progress (new shell
        // beside old, oz dec 18 2026): hotkey failures
        // are expected until the old shell exits and
        // App rebinds; suppresses the post-launch toast.
        public bool HandoffOverlap { get; set; }
        public int HotkeyFailureCount =>
            _hotkeyFailures.Count;
        // shell state file for daemon __diagnostics (oz dec 16
        // 2026): written on startup, hotkey rebind, and ~60s
        // throttled on the status poll. see WriteShellState.
        private readonly DateTimeOffset _shellStartedAt =
            DateTimeOffset.Now;
        private DateTime _lastShellStateWrite = DateTime.MinValue;
        private volatile bool _startupHeartbeat;
        private bool _shellStateWriteFailed;
        private string _anchor = AnchorMath.Default;
        private bool _appbar;
        private AppBarService? _appBar;
        private IntPtr _hwnd = IntPtr.Zero;
        private bool _vertical;
        private bool _placing;
        private DateTime _lastAppbarReposition = DateTime.MinValue;
        private StatusSnapshot? _status;
        private readonly StatusGate _statusGate = new StatusGate();
        private DateTime _statusReceivedAt = DateTime.MinValue;
        private bool _daemonOnline;
        private string _flashText = "";
        private bool _flashIsError;
        // modal chord armed indicator (oz 2027-01-01):
        // la.keys reports path + children while armed,
        // null clears. status segment, text + shape.
        private string _modalIndicatorText = "";
        private DateTime _flashUntil = DateTime.MinValue;
        // live update/download progress for the app-bar
        // subtitle (oz dec 19): same progress callback as
        // the toast, held for the whole apply instead of
        // expiring with the 5s flash.
        private readonly Laplaya.Core.UpdateProgressState
            _updateProgress = new();

        private readonly CancellationTokenSource _pollCts =
            new CancellationTokenSource();
        private DispatcherTimer? _progressTimer;
        private DispatcherTimer? _hoverTimer;
        private bool _barHover;
        private bool _volumeDragging;
        // starts true: the volume slider's xaml Value="0.8"
        // fires ValueChanged during InitializeComponent, and
        // QueueVolumeSend then ran before _services existed
        // -- the send task NRE'd on _services, and the dec 14
        // catch guard NRE'd again on _services.Log before it
        // could reset the in-flight flags (oz dec 14 install
        // log, still live dec 15). constructor clears it once
        // the whole tree is built; status/adjust paths set it
        // around programmatic slider writes so only real user
        // drags send. same _loading pattern as EqWindow.
        private bool _suppressVolumeEvents = true;
        private readonly VolumeGate _volumeGate = new VolumeGate();
        private readonly LocalOverrideGate<bool> _shuffleGate =
            new LocalOverrideGate<bool>();
        private readonly LocalOverrideGate<string> _repeatGate =
            new LocalOverrideGate<string>();
        private readonly LocalOverrideGate<bool> _muteGate =
            new LocalOverrideGate<bool>();
        private readonly LocalOverrideGate<bool> _playingGate =
            new LocalOverrideGate<bool>();
        private bool _volumeSendInFlight;
        private double? _volumePending;
        private bool _dragging;
        private bool _quitting;
        private string _exitReason = "quit";
        private bool _killing;

        public MainWindow(AppServices services)
        {
            // services first: xaml change events fire during
            // InitializeComponent and handlers may reach for it
            _services = services;
            InitializeComponent();
            // shell.downloads segment bars (oz dec 26
            // 2026, surfaces slice 2)
            _services.Update.BarsChanged =
                RenderDownloadBars;
            // allocator re-runs when the bar's long
            // axis changes (anchor/strip/display);
            // queue slideout animation holds its fixed
            // strip size and re-renders on settle via
            // PositionAtAnchor
            BarGrid.SizeChanged += (_, _) =>
            {
                if (_queueAnimating) return;
                if (Math.Abs(BarLength() -
                        _lastBarLength) > 1 ||
                    _vertical != _lastBarVertical)
                    RenderBar();
            };
            // alt-tab hidden (oz dec 25 2026): the
            // bar is chrome, not a switch target.
            // ShowInTaskbar=false alone left it in
            // alt-tab (appbar registration); explicit
            // toolwindow bits, appwindow cleared,
            // re-applied on every show in case the
            // appbar path rewrites ex-style.
            SourceInitialized += (_, _) =>
                ApplyToolWindowStyle();
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible) ApplyToolWindowStyle();
            };
            // bar is appbar/tab-strip: pinned by nature,
            // no pin button (oz dec 16 2026); config
            // always_on_top remains its authority
            Windows.WindowPin.Attach(this, _services.Ini,
                "bar",
                defaultPinned: _services.Config.AlwaysOnTop,
                showButton: false);
            _suppressVolumeEvents = false;
            MouseEnter += (_, _) =>
            {
                _barHover = true;
                Opacity = 1.0;
            };
            MouseLeave += (_, _) =>
            {
                _barHover = false;
                ApplyIdleOpacity();
            };
            // hover truth is cursor-vs-bounds, polled:
            // MouseEnter starves wherever hit-testing
            // does not reach the bar (toast/overlay
            // over it, hit region shorter than the
            // visual bar -- oz jan 1 2027). 100ms is
            // under fade perception, one GetCursorPos.
            _hoverTimer = new DispatcherTimer
            {
                Interval =
                    TimeSpan.FromMilliseconds(100),
            };
            _hoverTimer.Tick += (_, _) =>
                UpdateBarHover();
            _hoverTimer.Start();
            LocationChanged += OnLocationChanged;
            Closing += OnClosing;
            // appbar reservation follows visibility: show registers
            // the strip, hide releases the space back to the shell
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible) PositionAtAnchor(_anchor);
                else _appBar?.Unregister();
            };
            Activated += (_, _) => _appBar?.NotifyActivate();
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape &&
                    _queueOpen)
                {
                    // esc clears a non-empty queue filter
                    // first, closes on the next esc
                    if (!QueueEscapeClearsFilter())
                        ToggleQueuePanel(false);
                    e.Handled = true;
                }
            };
        }

        internal bool ToolWindowStyleApplied
        {
            get
            {
                var hwnd = new WindowInteropHelper(this)
                    .Handle;
                return hwnd != IntPtr.Zero &&
                    WindowChromeStyle.IsToolWindow(
                        GetWindowLong(hwnd, -20));
            }
        }

        private void ApplyToolWindowStyle()
        {
            var hwnd = new WindowInteropHelper(this)
                .Handle;
            if (hwnd == IntPtr.Zero) return;
            var style = GetWindowLong(hwnd, -20);
            var want = WindowChromeStyle
                .ToolWindow(style);
            if (want != style)
                SetWindowLong(hwnd, -20, want);
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(
            IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(
            IntPtr hWnd, int nIndex, int dwNewLong);

        public async Task InitializeAsync()
        {
            var cfg = _services.Config;
            _anchor = cfg.Anchor;
            _appbar = cfg.Appbar;
            if (_appbar) _anchor = AnchorMath.AppbarAnchor(_anchor);
            _appBar = new AppBarService(_services.Log);
            // theme apply is la.themes Activate
            // (dec 20 2026 extraction): until the
            // module loads, Theme.xaml compiled
            // defaults render -- never unstyled.
            // module absent = named failure, the
            // defaults (or last applied theme)
            // keep rendering.
            RefreshFromConfig();
            // [state] volume initial (daemon snapshot wins
            // once it lands)
            try { VolumeSlider.Value = cfg.Volume; } catch { }
            PositionAtAnchor(_anchor);

            // interface manifests: load + watch. a file change
            // only swaps the surface + generated commands; it
            // never reloads the mcp connector or daemon.
            _manifests = new ManifestService(_services.Log);
            _manifests.Initialize(_services.ExeDir,
                System.IO.Path.GetDirectoryName(
                    _services.Ini.IniPath) ?? _services.ExeDir,
                cfg.ManifestDirRaw);
            _manifests.Changed += result =>
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    RebuildBarButtons();
                    if (!result.Ok)
                        ShowError("manifest reload rejected, " +
                            "last good stays up (see prompt/logs)");
                }));

            // tray menu from declared surfaces
            // (contract v20): shell items declare
            // under shell., module items arrive by
            // declaration and withdraw on drain;
            // model resolves live at menu open.
            // the shell keeps its tray ALWAYS,
            // supervised or not (tray restore dec 28
            // 2026): declared items, badge, dark
            // Consolas menu and casu-deck.ico live
            // here; the supervisor tray is rescue-only
            // and hides while the heartbeat reports
            // tray_present. adoption later
            // (adopt-supervised) marks supervised and
            // leaves the tray untouched.
            _tray = new TrayService(TrayMenuModel,
                ToggleBar, _services.Log);
            if (Laplaya.Core.SupervisorMode.IsSupervised())
                _services.Log.Write(
                    "supervised shell: lifecycle owned " +
                    "by casu-supervisor, shell tray stays");
            InitScreenshots();

            // shell registration first (oz dec 26
            // 2026 crash loop): hwnd, visible bar,
            // appbar reservation, tray (above) and
            // shell state/heartbeat all land BEFORE
            // modules load. a module native fault
            // during load then leaves a visible,
            // diagnosable shell instead of no
            // appbar/tray at all.
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            _hwnd = hwnd;
            var source = HwndSource.FromHwnd(hwnd);
            source?.AddHook(WndProc);
            Show();
            PositionAtAnchor(_anchor);
            WriteShellState(force: true);
            _services.Log.Write(
                "shell visible; appbar/tray " +
                "registered; loading modules");
            // startup heartbeat (oz dec 26 2026): module
            // load blocks the ui thread and can exceed
            // the daemon watchdog's 75s stale window;
            // the watchdog then kills a healthy slow
            // boot mid-load, every relaunch, naming
            // whichever module was loading. a background
            // thread keeps the state file fresh (no
            // module states: the host gate is held by
            // load) until startup completes.
            _startupHeartbeat = true;
            _ = Task.Run(async () =>
            {
                while (_startupHeartbeat)
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(10));
                    // progress-gated: log silence >60s
                    // means load is wedged, not slow;
                    // stop heartbeating so the watchdog
                    // relaunches and quarantine skips
                    // the wedged artifact.
                    try
                    {
                        var logAge = DateTime.Now -
                            File.GetLastWriteTime(
                                _services.Log.FilePath);
                        if (logAge >
                            TimeSpan.FromSeconds(60))
                            break;
                    }
                    catch { /* keep heartbeating */ }
                    if (_startupHeartbeat)
                        WriteShellState(force: true,
                            heartbeatOnly: true);
                }
            });
            InitModules();
            PositionAtAnchor(_anchor);
            // hotkeys live in la.keys module (oz
            // dec 20 extract); RebindHotkeysAsync routes
            // registration through it once hwnd + binds
            // exist (module Activate deferred at boot).
            // keycap observer (pet keyboard transform,
            // opt-in): attaches to the bar handle;
            // raw input registers only while a module
            // subscribes, which the pet does only
            // under [pet] keyboard_transform=true
            _services.Keycaps.Attach(hwnd);
            await RebindHotkeysAsync();
            _startupHeartbeat = false;
            WriteShellState(force: true); // startup shell state

            _progressTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250),
            };
            _progressTimer.Tick += (_, _) => UpdateProgress();
            _progressTimer.Start();

            await LoadViewStateAsync();
            _ = Task.Run(() => PollLoopAsync(_pollCts.Token));
        }

        // after the bar is visible: daemon up, token prompt,
        // hotkey registration failures surfaced non-fatally
        public async Task PostLaunchAsync()
        {
            try
            {
                if (_killing || _quitting) return;
                // overlap handoff: failures here are the
                // old shell still owning the chords, by
                // design; rebind after it exits reports
                // for real. no toast for the overlap.
                if (_hotkeyFailures.Count > 0 &&
                    !HandoffOverlap)
                {
                    ShowError("some hotkeys could not register (ahk still " +
                        "running?): " + string.Join("; ", _hotkeyFailures));
                }
                bool up = await _services.Daemon.EnsureRunningAsync();
                if (!up && _services.Config.AutolaunchDaemon &&
                    !Laplaya.Core.SupervisorMode
                        .IsSupervised())
                {
                    ShowError("daemon unreachable; expected " +
                        _services.Daemon.ResolveDaemonPath());
                }
                var cfg = await _services.Ini.LoadAsync();
                if (cfg.Token == "")
                {
                    ShowInfo("no token stored -- authenticate to connect");
                    ShowOptions(focusAuth: true);
                }
            }
            catch (Exception ex)
            {
                _services.Log.Error("post-launch", ex);
                ShowError(ex.Message);
            }
        }

        public void HandleIntent(string intent)
        {
            switch (intent)
            {
                case "search": ShowSearch(); break;
                case "queue": ShowQueue(); break;
                case "library": ShowLibrary(); break;
                case "library-refresh":
                    ExecuteLibraryAction(
                        "library-refresh"); break;
                case "pond": ShowPond(); break;
                case "cheatsheet": ToggleCheatSheet(); break;
                case "palette": TogglePalette(); break;
                case "prompt": TogglePrompt(); break;
                case "options": ShowOptions(); break;
                case "fonts": ShowOptions(focusFonts: true); break;
                case "theme-picker":
                case "theme-picker-pet":
                    ExecuteThemesAction(intent);
                    break;
                case "debug": ShowOptions(focusDebug: true); break;
                case "logs": ShowLogs(); break;
                case "audit": ToggleAudit(); break;
                case "approvals": ToggleApprovalsQueue(); break;
                case "toasts-dismiss-all":
                    ExecuteToastsAction(intent);
                    break;
                case "trackist-open":
                case "trackist-reload":
                case "trackist-browser":
                    ExecuteTrackistAction(intent);
                    break;
                case "midi-open":
                case "midi-toggle":
                case "midi-panic":
                    ExecuteMidiAction(intent);
                    break;
                case "irc": ToggleIrc(); break;
                case "eq": ShowEq(); break;
                case "viz": ShowVisualizer("panel"); break;
                // la.cast module actions (dec 20
                // 2026 extraction): absent
                // generation is a named failure
                case "cast-open":
                case "cast-youtube":
                case "cast-search":
                case "cast-pair":
                case "cast-send":
                case "cast-stream":
                case "cast-playlist":
                case "cast-mode":
                case "cast-remote":
                    ExecuteCastAction(intent); break;
                case "pet-toggle": TogglePet(); break;
                case "pet-poke": PokePet(); break;
                case "pet-toy": RecallPetToy(); break;
                case "hub-update":
                    _ = Guard(() =>
                        CheckForUpdatesAsync()); break;
                case "hub-restart":
                    _ = Guard(() =>
                        RestartDeckAsync()); break;
                case "hub-restart-shell":
                    _ = Guard(() =>
                        RestartShellAsync()); break;
                case "auth-open":
                    ShowDeviceAuth(); break;
                case "auth-pair":
                    _ = Guard(PairDeviceAuthAsync);
                    break;
                case "auth-status":
                    _ = Guard(
                        DeviceAuthStatusToastAsync);
                    break;
                case "auth-revoke":
                    _ = Guard(RevokeDeviceAuthAsync);
                    break;
                case "kill": _ = Guard(KillPlayerAsync); break;
                // supervisor stop/restart/quit (rescue
                // tray or quit verb): graceful
                // shell-only quit via pipe
                case "quit": Quit(); break;
                // supervisor adoption (cutover dec 28
                // 2026): mark supervised in-process, no
                // restart; the shell tray stays.
                case "adopt-supervised":
                    AdoptSupervised(); break;
                case "toggle": ToggleBar(); break;
                default:
                    if (!IsVisible) ShowBar();
                    Activate();
                    break;
            }
        }

        // ---- status polling ----

        private async Task PollLoopAsync(CancellationToken ct)
        {
            DateTime lastProbe = DateTime.MinValue;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var status = await _services.Daemon.ReadStatusAsync();
                    bool fresh = status?.UpdatedAt != null &&
                        DateTimeOffset.Now - status.UpdatedAt.Value <
                        TimeSpan.FromSeconds(4);
                    bool online = fresh;
                    if (!fresh && DateTime.Now - lastProbe > TimeSpan.FromSeconds(5))
                    {
                        lastProbe = DateTime.Now;
                        online = await _services.Protocol.ProbeAsync(ct);
                    }
                    else if (!fresh)
                    {
                        online = _daemonOnline && status != null;
                    }
                    await Dispatcher.InvokeAsync(() =>
                        ApplyStatus(status, online));
                    await Task.Delay(
                        Math.Max(200, _services.Config.UiPollMs), ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _services.Log.Error("status poll", ex);
                    try { await Task.Delay(1000, ct); }
                    catch (OperationCanceledException) { return; }
                }
            }
        }

        private void ApplyStatus(StatusSnapshot? status, bool online)
        {
            _daemonOnline = online;
            WriteShellState(); // ~60s throttled inside
            MaybeSaveUiSnapshot(); // ~2s debounced, on change
            // sticky gate: transient empty/stale/null polls never
            // clear a paused track (oz dec 13 flicker)
            var gated = _statusGate.Accept(status);
            if (gated != null && !ReferenceEquals(gated, _status))
            {
                _status = gated;
                _statusReceivedAt = DateTime.Now;
            }
            var s = _status;
            // mcp cards/views/audit ride the freshest real
            // snapshot, not the anti-flicker display gate: a
            // held display snapshot must not delay a card, and
            // a foreign/stale writer must not pop one
            if (status != null &&
                !(status.IsLegacyForeign && s != null &&
                  s.BootId != "") &&
                !(s != null && !ReferenceEquals(s, status) &&
                  StatusEpoch.IsStale(s, status)))
            {
                ProcessDialoguesAndViews(status);
            }
            if (s != null && s.Message != "" &&
                s.Message != _lastDaemonMessage)
            {
                _lastDaemonMessage = s.Message;
                ShowInfo(s.Message);
            }
            if (s != null && s.AuthState != "" &&
                s.AuthState != _lastAuthState)
            {
                var prevAuth = _lastAuthState;
                _lastAuthState = s.AuthState;
                if (s.AuthState == "expired")
                {
                    // daemon api_error names the actual auth
                    // failure (missing scopes / revoked / token
                    // rejected); generic "token expired" masked
                    // it and pointed at dead re-login (jan 1).
                    var authMsg = s.ApiError != "" ? s.ApiError
                        : "device token rejected -- re-pair " +
                          "casu-deck in options (auth)";
                    _services.Log.Write("auth: " + authMsg);
                    ShowError(authMsg);
                }
                else if (prevAuth == "expired" && s.AuthState == "ok")
                {
                    ShowInfo("auth ok -- token accepted");
                }
            }
            _suppressVolumeEvents = true;
            try
            {
                StatusDot.Fill = !online
                    ? (Brush)FindResource("Pink")
                    : s != null && s.IsPlaying
                        ? (Brush)FindResource("Accent")
                        : (Brush)FindResource("Muted");
                StatusDot.ToolTip = online
                    ? "daemon up on 127.0.0.1:" + _services.Config.ControlPort
                    : "daemon unreachable on 127.0.0.1:" +
                      _services.Config.ControlPort;

                if (!online && (s == null || s.Title == ""))
                {
                    TitleText.Text = "la.playa";
                }
                else if (s != null)
                {
                    TitleText.Text = s.Title == "" ? "la.playa" : s.Title;
                }
                if (s == null ||
                    _playingGate.AcceptStatus(s.IsPlaying, DateTime.Now))
                    PlayBtn.Content = s != null && s.IsPlaying ? "⏸" : "▶";

                if (s != null)
                {
                    // local drag wins over stale status (snapback)
                    if (!_volumeDragging &&
                        _volumeGate.AcceptStatus(s.Volume, DateTime.Now))
                        VolumeSlider.Value = s.Volume;
                    if (_muteGate.AcceptStatus(s.Muted, DateTime.Now))
                        MuteToggle.IsChecked = s.Muted;
                    if (_shuffleGate.AcceptStatus(s.Shuffle, DateTime.Now))
                    {
                        ShuffleToggle.IsChecked = s.Shuffle;
                        ShuffleToggle.Content = "🔀";
                        ShortcutTooltip.Apply(ShuffleToggle,
                            "shuffle " + (s.Shuffle ? "on" : "off"),
                            "shuffle", _binds);
                    }
                    if (_repeatGate.AcceptStatus(s.Repeat, DateTime.Now))
                    {
                        RepeatToggle.IsChecked = s.Repeat != "off";
                        RepeatToggle.Tag = s.Repeat;
                        RepeatToggle.Content = s.Repeat == "one"
                            ? "🔂" : "🔁";
                        ShortcutTooltip.Apply(RepeatToggle,
                            "repeat " + s.Repeat, "repeat", _binds);
                    }
                    // station mode chip (dec 17 2026): stream =
                    // station controller, skip is a queue intent;
                    // direct = local instant skip. daemon status
                    // is truth; click sends station-mode verb.
                    StationToggle.IsChecked =
                        Laplaya.Core.Player.StationDisplay
                            .IsStream(s.Mode);
                    _stationMode = s.Mode ?? "";
                    StationToggle.Content =
                        StationChipContent();
                    StationToggle.ToolTip =
                        Laplaya.Core.Player.StationDisplay
                            .ChipTooltip(s.Mode);
                    NextBtn.ToolTip =
                        Laplaya.Core.Player.StationDisplay
                            .NextTooltip(s.Mode);
                    PrevBtn.ToolTip =
                        Laplaya.Core.Player.StationDisplay
                            .PrevTooltip(s.Mode);
                    NextBtn.IsEnabled = !(s.Station?.Switching ?? false);
                    PrevBtn.IsEnabled = NextBtn.IsEnabled;
                    // cast state feed only: the bar tv
                    // chip is la.cast's declared
                    // status-chip surface (contract
                    // v20); the module sets its label
                    // from this feed, absence collapses
                    // it
                    PublishCastState(s);
                }
            }
            finally { _suppressVolumeEvents = false; }
            if (s != null) UpdateQueuePanel(s);
            UpdateSubtitle();
            UpdateProgress();
        }

        private void UpdateSubtitle()
        {
            // shell flash + update progress live on
            // the shell.status segment (surfaces slice
            // 2), not the player subtitle; this poll
            // also expires the flash there
            UpdateStatusSegment();
            SubtitleText.ToolTip = null;
            SubtitleText.Foreground = (Brush)FindResource("Muted");
            var s = _status;
            if (!_daemonOnline)
            {
                SubtitleText.Text = "daemon offline -- options / tray to start";
                return;
            }
            // stream mode: subtitle is the station phase readout
            // (announcing/crossfading + next), even off-air.
            var stationLine = s == null ? "" :
                Laplaya.Core.Player.StationDisplay.Subtitle(
                    s.Mode, s.Station, s.Artist,
                    s.Title == "" ? "" :
                        FormatTime(CurrentPosition()) + " / " +
                        FormatTime(s.Duration));
            if (stationLine != "")
            {
                SubtitleText.Text = stationLine;
                if (s!.Station?.Switching == true)
                    SubtitleText.Foreground =
                        (Brush)FindResource("Accent");
                return;
            }
            if (s == null || s.Title == "")
            {
                SubtitleText.Text = s != null && s.ApiError != ""
                    ? s.ApiError
                    : s != null && s.AuthState == "expired"
                    ? "device token rejected -- re-pair in options (auth)"
                    : "nothing playing · find a track";
                return;
            }
            var parts = new List<string>();
            if (s.Buffering) parts.Add("buffering…");
            // audio cache state as text (dec 22 2026), not
            // color alone: pinned download / cached / local
            // file vs plain streaming (no label).
            if (s.AudioCacheCurrent == "pinned")
                parts.Add("↓ saved");
            else if (s.AudioCacheCurrent == "pin-pending")
                parts.Add("↓ downloading");
            else if (s.AudioCacheCurrent == "cached" ||
                s.StreamKind == "cache")
                parts.Add("↺ cached");
            else if (s.StreamKind == "local")
                parts.Add("local file");
            if (s.Artist != "") parts.Add(s.Artist);
            if (s.QueueTotal > 0)
                parts.Add(s.QueuePosition + "/" + s.QueueTotal);
            parts.Add(FormatTime(CurrentPosition()) + " / " +
                FormatTime(s.Duration));
            if (s.ApiError != "") parts.Add(s.ApiError);
            else if (s.AuthState == "expired")
                parts.Add("device token rejected -- re-pair in options (auth)");
            SubtitleText.Text = string.Join(" · ", parts);
        }

        private double CurrentPosition()
        {
            var s = _status;
            if (s == null) return 0;
            double pos = s.Position;
            if (s.IsPlaying && !s.Buffering)
                pos += (DateTime.Now - _statusReceivedAt).TotalSeconds;
            if (s.Duration > 0) pos = Math.Min(pos, s.Duration);
            return Math.Max(0, pos);
        }

        private void UpdateProgress()
        {
            var s = _status;
            double ratio = s != null && s.Duration > 0
                ? Math.Min(1, CurrentPosition() / s.Duration)
                : 0;
            ProgressFill.Width = ProgressTrack.ActualWidth * ratio;
            if (s != null && s.IsPlaying) UpdateSubtitle();
        }

        // shared with queue-row runtimes (TrackDuration,
        // oz dec 21 2026): one m:ss / h:mm:ss formatter.
        private static string FormatTime(double seconds) =>
            Laplaya.Core.Player.TrackDuration
                .FormatSeconds(seconds);

        // ---- transport ----

        private async Task SendVerbAsync(string cmd,
            System.Text.Json.Nodes.JsonObject? args = null)
        {
            var error = await _services.SendAsync(cmd, args);
            if (error != "") ShowError(error);
        }

        // insert now playing at cursor (oz dec 26
        // 2026): the hardchats /np 1 line --
        // "♪ NP: title - artist | listen link" --
        // into whatever app has focus. fetched from
        // the same /now endpoint /np reads (that is
        // where short_url lives); local status +
        // long listen link when the fetch fails or
        // the endpoint reports nothing playing (a
        // paused local track still inserts).
        // nothing playing / insert failure are
        // named, never silent.
        private static readonly System.Net.Http.HttpClient
            NowPlayingHttp = new System.Net.Http.HttpClient
            { Timeout = TimeSpan.FromSeconds(4) };

        private async Task InsertNowPlayingAsync()
        {
            var cfg = _services.Config;
            var text = "";
            try
            {
                var json = await NowPlayingHttp
                    .GetStringAsync(cfg.Api + "/now");
                text = Laplaya.Core.Player.NowPlayingInsert
                    .FormatNowJson(json, cfg.Web);
            }
            catch (Exception ex)
            {
                _services.Log.Write("now-playing insert " +
                    "/now fetch failed, local fallback: " +
                    ex.Message);
            }
            if (text == "")
            {
                var s = _status;
                text = Laplaya.Core.Player.NowPlayingInsert
                    .Format(s?.Title, s?.Artist,
                        Laplaya.Core.Player.NowPlayingInsert
                            .ListenLink(s?.TrackId, cfg.Web));
            }
            if (text == "")
            {
                ShowError("now playing insert: nothing playing");
                return;
            }
            var result = await TextInserter.InsertAsync(text);
            _services.Log.Write("now-playing insert " +
                (result.Ok ? "ok via " : "failed: ") +
                result.How + ": " + text);
            if (!result.Ok)
                ShowError("now playing insert failed: " +
                    result.How);
        }

        private async Task DispatchActionAsync(string action)
        {
            // la.themes parameterized action
            // (palette hub.theme.set.<id>): routes
            // to the module generation, absent =
            // named failure, current theme keeps
            // rendering
            if (action.StartsWith("theme-set:",
                    StringComparison.Ordinal))
            {
                ExecuteThemesAction(action);
                return;
            }
            // generated lay.<tenant> dispatch
            // (contract v17): summon landed on that
            // tenant, routed to the la.lay generation;
            // absent = named failure
            if (OverlayTenantCommands.TryParseTenantAction(
                    action, out _))
            {
                ExecuteLayAction(action);
                return;
            }
            // pet preview acts route through the
            // default module dispatch below
            // (core-extraction step 2: la.pet
            // validates the act id)
            switch (action)
            {
                case "next": await SendVerbAsync("next"); break;
                case "prev": await SendVerbAsync("prev"); break;
                case "station-mode":
                    await SendVerbAsync("station-mode",
                        Protocol.StationModeArgs(
                            Laplaya.Core.Player.StationDisplay
                                .IsStream(_status?.Mode)
                                ? "direct" : "stream"));
                    break;
                case "toggle": await SendVerbAsync("toggle"); break;
                case "stop": await SendVerbAsync("stop"); break;
                case "shuffle": await SendVerbAsync("shuffle"); break;
                case "repeat": await SendVerbAsync("repeat"); break;
                case "mute": await SendVerbAsync("mute"); break;
                case "now-playing-insert":
                    await InsertNowPlayingAsync(); break;
                case "cache-pin":
                    await SendVerbAsync("cache-pin"); break;
                case "cache-unpin":
                    await SendVerbAsync("cache-unpin"); break;
                case "volume-up": await AdjustVolumeAsync(0.05); break;
                case "volume-down": await AdjustVolumeAsync(-0.05); break;
                // la.search module action (dec 20
                // 2026 extraction): toggle is
                // module-owned; absent generation
                // is a named dispatch failure, bar/
                // tray/palette rows survive
                // module-down
                case "search":
                    ExecuteSearchAction(action);
                    break;
                case "queue": ShowQueue(); break;
                // la.library module actions (dec 20
                // 2026 extraction): toggle/tab/
                // recheck presentation is module-
                // owned; absent generation is a
                // named dispatch failure, bar/
                // palette rows survive module-down
                case "library":
                case "library-refresh":
                    ExecuteLibraryAction(action);
                    break;
                case "pond": ShowPond(); break;
                case "eq": ShowEq(); break;
                case "viz": ShowVisualizer("panel"); break;
                case "viz-spectrum": ShowVisualizer("spectrum"); break;
                case "viz-scope": ShowVisualizer("scope"); break;
                case "viz-spectrogram": ShowVisualizer("spectrogram"); break;
                case "viz-waveform": ShowVisualizer("waveform"); break;
                case "viz-mixer": ShowVisualizer("mixer"); break;
                case "viz-343": ShowVisualizer("343"); break;
                case "palette": TogglePalette(); break;
                case "prompt": TogglePrompt(); break;
                case "options": ShowOptions(); break;
                case "fonts": ShowOptions(focusFonts: true); break;
                case "theme-picker":
                case "theme-picker-pet":
                    ExecuteThemesAction(action);
                    break;
                case "debug": ShowOptions(focusDebug: true); break;
                case "logs": ShowLogs(); break;
                // la.approvals module actions (dec 20
                // 2026 extraction): visible-only routing
                // is module-owned; absent generation is
                // a named dispatch failure
                case "approve-top":
                case "veto-top":
                case "other-focus-top":
                    ExecuteModuleAction(action); break;
                case "audit": ToggleAudit(); break;
                case "approvals": ToggleApprovalsQueue(); break;
                case "toasts-dismiss-all":
                    ExecuteToastsAction(action);
                    break;
                // la.trackist module actions (dec
                // 21 2026): slide-out embed is
                // module-owned; absent generation
                // is a named dispatch failure,
                // palette rows survive module-down
                case "trackist-open":
                case "trackist-reload":
                case "trackist-browser":
                    ExecuteTrackistAction(action);
                    break;
                // la.midi module actions (dec 21
                // 2026): typing keyboard window +
                // winmm output module-owned;
                // absent generation is a named
                // dispatch failure
                case "midi-open":
                case "midi-toggle":
                case "midi-panic":
                    ExecuteMidiAction(action);
                    break;
                case "irc": ToggleIrc(); break;
                case "irc-next": ExecuteModuleAction("irc-next"); break;
                case "irc-prev": ExecuteModuleAction("irc-prev"); break;
                case "irc-back": ExecuteModuleAction("irc-back"); break;
                case "irc-forward": ExecuteModuleAction("irc-forward"); break;
                case "irc-unread": ExecuteModuleAction("irc-unread"); break;
                case "irc-part": ExecuteModuleAction("irc-part"); break;
                case "irc-join": ExecuteModuleAction("irc-join"); break;
                case "irc-search": ExecuteModuleAction("irc-search"); break;
                case "irc-notify-cycle":
                case "irc-notify-patterns":
                    ExecuteModuleAction(action); break;
                case "bar": ToggleBar(); break;
                case "pin-toggle":
                    if (!Windows.WindowPin.ToggleActive())
                        Windows.WindowPin.Toggle(this);
                    break;
                case "cheatsheet": ToggleCheatSheet(); break;
                case "daemon": await DaemonStatusAsync(); break;
                // la.screenshots module actions
                // (dec 20 2026 extraction): watcher
                // is headless in the generation,
                // search window module-owned;
                // absent generation is a named
                // dispatch failure, watcher paused
                // by absence (shots accumulate,
                // backfill reports on return)
                case "screenshots":
                case "screenshots-pause":
                case "screenshots-status":
                case "screenshots-retry":
                    ExecuteScreenshotsAction(action);
                    break;
                // la.cast module actions (dec 20
                // 2026 extraction): window focus +
                // daemon verbs are module-owned;
                // absent generation is a named
                // dispatch failure
                case "cast-open":
                case "cast-youtube":
                case "cast-search":
                case "cast-pair":
                case "cast-send":
                case "cast-stream":
                case "cast-playlist":
                case "cast-mode":
                case "cast-launch":
                case "cast-remote":
                case "cast-input":
                case "cast-volume-up":
                case "cast-volume-down":
                case "cast-mute":
                case "cast-power":
                    ExecuteCastAction(action); break;
                case "pet-toggle": TogglePet(); break;
                case "pet-settings":
                    // pet settings live in the theme
                    // window (oz dec 21 2026). pet
                    // module routes there itself; pet
                    // module down still opens the theme
                    // window pet tab; themes down is a
                    // named failure, never options.
                    if (_moduleHost != null &&
                        _moduleHost.OwnsAction(
                            "pet-settings"))
                        ExecuteModuleAction(
                            "pet-settings");
                    else
                        ExecuteThemesAction(
                            "theme-picker-pet");
                    break;
                case "pet-click-through":
                    ExecuteModuleAction(action);
                    break;
                case "pet-poke": PokePet(); break;
                case "pet-toy": RecallPetToy(); break;
                case "pet-preview":
                    ShowPetPreviewPalette(); break;
                case "pet-preview-window":
                    ExecuteModuleAction(
                        "pet-preview-window"); break;
                case "lay-toggle":
                case "lay-next-tenant":
                case "lay-prev-tenant":
                    ExecuteLayAction(action); break;
                case "keys-status":
                case "keys-register":
                    ExecuteModuleAction(action); break;
                case "module-list": ShowModuleList(); break;
                case "module-reload": ReloadModule(); break;
                case "module-rollback":
                    RollbackModule(); break;
                case "hub-update":
                    await CheckForUpdatesAsync(); break;
                case "hub-restart":
                    await RestartDeckAsync(); break;
                case "hub-restart-shell":
                    await RestartShellAsync(); break;
                case "auth-open":
                    ShowDeviceAuth(); break;
                case "auth-pair":
                    await PairDeviceAuthAsync(); break;
                case "auth-status":
                    await DeviceAuthStatusToastAsync();
                    break;
                case "auth-revoke":
                    await RevokeDeviceAuthAsync(); break;
                case "kill": await KillPlayerAsync(); break;
                // default: module-owned actions not
                // named above (external modules e.g.
                // la.logos logos-hold/-release/-esc/-enter,
                // logos-toggle) route to owning
                // generation via TryExecute; unknown
                // action = named failure toast, never
                // silent fall-through (oz dec 26:
                // caps hold swallowed, overlay never
                // appeared, no error anywhere)
                default:
                    ExecuteModuleAction(action);
                    break;
            }
        }

        private Task AdjustVolumeAsync(double delta)
        {
            double level = Math.Min(1, Math.Max(0, VolumeSlider.Value + delta));
            _suppressVolumeEvents = true;
            try { VolumeSlider.Value = level; }
            finally { _suppressVolumeEvents = false; }
            QueueVolumeSend(level);
            return Task.CompletedTask;
        }

        // volume goes out immediately (oz dec 14: 120ms debounce
        // + status snapback felt broken). while a send is in
        // flight, coalesce to the latest value only -- a drag
        // produces a stream of sends ~roundtrip apart, never a
        // queue of stale levels, and the final value always lands.
        private void QueueVolumeSend(double level)
        {
            // belt and braces beside _suppressVolumeEvents:
            // never send (or log through) services that do not
            // exist yet, whatever event path got here
            if (_services == null || VolumeSlider == null) return;
            _volumeGate.NoteLocal(level, DateTime.Now);
            ShortcutTooltip.ApplyActions(VolumeSlider,
                "volume " + Math.Round(level * 100) + "%",
                _binds, "volume-up", "volume-down");
            if (_volumeSendInFlight)
            {
                _volumePending = level;
                return;
            }
            _volumeSendInFlight = true;
            _ = Task.Run(async () =>
            {
                double current = level;
                try
                {
                    while (true)
                    {
                        var error = await _services.SendAsync("volume",
                            Protocol.VolumeArgs(current));
                        double? next = null;
                        await Dispatcher.InvokeAsync(() =>
                        {
                            if (error != "") ShowError(error);
                            next = _volumePending;
                            _volumePending = null;
                            if (next == null) _volumeSendInFlight = false;
                        });
                        if (next == null) break;
                        current = next.Value;
                    }
                }
                catch (Exception ex)
                {
                    // never let a volume send die as an unobserved
                    // task exception (oz dec 14 log paste NRE here).
                    // reset flags BEFORE logging, and guard the log
                    // itself: the dec 14 guard dereferenced
                    // _services.Log while _services was still null
                    // (constructor order), so the catch threw and
                    // _volumeSendInFlight stayed stuck true.
                    _volumeSendInFlight = false;
                    _volumePending = null;
                    try { _services?.Log.Error("volume send", ex); }
                    catch { /* logging must never throw */ }
                }
            });
        }

        private async void PrevBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => SendVerbAsync("prev"));

        private async void PlayBtn_Click(object sender, RoutedEventArgs e)
        {
            bool playing = PlayBtn.Content as string != "⏸";
            _playingGate.NoteLocal(playing, DateTime.Now);
            PlayBtn.Content = playing ? "⏸" : "▶";
            await Guard(() => SendVerbAsync("toggle"));
        }

        private async void NextBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => SendVerbAsync("next"));

        private async void StationToggle_Click(object sender, RoutedEventArgs e)
        {
            // cycle direct -> stream -> cast (oz dec 18)
            string next = Laplaya.Core.Player
                .StationDisplay.NextMode(_status?.Mode);
            _stationMode = next;
            StationToggle.Content =
                StationChipContent();
            ShowInfo(next == "cast"
                ? "cast mode -- queue plays on the tv"
                : next == "stream"
                ? "stream mode -- skip asks the station " +
                  "(announce + crossfade)"
                : "direct mode -- local queue, instant skip");
            await Guard(() => SendVerbAsync("station-mode",
                Protocol.StationModeArgs(next)));
        }

        private async void ShuffleToggle_Click(object sender, RoutedEventArgs e)
        {
            bool on = ShuffleToggle.IsChecked == true;
            _shuffleGate.NoteLocal(on, DateTime.Now);
            ShuffleToggle.Content = "🔀";
            ShowInfo("shuffle " + (on ? "on" : "off"));
            await Guard(() => SendVerbAsync("shuffle",
                Protocol.ShuffleArgs(on)));
        }

        private async void MuteToggle_Click(object sender, RoutedEventArgs e)
        {
            bool muted = MuteToggle.IsChecked == true;
            _muteGate.NoteLocal(muted, DateTime.Now);
            await Guard(() => SendVerbAsync("mute",
                Protocol.MuteArgs(muted)));
        }

        private async void RepeatToggle_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var current = _status?.Repeat ?? "off";
                var next = current == "off" ? "all"
                    : current == "all" ? "one" : "off";
                _repeatGate.NoteLocal(next, DateTime.Now);
                RepeatToggle.IsChecked = next != "off";
                RepeatToggle.Tag = next;
                RepeatToggle.Content = next == "one"
                    ? "🔂" : "🔁";
                ShowInfo("repeat " + next);
                await SendVerbAsync("repeat", Protocol.RepeatArgs(next));
            });

        private void VolumeSlider_PreviewMouseLeftButtonDown(object sender,
            MouseButtonEventArgs e) => _volumeDragging = true;

        private void VolumeSlider_PreviewMouseLeftButtonUp(object sender,
            MouseButtonEventArgs e)
        {
            _volumeDragging = false;
            // final value lands even if the last move coalesced
            if (sender is Slider slider)
                QueueVolumeSend(slider.Value);
        }

        private void VolumeSlider_LostMouseCapture(object sender,
            MouseEventArgs e) => _volumeDragging = false;

        private void VolumeSlider_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (_suppressVolumeEvents) return;
            // e.NewValue, not VolumeSlider.Value: during xaml
            // load the named field may not be assigned yet
            QueueVolumeSend(e.NewValue);
        }

        private async void ProgressTrack_MouseLeftButtonDown(object sender,
            MouseButtonEventArgs e)
        {
            var s = _status;
            if (s == null || s.Duration <= 0 || ProgressTrack.ActualWidth <= 0)
                return;
            double ratio = Math.Min(1, Math.Max(0,
                e.GetPosition(ProgressTrack).X / ProgressTrack.ActualWidth));
            double target = ratio * s.Duration;
            s.Position = target;
            _statusReceivedAt = DateTime.Now;
            UpdateProgress();
            await Guard(() => SendVerbAsync("seek",
                Protocol.SeekPositionArgs(target)));
        }

        // ---- bar chrome: anchor, alt-drag, fade ----

        // monitor the bar is on (nearest), primary before first show
        private MonitorInfo TargetMonitor() =>
            _hwnd != IntPtr.Zero && IsVisible
                ? Monitors.ForWindow(_hwnd)
                : Monitors.Primary();

        public bool AppbarOn => _appbar;

        // live bar bounds for toast placement: the
        // stack anchors clear of this rect so it
        // never covers bar buttons (oz jan 1 2027)
        public Laplaya.Core.RectD BarBounds =>
            IsVisible && !double.IsNaN(Left) &&
            ActualWidth > 0 && ActualHeight > 0
                ? new Laplaya.Core.RectD(Left, Top,
                    ActualWidth, ActualHeight)
                : new Laplaya.Core.RectD(0, 0, 0, 0);

        // overlap handoff (oz dec 18): the new shell
        // places/registers its strip while the old
        // shell's appbar still owns the edge -- ABM_NEW
        // can fail or QUERYPOS approves a shifted rect,
        // and nothing retries once the old shell exits,
        // so the reservation never lands until a manual
        // hide/reshow. re-assert after old exit.
        public void ReassertAppbar()
        {
            if (IsVisible) PositionAtAnchor(_anchor);
        }

        // flush placement: anchor math in monitor-local dips,
        // final move in physical px so the flush edge lands on
        // the exact pixel at any dpi / monitor. side anchors are
        // vertical; appbar+side is the full-height reserved strip.
        private void PositionAtAnchor(string anchor, MonitorInfo? monitor = null)
        {
            if (_placing) return;
            if (_queueOpen) CloseQueuePanelInstant();
            _placing = true;
            try
            {
                var mon = monitor ?? TargetMonitor();
                bool vertical = AnchorMath.IsVertical(anchor);
                bool strip = _appbar && AnchorMath.IsAppbarAnchor(anchor);
                ApplyLayout(vertical, anchor, strip);
                var work = mon.WorkDip;
                // exact closed rect (core-tested): a strip is
                // precisely the configured strip_width, flush;
                // this is also the post-queue-close restore, so
                // the appbar re-registers at strip size below
                var closed = QueueSlideout.ClosedRect(anchor, work,
                    strip, _services.Config.StripWidth);
                var size = new SizeD(closed.Width, closed.Height);
                Width = size.Width;
                Height = size.Height;

                if (strip && IsVisible && _hwnd != IntPtr.Zero &&
                    _appBar != null)
                {
                    var boundsDip = new RectD(0, 0,
                        mon.BoundsPx.Width / mon.DpiScale,
                        mon.BoundsPx.Height / mon.DpiScale);
                    var proposedDip = AnchorMath.StripRect(anchor,
                        boundsDip, _services.Config.StripWidth);
                    var proposedPx = mon.ToPx(proposedDip.Left,
                        proposedDip.Top, proposedDip.Width,
                        proposedDip.Height);
                    var approved = _appBar.RegisterOrUpdate(
                        _hwnd, anchor, proposedPx);
                    Width = approved.Width / mon.DpiScale;
                    Height = approved.Height / mon.DpiScale;
                    Monitors.MoveWindowPx(_hwnd, approved);
                    _appBar.NotifyWindowPosChanged();
                }
                else
                {
                    // not a strip: make sure no reservation lingers
                    _appBar?.Unregister();
                    var pos = new PointD(closed.Left, closed.Top);
                    if (_hwnd != IntPtr.Zero)
                        Monitors.MoveWindowPx(_hwnd, mon.ToPx(pos.X, pos.Y,
                            size.Width, size.Height));
                    else
                    {
                        Left = pos.X;
                        Top = pos.Y;
                    }
                }
            }
            catch (Exception ex)
            {
                _services.Log.Error("position at anchor " + anchor, ex);
            }
            finally { _placing = false; }
        }

        public async Task ApplyAnchorAsync(string anchor)
        {
            _anchor = AnchorMath.Normalize(anchor);
            // appbar strip: side edges vertical, top/bottom
            // horizontal; corner anchors exit strip mode
            if (_appbar && !AnchorMath.IsAppbarAnchor(_anchor))
                _appbar = false;
            PositionAtAnchor(_anchor);
            await SavePlacementAsync();
        }

        // appbar toggle (options / tray / bar menu): on = side
        // anchor + full-height strip reserving screen space,
        // off = back to the plain anchored bar
        public async Task ApplyAppbarAsync(bool on)
        {
            _appbar = on;
            if (on) _anchor = AnchorMath.AppbarAnchor(_anchor);
            if (!IsVisible) Show();
            PositionAtAnchor(_anchor);
            await SavePlacementAsync();
            ShowInfo(on
                ? "appbar strip on: space reserved on the " +
                  _anchor.Replace("-center", "") + " edge"
                : "appbar strip off");
        }

        private async Task SavePlacementAsync()
        {
            await _services.Ini.SetManyAsync(new (string, string, string?)[]
            {
                ("ui", "anchor", _anchor),
                ("ui", "appbar", _appbar ? "1" : "0"),
                // [ui] x/y dropped dec 16: written, never read;
                // anchor is the placement truth.
            });
        }

        // reorient the bar: horizontal row <-> vertical column.
        // same controls, grid axes swapped; volume slider goes
        // vertical, title/subtitle wrap inside the strip width.
        private void ApplyLayout(bool vertical, string anchor, bool strip)
        {
            // never let slideout columns/rows survive into the
            // plain bar layout (oz dec 14 clipped strip)
            if (!_queueOpen) ResetQueueLayout();
            _vertical = vertical;
            var corners = AnchorMath.Corners(anchor);
            RootBorder.CornerRadius = new CornerRadius(corners.TopLeft,
                corners.TopRight, corners.BottomRight, corners.BottomLeft);
            var flush = AnchorMath.FlushEdges(anchor, strip);
            RootBorder.BorderThickness = new Thickness(
                flush.Left ? 0 : 1, flush.Top ? 0 : 1,
                flush.Right ? 0 : 1, flush.Bottom ? 0 : 1);
            Grip.CornerRadius = vertical
                ? new CornerRadius(corners.TopLeft, corners.TopRight, 0, 0)
                : new CornerRadius(corners.TopLeft, 0, 0, corners.BottomLeft);

            BarGrid.Width = double.NaN;
            BarGrid.Height = double.NaN;
            // placement is the allocator's (surfaces
            // slice 2): zones + declared priorities
            // keep the oz dec 18 order -- station
            // before transport in leading, now-playing
            // flexible primary, volume then chips in
            // trailing (cast chip below volume, never
            // above it), action buttons last so they
            // cannot push volume up. user ctrl+drag
            // order beats priority inside a zone.
            // this method only restyles segment
            // contents for the orientation; RenderBar
            // at the end allocates and places.
            var orientation = vertical
                ? Orientation.Vertical : Orientation.Horizontal;
            // transport is always two stacked rows (oz dec 18
            // 13:29 cst): prev/play/next, shuffle/repeat icons
            // underneath — in both strip orientations
            TransportPanel.Orientation = Orientation.Vertical;
            StationPanel.Orientation = orientation;
            VolumePanel.Orientation = orientation;
            TitleRow.Orientation = orientation;
            DownloadBarsPanel.Margin = vertical
                ? new Thickness(6, 4, 6, 4)
                : new Thickness(8, 0, 8, 0);
            DownloadBarsPanel.VerticalAlignment = vertical
                ? VerticalAlignment.Top
                : VerticalAlignment.Center;
            StatusPanel.Margin = vertical
                ? new Thickness(6, 4, 6, 4)
                : new Thickness(8, 0, 8, 0);
            StatusPanel.VerticalAlignment = vertical
                ? VerticalAlignment.Top
                : VerticalAlignment.Center;
            StatusText.TextAlignment = vertical
                ? TextAlignment.Center
                : TextAlignment.Left;

            TransportPanel.Margin = vertical
                ? new Thickness(0, 10, 0, 4) : new Thickness(8, 0, 4, 0);
            TransportPanel.HorizontalAlignment = vertical
                ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            TransportPanel.VerticalAlignment = vertical
                ? VerticalAlignment.Top : VerticalAlignment.Center;
            PlayBtn.Margin = new Thickness(4, 0, 4, 0);

            InfoPanel.Margin = vertical
                ? new Thickness(6, 8, 6, 8) : new Thickness(8, 0, 8, 0);
            InfoPanel.VerticalAlignment = vertical
                ? VerticalAlignment.Top : VerticalAlignment.Center;
            StatusDot.Margin = vertical
                ? new Thickness(0, 0, 0, 5) : new Thickness(0, 0, 7, 0);
            StatusDot.HorizontalAlignment = vertical
                ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            TitleText.MaxWidth = vertical ? 76 : 300;
            TitleText.TextWrapping = vertical
                ? TextWrapping.Wrap : TextWrapping.NoWrap;
            TitleText.TextAlignment = vertical
                ? TextAlignment.Center : TextAlignment.Left;
            SubtitleText.Margin = vertical
                ? new Thickness(0, 3, 0, 0) : new Thickness(15, 1, 0, 0);
            SubtitleText.TextWrapping = vertical
                ? TextWrapping.Wrap : TextWrapping.NoWrap;
            SubtitleText.TextAlignment = vertical
                ? TextAlignment.Center : TextAlignment.Left;
            ProgressTrack.Margin = vertical
                ? new Thickness(2, 6, 2, 0) : new Thickness(15, 3, 0, 0);

            StationPanel.Margin = vertical
                ? new Thickness(0, 6, 0, 2) : new Thickness(2, 0, 2, 0);
            StationPanel.HorizontalAlignment = vertical
                ? HorizontalAlignment.Center : HorizontalAlignment.Left;

            VolumePanel.Margin = vertical
                ? new Thickness(0, 6, 0, 6) : new Thickness(8, 0, 2, 0);
            VolumePanel.HorizontalAlignment = vertical
                ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            VolumeSlider.Style = (Style)FindResource(
                vertical ? "EqSlider" : "DarkSlider");
            VolumeSlider.Orientation = orientation;
            VolumeSlider.Width = vertical ? 24 : 80;
            VolumeSlider.Height = vertical ? 96 : double.NaN;
            VolumeSlider.HorizontalAlignment = vertical
                ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            MuteToggle.Margin = vertical
                ? new Thickness(0, 7, 0, 0) : new Thickness(7, 0, 0, 0);

            _barVertical = vertical;
            RenderBar();
        }

        // shell -> appbar messages: ABN_POSCHANGED (taskbar /
        // other appbar / display change) re-reserves the strip;
        // display + dpi changes re-place any anchored bar flush
        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam,
            IntPtr lParam, ref bool handled)
        {
            const int WM_DISPLAYCHANGE = 0x007E;
            const int WM_DPICHANGED = 0x02E0;
            bool appbarPosChanged = _appBar != null &&
                msg == (int)_appBar.CallbackMessage &&
                wParam.ToInt32() == AppBarService.ABN_POSCHANGED;
            if (appbarPosChanged || msg == WM_DISPLAYCHANGE ||
                msg == WM_DPICHANGED)
            {
                if (DateTime.Now - _lastAppbarReposition >
                    TimeSpan.FromMilliseconds(250))
                {
                    _lastAppbarReposition = DateTime.Now;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (IsVisible) PositionAtAnchor(_anchor);
                    }));
                }
            }
            return IntPtr.Zero;
        }

        private void RootBorder_MouseLeftButtonDown(object sender,
            MouseButtonEventArgs e)
        {
            // plain drag does nothing: the bar cannot be knocked
            // loose. alt-drag moves it, snapping to an anchor.
            if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0) return;
            if (IsInteractive(e.OriginalSource as DependencyObject)) return;
            try
            {
                _dragging = true;
                // release the strip reservation while dragging;
                // drop re-registers if it lands on a side anchor
                _appBar?.Unregister();
                if (_appbar && _vertical && _hwnd != IntPtr.Zero)
                {
                    // shrink the full-height strip to the compact
                    // column under the cursor so drag + snap-center
                    // math behave; drop re-expands on a side anchor
                    var mon = TargetMonitor();
                    var compact = AnchorMath.BarSize(_anchor,
                        mon.WorkDip, appbar: false,
                        _services.Config.StripWidth);
                    Width = compact.Width;
                    Height = compact.Height;
                    var (cx, cy) = Monitors.CursorPx();
                    Monitors.MoveWindowPx(_hwnd, new RectD(
                        cx - compact.Width * mon.DpiScale / 2,
                        cy - 40 * mon.DpiScale,
                        compact.Width * mon.DpiScale,
                        compact.Height * mon.DpiScale));
                }
                _ghost ??= new GhostWindow();
                UpdateGhost();
                DragMove(); // modal until mouse-up; LocationChanged fires
            }
            catch (Exception ex)
            {
                _services.Log.Error("alt-drag", ex);
            }
            finally
            {
                _dragging = false;
                _ghost?.Hide();
                var (nearest, monitor) = NearestAnchorForDrag();
                _ = Guard(async () =>
                {
                    _anchor = nearest;
                    if (_appbar && !AnchorMath.IsVertical(_anchor))
                        _appbar = false;
                    PositionAtAnchor(_anchor, monitor);
                    await SavePlacementAsync();
                });
            }
        }

        private void OnLocationChanged(object? sender, EventArgs e)
        {
            if (_dragging) UpdateGhost();
        }

        // nearest anchor + its monitor, from the dragged bar's
        // center in physical px (multi-monitor drag targeting)
        private (string Anchor, MonitorInfo Monitor) NearestAnchorForDrag()
        {
            var rect = Monitors.WindowRectPx(_hwnd);
            double centerX, centerY;
            if (rect.HasValue)
            {
                centerX = rect.Value.Left + rect.Value.Width / 2;
                centerY = rect.Value.Top + rect.Value.Height / 2;
            }
            else
            {
                (centerX, centerY) = Monitors.CursorPx();
            }
            var mon = Monitors.ForPointPx(centerX, centerY);
            double localX = (centerX - mon.BoundsPx.Left) / mon.DpiScale;
            double localY = (centerY - mon.BoundsPx.Top) / mon.DpiScale;
            var nearest = AnchorMath.NearestForDrag(mon.WorkDip,
                localX, localY, _appbar, _services.Config.StripWidth);
            return (nearest, mon);
        }

        private void UpdateGhost()
        {
            if (_ghost == null) return;
            var (nearest, mon) = NearestAnchorForDrag();
            var size = AnchorMath.BarSize(nearest, mon.WorkDip,
                _appbar && AnchorMath.IsVertical(nearest),
                _services.Config.StripWidth);
            var pos = AnchorMath.Position(nearest, mon.WorkDip,
                size.Width, size.Height);
            _ghost.ShowAtPx(mon.ToPx(pos.X, pos.Y, size.Width, size.Height),
                mon.DpiScale);
        }

        private static bool IsInteractive(DependencyObject? source)
        {
            while (source != null)
            {
                if (source is Button || source is CheckBox || source is Slider ||
                    source is TextBox || source is ListBox || source is ComboBox)
                    return true;
                source = VisualAncestor.ParentOf(source);
            }
            return false;
        }

        private void ApplyIdleOpacity()
        {
            var cfg = _services.Config;
            Opacity = cfg.Fade ? cfg.IdleOpacity / 255.0 : 1.0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CursorPoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(
            out CursorPoint point);

        // cursor against the bar's full visual
        // bounds (core BarHover): hover/fade follows
        // where the pointer is, not whether
        // hit-testing reached this window. a toast
        // or transparent overlay over the bar, or a
        // hit region shorter than the visual bar,
        // no longer drops the bar to idle under
        // the pointer (oz jan 1 2027).
        private void UpdateBarHover()
        {
            if (!IsVisible || _quitting) return;
            if (!GetCursorPos(out var cursor)) return;
            Point local;
            try
            {
                local = PointFromScreen(new Point(
                    cursor.X, cursor.Y));
            }
            catch { return; }
            bool hover = BarHover.Contains(
                new RectD(0, 0, ActualWidth,
                    ActualHeight),
                local.X, local.Y);
            if (hover == _barHover) return;
            _barHover = hover;
            if (hover) Opacity = 1.0;
            else ApplyIdleOpacity();
        }

        // manual font selector pick while font_lock is
        // off: local until the next theme change
        // (cookie contract parity), then the theme's
        // preferred face takes over again.
        private string? _manualBodyChain;

        public void RefreshFromConfig()
        {
            // marshal (oz dec 21 2026 float-size
            // toast): options apply calls this
            // after ini SetAsync
            // ConfigureAwait(false), i.e. on a
            // threadpool thread; everything
            // below touches wpf objects and
            // module OnConfigChanged handlers
            // (pet ApplySettings) assume ui.
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(
                    RefreshFromConfig));
                return;
            }
            var cfg = _services.Config;
            // theme fonts re-apply through
            // la.themes OnConfigChanged (notified
            // by RefreshPetFromConfig below)
            Windows.WindowPin.SetPinned(this,
                cfg.AlwaysOnTop, persist: true);
            RebuildBarButtons();
            RefreshPetFromConfig();
            if (!_barHover && !IsMouseOver)
                ApplyIdleOpacity();
            else Opacity = 1.0;
        }

        public void ApplyFonts(string bodyChain,
            string emphasisChain)
        {
            _manualBodyChain = bodyChain;
            Services.FontResources.Apply(bodyChain,
                emphasisChain);
        }

        public void ApplyAccent(string accentHex)
        {
            object? converted;
            try
            {
                converted = ColorConverter.ConvertFromString(accentHex.Trim());
            }
            catch (Exception)
            {
                throw new FormatException(
                    "accent must be a hex color like #7cfc9a, got \"" +
                    accentHex + "\"");
            }
            if (converted is Color color)
            {
                Services.ThemeBrushes.SetBrush(
                    Application.Current.Resources,
                    "Accent", accentHex.Trim());
            }
            else
            {
                throw new FormatException(
                    "accent must be a hex color like #7cfc9a, got \"" +
                    accentHex + "\"");
            }
        }

        // ---- windows / host ----

        public void ToggleBar()
        {
            if (IsVisible) HideBar();
            else ShowBar();
        }

        // hide releases the appbar reservation (IsVisibleChanged);
        // show re-places flush + re-registers the strip
        public void HideBar()
        {
            CloseQueuePanelInstant();
            Hide();
        }

        public void ShowBar()
        {
            Show();
            Services.TransientFocus.BringToFront(this,
                m => _services.Log.Write(m), "bar");
            // pin toggle wins once attached; config
            // AlwaysOnTop is only the default (dec 16)
            PositionAtAnchor(_anchor);
        }

        // find window: la.search module (dec 20
        // 2026 extraction); toggle semantics live
        // in the module, absent generation names
        // itself
        public void ShowSearch() =>
            ExecuteSearchAction("search");

        // library browser: la.library module
        // (dec 20 2026 extraction); toggle/tab
        // semantics live in the module, absent
        // generation names itself
        public void ShowLibrary() =>
            ExecuteLibraryAction("library");

        // playlists live in the library viewer
        // (tab), oz dec 14
        public void ShowPlaylists() =>
            ExecuteLibraryAction(
                "library-playlists");

        // toggle: repeating the keybind/button closes it
        public void ShowPond()
        {
            if (_pondWindow != null && _pondWindow.IsVisible)
            {
                _pondWindow.Close();
                return;
            }
            if (_pondWindow == null)
            {
                _pondWindow = new PondWindow(_services, this);
                Windows.WindowPin.Attach(_pondWindow, _services.Ini, "pond");
                _pondWindow.Closed += (_, _) => _pondWindow = null;
            }
            Services.TransientFocus.BringToFront(
                _pondWindow,
                m => _services.Log.Write(m), "pondWindow");
        }

        // toggle: repeating the keybind/button closes it
        public void ShowEq()
        {
            if (_eqWindow != null && _eqWindow.IsVisible)
            {
                _eqWindow.Close();
                return;
            }
            if (_eqWindow == null)
            {
                _eqWindow = new EqWindow(_services, this);
                Windows.WindowPin.Attach(_eqWindow, _services.Ini, "eq");
                _eqWindow.Closed += (_, _) => _eqWindow = null;
            }
            Services.TransientFocus.BringToFront(
                _eqWindow,
                m => _services.Log.Write(m), "eqWindow");
        }

        // visualizers (oz dec 15 2026): each mode its own
        // window; repeating the command toggles it closed,
        // same rule as every other popup. mode chips inside
        // switch in place; f11/double-click fullscreen.
        public void ShowVisualizer(string mode)
        {
            if (_vizWindows.TryGetValue(mode, out var existing))
            {
                if (existing.IsVisible)
                {
                    existing.Close();
                    return;
                }
                existing.SetMode(mode);
                Services.TransientFocus.BringToFront(
                    existing,
                    m => _services.Log.Write(m), "existing");
                return;
            }
            var window = new VisualizerWindow(_services, mode);
            Windows.WindowPin.Attach(window, _services.Ini, "visualizer");
            _vizWindows[mode] = window;
            window.Closed += (_, _) => _vizWindows.Remove(mode);
            Services.TransientFocus.BringToFront(
                window,
                m => _services.Log.Write(m), "window");
        }

        public void ToggleCheatSheet()
        {
            if (_cheat != null)
            {
                _cheat.Close();
                _cheat = null;
                return;
            }
            _cheat = new CheatSheetWindow(_binds);
            Windows.WindowPin.Attach(_cheat, _services.Ini, "cheatsheet");
            _cheat.Closed += (_, _) => _cheat = null;
            Services.TransientFocus.BringToFront(
                _cheat,
                m => _services.Log.Write(m), "cheat");
        }

        // la.palette host seam (contract v6, dec 20
        // 2026 continue extractions): the shell
        // composes the one registry (code + manifest
        // + loaded modules, theme + pet.preview
        // commands included) and lends a snapshot;
        // the module owns the surface. bind
        // persistence + re-register stay shell /
        // la.keys; pet preview entries read live
        // editor weights from ini [pet].
        public CasuDeck.Contracts
            .PaletteRegistrySnapshot
            PaletteRegistrySnapshot() =>
            new CasuDeck.Contracts
                .PaletteRegistrySnapshot
            {
                Registry = Registry,
                Binds = _binds.Cast<object>().ToList(),
            };

        public async Task<CasuDeck.Contracts
            .PaletteBindResult> ApplyPaletteBindAsync(
            string slug, string? value)
        {
            await _services.Ini.SetManyAsync(new[]
                { ("keys", slug, value) });
            var result = await RebindHotkeysAsync();
            return new CasuDeck.Contracts
                .PaletteBindResult
            {
                Message = result,
                Binds = _binds.Cast<object>().ToList(),
            };
        }

        // la.palette is a hot-swap module (dec 20
        // 2026 extraction): chords/bar/options/
        // pet.preview route through the module
        // host; absent module is a named dispatch
        // failure, never a silent dead
        // ctrl+alt+win+/ or ctrl+alt+win+c.
        public void ShowPalette() =>
            ExecuteModuleAction("palette-show");

        // pet.preview: palette in registry-dispatch
        // sub-mode (oz dec 19 16:19 cst)
        public void ShowPetPreviewPalette() =>
            ExecuteModuleAction(
                "palette-pet-preview");

        public void TogglePalette() =>
            ExecuteModuleAction("palette");

        // freeform prompt element (oz dec 15 2026):
        // double-alt. dispatch is stateless cold dispatch
        // to 343-harness via the api host
        // (docs/prompt-harness.md, oz go dec 16 2026);
        // endpoint empty reverts to outbox-only, failures
        // fall back to the outbox when configured.
        private PromptDispatchService? _promptDispatch;

        private ManifestService EnsureManifests()
        {
            if (_manifests == null)
            {
                _manifests = new ManifestService(
                    _services.Log);
                _manifests.Initialize(_services.ExeDir,
                    System.IO.Path.GetDirectoryName(
                        _services.Ini.IniPath) ??
                        _services.ExeDir,
                    _services.Config.ManifestDirRaw);
            }
            return _manifests;
        }

        // la.prompt host seam (contract v7, dec 20
        // 2026 continue extractions): the shell
        // keeps manifest file resolution/watching/
        // last-good validation and the dispatch
        // service (bootstrap assembly, auth
        // selection with the [prompt] token /
        // [bouncer] session / onboarding token,
        // http, history/outbox append -- secrets
        // never cross into the collectible
        // generation); the module owns the window,
        // manifest renderer, composer, and
        // carry-context history presentation.
        public CasuDeck.Contracts
            .PromptManifestSnapshot
            PromptManifestSnapshot(bool ok = true)
        {
            var manifests = EnsureManifests();
            return new CasuDeck.Contracts
                .PromptManifestSnapshot
            {
                Manifest = manifests.Slot.Current,
                State = manifests.Slot.State,
                SourceLabel = manifests.SourceLabel,
                LastError = manifests.Slot.LastError,
                Ok = ok,
            };
        }

        public IDisposable SubscribePromptManifest(
            Action<CasuDeck.Contracts
                .PromptManifestSnapshot> onChanged)
        {
            var manifests = EnsureManifests();
            void Handler(ManifestLoadResult result) =>
                onChanged(PromptManifestSnapshot(
                    result.Ok));
            manifests.Changed += Handler;
            return new PromptManifestSubscription(
                () => manifests.Changed -= Handler);
        }

        private sealed class
            PromptManifestSubscription : IDisposable
        {
            private Action? _dispose;
            public PromptManifestSubscription(
                Action dispose) => _dispose = dispose;
            public void Dispose()
            {
                _dispose?.Invoke();
                _dispose = null;
            }
        }

        public async Task<CasuDeck.Contracts
            .PromptDispatchResult> DispatchPromptAsync(
            string prompt, string? carriedPrompt,
            string? carriedReply,
            Action<string>? phase,
            CancellationToken cancel)
        {
            _promptDispatch ??= new
                PromptDispatchService(_services.Ini,
                    _services.Log);
            var outcome = await _promptDispatch
                .DispatchAsync(prompt, carriedPrompt,
                    carriedReply, phase, cancel);
            var cfg = _promptDispatch.CurrentConfig;
            return new CasuDeck.Contracts
                .PromptDispatchResult
            {
                Status = outcome.Status,
                Prompt = outcome.Prompt,
                Reply = outcome.Reply,
                // provenance + title computed from
                // the core outcome exactly as the
                // history jsonl recorded them:
                // harness agent + model, never
                // tacitus
                Title = outcome.Title,
                Provenance = outcome.Provenance(cfg),
                ErrorKind = outcome.ErrorKind,
                ErrorDetail = outcome.ErrorDetail,
                LatencyMs = outcome.LatencyMs,
                OutboxAppended =
                    outcome.OutboxAppended,
            };
        }

        // la.prompt is a hot-swap module (dec 20
        // 2026 extraction): double-alt (la.keys
        // dispatch), bar, and palette route through
        // the module host; absent module is a named
        // dispatch failure, never a silent dead
        // double-alt.
        public void TogglePrompt() =>
            ExecuteModuleAction("prompt");

        // la.irc is a hot-swap module (dec 20 2026
        // extraction): the chord/palette/tray route
        // through the module host; absent module is a
        // named dispatch failure, never a silent dead
        // ctrl+alt+win+i.
        public void ToggleIrc() =>
            ExecuteModuleAction("irc");

        // la.options is a hot-swap module (dec 20
        // 2026 extraction): chord/bar/palette/tray/
        // daemon-status/auth/pet entry points route
        // through the module host; toggle/refocus
        // semantics are module-owned (core
        // OptionsToggle), absent module is a named
        // dispatch failure, never a silent dead
        // ctrl+alt+win+o.
        public void ShowOptions(bool focusAuth = false,
            bool focusFonts = false,
            bool focusDebug = false,
            bool focusPet = false)
        {
            if (focusAuth)
                ExecuteOptionsAction("options-auth");
            else if (focusPet)
                // pet settings home is the theme
                // window (oz dec 21 2026); every
                // legacy focus-pet path lands there
                ExecuteThemesAction(
                    "theme-picker-pet");
            else if (focusFonts)
                ExecuteModuleAction("fonts");
            else if (focusDebug)
                ExecuteModuleAction("debug");
            else
                ExecuteModuleAction("options");
        }

        // toggle: repeating the keybind/button closes it
        public void ShowLogs()
        {
            if (_logsWindow != null && _logsWindow.IsVisible)
            {
                _logsWindow.Close();
                return;
            }
            if (_logsWindow == null)
            {
                _logsWindow = new LogsWindow(_services);
                Windows.WindowPin.Attach(_logsWindow, _services.Ini, "logs");
                _logsWindow.Closed += (_, _) => _logsWindow = null;
            }
            Services.TransientFocus.BringToFront(
                _logsWindow,
                m => _services.Log.Write(m), "logsWindow");
        }

        // in-deck device auth (jan 1 2027): single
        // topmost window over deck-auth.exe beside
        // the shell exe; no cli, no token in shell
        private DeviceAuthService DeviceAuthSvc =>
            _deviceAuth ??= new DeviceAuthService(
                _services.ExeDir, _services.Log);

        private DeviceAuthWindow ShowDeviceAuth()
        {
            if (_deviceAuthWindow == null)
            {
                _deviceAuthWindow =
                    new DeviceAuthWindow(DeviceAuthSvc,
                        ShowInfo, ShowError);
                _deviceAuthWindow.Closed +=
                    (_, _) => _deviceAuthWindow = null;
            }
            Services.TransientFocus.BringToFront(
                _deviceAuthWindow,
                m => _services.Log.Write(m),
                "deviceAuthWindow");
            return _deviceAuthWindow;
        }

        private async Task PairDeviceAuthAsync() =>
            await ShowDeviceAuth().StartPairAsync();

        private async Task RevokeDeviceAuthAsync() =>
            await ShowDeviceAuth().BeginRevokeAsync();

        private async Task DeviceAuthStatusToastAsync()
        {
            var status = await DeviceAuthSvc.StatusAsync();
            if (status.IsError)
                ShowError(DeviceAuth.StatusText(status));
            else
                ShowInfo(DeviceAuth.StatusText(status));
        }

        // hover: label left, registry shortcut right-aligned
        // (oz dec 16 2026). re-applied on every rebind.
        private void ApplyBarTooltips()
        {
            void T(FrameworkElement el, string label,
                string action) =>
                ShortcutTooltip.Apply(el, label, action, _binds);
            T(PrevBtn, "previous", "prev");
            T(PlayBtn, "play / pause", "toggle");
            T(NextBtn, "next", "next");
            T(ShuffleToggle, "shuffle", "shuffle");
            T(RepeatToggle, "repeat", "repeat");
            T(MuteToggle, "mute", "mute");
            foreach (var (cmd, btn) in _actionButtons)
                T(btn, cmd.Title, cmd.Action);
            ShortcutTooltip.ApplyActions(VolumeSlider, "volume",
                _binds, "volume-up", "volume-down");
        }

        public void SuspendHotkeys()
        {
            // la.keys unregisters + logs; palette
            // capture then listens without chords firing.
            // modules owning keyboard hooks (la.logos
            // caps) stand down on the broadcast
            // (contract v16).
            _moduleHost?
                .NotifyKeybindCaptureSuspendChanged(
                    true);
            ExecuteModuleActionQuiet("keys-suspend");
        }

        // resolved binds as contracts data for
        // la.keys (shell resolves, module registers)
        public (IReadOnlyList<
            CasuDeck.Contracts.HotkeyBindDescriptor>, int)
            HotkeyBindDescriptors()
        {
            var list = _binds.Select(b =>
                new CasuDeck.Contracts.HotkeyBindDescriptor
                {
                    Slug = b.Slug,
                    Action = b.Action,
                    Label = b.Label,
                    Display = b.Display,
                    Modifiers = (int)b.Modifiers,
                    VirtualKey = b.VirtualKey,
                    DoubleTap = b.DoubleTap,
                    Hold = b.Hold,
                    Kind = b.Kind,
                    Sequence = b.Display,
                }).ToList();
            return (list, _services.Config.DoubleTapMs);
        }

        public void OnHotkeyReport(
            CasuDeck.Contracts.HotkeyRegistrationReport report)
        {
            _hotkeyFailures = report.Failures.ToList();
            WriteShellState(force: true);
        }

        public async Task ResumeHotkeysAsync()
        {
            await RebindHotkeysAsync();
            _moduleHost?
                .NotifyKeybindCaptureSuspendChanged(
                    false);
            _services.Log.Write("hotkeys resumed after capture");
        }

        public async Task<string> RebindHotkeysAsync()
        {
            var cfg = await _services.Ini.LoadAsync();
            var resolved = Registry
                .ResolveBinds(cfg.KeybindOverrides);
            _binds = resolved.Binds;
            _services.Binds = _binds;
            ApplyBarTooltips();
            foreach (var error in resolved.Errors)
                _services.Log.Write(error);
            // registration lives in la.keys; report
            // callback fills _hotkeyFailures synchronously.
            // module absent = named failure, never silent
            // dead chords.
            _hotkeyFailures = new List<string>();
            if (!ExecuteModuleActionQuiet("keys-register"))
                _hotkeyFailures = new List<string>
                {
                    "la.keys module not loaded; " +
                    "hotkeys unavailable (module list / " +
                    "options modules section names why)",
                };
            var parts = new List<string>
            {
                _binds.Count - _hotkeyFailures.Count + "/" + _binds.Count +
                    " hotkeys registered",
            };
            parts.AddRange(resolved.Errors);
            parts.AddRange(_hotkeyFailures);
            WriteShellState(force: true); // hotkeys just changed
            return string.Join("\n", parts);
        }

        // cache_dir/casu-deck-shell.json for the daemon's
        // __diagnostics shell section (oz dec 16 2026): version/
        // build/pid/hotkeys + wpf/update log paths to tail.
        // startup + rebind force a write; the status poll calls
        // unforced and this throttles to ~15s, so the daemon's
        // stale check (60s) and shell watchdog (75s, oz dec
        // 16 23:40 cst: shell died, no tray, daemon alive)
        // mean "shell gone/hung", not "poll hiccup".
        // snapshot on the caller thread, atomic write off
        // it; failure logs and retries, never takes the bar
        // down. clean exit writes state=exiting
        // synchronously (MarkShellExiting) so the watchdog
        // never resurrects a deliberate quit/update.
        private void WriteShellState(bool force = false,
            string shellState = "running", bool synchronous = false,
            bool heartbeatOnly = false)
        {
            var now = DateTime.Now;
            if (!force &&
                now - _lastShellStateWrite < TimeSpan.FromSeconds(15))
                return;
            _lastShellStateWrite = now;
            try
            {
                var cacheDir = _services.Config.CacheDir;
                if (string.IsNullOrEmpty(cacheDir)) return;
                var state = new ShellState
                {
                    Version = UpdateService.CurrentVersion,
                    Build = UpdateService.CurrentSnapshot,
                    ComponentBuild =
                        UpdateService.CurrentComponentBuild,
                    Pid = Environment.ProcessId,
                    StartedAt = _shellStartedAt,
                    UpdatedAt = DateTimeOffset.Now,
                    HotkeysRegistered =
                        Math.Max(0, _binds.Count - _hotkeyFailures.Count),
                    HotkeysTotal = _binds.Count,
                    HotkeyFailures = new List<string>(_hotkeyFailures),
                    Binds = _binds.Select(b =>
                        new ShellState.BindEntry
                        {
                            Slug = b.Slug,
                            Action = b.Action,
                            Display = b.Display,
                        }).ToList(),
                    UpdatesEnabled = _services.Update.Enabled,
                    State = shellState,
                    ExitReason = shellState == "exiting"
                        ? _exitReason : "",
                    Supervised = Laplaya.Core
                        .SupervisorMode.IsSupervised(),
                    TrayPresent = _tray != null,
                    ExePath = Environment.ProcessPath ?? "",
                    WpfLogPath = _services.Log.FilePath,
                    UpdateLogPath = _services.Update.UpdateLogPath,
                };
                var pk = LaplayaWpf.Services.PasskeyDiagnostics
                    .Snapshot();
                state.WindowsBuild = pk.build;
                state.WindowsUbr = pk.ubr;
                state.WebAuthnApi = pk.api;
                state.PasskeyPlugins = pk.plugins;
                state.Modules = heartbeatOnly
                    ? new List<ShellState.ModuleStateEntry>()
                    : ModuleStates().Select(m =>
                    new ShellState.ModuleStateEntry
                    {
                        Id = m.Id,
                        Version = m.Version,
                        Build = m.Build,
                        HistoryUrl = m.HistoryUrl,
                        Generation = m.Generation,
                        State = m.State,
                        Source = m.Source,
                        LastError = m.LastError,
                        ZombieGenerations =
                            m.ZombieGenerations,
                        Dependencies = m.Dependencies
                            .Select(d =>
                                new ShellState
                                    .DependencyEntry
                                {
                                    Id = d.Id,
                                    State = d.State,
                                    Pid = d.Pid,
                                    Restarts = d.Restarts,
                                    LastExitCode =
                                        d.LastExitCode,
                                    LastError =
                                        d.LastError,
                                }).ToList(),
                        OverlayElements =
                            m.OverlayElements,
                        Surfaces = m.Surfaces,
                    }).ToList();
                if (synchronous)
                {
                    try
                    {
                        ShellState.WriteAtomic(cacheDir, state);
                    }
                    catch { /* exiting anyway */ }
                    return;
                }
                _ = Task.Run(() =>
                {
                    try
                    {
                        ShellState.WriteAtomic(cacheDir, state);
                        _shellStateWriteFailed = false;
                    }
                    catch (Exception ex)
                    {
                        // log once per failure run, not an
                        // error toast every minute (update
                        // overlap tmp lock, oz dec 16 2026)
                        if (!_shellStateWriteFailed)
                        {
                            _shellStateWriteFailed = true;
                            _services.Log.Write(
                                "shell state write failed " +
                                "(will retry): " + ex.Message);
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                _services.Log.Error("shell state snapshot", ex);
            }
        }

        // clean-exit marker for the daemon shell watchdog:
        // synchronous, because the process is going away.
        public void MarkShellExiting() =>
            WriteShellState(force: true, shellState: "exiting",
                synchronous: true);

        public void ShowError(string message)
        {
            _services.Log.Write("ui error: " + message);
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.InvokeAsync(() => ShowError(message));
                return;
            }
            FlashStatusSegment(message, error: true);
            RaiseBalloon("la.playa", message,
                error: true);
        }

        public void ShowInfo(string message)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.InvokeAsync(() => ShowInfo(message));
                return;
            }
            FlashStatusSegment(message, error: false);
        }

        // concise subtitle publish (oz dec 20 14:49)
        // update progress feeds toast/flash AND the app-bar
        // subtitle from the one progress callback; the
        // subtitle state holds until ClearUpdateProgress
        // at apply end, then the normal subtitle returns.
        public void ShowUpdateProgress(string message)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.InvokeAsync(
                    () => ShowUpdateProgress(message));
                return;
            }
            _services.Log.Write("update: " + message);
            _updateProgress.Report(
                Laplaya.Core.Hub.ToastText.ForSubtitle(message));
            ShowInfo(message);
        }

        public void ClearUpdateProgress()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.InvokeAsync(ClearUpdateProgress);
                return;
            }
            _updateProgress.Clear();
            _services.Update.ClearBars();
            UpdateSubtitle();
        }

        // shell.downloads segment content (oz dec 26
        // 2026 bars, surfaces slice 2 segment):
        // overall bar with count/percent text,
        // then one segment bar per component in the
        // plan -- queued segments sit empty and named,
        // so how many downloads the apply has is visible
        // before the first byte. state is text (percent,
        // check, bang), never color alone (protanomaly).
        private void RenderDownloadBars(
            Laplaya.Core.DownloadBarsState bars)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.InvokeAsync(
                    () => RenderDownloadBars(bars));
                return;
            }
            // at most 3 component bars (oz jan 1 2027):
            // completions swap out, next queued swaps in;
            // overall label + "+N more" carry the rest
            var items = bars.VisibleItems;
            DownloadBarsPanel.Children.Clear();
            bool wasActive = _downloadsActive;
            _downloadsActive = bars.Total > 0;
            if (!_downloadsActive)
            {
                if (wasActive) RenderBar();
                return;
            }

            Border Track(double height) => new()
            {
                Height = height,
                CornerRadius = new CornerRadius(2),
                Background = (Brush)FindResource("Line"),
            };
            Grid Fill(double ratio, double height,
                Brush brush)
            {
                var grid = new Grid();
                grid.Children.Add(Track(height));
                var fill = new Border
                {
                    Height = height,
                    CornerRadius = new CornerRadius(2),
                    Background = brush,
                    HorizontalAlignment =
                        HorizontalAlignment.Left,
                };
                grid.Children.Add(fill);
                grid.SizeChanged += (_, _) =>
                    fill.Width = grid.ActualWidth *
                        Math.Max(0, Math.Min(1, ratio));
                fill.Width = 0;
                return grid;
            }

            // overall
            var overall = new Grid();
            overall.ColumnDefinitions.Add(
                new ColumnDefinition
                {
                    Width = new GridLength(1,
                        GridUnitType.Star),
                });
            overall.ColumnDefinitions.Add(
                new ColumnDefinition
                {
                    Width = GridLength.Auto,
                });
            var overallBar = Fill(bars.OverallRatio, 5,
                (Brush)FindResource("Accent"));
            overallBar.VerticalAlignment =
                VerticalAlignment.Center;
            overallBar.ToolTip = "overall download: " +
                bars.OverallLabel;
            Grid.SetColumn(overallBar, 0);
            overall.Children.Add(overallBar);
            var overallLabel = new TextBlock
            {
                Text = bars.OverallLabel,
                FontSize = 9,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment =
                    VerticalAlignment.Center,
                Foreground = (Brush)FindResource("Muted"),
            };
            Grid.SetColumn(overallLabel, 1);
            overall.Children.Add(overallLabel);
            DownloadBarsPanel.Children.Add(overall);

            // per-component segments
            var hidden = bars.HiddenCount;
            var segments = new System.Windows.Controls
                .Primitives.UniformGrid
            {
                Rows = 1,
                Columns = items.Count +
                    (hidden > 0 ? 1 : 0),
                Margin = new Thickness(0, 2, 0, 0),
            };
            foreach (var item in items)
            {
                var mark = item.Phase switch
                {
                    Laplaya.Core.DownloadBarPhase.Done =>
                        "✓ ",
                    Laplaya.Core.DownloadBarPhase.Failed =>
                        "! ",
                    _ => "",
                };
                var cell = new StackPanel
                {
                    Margin = new Thickness(0, 0, 3, 0),
                    ToolTip = item.Label + " " +
                        item.Percent + "% (" +
                        item.Phase.ToString()
                            .ToLowerInvariant() + ", " +
                        Laplaya.Core.UpdateMath.HumanBytes(
                            item.Done) + " / " +
                        (item.Expected > 0
                            ? Laplaya.Core.UpdateMath
                                .HumanBytes(item.Expected)
                            : "?") + ")",
                };
                cell.Children.Add(new TextBlock
                {
                    Text = mark + item.Label + " " +
                        item.Percent + "%",
                    FontSize = 8,
                    TextTrimming =
                        TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)FindResource(
                        item.Phase == Laplaya.Core
                                .DownloadBarPhase.Failed
                            ? "Pink" : "Muted"),
                });
                cell.Children.Add(Fill(item.Ratio, 3,
                    (Brush)FindResource(
                        item.Phase == Laplaya.Core
                                .DownloadBarPhase.Failed
                            ? "Pink" : "Accent")));
                segments.Children.Add(cell);
            }
            if (hidden > 0)
            {
                // aggregate for everything outside the
                // 3-bar window: count as text, tooltip
                // names the totals
                var more = new StackPanel
                {
                    Margin = new Thickness(0, 0, 3, 0),
                    ToolTip = hidden + " more component" +
                        (hidden == 1 ? "" : "s") +
                        " outside the visible bars (" +
                        bars.Completed + "/" + bars.Total +
                        " done)",
                };
                more.Children.Add(new TextBlock
                {
                    Text = "+" + hidden + " more",
                    FontSize = 8,
                    TextTrimming =
                        TextTrimming.CharacterEllipsis,
                    Foreground =
                        (Brush)FindResource("Muted"),
                });
                more.Children.Add(Fill(bars.OverallRatio,
                    3, (Brush)FindResource("Muted")));
                segments.Children.Add(more);
            }
            DownloadBarsPanel.Children.Add(segments);
            ApplyDownloadsStep();
            // appearing/collapsing downloads reflow
            // the bar through the allocator; progress
            // ticks alone do not re-render it
            if (!wasActive) RenderBar();
        }

        // ctrl+alt+win+x: kill means kill, no confirm. daemon
        // down (shutdown verb, then process kill), then wpf exits.
        // quit (tray/menu) stays ui-only.
        public async Task KillPlayerAsync()
        {
            if (_killing) return;
            _killing = true;
            _services.Log.Write("kill player (ctrl+alt+win+x): " +
                "stopping daemon, exiting wpf");
            try { await _services.Daemon.KillAsync(); }
            catch (Exception ex)
            {
                _services.Log.Error("killing daemon", ex);
            }
            Quit("kill");
        }

        private bool _restarting;

        // hub.restart / tray "restart casu-deck
        // (finish update)" (oz dec 25 2026): full
        // restart into the installed build. spawn
        // the on-disk exe as a --restart-after
        // waiter first (it launches the installed
        // build once this pid exits), then kill
        // the daemon (holder included -- a stale
        // holder is exactly what a half-applied
        // update leaves behind), then quit. the
        // new shell autolaunches a fresh daemon.
        public Task RestartDeckAsync() =>
            RestartAsync(shellOnly: false);

        // hub.restart-shell (oz dec 26 2026): restart
        // the shell only into the installed build,
        // daemon untouched -- finishes a shell-only
        // component update without stopping the daemon
        // (music/cards/listener keep running).
        public Task RestartShellAsync() =>
            RestartAsync(shellOnly: true);

        private async Task RestartAsync(bool shellOnly)
        {
            if (_restarting) return;
            _restarting = true;
            // relauncher goes through the bootstrapper
            // (casu-deck.exe) when present so the runtime
            // check runs on the way back up; it forwards
            // --restart-after to the shell waiter.
            var exe = Laplaya.Core.AppIdentity.LauncherPath(
                _services.ExeDir,
                Environment.ProcessPath ?? "",
                System.IO.File.Exists);
            _services.Log.Write(
                (shellOnly
                    ? "restart shell requested " +
                      "(hub.restart-shell); daemon " +
                      "untouched; relauncher waits on pid "
                    : "restart casu-deck requested " +
                      "(hub.restart / tray); relauncher " +
                      "waits on pid ") +
                Environment.ProcessId);
            ShowInfo(shellOnly
                ? "restarting shell (daemon untouched)…"
                : "restarting casu-deck…");
            FlushUiSnapshot();
            try
            {
                if (exe != "")
                    System.Diagnostics.Process.Start(
                        new System.Diagnostics
                            .ProcessStartInfo
                        {
                            FileName = exe,
                            Arguments =
                                Laplaya.Core
                                    .UpdateHandoff
                                    .RestartAfterArg +
                                " " +
                                Environment.ProcessId,
                            WorkingDirectory =
                                _services.ExeDir,
                            UseShellExecute = false,
                        });
            }
            catch (Exception ex)
            {
                _restarting = false;
                _services.Log.Error(
                    "restart relauncher spawn", ex);
                ShowError("restart: relauncher " +
                    "failed to start (" +
                    ex.Message + "); not quitting");
                return;
            }
            if (!shellOnly)
            {
                try
                {
                    await _services.Daemon.KillAsync();
                }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "restart daemon kill", ex);
                }
            }
            Quit("handoff");
        }

        // tray "check for updates": check the rolling edge
        // release, offer one-click update (download, stop
        // daemon, staged exe swaps + relaunches, ini kept,
        // rollback on failure). options has the same flow.
        public async Task CheckForUpdatesAsync()
        {
            if (!_services.Update.Enabled)
            {
                ShowInfo(UpdateService.DisabledReason);
                return;
            }
            ShowInfo("checking for updates…");
            var info = await _services.Update.CheckAsync();
            if (info == null)
            {
                ShowError("update check: no release info (offline?)");
                return;
            }
            bool snapshotNewer =
                Laplaya.Core.UpdateMath.IsNewer(
                    UpdateService.CurrentSnapshot, info);
            // scoped steps (oz dec 26 2026): module
            // update never drags a shell download;
            // shell snapshot is its own explicit
            // prompt, after and separate.
            var steps = Laplaya.Core.Hub.UpdateScope
                .Steps(snapshotNewer,
                    info.ModuleChannelUpdateAvailable);
            if (steps.Count == 0)
            {
                ShowInfo("up to date: " +
                    _services.Update.CurrentDescribe);
                return;
            }
            foreach (var step in steps)
            {
                var moduleStep = step ==
                    Laplaya.Core.Hub.UpdateScopeStep
                        .Module;
                // modal + always on top (oz jan 1
                // 2027): keybind-triggered confirm
                // must not hide behind other windows
                var answer = TopmostMessageBox.ShowYesNo(
                    (moduleStep
                        ? "module channel update " +
                          "available: " +
                          info.ModuleChannelDescribe +
                          "\n\napply modules only? " +
                          "no shell download, no " +
                          "restart."
                        : "shell update available: " +
                          info.Describe() +
                          "\ncurrent: " +
                          _services.Update
                              .CurrentDescribe +
                          "\n\ndownload shell + " +
                          "restart into it now? " +
                          "daemon stops, config/token " +
                          "preserved, rollback if it " +
                          "fails."),
                    "la.playa update");
                if (answer != MessageBoxResult.Yes)
                    continue;
                var result = await _services.Update
                    .DownloadAndApplyAsync(
                        info,
                        msg => ShowUpdateProgress(msg),
                        moduleOnly: moduleStep,
                        componentIds: moduleStep
                            ? info.ChannelNewerModules
                                .FindAll(id => id.StartsWith(
                                    "artifact:"))
                            : null);
                ClearUpdateProgress();
                if (result.Error != "")
                {
                    ShowError(result.Error);
                    return;
                }
                if (!result.QuitShell)
                {
                    ShowInfo(result.Detail);
                    continue;
                }
                // ui state flush before the restart
                FlushUiSnapshot();
                Quit("handoff");
                return;
            }
        }

        // supervisor adoption (cutover dec 28 2026):
        // casu-supervisor started under this running
        // shell. mark supervised (daemon autolaunch
        // stops here too), heartbeat it immediately so
        // the supervisor sees adoption landed. the
        // shell tray is NOT disposed (tray restore dec
        // 28 2026): declared items, badge and icon
        // stay; the supervisor tray hides on
        // tray_present.
        public void AdoptSupervised()
        {
            if (Laplaya.Core.SupervisorMode.Adopted)
                return;
            Laplaya.Core.SupervisorMode.MarkAdopted();
            _services.Log.Write(
                "adopted by casu-supervisor: supervisor " +
                "owns lifecycle, shell tray stays");
            WriteShellState(force: true);
        }

        // reason: quit (tray/menu, ui only) | kill
        // (daemon too) | handoff (successor expected).
        // Written into the shell state file on exit so
        // the supervisor never resurrects a quit and
        // always covers a handoff (slice 1).
        public void Quit() => Quit("quit");

        public void Quit(string reason)
        {
            _exitReason = reason;
            // ui state flush BEFORE closing anything:
            // capture reads live windows/drafts
            FlushUiSnapshot();
            _quitting = true;
            try { _pollCts.Cancel(); } catch { }
            try { _progressTimer?.Stop(); } catch { }
            // search window: la.search module,
            // closed by DrainModules below
            // library window: la.library module,
            // closed by DrainModules below
            try { _pondWindow?.Close(); } catch { }
            try { _eqWindow?.Close(); } catch { }
            try { _cheat?.Close(); } catch { }
            // options window: la.options module,
            // closed by DrainModules below
            try { _logsWindow?.Close(); } catch { }
            CloseDialogueWindows();
            try { _ghost?.Close(); } catch { }
            try { _appBar?.Dispose(); } catch { }
            try { _services.Keycaps.Dispose(); }
            catch { }
            DisposeScreenshots();
            try { DrainModules(); } catch { }
            try { _tray?.Dispose(); } catch { }
            Application.Current.Shutdown();
        }

        private void OnClosing(object? sender,
            System.ComponentModel.CancelEventArgs e)
        {
            if (_quitting) return;
            e.Cancel = true; // close = hide to tray; quit is explicit
            HideBar();
        }

        // ---- daemon actions ----

        // daemon start/stop (tray + bar menu): while
        // supervised the supervisor owns desired state,
        // so route through its verbs -- a direct shell
        // spawn/kill would race its reconcile (stop
        // would just be resurrected). verb failure is
        // the named fallback: direct path + log, the
        // supervisor adopts the result. unsupervised
        // is the direct path exactly as before.
        private async Task DaemonStartAsync()
        {
            if (Laplaya.Core.SupervisorMode
                    .IsSupervised())
            {
                var queued = await Services
                    .SupervisorLauncher.VerbAsync(
                        _services.ExeDir, "start daemon",
                        _services.Log);
                if (queued)
                {
                    ShowInfo("daemon start queued " +
                        "with casu-supervisor");
                    return;
                }
                _services.Log.Write(
                    "daemon start: supervisor verb " +
                    "failed; starting daemon from shell");
            }
            bool up = await _services.Daemon.EnsureRunningAsync(force: true, reason: "wpf-manual-start");
            if (up) ShowInfo("daemon up");
            else ShowError("daemon did not come up; check the daemon log");
        }

        // the tray/bar daemon entry is one dynamic
        // toggle (oz dec 28 2026): online -> stop,
        // offline -> start. state is the status
        // poll's _daemonOnline, the same value the
        // label and check mark rendered from.
        private Task DaemonToggleAsync() =>
            _daemonOnline
                ? DaemonStopAsync()
                : DaemonStartAsync();

        private async Task DaemonStopAsync()
        {
            if (Laplaya.Core.SupervisorMode
                    .IsSupervised())
            {
                var queued = await Services
                    .SupervisorLauncher.VerbAsync(
                        _services.ExeDir, "stop daemon",
                        _services.Log);
                if (queued)
                {
                    ShowInfo("daemon stop queued " +
                        "with casu-supervisor");
                    return;
                }
                _services.Log.Write(
                    "daemon stop: supervisor verb " +
                    "failed; stopping daemon from shell");
            }
            bool stopped = await _services.Daemon.StopAsync();
            if (stopped) ShowInfo("daemon stopped");
            else ShowError("daemon stop failed");
        }

        // daemon status is a structured viewer, never a
        // notification (oz dec 18 13:04 cst: raw json wall
        // toast, audit_tail and all). options debug
        // section renders the JsonView tree + search +
        // copy; nothing pops up as a toast/balloon/flash.
        private Task DaemonStatusAsync()
        {
            _services.Log.Write(
                "daemon status: toggling structured viewer");
            ShowOptions(focusDebug: true);
            return Task.CompletedTask;
        }

        // ---- menu / buttons ----

        // bar context menu: populated
        // programmatically from declarations at
        // open (surfaces slice 6).
        private void BarContextMenu_Opening(object sender, RoutedEventArgs e)
        {
            RootBorder.ContextMenu =
                BuildBarContextMenu();
        }

        private async Task Guard(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                _services.Log.Error("bar action", ex);
                ShowError(ex.Message);
            }
        }
    }
}
