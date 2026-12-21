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
        private bool _focusAuth;
        private bool _focusFonts;
        private bool _focusDebug;
        private bool _focusPet;
        private bool _debugLoaded;
        private bool _loading = true;
        // daemon-status entry point asked to land on the
        // status expander; consumed after the async status
        // fetch populates the tree (height settles), not
        // synchronously before layout (oz dec 18 15:04
        // cst: BringIntoView on the debug heading did not
        // actually scroll to the daemon status).
        private bool _scrollToDaemonStatusPending;
        private bool _daemonStatusLoaded;

        public OptionsWindow(AppServices services, IAppHost host, bool focusAuth = false, bool focusFonts = false, bool focusDebug = false, bool focusPet = false)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            // inner capped panes (bar buttons, all settings,
            // daemon tree, keybinds) must not eat the wheel
            // at their boundaries (oz dec 19 2026)
            NestedWheel.Attach(OptionsScroll);
            _services = services;
            _host = host;
            _focusAuth = focusAuth;
            _focusFonts = focusFonts;
            _focusDebug = focusDebug;
            _focusPet = focusPet;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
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
            Loaded += async (_, _) => await Guard(() => LoadAsync());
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
                ThemeCombo.Items.Clear();
                foreach (var t in Laplaya.Core.Hub
                             .ThemeCatalogue.All)
                    ThemeCombo.Items.Add(t.Id);
                ThemeCombo.SelectedItem =
                    LaplayaWpf.Services.ThemeService
                        .CurrentId;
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
                DoubleTapMsBox.Text = cfg.DoubleTapMs.ToString(CultureInfo.InvariantCulture);
                BuildBarButtonRows(cfg);
                BuildFontSelectors(cfg);
                // debug hidden unless requested (oz dec
                // 16 23:37 cst); palette hub.debug opens
                // expanded for this visit only
                ShowDebugCheck.IsChecked =
                    cfg.ShowDebug || _focusDebug;
                ApplyDebugVisibility();
                BuildAllSettings();
                RefreshModules();
            }
            finally { _loading = false; }

            if (_focusAuth) PasscodeBox.Focus();
            if (_focusFonts)
            {
                FontsHeading.BringIntoView();
                BodyFontCombo.Focus();
            }
            if (_focusDebug)
            {
                DaemonStatusExpander.IsExpanded = true;
                _scrollToDaemonStatusPending =
                    !_daemonStatusLoaded;
                ScrollToDaemonStatus();
            }
            if (_focusPet) FocusPetGroup();
            if (ShowDebugCheck.IsChecked == true)
                LoadDebugInfo();
        }

        // refocus the live window on another section
        // (daemon status / fonts / auth entry points):
        // in place, never kill+recreate (oz dec 18 2026
        // 14:56 cst). debug expands for this visit only,
        // same as the ctor path -- the _loading guard
        // keeps the checkbox handler from persisting
        // show_debug to ini.
        public void FocusSection(bool focusAuth,
            bool focusFonts, bool focusDebug,
            bool focusPet = false)
        {
            _focusAuth = focusAuth;
            _focusFonts = focusFonts;
            _focusDebug = focusDebug;
            _focusPet = focusPet;
            if (_focusDebug)
            {
                bool wasLoading = _loading;
                _loading = true;
                try { ShowDebugCheck.IsChecked = true; }
                finally { _loading = wasLoading; }
                ApplyDebugVisibility();
                DaemonStatusExpander.IsExpanded = true;
                _scrollToDaemonStatusPending =
                    !_daemonStatusLoaded;
                LoadDebugInfo();
                ScrollToDaemonStatus();
            }
            if (_focusFonts)
            {
                FontsHeading.BringIntoView();
                BodyFontCombo.Focus();
            }
            if (_focusAuth) PasscodeBox.Focus();
            // pet group lives inside all-settings; if the
            // async load has not built it yet, LoadAsync
            // consumes _focusPet after BuildAllSettings
            if (_focusPet && _allSettingsBuilt)
                FocusPetGroup();
        }

        // pet settings entry (oz dec 19 13:57 cst: palette
        // pet.settings opened plain options, pet group
        // collapsed/buried in all-settings, looked like
        // nothing happened): expand all-settings + pet
        // group, clear any search filter hiding rows,
        // scroll both panes post-layout so the pet
        // heading lands at the top of the inner pane.
        private void FocusPetGroup()
        {
            if (AllSettingsSearchBox.Text != "")
                AllSettingsSearchBox.Text = "";
            AllSettingsExpander.IsExpanded = true;
            if (_petGroupExpander != null)
                _petGroupExpander.IsExpanded = true;
            Dispatcher.BeginInvoke(
                DispatcherPriority.Loaded, new Action(() =>
            {
                if (!IsLoaded) return;
                UpdateLayout();
                var outer = AllSettingsExpander
                    .TransformToAncestor(OptionsContent)
                    .Transform(new Point(0, 0));
                OptionsScroll.ScrollToVerticalOffset(
                    Math.Max(0, outer.Y - 8));
                if (_petGroupExpander != null &&
                    _petGroupExpander.IsVisible)
                {
                    var inner = _petGroupExpander
                        .TransformToAncestor(
                            AllSettingsPanel)
                        .Transform(new Point(0, 0));
                    AllSettingsScroll
                        .ScrollToVerticalOffset(
                            Math.Max(0, inner.Y - 8));
                }
            }));
        }

        // explicit post-layout scroll: expand first, wait
        // for the dispatcher to lay out the expanded
        // debug panel, then set the outer scroll offset
        // so the daemon status expander sits at the top.
        // BringIntoView alone requested only minimal
        // visibility of the heading, before the async
        // status tree had even populated.
        private void ScrollToDaemonStatus()
        {
            Dispatcher.BeginInvoke(
                DispatcherPriority.Loaded, new Action(() =>
            {
                if (!IsLoaded ||
                    !DaemonStatusExpander.IsVisible) return;
                UpdateLayout();
                var origin = DaemonStatusExpander
                    .TransformToAncestor(OptionsContent)
                    .Transform(new Point(0, 0));
                OptionsScroll.ScrollToVerticalOffset(
                    Math.Max(0, origin.Y - 8));
            }));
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

        private async void ThemeCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading ||
                ThemeCombo.SelectedItem is not string id)
                return;
            await Guard(async () =>
            {
                await _host.ApplyThemeAsync(id, null);
                SetStatus("theme " + id +
                    " applied + saved");
            });
        }

        private void ThemePickerBtn_Click(object sender,
            RoutedEventArgs e) => _host.ShowThemePicker();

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
            _daemonStatusLoaded = true;
            DaemonStatusTree.ItemsSource = JsonView.Filter(
                JsonView.Sections(status), DaemonSearchBox.Text);
            DaemonStatusRawBox.Text = status;
            if (_scrollToDaemonStatusPending)
            {
                _scrollToDaemonStatusPending = false;
                ScrollToDaemonStatus();
            }
        }

        private void DaemonRawToggle_Changed(
            object sender, RoutedEventArgs e)
        {
            bool raw = DaemonRawToggle.IsChecked == true;
            DaemonStatusTree.Visibility = raw
                ? Visibility.Collapsed : Visibility.Visible;
            DaemonStatusRawBox.Visibility = raw
                ? Visibility.Visible : Visibility.Collapsed;
            DaemonSearchBox.IsEnabled = !raw;
            if (raw) DaemonStatusRawBox.Text = _daemonStatusRaw;
        }

        private void DaemonExpandAllBtn_Click(
            object sender, RoutedEventArgs e) =>
            SetDaemonTreeExpanded(true);

        private void DaemonCollapseBtn_Click(
            object sender, RoutedEventArgs e) =>
            SetDaemonTreeExpanded(false);

        private void SetDaemonTreeExpanded(bool expanded)
        {
            if (_daemonStatusRaw == "") return;
            DaemonStatusTree.ItemsSource = JsonView.SetExpanded(
                JsonView.Filter(
                    JsonView.Sections(_daemonStatusRaw),
                    DaemonSearchBox.Text),
                expanded);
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
            {
                DaemonStatusExpander.IsExpanded = true;
                _scrollToDaemonStatusPending = true;
                ShowDaemonStatus(await _services.Daemon.StatusTextAsync());
            });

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
                    if (UpdateMath.IsNewer(UpdateService.CurrentSnapshot, info) ||
                        info.ModuleChannelUpdateAvailable)
                    {
                        _pendingUpdate = info;
                        ApplyUpdateBtn.IsEnabled = true;
                        ApplyUpdateBtn.Content =
                            UpdateMath.IsNewer(
                                UpdateService.CurrentSnapshot, info)
                            ? "update to snapshot " + info.Build +
                              " + restart"
                            : "apply module channel update " +
                              "(no restart)";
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
                var result = await _services.Update.DownloadAndApplyAsync(
                    _pendingUpdate,
                    msg =>
                    {
                        _host.ShowUpdateProgress(msg);
                        Dispatcher.InvokeAsync(() =>
                        {
                            UpdateStatusText.Text = msg;
                            SetStatus(msg);
                        });
                    });
                _host.ClearUpdateProgress();
                if (result.Error != "")
                {
                    UpdateStatusText.Text = result.Error;
                    SetStatus(result.Error);
                    ApplyUpdateBtn.IsEnabled = true;
                    CheckUpdateBtn.IsEnabled = true;
                    return;
                }
                if (!result.QuitShell)
                {
                    // selective apply landed in this shell
                    UpdateStatusText.Text = result.Detail;
                    SetStatus(result.Detail);
                    ApplyUpdateBtn.IsEnabled = true;
                    CheckUpdateBtn.IsEnabled = true;
                    return;
                }
                SetStatus("restarting into the new build…");
                _host.Quit(); // staged updater swaps + relaunches
            });

        // ---- keybinds (palette-owned, oz dec 18 2026) ----

        private void OpenPaletteBtn_Click(object sender,
            RoutedEventArgs e) => _host.ShowPalette();

        private async void SaveDoubleTapBtn_Click(object sender,
            RoutedEventArgs e) => await Guard(async () =>
            {
                var text = DoubleTapMsBox.Text.Trim();
                string? value;
                if (text == "" || text == DoubleTapDetector
                        .DefaultWindowMs.ToString(
                            CultureInfo.InvariantCulture))
                    value = null;
                else if (int.TryParse(text, out var ms) &&
                    ms >= DoubleTapDetector.MinWindowMs &&
                    ms <= DoubleTapDetector.MaxWindowMs)
                    value = ms.ToString(CultureInfo.InvariantCulture);
                else
                {
                    SetStatus("double_tap_ms: \"" + text +
                        "\" is not " +
                        DoubleTapDetector.MinWindowMs + "-" +
                        DoubleTapDetector.MaxWindowMs);
                    return;
                }
                await _services.Ini.SetManyAsync(new[]
                    { ("keybinds", "double_tap_ms", value) });
                SetStatus("double-tap window saved. " +
                    await _host.RebindHotkeysAsync());
            });

        private async void ResetHotkeysBtn_Click(object sender,
            RoutedEventArgs e) => await Guard(async () =>
            {
                var changes = new List<(string, string, string?)>();
                foreach (var def in _host.Registry.BindableDefs())
                    changes.Add(("keybinds", def.Slug, null));
                changes.Add(("keybinds", "double_tap_ms", null));
                var cfg = await _services.Ini.SetManyAsync(changes);
                DoubleTapMsBox.Text = cfg.DoubleTapMs.ToString(
                    CultureInfo.InvariantCulture);
                BuildBarButtonRows(cfg);
                SetStatus("keybinds reset to defaults. " +
                    await _host.RebindHotkeysAsync());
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
