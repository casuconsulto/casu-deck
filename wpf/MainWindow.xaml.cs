using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core;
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
        private HotkeyManager? _hotkeys;
        private TrayService? _tray;
        private SearchWindow? _search;
        private QueueWindow? _queueWindow;
        private LibraryWindow? _libraryWindow;
        private PondWindow? _pondWindow;
        private string _lastDaemonMessage = "";
        private EqWindow? _eqWindow;
        private CheatSheetWindow? _cheat;
        private OptionsWindow? _options;
        private GhostWindow? _ghost;

        private List<KeybindDef> _binds = new List<KeybindDef>();
        private List<string> _hotkeyFailures = new List<string>();
        private string _anchor = AnchorMath.Default;
        private StatusSnapshot? _status;
        private readonly StatusGate _statusGate = new StatusGate();
        private DateTime _statusReceivedAt = DateTime.MinValue;
        private bool _daemonOnline;
        private string _flashText = "";
        private bool _flashIsError;
        private DateTime _flashUntil = DateTime.MinValue;

        private readonly CancellationTokenSource _pollCts =
            new CancellationTokenSource();
        private DispatcherTimer? _progressTimer;
        private bool _volumeDragging;
        private bool _updatingFromStatus;
        private CancellationTokenSource? _volumeCts;
        private bool _dragging;
        private bool _quitting;
        private bool _killing;

        public MainWindow(AppServices services)
        {
            InitializeComponent();
            _services = services;
            MouseEnter += (_, _) => Opacity = 1.0;
            MouseLeave += (_, _) => ApplyIdleOpacity();
            LocationChanged += OnLocationChanged;
            Closing += OnClosing;
        }

        public async Task InitializeAsync()
        {
            var cfg = _services.Config;
            _anchor = cfg.Anchor;
            try { ApplyAccent(cfg.Accent); }
            catch (Exception ex) { _services.Log.Error("accent " + cfg.Accent, ex); }
            RefreshFromConfig();
            PositionAtAnchor(_anchor);

            _tray = new TrayService(new TrayService.Callbacks
            {
                ToggleBar = ToggleBar,
                Search = ShowSearch,
                Queue = ShowQueue,
                Library = ShowLibrary,
                Pond = ShowPond,
                Eq = ShowEq,
                CheatSheet = ToggleCheatSheet,
                Options = () => ShowOptions(),
                DaemonStart = () => _ = Guard(DaemonStartAsync),
                DaemonStop = () => _ = Guard(DaemonStopAsync),
                DaemonStatus = () => _ = Guard(DaemonStatusAsync),
                Quit = Quit,
                Kill = () => _ = Guard(KillPlayerAsync),
            }, _services.Log);

            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            _hotkeys = new HotkeyManager(hwnd,
                bind => _ = Guard(() => DispatchActionAsync(bind.Action)),
                _services.Log);
            await RebindHotkeysAsync();

            _progressTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250),
            };
            _progressTimer.Tick += (_, _) => UpdateProgress();
            _progressTimer.Start();

            _ = Task.Run(() => PollLoopAsync(_pollCts.Token));
        }

        // after the bar is visible: daemon up, token prompt,
        // hotkey registration failures surfaced non-fatally
        public async Task PostLaunchAsync()
        {
            try
            {
                if (_killing || _quitting) return;
                if (_hotkeyFailures.Count > 0)
                {
                    ShowError("some hotkeys could not register (ahk still " +
                        "running?): " + string.Join("; ", _hotkeyFailures));
                }
                bool up = await _services.Daemon.EnsureRunningAsync();
                if (!up && _services.Config.AutolaunchDaemon)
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
                case "pond": ShowPond(); break;
                case "cheatsheet": ToggleCheatSheet(); break;
                case "options": ShowOptions(); break;
                case "eq": ShowEq(); break;
                case "kill": _ = Guard(KillPlayerAsync); break;
                case "toggle": ToggleBar(); break;
                default:
                    if (!IsVisible) Show();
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
            // sticky gate: transient empty/stale/null polls never
            // clear a paused track (oz dec 13 flicker)
            var gated = _statusGate.Accept(status);
            if (gated != null && !ReferenceEquals(gated, _status))
            {
                _status = gated;
                _statusReceivedAt = DateTime.Now;
            }
            var s = _status;
            if (s != null && s.Message != "" &&
                s.Message != _lastDaemonMessage)
            {
                _lastDaemonMessage = s.Message;
                ShowInfo(s.Message);
            }
            _updatingFromStatus = true;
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
                PlayBtn.Content = s != null && s.IsPlaying ? "⏸" : "▶";

                if (s != null)
                {
                    if (!_volumeDragging) VolumeSlider.Value = s.Volume;
                    MuteToggle.IsChecked = s.Muted;
                    ShuffleToggle.IsChecked = s.Shuffle;
                    RepeatToggle.IsChecked = s.Repeat != "off";
                    RepeatToggle.Content = s.Repeat == "off"
                        ? "rep" : "rep·" + s.Repeat;
                }
            }
            finally { _updatingFromStatus = false; }
            UpdateSubtitle();
            UpdateProgress();
        }

        private void UpdateSubtitle()
        {
            if (DateTime.Now < _flashUntil && _flashText != "")
            {
                SubtitleText.Text = _flashText;
                SubtitleText.Foreground = _flashIsError
                    ? (Brush)FindResource("Pink")
                    : (Brush)FindResource("Accent");
                return;
            }
            SubtitleText.Foreground = (Brush)FindResource("Muted");
            var s = _status;
            if (!_daemonOnline)
            {
                SubtitleText.Text = "daemon offline -- options / tray to start";
                return;
            }
            if (s == null || s.Title == "")
            {
                SubtitleText.Text = s != null && s.ApiError != ""
                    ? s.ApiError
                    : "nothing playing · find a track";
                return;
            }
            var parts = new List<string>();
            if (s.Buffering) parts.Add("buffering…");
            if (s.Artist != "") parts.Add(s.Artist);
            if (s.QueueTotal > 0)
                parts.Add(s.QueuePosition + "/" + s.QueueTotal);
            parts.Add(FormatTime(CurrentPosition()) + " / " +
                FormatTime(s.Duration));
            if (s.ApiError != "") parts.Add(s.ApiError);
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

        private static string FormatTime(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds)) seconds = 0;
            var t = TimeSpan.FromSeconds(seconds);
            return t.TotalHours >= 1
                ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
                : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
        }

        // ---- transport ----

        private async Task SendVerbAsync(string cmd,
            System.Text.Json.Nodes.JsonObject? args = null)
        {
            var error = await _services.SendAsync(cmd, args);
            if (error != "") ShowError(error);
        }

        private async Task DispatchActionAsync(string action)
        {
            switch (action)
            {
                case "next": await SendVerbAsync("next"); break;
                case "prev": await SendVerbAsync("prev"); break;
                case "toggle": await SendVerbAsync("toggle"); break;
                case "stop": await SendVerbAsync("stop"); break;
                case "shuffle": await SendVerbAsync("shuffle"); break;
                case "repeat": await SendVerbAsync("repeat"); break;
                case "mute": await SendVerbAsync("mute"); break;
                case "volume-up": await AdjustVolumeAsync(0.05); break;
                case "volume-down": await AdjustVolumeAsync(-0.05); break;
                case "search": ShowSearch(); break;
                case "queue": ShowQueue(); break;
                case "library": ShowLibrary(); break;
                case "pond": ShowPond(); break;
                case "options": ShowOptions(); break;
                case "bar": ToggleBar(); break;
                case "cheatsheet": ToggleCheatSheet(); break;
                case "daemon": await DaemonStatusAsync(); break;
                case "kill": await KillPlayerAsync(); break;
            }
        }

        private async Task AdjustVolumeAsync(double delta)
        {
            double level = Math.Min(1, Math.Max(0, VolumeSlider.Value + delta));
            _updatingFromStatus = true;
            try { VolumeSlider.Value = level; }
            finally { _updatingFromStatus = false; }
            await SendVerbAsync("volume", Protocol.VolumeArgs(level));
        }

        private async void PrevBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => SendVerbAsync("prev"));

        private async void PlayBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => SendVerbAsync("toggle"));

        private async void NextBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => SendVerbAsync("next"));

        private async void ShuffleToggle_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => SendVerbAsync("shuffle",
                Protocol.ShuffleArgs(ShuffleToggle.IsChecked == true)));

        private async void MuteToggle_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => SendVerbAsync("mute",
                Protocol.MuteArgs(MuteToggle.IsChecked == true)));

        private async void RepeatToggle_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var current = _status?.Repeat ?? "off";
                var next = current == "off" ? "all"
                    : current == "all" ? "one" : "off";
                await SendVerbAsync("repeat", Protocol.RepeatArgs(next));
            });

        private void VolumeSlider_PreviewMouseLeftButtonDown(object sender,
            MouseButtonEventArgs e) => _volumeDragging = true;

        private void VolumeSlider_PreviewMouseLeftButtonUp(object sender,
            MouseButtonEventArgs e) => _volumeDragging = false;

        private void VolumeSlider_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (_updatingFromStatus) return;
            var level = VolumeSlider.Value;
            _volumeCts?.Cancel();
            var cts = new CancellationTokenSource();
            _volumeCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(120, cts.Token);
                    var error = await _services.SendAsync("volume",
                        Protocol.VolumeArgs(level));
                    if (error != "")
                        await Dispatcher.InvokeAsync(() => ShowError(error));
                }
                catch (OperationCanceledException) { }
            });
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

        private RectD WorkArea()
        {
            // primary monitor work area (excludes taskbar), same as
            // the old ahk bar's MonitorGetWorkArea(1)
            var wa = SystemParameters.WorkArea;
            return new RectD(wa.Left, wa.Top, wa.Width, wa.Height);
        }

        private void PositionAtAnchor(string anchor)
        {
            var p = AnchorMath.Position(anchor, WorkArea(), Width, Height);
            Left = p.X;
            Top = p.Y;
        }

        public async Task ApplyAnchorAsync(string anchor)
        {
            _anchor = AnchorMath.Normalize(anchor);
            PositionAtAnchor(_anchor);
            await _services.Ini.SetManyAsync(new (string, string, string?)[]
            {
                ("ui", "anchor", _anchor),
                ("ui", "x", ((int)Left).ToString(CultureInfo.InvariantCulture)),
                ("ui", "y", ((int)Top).ToString(CultureInfo.InvariantCulture)),
            });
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
                var nearest = AnchorMath.Nearest(WorkArea(), Width, Height,
                    Left, Top);
                _ = Guard(() => ApplyAnchorAsync(nearest));
            }
        }

        private void OnLocationChanged(object? sender, EventArgs e)
        {
            if (_dragging) UpdateGhost();
        }

        private void UpdateGhost()
        {
            if (_ghost == null) return;
            var nearest = AnchorMath.Nearest(WorkArea(), Width, Height, Left, Top);
            var p = AnchorMath.Position(nearest, WorkArea(), Width, Height);
            _ghost.ShowAt(p.X, p.Y, Width, Height);
        }

        private static bool IsInteractive(DependencyObject? source)
        {
            while (source != null)
            {
                if (source is Button || source is CheckBox || source is Slider ||
                    source is TextBox || source is ListBox || source is ComboBox)
                    return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        private void ApplyIdleOpacity()
        {
            var cfg = _services.Config;
            Opacity = cfg.Fade ? cfg.IdleOpacity / 255.0 : 1.0;
        }

        public void RefreshFromConfig()
        {
            var cfg = _services.Config;
            Topmost = cfg.AlwaysOnTop;
            if (!IsMouseOver) ApplyIdleOpacity();
            else Opacity = 1.0;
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
                Application.Current.Resources["Accent"] =
                    new SolidColorBrush(color);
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
            if (IsVisible) Hide();
            else
            {
                Show();
                Topmost = _services.Config.AlwaysOnTop;
            }
        }

        public void ShowSearch()
        {
            if (_search == null)
            {
                _search = new SearchWindow(_services, this);
                _search.Closed += (_, _) => _search = null;
            }
            _search.Show();
            _search.Activate();
        }

        public void ShowQueue()
        {
            if (_queueWindow == null)
            {
                _queueWindow = new QueueWindow(_services, this);
                _queueWindow.Closed += (_, _) => _queueWindow = null;
            }
            _queueWindow.Show();
            _queueWindow.Activate();
        }

        public void ShowLibrary()
        {
            if (_libraryWindow == null)
            {
                _libraryWindow = new LibraryWindow(_services, this);
                _libraryWindow.Closed += (_, _) => _libraryWindow = null;
            }
            _libraryWindow.Show();
            _libraryWindow.Activate();
        }

        public void ShowPond()
        {
            if (_pondWindow == null)
            {
                _pondWindow = new PondWindow(_services, this);
                _pondWindow.Closed += (_, _) => _pondWindow = null;
            }
            _pondWindow.Show();
            _pondWindow.Activate();
        }

        public void ShowEq()
        {
            if (_eqWindow == null)
            {
                _eqWindow = new EqWindow(_services, this);
                _eqWindow.Closed += (_, _) => _eqWindow = null;
            }
            _eqWindow.Show();
            _eqWindow.Activate();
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
            _cheat.Closed += (_, _) => _cheat = null;
            _cheat.Show();
            _cheat.Activate();
        }

        public void ShowOptions(bool focusAuth = false)
        {
            if (_options != null && focusAuth)
            {
                _options.Close();
                _options = null;
            }
            if (_options == null)
            {
                _options = new OptionsWindow(_services, this, focusAuth);
                _options.Closed += (_, _) => _options = null;
            }
            _options.Show();
            _options.Activate();
        }

        public async Task<string> RebindHotkeysAsync()
        {
            var cfg = await _services.Ini.LoadAsync();
            var resolved = Keybinds.Resolve(cfg.KeybindOverrides);
            _binds = resolved.Binds;
            foreach (var error in resolved.Errors)
                _services.Log.Write(error);
            _hotkeyFailures = _hotkeys?.RegisterAll(_binds) ??
                new List<string>();
            var parts = new List<string>
            {
                _binds.Count - _hotkeyFailures.Count + "/" + _binds.Count +
                    " hotkeys registered",
            };
            parts.AddRange(resolved.Errors);
            parts.AddRange(_hotkeyFailures);
            return string.Join("\n", parts);
        }

        public void ShowError(string message)
        {
            _services.Log.Write("ui error: " + message);
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.InvokeAsync(() => ShowError(message));
                return;
            }
            _flashText = message;
            _flashIsError = true;
            _flashUntil = DateTime.Now.AddSeconds(8);
            UpdateSubtitle();
            _tray?.ShowBalloon("la.playa", message, error: true);
        }

        public void ShowInfo(string message)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.InvokeAsync(() => ShowInfo(message));
                return;
            }
            _flashText = message;
            _flashIsError = false;
            _flashUntil = DateTime.Now.AddSeconds(5);
            UpdateSubtitle();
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
            Quit();
        }

        public void Quit()
        {
            _quitting = true;
            try { _pollCts.Cancel(); } catch { }
            try { _progressTimer?.Stop(); } catch { }
            try { _search?.Close(); } catch { }
            try { _queueWindow?.Close(); } catch { }
            try { _libraryWindow?.Close(); } catch { }
            try { _pondWindow?.Close(); } catch { }
            try { _eqWindow?.Close(); } catch { }
            try { _cheat?.Close(); } catch { }
            try { _options?.Close(); } catch { }
            try { _ghost?.Close(); } catch { }
            try { _hotkeys?.Dispose(); } catch { }
            try { _tray?.Dispose(); } catch { }
            Application.Current.Shutdown();
        }

        private void OnClosing(object? sender,
            System.ComponentModel.CancelEventArgs e)
        {
            if (_quitting) return;
            e.Cancel = true; // close = hide to tray; quit is explicit
            Hide();
        }

        // ---- daemon actions ----

        private async Task DaemonStartAsync()
        {
            bool up = await _services.Daemon.EnsureRunningAsync(force: true);
            if (up) ShowInfo("daemon up");
            else ShowError("daemon did not come up; check the daemon log");
        }

        private async Task DaemonStopAsync()
        {
            bool stopped = await _services.Daemon.StopAsync();
            if (stopped) ShowInfo("daemon stopped");
            else ShowError("daemon stop failed");
        }

        private async Task DaemonStatusAsync()
        {
            var text = await _services.Daemon.StatusTextAsync();
            _services.Log.Write("daemon status: " + text.Replace("\n", " | "));
            ShowInfo(text.Replace("\n", " · "));
            _tray?.ShowBalloon("la.playa daemon", text);
        }

        // ---- menu / buttons ----

        private void FindBtn_Click(object sender, RoutedEventArgs e) => ShowSearch();
        private void EqBtn_Click(object sender, RoutedEventArgs e) => ShowEq();
        private void OptionsBtn_Click(object sender, RoutedEventArgs e) => ShowOptions();
        private void HideBtn_Click(object sender, RoutedEventArgs e) => Hide();
        private void MenuSearch_Click(object sender, RoutedEventArgs e) => ShowSearch();
        private void MenuQueue_Click(object sender, RoutedEventArgs e) => ShowQueue();
        private void MenuLibrary_Click(object sender, RoutedEventArgs e) => ShowLibrary();
        private void MenuPond_Click(object sender, RoutedEventArgs e) => ShowPond();
        private void MenuEq_Click(object sender, RoutedEventArgs e) => ShowEq();
        private void MenuCheat_Click(object sender, RoutedEventArgs e) => ToggleCheatSheet();
        private void MenuOptions_Click(object sender, RoutedEventArgs e) => ShowOptions();
        private void MenuHide_Click(object sender, RoutedEventArgs e) => Hide();
        private void MenuQuit_Click(object sender, RoutedEventArgs e) => Quit();

        private async void MenuKill_Click(object sender, RoutedEventArgs e) =>
            await Guard(KillPlayerAsync);

        private async void MenuAnchor_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as MenuItem)?.Tag is string anchor)
                await Guard(() => ApplyAnchorAsync(anchor));
        }

        private async void MenuDaemonStart_Click(object sender, RoutedEventArgs e) =>
            await Guard(DaemonStartAsync);

        private async void MenuDaemonStop_Click(object sender, RoutedEventArgs e) =>
            await Guard(DaemonStopAsync);

        private async void MenuDaemonStatus_Click(object sender, RoutedEventArgs e) =>
            await Guard(DaemonStatusAsync);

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
