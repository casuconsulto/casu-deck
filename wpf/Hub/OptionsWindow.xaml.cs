using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // every handler is async + guarded: network, file and process
    // work happens off the ui thread, the dialogue never freezes
    // (the previous go gui freezing is why this client exists)
    public partial class OptionsWindow : Window
    {
        private readonly AppServices _services;
        private readonly IAppHost _host;
        private readonly bool _focusAuth;
        private readonly bool _focusFonts;
        private readonly bool _focusDebug;
        private bool _debugLoaded;
        private bool _loading = true;
        // bind rows are text displays, not textareas (oz
        // dec 16 2026): click a display to capture actual
        // key presses; specs live in _hotkeySpecs
        private readonly Dictionary<string, TextBlock> _hotkeyDisplays =
            new Dictionary<string, TextBlock>();
        private readonly Dictionary<string, Border> _hotkeyBorders =
            new Dictionary<string, Border>();
        private readonly Dictionary<string, string> _hotkeySpecs =
            new Dictionary<string, string>();

        // keybind capture (oz dec 16 2026 ~01:29 cst): press
        // the actual keys instead of typing the spec. while
        // listening, global hotkeys are suspended (capturing
        // a bound chord must not fire it) and every key event
        // is swallowed by this window; esc or click outside
        // cancels, backspace clears the override.
        private string? _captureSlug;
        private KeyCaptureSession? _capture;
        private string _captureOriginal = "";
        private DispatcherTimer? _captureTimer;

        public OptionsWindow(AppServices services, IAppHost host, bool focusAuth = false, bool focusFonts = false, bool focusDebug = false)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            _services = services;
            _host = host;
            _focusAuth = focusAuth;
            _focusFonts = focusFonts;
            _focusDebug = focusDebug;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (_capture != null)
                {
                    FeedCapture(e, isDown: true);
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            };
            PreviewKeyUp += (_, e) =>
            {
                if (_capture != null)
                {
                    FeedCapture(e, isDown: false);
                    e.Handled = true;
                }
            };
            PreviewMouseDown += (_, e) =>
            {
                // clicking away cancels listening (the click
                // itself still lands where it was aimed)
                if (_capture != null &&
                    !IsCaptureControl(e.OriginalSource as DependencyObject))
                    CancelCapture();
            };
            Closed += (_, _) =>
            {
                if (_capture != null) CancelCapture();
            };
            PasscodeBox.KeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    await Guard(AuthenticateAsync);
                }
            };
            foreach (var anchor in AnchorMath.All)
                AnchorCombo.Items.Add(anchor);
            BuildHotkeyRows();
            Loaded += async (_, _) => await Guard(LoadAsync);
        }

        private async Task LoadAsync()
        {
            _loading = true;
            try
            {
                var cfg = await _services.Ini.LoadAsync();
                ApiBaseLabel.Text = "api base url (blank = " +
                    Laplaya.Core.ConfigResolver.DefaultApi + ")";
                ApiBaseBox.Text = cfg.ApiBaseRaw;
                PlayerBaseBox.Text = cfg.PlayerBaseRaw;
                ResolvedApiText.Text = "api: " + cfg.Api;
                AnchorCombo.SelectedItem = cfg.Anchor;
                AppbarCheck.IsChecked = _host.AppbarOn;
                StripWidthBox.Text = cfg.StripWidth.ToString("0",
                    CultureInfo.InvariantCulture);
                AccentBox.Text = cfg.Accent;
                AlwaysOnTopCheck.IsChecked = cfg.AlwaysOnTop;
                FadeCheck.IsChecked = cfg.Fade;
                CrossfadeCheck.IsChecked = cfg.CrossfadeOn;
                CrossfadeSecsSlider.Value = cfg.CrossfadeSecs;
                CrossfadeSecsText.Text = cfg.CrossfadeSecs.ToString("0.0",
                    CultureInfo.InvariantCulture);
                EqOnCheck.IsChecked = _services.Eq.On;
                DaemonPathText.Text = "daemon: " + _services.Daemon.ResolveDaemonPath();
                UpdateStatusText.Text = "current: " +
                    _services.Update.CurrentDescribe +
                    (_services.Update.Enabled
                        ? ". updates come from [hub] update_url " +
                          "(" + cfg.UpdateUrl + "); "
                        : ". " + UpdateService.DisabledReason +
                          " -- set [hub] update_url to enable. ") +
                    "one click downloads, stops the daemon, swaps " +
                    "exe+daemon (config/token preserved), relaunches, " +
                    "rolls back on failure.";
                ConfigPathText.Text = "config: " + _services.Ini.IniPath;
                UpdateAuthStatus(cfg);
                RefreshHotkeyRows(cfg);
                BuildBarButtonRows(cfg);
                BuildFontSelectors(cfg);
                // debug hidden unless requested (oz dec
                // 16 23:37 cst); palette hub.debug opens
                // expanded for this visit only
                ShowDebugCheck.IsChecked =
                    cfg.ShowDebug || _focusDebug;
                ApplyDebugVisibility();
                BuildAllSettings();
            }
            finally { _loading = false; }

            if (_focusAuth) PasscodeBox.Focus();
            if (_focusFonts)
            {
                FontsHeading.BringIntoView();
                BodyFontCombo.Focus();
            }
            if (_focusDebug) DebugHeading.BringIntoView();
            if (ShowDebugCheck.IsChecked == true)
                LoadDebugInfo();
        }

        private void ApplyDebugVisibility() =>
            DebugPanel.Visibility =
                ShowDebugCheck.IsChecked == true
                    ? Visibility.Visible
                    : Visibility.Collapsed;

        private async void ShowDebugCheck_Changed(
            object sender, RoutedEventArgs e)
        {
            ApplyDebugVisibility();
            if (_loading) return;
            if (ShowDebugCheck.IsChecked == true)
                LoadDebugInfo();
            await Guard(async () =>
            {
                await _services.Ini.SetAsync("ui",
                    "show_debug",
                    ShowDebugCheck.IsChecked == true
                        ? "true" : null);
            });
        }

        // daemon-reported facts, fetched only when the
        // debug section is actually shown
        private void LoadDebugInfo()
        {
            if (_debugLoaded) return;
            _debugLoaded = true;
            _ = Task.Run(async () =>
            {
                var (code, stdout, _) = await _services.Daemon
                    .RunVerbAsync("config-path", 4);
                if (code == 0 && stdout != "")
                {
                    // config-path verb returns json; show the
                    // path, full object lands in status tree
                    var cfgNode = JsonView.Sections(stdout)
                        .Find(n => n.Key == "config");
                    await Dispatcher.InvokeAsync(() =>
                        ConfigPathText.Text = "config: " +
                            (cfgNode?.Value ?? stdout));
                }
                var status = await _services.Daemon.StatusTextAsync();
                await Dispatcher.InvokeAsync(() =>
                    ShowDaemonStatus(status));
            });
        }

        private void UpdateAuthStatus(AppConfig cfg)
        {
            AuthStatusText.Text = cfg.Token == ""
                ? "no token stored. paste the passcode or use passkey to authenticate against " +
                  cfg.Api + "/auth"
                : "token stored in ini [auth] (api " + cfg.Api + ")";
        }

        private void SetStatus(string text) => StatusText.Text = text;

        // ---- connection / auth ----

        private async void SaveConnectionBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(SaveConnectionAsync);

        private async Task SaveConnectionAsync()
        {
            var apiRaw = ApiBaseBox.Text.Trim();
            var playerRaw = PlayerBaseBox.Text.Trim();
            var cfg = await _services.Ini.SetManyAsync(new (string, string, string?)[]
            {
                ("config", "api_base_url", apiRaw == "" ? null : apiRaw),
                ("config", "player_base_url", playerRaw == "" ? null : playerRaw),
            });
            ResolvedApiText.Text = "api: " + cfg.Api;
            UpdateAuthStatus(cfg);
            var error = await _services.SendAsync("reload-config",
                ensureDaemon: false);
            SetStatus(error == ""
                ? "connection saved; daemon reloaded config"
                : "connection saved to ini; daemon reload failed (" + error +
                  ") -- restart the daemon to apply");
        }

        private async void AuthBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(AuthenticateAsync);

        private async void PasskeyAuthBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(AuthenticatePasskeyAsync);

        private async Task AuthenticatePasskeyAsync()
        {
            PasskeyAuthBtn.IsEnabled = false;
            try
            {
                SetStatus("passkey auth\u2026");
                var (_, api) = ConfigResolver.DeriveBases(
                    ApiBaseBox.Text.Trim(), PlayerBaseBox.Text.Trim());
                var hwnd = new WindowInteropHelper(this).Handle;
                var (token, error) = await _services.Auth
                    .AuthenticatePasskeyAsync(api, hwnd);
                if (token == null)
                {
                    SetStatus(error);
                    _host.ShowError(error);
                    return;
                }
                var apiRaw = ApiBaseBox.Text.Trim();
                var playerRaw = PlayerBaseBox.Text.Trim();
                var cfg = await _services.Ini.SetManyAsync(new (string, string, string?)[]
                {
                    ("config", "api_base_url", apiRaw == "" ? null : apiRaw),
                    ("config", "player_base_url", playerRaw == "" ? null : playerRaw),
                    ("auth", "token", (string?)token),
                });
                UpdateAuthStatus(cfg);
                var sendError = await _services.SendAsync("set-token",
                    Protocol.SetTokenArgs(token), ensureDaemon: false);
                SetStatus(sendError == ""
                    ? "authenticated with passkey; token stored + pushed to daemon"
                    : "authenticated with passkey; token stored in ini");
                _host.ShowInfo("authenticated");
            }
            finally { PasskeyAuthBtn.IsEnabled = true; }
        }

        private async Task AuthenticateAsync()
        {
            var passcode = PasscodeBox.Password;
            PasscodeBox.Clear();
            if (string.IsNullOrEmpty(passcode))
            {
                SetStatus("paste the passcode first");
                PasscodeBox.Focus();
                return;
            }
            AuthBtn.IsEnabled = false;
            try
            {
                SetStatus("authenticating…");
                var (_, api) = ConfigResolver.DeriveBases(
                    ApiBaseBox.Text.Trim(), PlayerBaseBox.Text.Trim());
                var (token, error) = await _services.Auth
                    .AuthenticateAsync(api, passcode);
                if (token == null)
                {
                    SetStatus(error);
                    _host.ShowError(error);
                    return;
                }
                // persist token (and the connection it was minted
                // against), then push it to the live daemon
                var apiRaw = ApiBaseBox.Text.Trim();
                var playerRaw = PlayerBaseBox.Text.Trim();
                var cfg = await _services.Ini.SetManyAsync(new (string, string, string?)[]
                {
                    ("config", "api_base_url", apiRaw == "" ? null : apiRaw),
                    ("config", "player_base_url", playerRaw == "" ? null : playerRaw),
                    ("auth", "token", (string?)token),
                });
                UpdateAuthStatus(cfg);
                var sendError = await _services.SendAsync("set-token",
                    Protocol.SetTokenArgs(token), ensureDaemon: false);
                SetStatus(sendError == ""
                    ? "authenticated; token stored + pushed to daemon (set-token)"
                    : "authenticated; token stored in ini. daemon not reachable " +
                      "for set-token, it will pick the token up on start");
                _host.ShowInfo("authenticated");
            }
            finally { AuthBtn.IsEnabled = true; }
        }

        private async void ResetTokenBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(ResetTokenAsync);

        private async Task ResetTokenAsync()
        {
            // clear ini, push empty token to the live daemon, and
            // best-effort the driver verb for good measure
            var cfg = await _services.Ini.SetAsync("auth", "token", null);
            var sendError = await _services.SendAsync("set-token",
                Protocol.SetTokenArgs(""), ensureDaemon: false);
            var (code, _, stderr) = await _services.Daemon
                .RunVerbAsync("reset-auth", 5);
            _services.Log.Write("reset-auth verb exit " + code +
                (stderr == "" ? "" : ": " + stderr));
            UpdateAuthStatus(cfg);
            SetStatus(sendError == ""
                ? "token reset (ini cleared, daemon set-token empty)"
                : "token cleared from ini; daemon unreachable for set-token");
        }

        // ---- bar ----

        private async void AnchorCombo_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            if (_loading) return;
            if (AnchorCombo.SelectedItem is string anchor)
                await Guard(async () =>
                {
                    await _host.ApplyAnchorAsync(anchor);
                    // horizontal anchor exits appbar mode; sync box
                    _loading = true;
                    try { AppbarCheck.IsChecked = _host.AppbarOn; }
                    finally { _loading = false; }
                });
        }

        private async void AppbarCheck_Changed(object sender,
            RoutedEventArgs e)
        {
            if (_loading) return;
            await Guard(async () =>
            {
                await _host.ApplyAppbarAsync(
                    AppbarCheck.IsChecked == true);
                var cfg = await _services.Ini.LoadAsync();
                _loading = true;
                try { AnchorCombo.SelectedItem = cfg.Anchor; }
                finally { _loading = false; }
                SetStatus(AppbarCheck.IsChecked == true
                    ? "appbar strip on (" + cfg.Anchor +
                      "): screen space reserved"
                    : "appbar strip off");
            });
        }

        private async void ApplyStripWidthBtn_Click(object sender,
            RoutedEventArgs e) =>
            await Guard(async () =>
            {
                if (!double.TryParse(StripWidthBox.Text.Trim(),
                        NumberStyles.Float, CultureInfo.InvariantCulture,
                        out var width))
                {
                    SetStatus("strip width must be a number (64-240)");
                    return;
                }
                width = AnchorMath.ClampStripWidth(width);
                StripWidthBox.Text = width.ToString("0",
                    CultureInfo.InvariantCulture);
                await _services.Ini.SetAsync("ui", "strip_width",
                    width.ToString("0", CultureInfo.InvariantCulture));
                var cfg = await _services.Ini.LoadAsync();
                await _host.ApplyAnchorAsync(cfg.Anchor);
                SetStatus("strip width " + width.ToString("0",
                    CultureInfo.InvariantCulture) + " applied + saved");
            });

        private async void ApplyAccentBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var accent = AccentBox.Text.Trim();
                _host.ApplyAccent(accent); // throws on bad hex, caught by Guard
                await _services.Ini.SetAsync("ui", "accent", accent);
                SetStatus("accent " + accent + " applied + saved");
            });

        private async void UiCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            await Guard(async () =>
            {
                await _services.Ini.SetManyAsync(new (string, string, string?)[]
                {
                    ("ui", "always_on_top",
                        (string?)(AlwaysOnTopCheck.IsChecked == true ? "1" : "0")),
                    ("ui", "fade",
                        (string?)(FadeCheck.IsChecked == true ? "1" : "0")),
                });
                _host.RefreshFromConfig();
            });
        }

        // ---- audio ----

        private void CrossfadeSecsSlider_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            CrossfadeSecsText.Text = CrossfadeSecsSlider.Value
                .ToString("0.0", CultureInfo.InvariantCulture);
        }

        private async void ApplyAudioBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(ApplyAudioAsync);

        private async Task ApplyAudioAsync()
        {
            bool xfadeOn = CrossfadeCheck.IsChecked == true;
            double secs = CrossfadeSecsSlider.Value;
            var error = await _services.SendAsync("crossfade",
                Protocol.CrossfadeArgs(xfadeOn, secs));
            if (error != "")
            {
                await _services.Ini.SetManyAsync(new (string, string, string?)[]
                {
                    ("audio", "crossfade_on", (string?)(xfadeOn ? "1" : "0")),
                    ("audio", "crossfade_secs",
                        (string?)secs.ToString(CultureInfo.InvariantCulture)),
                });
            }

            _services.Eq.On = EqOnCheck.IsChecked == true;
            var eqError = await _services.SendAsync("eq",
                Protocol.EqArgs(_services.Eq));
            if (eqError != "")
            {
                await _services.Ini.SetAsync("audio", "eq_json",
                    _services.Eq.ToJsonString());
            }
            SetStatus(error == "" && eqError == ""
                ? "audio applied to daemon"
                : "daemon offline; audio settings saved to ini");
        }

        // ---- daemon ----

        private async void DaemonStartBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                SetStatus("starting daemon…");
                bool up = await _services.Daemon.EnsureRunningAsync(force: true, reason: "wpf-manual-start");
                ShowDaemonStatus(await _services.Daemon.StatusTextAsync());
                SetStatus(up ? "daemon up" :
                    "daemon did not come up; check " +
                    _services.Daemon.ResolveDaemonPath() + " + daemon log");
            });

        private async void DaemonStopBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                SetStatus("stopping daemon…");
                bool stopped = await _services.Daemon.StopAsync();
                ShowDaemonStatus(await _services.Daemon.StatusTextAsync());
                SetStatus(stopped ? "daemon stopped" : "daemon stop failed");
            });

        private async void DaemonRestartBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                SetStatus("restarting daemon…");
                bool up = await _services.Daemon.RestartAsync();
                ShowDaemonStatus(await _services.Daemon.StatusTextAsync());
                SetStatus(up ? "daemon restarted" : "daemon restart failed");
            });

        private string _daemonStatusRaw = "";

        private void ShowDaemonStatus(string status)
        {
            _daemonStatusRaw = status;
            DaemonStatusTree.ItemsSource = JsonView.Filter(
                JsonView.Sections(status), DaemonSearchBox.Text);
        }

        private void DaemonSearchBox_TextChanged(
            object sender, TextChangedEventArgs e)
        {
            if (_daemonStatusRaw != "")
                DaemonStatusTree.ItemsSource = JsonView.Filter(
                    JsonView.Sections(_daemonStatusRaw),
                    DaemonSearchBox.Text);
        }

        private void DaemonCopyBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(JsonView.Pretty(_daemonStatusRaw));
                SetStatus("daemon status copied (pretty json)");
            }
            catch (Exception ex)
            {
                SetStatus("copy failed: " + ex.Message);
            }
        }

        private async void DaemonStatusBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
                ShowDaemonStatus(await _services.Daemon.StatusTextAsync()));

        private async void DaemonHealthBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var (code, stdout, stderr) = await _services.Daemon
                    .RunVerbAsync("health", 12);
                SetStatus("health exit " + code + ": " +
                    (stdout != "" ? stdout : stderr));
            });

        private void ViewLogsBtn_Click(object sender, RoutedEventArgs e) =>
            _host.ShowLogs();

        private void OpenWpfLogBtn_Click(object sender, RoutedEventArgs e) =>
            OpenPath(_services.Log.FilePath);

        private void OpenDaemonLogBtn_Click(object sender, RoutedEventArgs e) =>
            OpenPath(Path.Combine(_services.Config.CacheDir, "laplaya-daemon.log"));

        private void OpenConfigFolderBtn_Click(object sender, RoutedEventArgs e) =>
            OpenPath(_services.Ini.BaseDir);

        private void OpenPath(string path)
        {
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path))
                {
                    SetStatus("not found yet: " + path);
                    return;
                }
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                _services.Log.Error("opening " + path, ex);
                SetStatus("could not open " + path + ": " + ex.Message);
            }
        }

        // ---- updates ----

        private UpdateInfo? _pendingUpdate;

        private async void CheckUpdateBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                CheckUpdateBtn.IsEnabled = false;
                try
                {
                    if (!_services.Update.Enabled)
                    {
                        UpdateStatusText.Text =
                            UpdateService.DisabledReason +
                            ". current: " +
                            _services.Update.CurrentDescribe;
                        return;
                    }
                    UpdateStatusText.Text = "checking… current: " +
                        _services.Update.CurrentDescribe;
                    var info = await _services.Update.CheckAsync();
                    if (info == null)
                    {
                        UpdateStatusText.Text =
                            "no release info (offline, or edge release " +
                            "not published yet). current: " +
                            _services.Update.CurrentDescribe;
                        return;
                    }
                    if (UpdateMath.IsNewer(UpdateService.CurrentBuild, info))
                    {
                        _pendingUpdate = info;
                        ApplyUpdateBtn.IsEnabled = true;
                        ApplyUpdateBtn.Content =
                            "update to build " + info.Build + " + restart";
                        UpdateStatusText.Text = "update available: " +
                            info.Describe() + " (current: " +
                            _services.Update.CurrentDescribe + ")";
                    }
                    else
                    {
                        _pendingUpdate = null;
                        ApplyUpdateBtn.IsEnabled = false;
                        UpdateStatusText.Text = "up to date: " +
                            _services.Update.CurrentDescribe +
                            " (latest " + info.Describe() + ")";
                    }
                }
                finally { CheckUpdateBtn.IsEnabled = true; }
            });

        private async void ApplyUpdateBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                if (_pendingUpdate == null) return;
                ApplyUpdateBtn.IsEnabled = false;
                CheckUpdateBtn.IsEnabled = false;
                var error = await _services.Update.DownloadAndApplyAsync(
                    _pendingUpdate,
                    msg => Dispatcher.InvokeAsync(() =>
                    {
                        UpdateStatusText.Text = msg;
                        SetStatus(msg);
                    }));
                if (error != "")
                {
                    UpdateStatusText.Text = error;
                    SetStatus(error);
                    ApplyUpdateBtn.IsEnabled = true;
                    CheckUpdateBtn.IsEnabled = true;
                    return;
                }
                SetStatus("restarting into the new build…");
                _host.Quit(); // staged updater swaps + relaunches
            });

        // ---- hotkeys ----

        private void BuildHotkeyRows()
        {
            foreach (var def in _host.Registry.BindableDefs())
            {
                var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                grid.ColumnDefinitions.Add(new ColumnDefinition
                    { Width = new GridLength(250) });
                grid.ColumnDefinitions.Add(new ColumnDefinition
                    { Width = new GridLength(1, GridUnitType.Star) });
                var label = new TextBlock
                {
                    Text = def.Label + "  [" + def.Slug + "]",
                    Style = (Style)FindResource("MutedText"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                var slug = def.Slug;
                var display = new TextBlock
                {
                    Style = (Style)FindResource("BaseText"),
                    FontFamily = (FontFamily)FindResource("FontMono"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                var border = new Border
                {
                    Background = (Brush)FindResource("Panel2"),
                    BorderBrush = (Brush)FindResource("Line"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 5, 8, 5),
                    Cursor = Cursors.Hand,
                    Child = display,
                    ToolTip = (def.Display == ""
                        ? "unbound by default. "
                        : "default: " + def.Display + ". ") +
                        "click, then press the actual keys: chord, " +
                        "modifier-only (win+alt), or double-tap " +
                        "(tap alt twice). esc or click outside " +
                        "cancels, backspace clears the override",
                };
                border.MouseLeftButtonDown += (_, e) =>
                {
                    if (_captureSlug == slug) CancelCapture();
                    else StartCapture(slug);
                    e.Handled = true;
                };
                Grid.SetColumn(border, 1);
                grid.Children.Add(label);
                grid.Children.Add(border);
                HotkeysPanel.Children.Add(grid);
                _hotkeyDisplays[def.Slug] = display;
                _hotkeyBorders[def.Slug] = border;
                _hotkeySpecs[def.Slug] = "";
            }
        }

        private void SetHotkeySpec(string slug, string spec)
        {
            _hotkeySpecs[slug] = spec;
            if (_hotkeyDisplays.TryGetValue(slug, out var display))
                display.Text = spec == "" ? "(unbound)" : spec;
        }

        private void RefreshHotkeyRows(AppConfig cfg)
        {
            var registry = _host.Registry;
            var resolved = registry.ResolveBinds(cfg.KeybindOverrides);
            foreach (var def in registry.BindableDefs())
                SetHotkeySpec(def.Slug, "");
            foreach (var bind in resolved.Binds)
                SetHotkeySpec(bind.Slug, bind.Display);
            DoubleTapMsBox.Text = cfg.DoubleTapMs.ToString(
                CultureInfo.InvariantCulture);
        }

        // ---- keybind capture ----

        private void StartCapture(string slug)
        {
            if (_capture != null) CancelCapture();
            var display = _hotkeyDisplays[slug];
            _captureSlug = slug;
            _captureOriginal = _hotkeySpecs[slug];
            int windowMs = int.TryParse(DoubleTapMsBox.Text.Trim(),
                    out var ms)
                ? ms : DoubleTapDetector.DefaultWindowMs;
            _capture = new KeyCaptureSession(windowMs);
            _host.SuspendHotkeys();
            _hotkeyBorders[slug].BorderBrush =
                (Brush)FindResource("Accent");
            display.Text = _capture.Preview;
            SetStatus("capturing " + slug +
                ": press a chord, modifier-only combo, or " +
                "double-tap a key. esc cancels, backspace " +
                "clears the override. global hotkeys are " +
                "suspended while listening.");
            Focus();
            _captureTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(30),
            };
            _captureTimer.Tick += (_, _) =>
            {
                if (_capture == null) return;
                ApplyCaptureResult(
                    _capture.Tick(Environment.TickCount64));
            };
            _captureTimer.Start();
        }

        private void FeedCapture(KeyEventArgs e, bool isDown)
        {
            if (_capture == null) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk == 0) return;
            ApplyCaptureResult(_capture.Feed(
                vk, isDown, Environment.TickCount64));
        }

        private void ApplyCaptureResult(CaptureResult result)
        {
            if (_captureSlug == null) return;
            var slug = _captureSlug;
            var display = _hotkeyDisplays[slug];
            switch (result.Outcome)
            {
                case CaptureOutcome.Pending:
                    display.Text = result.Preview;
                    if (result.Note != "") SetStatus(result.Note);
                    break;
                case CaptureOutcome.Rejected:
                    display.Text = result.Preview;
                    SetStatus(result.Note);
                    break;
                case CaptureOutcome.Cancelled:
                    EndCapture(restoreOriginal: true);
                    SetStatus("capture cancelled; " + slug +
                        " unchanged");
                    break;
                case CaptureOutcome.Cleared:
                    EndCapture(restoreOriginal: false);
                    SetHotkeySpec(slug, "");
                    SetStatus(slug + " cleared (blank = " +
                        "default on save; unbound if it has no " +
                        "default). save + apply to take effect.");
                    break;
                case CaptureOutcome.Captured:
                    EndCapture(restoreOriginal: false);
                    SetHotkeySpec(slug, result.Spec);
                    var notes = new List<string>();
                    if (result.Note != "") notes.Add(result.Note);
                    notes.AddRange(CaptureConflicts.Check(
                        result.Spec, slug, OtherRowSpecs(slug)));
                    SetStatus(slug + " = " + result.Spec +
                        (notes.Count > 0
                            ? "\n" + string.Join("\n", notes)
                            : "") +
                        "\nsave + apply to take effect.");
                    break;
            }
        }

        private IEnumerable<(string, string)> OtherRowSpecs(
            string ownSlug)
        {
            foreach (var kv in _hotkeySpecs)
                if (kv.Key != ownSlug && kv.Value.Trim() != "")
                    yield return (kv.Key, kv.Value.Trim());
        }

        private bool IsCaptureControl(DependencyObject? source)
        {
            if (_captureSlug == null) return false;
            var border = _hotkeyBorders[_captureSlug];
            for (var node = source; node != null;
                 node = VisualAncestor.ParentOf(node))
                if (node == border) return true;
            return false;
        }

        private void CancelCapture()
        {
            if (_capture == null) return;
            var slug = _captureSlug;
            EndCapture(restoreOriginal: true);
            SetStatus("capture cancelled; " + slug + " unchanged");
        }

        private void EndCapture(bool restoreOriginal)
        {
            if (_captureSlug != null)
            {
                if (restoreOriginal)
                    SetHotkeySpec(_captureSlug, _captureOriginal);
                _hotkeyBorders[_captureSlug].BorderBrush =
                    (Brush)FindResource("Line");
            }
            _capture = null;
            _captureSlug = null;
            _captureTimer?.Stop();
            _captureTimer = null;
            _ = Guard(async () => await _host.ResumeHotkeysAsync());
        }

        private async void SaveHotkeysBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(SaveHotkeysAsync);

        private async Task SaveHotkeysAsync()
        {
            if (_capture != null) CancelCapture();
            var changes = new List<(string, string, string?)>();
            var errors = new List<string>();
            var effective = new List<(string, string)>();
            foreach (var def in _host.Registry.BindableDefs())
            {
                var text = _hotkeySpecs[def.Slug].Trim();
                var eff = text == "" ? def.Display : text;
                if (eff != "") effective.Add((def.Slug, eff));
                if (text == "" ||
                    string.Equals(text, def.Display, StringComparison.OrdinalIgnoreCase))
                {
                    changes.Add(("keybinds", def.Slug, null));
                    continue;
                }
                if (Keybinds.IsNarratorSpec(text))
                    errors.Add(def.Slug + ": \"" + text +
                        "\" is ctrl+win+enter (windows narrator), retired");
                else if (Keybinds.TryParse(text, out _, out _, out var normalized))
                    changes.Add(("keybinds", def.Slug, normalized));
                else
                    errors.Add(def.Slug + ": cannot parse \"" + text + "\"");
            }
            // exact duplicates block save (second registration
            // would be refused / duplicate double-tap dropped);
            // chord-vs-double overlap only warns, via rebind
            foreach (var (slug, spec) in effective)
                foreach (var note in CaptureConflicts.Check(
                             spec, slug, effective))
                    if (CaptureConflicts.IsExactDuplicate(note) &&
                        !errors.Contains(slug + ": " + note))
                        errors.Add(slug + ": " + note);
            var dtText = DoubleTapMsBox.Text.Trim();
            if (dtText == "" ||
                dtText == DoubleTapDetector.DefaultWindowMs
                    .ToString(CultureInfo.InvariantCulture))
                changes.Add(("keybinds", "double_tap_ms", null));
            else if (int.TryParse(dtText, out var dtMs) &&
                dtMs >= DoubleTapDetector.MinWindowMs &&
                dtMs <= DoubleTapDetector.MaxWindowMs)
                changes.Add(("keybinds", "double_tap_ms",
                    dtMs.ToString(CultureInfo.InvariantCulture)));
            else
                errors.Add("double_tap_ms: \"" + dtText +
                    "\" is not " + DoubleTapDetector.MinWindowMs +
                    "-" + DoubleTapDetector.MaxWindowMs);
            if (errors.Count > 0)
            {
                SetStatus("hotkeys not saved:\n" + string.Join("\n", errors));
                return;
            }
            var cfg = await _services.Ini.SetManyAsync(changes);
            RefreshHotkeyRows(cfg);
            var result = await _host.RebindHotkeysAsync();
            SetStatus("hotkeys saved. " + result);
        }

        private async void ResetHotkeysBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var changes = new List<(string, string, string?)>();
                foreach (var def in _host.Registry.BindableDefs())
                    changes.Add(("keybinds", def.Slug, null));
                changes.Add(("keybinds", "double_tap_ms", null));
                var cfg = await _services.Ini.SetManyAsync(changes);
                RefreshHotkeyRows(cfg);
                BuildBarButtonRows(cfg);
                var result = await _host.RebindHotkeysAsync();
                SetStatus("hotkeys reset to defaults. " + result);
            });

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private async Task Guard(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                _services.Log.Error("options action", ex);
                SetStatus("error: " + ex.Message);
                _host.ShowError(ex.Message);
            }
        }
    }
}
