using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core;
using Laplaya.Core.Hub;

namespace CasuDeck.LaOptions
{
    // options window (oz dec 16 2026; la.options
    // module dec 20 17:55 cst continue
    // extractions, sequence after la.prompt):
    // connection/auth, bar anchor/theme/accent/
    // appbar/strip, bar buttons enabled/disabled
    // expanders, fonts, all-settings registry
    // (bool/int/double/enum/text/secret, grouped
    // expanders + search, SettingRow slider/value/
    // reset badges), audio, daemon/debug (hidden
    // unless requested), modules debug expandable
    // reload/rollback, updates, keybinds double-
    // tap. every handler is async + guarded:
    // network/file/process work happens shell-side
    // behind the v8 seam, the dialogue never
    // freezes. secrets are write-only here:
    // passcode + secret rows are cleared before
    // the seam call / on save, never captured in
    // snapshot/restore, never logged.
    public partial class OptionsWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly Action _stateChanged;
        private OptionsSnapshot _snapshot =
            new OptionsSnapshot();
        private bool _focusAuth;
        private bool _focusFonts;
        private bool _focusDebug;
        private bool _focusPet;
        private bool _debugLoaded;
        private bool _loading = true;
        private bool _everShown;
        private bool _closed;
        private bool _drained;
        // daemon-status entry point asked to land on
        // the status expander; consumed after the
        // async status fetch populates the tree
        // (height settles), not synchronously before
        // layout (oz dec 18 15:04 cst).
        private bool _scrollToDaemonStatusPending;
        private bool _daemonStatusLoaded;
        // swap/restart restore state, applied after
        // the async snapshot load builds the surface
        private OptionsWindowState? _pendingRestore;

        public OptionsWindow(IModuleHostContext host,
            Action stateChanged,
            bool focusAuth = false,
            bool focusFonts = false,
            bool focusDebug = false,
            bool focusPet = false)
        {
            _host = host;
            _stateChanged = stateChanged;
            LoadLooseXaml();
            _host.AttachWindowDrag(this);
            // inner capped panes (bar buttons, all
            // settings, daemon tree, keybinds) must
            // not eat the wheel at their boundaries
            // (oz dec 19 2026)
            NestedWheel.Attach(OptionsScroll);
            _focusAuth = focusAuth;
            _focusFonts = focusFonts;
            _focusDebug = focusDebug;
            _focusPet = focusPet;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState ==
                    MouseButtonState.Pressed)
                    DragMove();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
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
            // restore-state capture hooks: expanded/
            // search/scroll changes persist debounced
            // module-side (secret fields never ride)
            foreach (var expander in new[]
                     {
                         AllSettingsExpander,
                         DisabledBarExpander,
                         DaemonStatusExpander,
                         ModulesExpander,
                         KeybindsExpander,
                     })
            {
                expander.Expanded += (_, _) =>
                    _stateChanged();
                expander.Collapsed += (_, _) =>
                    _stateChanged();
            }
            OptionsScroll.ScrollChanged += (_, _) =>
                _stateChanged();
            AllSettingsScroll.ScrollChanged +=
                (_, _) => _stateChanged();
            Loaded += async (_, _) =>
            {
                _everShown = true;
                await Guard(LoadAsync);
            };
            Closed += (_, _) =>
            {
                _closed = true;
                PasscodeBox.Clear();
                ClearSecretBoxes();
                _stateChanged();
            };
        }

        internal bool IsOpen => IsVisible && !_closed;
        internal OptionsFocus CurrentFocus =>
            _focusAuth ? OptionsFocus.Auth
            : _focusFonts ? OptionsFocus.Fonts
            : _focusDebug ? OptionsFocus.Debug
            : _focusPet ? OptionsFocus.Pet
            : OptionsFocus.None;

        private async Task LoadAsync()
        {
            _loading = true;
            try
            {
                _snapshot = await _host
                    .GetOptionsSnapshotAsync();
                ApplySnapshot(_snapshot);
                BuildBarButtonRows(_snapshot);
                BuildFontSelectors(_snapshot);
                // debug hidden unless requested (oz
                // dec 16 23:37 cst); palette hub.debug
                // opens expanded for this visit only
                ShowDebugCheck.IsChecked =
                    _snapshot.ShowDebug || _focusDebug;
                ApplyDebugVisibility();
                BuildAllSettings();
                RefreshModules();
            }
            finally { _loading = false; }

            if (_pendingRestore != null)
            {
                var restore = _pendingRestore;
                _pendingRestore = null;
                ApplyRestoreState(restore);
                return;
            }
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

        private void ApplySnapshot(
            OptionsSnapshot snapshot)
        {
            ApiBaseLabel.Text = "api base url (blank = " +
                ConfigResolver.DefaultApi + ")";
            // blank raw = derived default; showing
            // blank read as "not connected" (oz dec
            // 26 2026) -- show the resolved value,
            // saving it persists the same endpoint
            ApiBaseBox.Text = snapshot.ApiBaseRaw != ""
                ? snapshot.ApiBaseRaw
                : snapshot.ResolvedApi;
            PlayerBaseBox.Text =
                snapshot.PlayerBaseRaw != ""
                    ? snapshot.PlayerBaseRaw
                    : snapshot.ResolvedWeb;
            ResolvedApiText.Text =
                "api: " + snapshot.ResolvedApi;
            AnchorCombo.SelectedItem = snapshot.Anchor;
            AppbarCheck.IsChecked = snapshot.AppbarOn;
            StripWidthBox.Text = snapshot.StripWidth
                .ToString("0",
                    CultureInfo.InvariantCulture);
            AccentBox.Text = snapshot.Accent;
            ThemeCombo.Items.Clear();
            foreach (var id in snapshot.ThemeIds)
                ThemeCombo.Items.Add(id);
            ThemeCombo.SelectedItem =
                snapshot.CurrentThemeId;
            AlwaysOnTopCheck.IsChecked =
                snapshot.AlwaysOnTop;
            FadeCheck.IsChecked = snapshot.Fade;
            CrossfadeCheck.IsChecked =
                snapshot.CrossfadeOn;
            CrossfadeSecsSlider.Value =
                snapshot.CrossfadeSecs;
            CrossfadeSecsText.Text = snapshot
                .CrossfadeSecs.ToString("0.0",
                    CultureInfo.InvariantCulture);
            EqOnCheck.IsChecked = snapshot.EqOn;
            DaemonPathText.Text =
                "daemon: " + snapshot.DaemonPath;
            UpdateStatusText.Text =
                snapshot.UpdateStatusText;
            ConfigPathText.Text =
                "config: " + snapshot.ConfigPath;
            UpdateAuthStatus(snapshot.TokenStored,
                snapshot.ResolvedApi);
            DoubleTapMsBox.Text = snapshot.DoubleTapMs
                .ToString(CultureInfo.InvariantCulture);
        }

        // refocus the live window on another section
        // (daemon status / fonts / auth entry
        // points): in place, never kill+recreate
        // (oz dec 18 2026 14:56 cst). debug expands
        // for this visit only, same as the ctor
        // path -- the _loading guard keeps the
        // checkbox handler from persisting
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
            // pet group lives inside all-settings; if
            // the async load has not built it yet,
            // LoadAsync consumes _focusPet after
            // BuildAllSettings
            if (_focusPet && _allSettingsBuilt)
                FocusPetGroup();
            _stateChanged();
        }

        // pet settings entry (oz dec 19 13:57 cst:
        // palette pet.settings opened plain options,
        // pet group collapsed/buried in all-settings,
        // looked like nothing happened): expand
        // all-settings + pet group, clear any search
        // filter hiding rows, scroll both panes
        // post-layout so the pet heading lands at
        // the top of the inner pane.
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

        // explicit post-layout scroll: expand first,
        // wait for layout, then set the outer scroll
        // offset so the daemon status expander sits
        // at the top. BringIntoView alone requested
        // only minimal visibility of the heading,
        // before the async status tree populated.
        private void ScrollToDaemonStatus()
        {
            Dispatcher.BeginInvoke(
                DispatcherPriority.Loaded, new Action(() =>
            {
                if (!IsLoaded ||
                    !DaemonStatusExpander.IsVisible)
                    return;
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
                await _host.SetIniValuesAsync(new[]
                {
                    new ModuleIniWrite
                    {
                        Section = "ui",
                        Key = "show_debug",
                        Value =
                            ShowDebugCheck.IsChecked ==
                                true
                                ? "true" : null,
                    },
                });
                _stateChanged();
            });
        }

        // daemon-reported facts, fetched only when
        // the debug section is actually shown
        private void LoadDebugInfo()
        {
            if (_debugLoaded) return;
            _debugLoaded = true;
            _ = Task.Run(async () =>
            {
                var result = await _host
                    .OptionsDaemonAsync("debug-info");
                await Dispatcher.InvokeAsync(() =>
                {
                    if (result.ConfigPath != "")
                        ConfigPathText.Text =
                            result.ConfigPath;
                    ShowDaemonStatus(
                        result.StatusText);
                });
            });
        }

        private void UpdateAuthStatus(bool tokenStored,
            string api)
        {
            AuthStatusText.Text = !tokenStored
                ? "no token stored. paste the " +
                  "passcode or use passkey to " +
                  "authenticate against " + api +
                  "/auth"
                : "token stored in ini [auth] (api " +
                  api + ")";
        }

        private void SetStatus(string text) =>
            StatusText.Text = text;

        private void ApplyResult(OptionsResult result)
        {
            if (result.ResolvedApi != "")
                ResolvedApiText.Text =
                    "api: " + result.ResolvedApi;
            if (result.TokenStored.HasValue)
                UpdateAuthStatus(
                    result.TokenStored.Value,
                    result.ResolvedApi != ""
                        ? result.ResolvedApi
                        : _snapshot.ResolvedApi);
            if (result.Status != "")
                SetStatus(result.Status);
            if (result.Error != "")
                _host.ShowError(result.Error);
        }

        // ---- connection / auth ----

        private async void SaveConnectionBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var result = await _host
                    .SaveOptionsConnectionAsync(
                        ApiBaseBox.Text.Trim(),
                        PlayerBaseBox.Text.Trim());
                ApplyResult(result);
            });

        private async void AuthBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(AuthenticateAsync);

        private async void PasskeyAuthBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(AuthenticatePasskeyAsync);

        private async Task AuthenticatePasskeyAsync()
        {
            PasskeyAuthBtn.IsEnabled = false;
            try
            {
                SetStatus("passkey auth…");
                var hwnd = new WindowInteropHelper(
                    this).Handle;
                var result = await _host
                    .AuthenticateOptionsAsync(
                        ApiBaseBox.Text.Trim(),
                        PlayerBaseBox.Text.Trim(),
                        passcode: null,
                        usePasskey: true, hwnd);
                ApplyResult(result);
            }
            finally
            {
                PasskeyAuthBtn.IsEnabled = true;
            }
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
                var result = await _host
                    .AuthenticateOptionsAsync(
                        ApiBaseBox.Text.Trim(),
                        PlayerBaseBox.Text.Trim(),
                        passcode, usePasskey: false,
                        IntPtr.Zero);
                ApplyResult(result);
            }
            finally { AuthBtn.IsEnabled = true; }
        }

        private async void ResetTokenBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var result = await _host
                    .ResetOptionsTokenAsync();
                ApplyResult(result);
            });

        // ---- bar ----

        private async void AnchorCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            if (AnchorCombo.SelectedItem is string anchor)
                await Guard(async () =>
                {
                    var result = await _host
                        .ApplyOptionsAnchorAsync(anchor);
                    ApplyResult(result);
                    if (result.Snapshot != null)
                    {
                        _snapshot = result.Snapshot;
                        // horizontal anchor exits
                        // appbar mode; sync box
                        _loading = true;
                        try
                        {
                            AppbarCheck.IsChecked =
                                _snapshot.AppbarOn;
                        }
                        finally { _loading = false; }
                    }
                });
        }

        private async void AppbarCheck_Changed(
            object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            await Guard(async () =>
            {
                var result = await _host
                    .ApplyOptionsAppbarAsync(
                        AppbarCheck.IsChecked == true);
                ApplyResult(result);
                if (result.Snapshot != null)
                {
                    _snapshot = result.Snapshot;
                    _loading = true;
                    try
                    {
                        AnchorCombo.SelectedItem =
                            _snapshot.Anchor;
                    }
                    finally { _loading = false; }
                }
            });
        }

        private async void ApplyStripWidthBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                if (!double.TryParse(
                        StripWidthBox.Text.Trim(),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var width))
                {
                    SetStatus(
                        "strip width must be a " +
                        "number (64-240)");
                    return;
                }
                width = AnchorMath
                    .ClampStripWidth(width);
                StripWidthBox.Text = width.ToString(
                    "0", CultureInfo.InvariantCulture);
                await _host.SetIniValuesAsync(new[]
                {
                    new ModuleIniWrite
                    {
                        Section = "ui",
                        Key = "strip_width",
                        Value = width.ToString("0",
                            CultureInfo
                                .InvariantCulture),
                    },
                });
                var result = await _host
                    .ApplyOptionsAnchorAsync(
                        _snapshot.Anchor);
                ApplyResult(result);
                SetStatus("strip width " +
                    width.ToString("0",
                        CultureInfo.InvariantCulture) +
                    " applied + saved");
            });

        private async void ThemeCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading ||
                ThemeCombo.SelectedItem is not string id)
                return;
            await Guard(async () =>
            {
                var result = await _host
                    .ApplyOptionsThemeAsync(id);
                ApplyResult(result);
            });
        }

        private void ThemePickerBtn_Click(
            object sender, RoutedEventArgs e) =>
            _host.ShowOptionsThemePicker();

        private async void ApplyAccentBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var result = await _host
                    .ApplyOptionsAccentAsync(
                        AccentBox.Text.Trim());
                ApplyResult(result);
            });

        private async void UiCheck_Changed(
            object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            await Guard(async () =>
            {
                await _host.SetIniValuesAsync(new[]
                {
                    new ModuleIniWrite
                    {
                        Section = "ui",
                        Key = "always_on_top",
                        Value =
                            AlwaysOnTopCheck.IsChecked ==
                                true ? "1" : "0",
                    },
                    new ModuleIniWrite
                    {
                        Section = "ui",
                        Key = "fade",
                        Value = FadeCheck.IsChecked ==
                                true ? "1" : "0",
                    },
                });
                _host.RefreshOptionsFromConfig();
            });
        }

        // ---- audio ----

        private void CrossfadeSecsSlider_ValueChanged(
            object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            CrossfadeSecsText.Text =
                CrossfadeSecsSlider.Value.ToString(
                    "0.0",
                    CultureInfo.InvariantCulture);
        }

        private async void ApplyAudioBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var result = await _host
                    .ApplyOptionsAudioAsync(
                        CrossfadeCheck.IsChecked == true,
                        CrossfadeSecsSlider.Value,
                        EqOnCheck.IsChecked == true);
                ApplyResult(result);
            });

        // ---- daemon ----

        private async Task DaemonActionAsync(
            string action)
        {
            SetStatus(action switch
            {
                "start" => "starting daemon…",
                "stop" => "stopping daemon…",
                "restart" => "restarting daemon…",
                _ => StatusText.Text,
            });
            var result = await _host
                .OptionsDaemonAsync(action);
            if (result.StatusText != "" ||
                action != "health")
                ShowDaemonStatus(result.StatusText);
            if (result.Status != "")
                SetStatus(result.Status);
        }

        private async void DaemonStartBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(() =>
                DaemonActionAsync("start"));

        private async void DaemonStopBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(() =>
                DaemonActionAsync("stop"));

        private async void DaemonRestartBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(() =>
                DaemonActionAsync("restart"));

        private string _daemonStatusRaw = "";

        internal void ShowDaemonStatus(string status)
        {
            _daemonStatusRaw = status;
            _daemonStatusLoaded = true;
            DaemonStatusTree.ItemsSource = JsonView
                .Filter(JsonView.Sections(status),
                    DaemonSearchBox.Text);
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
                ? Visibility.Collapsed
                : Visibility.Visible;
            DaemonStatusRawBox.Visibility = raw
                ? Visibility.Visible
                : Visibility.Collapsed;
            DaemonSearchBox.IsEnabled = !raw;
            if (raw)
                DaemonStatusRawBox.Text =
                    _daemonStatusRaw;
            _stateChanged();
        }

        private void DaemonExpandAllBtn_Click(
            object sender, RoutedEventArgs e) =>
            SetDaemonTreeExpanded(true);

        private void DaemonCollapseBtn_Click(
            object sender, RoutedEventArgs e) =>
            SetDaemonTreeExpanded(false);

        private void SetDaemonTreeExpanded(
            bool expanded)
        {
            if (_daemonStatusRaw == "") return;
            DaemonStatusTree.ItemsSource = JsonView
                .SetExpanded(
                    JsonView.Filter(
                        JsonView.Sections(
                            _daemonStatusRaw),
                        DaemonSearchBox.Text),
                    expanded);
        }

        private void DaemonSearchBox_TextChanged(
            object sender, TextChangedEventArgs e)
        {
            if (_daemonStatusRaw != "")
                DaemonStatusTree.ItemsSource = JsonView
                    .Filter(
                        JsonView.Sections(
                            _daemonStatusRaw),
                        DaemonSearchBox.Text);
            _stateChanged();
        }

        private void DaemonCopyBtn_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(
                    JsonView.Pretty(_daemonStatusRaw));
                SetStatus(
                    "daemon status copied (pretty json)");
            }
            catch (Exception ex)
            {
                SetStatus("copy failed: " + ex.Message);
            }
        }

        private async void DaemonStatusBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                DaemonStatusExpander.IsExpanded = true;
                _scrollToDaemonStatusPending = true;
                var result = await _host
                    .OptionsDaemonAsync("status");
                ShowDaemonStatus(result.StatusText);
            });

        private async void DaemonHealthBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(() =>
                DaemonActionAsync("health"));

        private void ViewLogsBtn_Click(
            object sender, RoutedEventArgs e) =>
            _host.ShowOptionsLogs();

        private void OpenWpfLogBtn_Click(
            object sender, RoutedEventArgs e) =>
            OpenPath("wpf-log");

        private void OpenDaemonLogBtn_Click(
            object sender, RoutedEventArgs e) =>
            OpenPath("daemon-log");

        private void OpenConfigFolderBtn_Click(
            object sender, RoutedEventArgs e) =>
            OpenPath("config-folder");

        private void OpenPath(string kind)
        {
            var status = _host.OpenOptionsPath(kind);
            if (status != "") SetStatus(status);
        }

        // ---- updates ----

        private async void CheckUpdateBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                CheckUpdateBtn.IsEnabled = false;
                try
                {
                    UpdateStatusText.Text =
                        "checking… current: " +
                        _snapshot.CurrentDescribe;
                    var check = await _host
                        .CheckOptionsUpdateAsync();
                    UpdateStatusText.Text = check.Status;
                    ApplyUpdateBtn.IsEnabled =
                        check.CanApply;
                    if (check.CanApply &&
                        check.ApplyLabel != "")
                        ApplyUpdateBtn.Content =
                            check.ApplyLabel;
                }
                finally
                {
                    CheckUpdateBtn.IsEnabled = true;
                }
            });

        private async void ApplyUpdateBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                ApplyUpdateBtn.IsEnabled = false;
                CheckUpdateBtn.IsEnabled = false;
                // progress is polled shell-side state,
                // never a module callback the shell
                // holds across drain
                var poll = new DispatcherTimer
                {
                    Interval =
                        TimeSpan.FromMilliseconds(500),
                };
                poll.Tick += (_, _) =>
                {
                    var progress =
                        _host.OptionsUpdateProgress;
                    if (progress != "")
                    {
                        UpdateStatusText.Text = progress;
                        SetStatus(progress);
                    }
                };
                poll.Start();
                OptionsUpdateApply result;
                try
                {
                    result = await _host
                        .ApplyOptionsUpdateAsync();
                }
                finally { poll.Stop(); }
                if (result.Error != "")
                {
                    UpdateStatusText.Text = result.Error;
                    SetStatus(result.Error);
                    ApplyUpdateBtn.IsEnabled = true;
                    CheckUpdateBtn.IsEnabled = true;
                    return;
                }
                UpdateStatusText.Text = result.Status;
                SetStatus(result.Status);
                if (!result.QuitShell)
                {
                    // selective apply landed in this
                    // shell; a shell snapshot step may
                    // still be pending explicitly
                    if (result.NextApplyLabel != "")
                        ApplyUpdateBtn.Content =
                            result.NextApplyLabel;
                    ApplyUpdateBtn.IsEnabled =
                        result.NextApplyLabel != "";
                    CheckUpdateBtn.IsEnabled = true;
                    return;
                }
                _host.QuitOptionsShell();
            });

        // ---- keybinds (palette-owned, oz dec 18
        // 2026) ----

        private void OpenPaletteBtn_Click(
            object sender, RoutedEventArgs e) =>
            _host.RequestPalette("");

        private async void SaveDoubleTapBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var text = DoubleTapMsBox.Text.Trim();
                string? value;
                if (text == "" || text ==
                        DoubleTapDetector
                            .DefaultWindowMs.ToString(
                                CultureInfo
                                    .InvariantCulture))
                    value = null;
                else if (int.TryParse(text,
                             out var ms) &&
                         ms >= DoubleTapDetector
                             .MinWindowMs &&
                         ms <= DoubleTapDetector
                             .MaxWindowMs)
                    value = ms.ToString(
                        CultureInfo.InvariantCulture);
                else
                {
                    SetStatus("double_tap_ms: \"" +
                        text + "\" is not " +
                        DoubleTapDetector.MinWindowMs +
                        "-" +
                        DoubleTapDetector.MaxWindowMs);
                    return;
                }
                await _host.SetIniValuesAsync(new[]
                {
                    new ModuleIniWrite
                    {
                        Section = "keys",
                        Key = "double_tap_ms",
                        Value = value,
                    },
                });
                SetStatus("double-tap window saved. " +
                    await _host
                        .RebindOptionsHotkeysAsync());
            });

        private async void ResetHotkeysBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var writes =
                    new List<ModuleIniWrite>();
                if (_snapshot.Registry is
                        CommandRegistry registry)
                    foreach (var def in
                             registry.BindableDefs())
                        writes.Add(new ModuleIniWrite
                        {
                            Section = "keys",
                            Key = def.Slug,
                            Value = null,
                        });
                writes.Add(new ModuleIniWrite
                {
                    Section = "keys",
                    Key = "double_tap_ms",
                    Value = null,
                });
                await _host.SetIniValuesAsync(writes);
                _snapshot = await _host
                    .GetOptionsSnapshotAsync();
                DoubleTapMsBox.Text = _snapshot
                    .DoubleTapMs.ToString(
                        CultureInfo.InvariantCulture);
                BuildBarButtonRows(_snapshot);
                SetStatus(
                    "keybinds reset to defaults. " +
                    await _host
                        .RebindOptionsHotkeysAsync());
            });

        private void CloseBtn_Click(
            object sender, RoutedEventArgs e) =>
            Close();

        private async Task Guard(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                _host.LogError("options action", ex);
                SetStatus("error: " + ex.Message);
                _host.ShowError(ex.Message);
            }
        }

        // ---- swap/restart state ----
        // open/focus/expanded/search/scroll + main
        // non-secret text fields. passcode + secret
        // rows are blank by construction: they are
        // never read here, and DrainWindow/Closed
        // clear them.

        internal OptionsWindowState CaptureState()
        {
            var groups =
                new Dictionary<string, bool>();
            foreach (var pair in _groupExpanders)
                groups[pair.Key] =
                    pair.Value.IsExpanded;
            return new OptionsWindowState
            {
                Focus = CurrentFocus.ToString()
                    .ToLowerInvariant(),
                AllSettingsExpanded =
                    AllSettingsExpander.IsExpanded,
                DisabledBarExpanded =
                    DisabledBarExpander.IsExpanded,
                DaemonStatusExpanded =
                    DaemonStatusExpander.IsExpanded,
                ModulesExpanded =
                    ModulesExpander.IsExpanded,
                KeybindsExpanded =
                    KeybindsExpander.IsExpanded,
                ShowDebug =
                    ShowDebugCheck.IsChecked == true,
                GroupExpanded = groups,
                AllSettingsSearch =
                    AllSettingsSearchBox.Text,
                BarFilter = BarButtonsFilterBox.Text,
                DaemonSearch = DaemonSearchBox.Text,
                DaemonRaw =
                    DaemonRawToggle.IsChecked == true,
                ScrollOffset =
                    OptionsScroll.VerticalOffset,
                AllSettingsScrollOffset =
                    AllSettingsScroll.VerticalOffset,
                ApiBase = ApiBaseBox.Text,
                PlayerBase = PlayerBaseBox.Text,
                Accent = AccentBox.Text,
                StripWidth = StripWidthBox.Text,
                DoubleTapMs = DoubleTapMsBox.Text,
                Status = StatusText.Text,
            };
        }

        internal void RestoreState(
            OptionsWindowState state)
        {
            if (_loading || !_allSettingsBuilt)
            {
                _pendingRestore = state;
                return;
            }
            ApplyRestoreState(state);
        }

        private void ApplyRestoreState(
            OptionsWindowState state)
        {
            _focusAuth = state.Focus == "auth";
            _focusFonts = state.Focus == "fonts";
            _focusDebug = state.Focus == "debug";
            _focusPet = state.Focus == "pet";
            if (state.ApiBase != "")
                ApiBaseBox.Text = state.ApiBase;
            if (state.PlayerBase != "")
                PlayerBaseBox.Text = state.PlayerBase;
            if (state.Accent != "")
                AccentBox.Text = state.Accent;
            if (state.StripWidth != "")
                StripWidthBox.Text = state.StripWidth;
            if (state.DoubleTapMs != "")
                DoubleTapMsBox.Text =
                    state.DoubleTapMs;
            if (state.Status != "")
                SetStatus(state.Status);
            bool wasLoading = _loading;
            _loading = true;
            try
            {
                ShowDebugCheck.IsChecked =
                    state.ShowDebug || _focusDebug;
            }
            finally { _loading = wasLoading; }
            ApplyDebugVisibility();
            // search first (it auto-expands matching
            // groups), then the captured expanded
            // set wins exactly
            if (BarButtonsFilterBox.Text !=
                state.BarFilter)
                BarButtonsFilterBox.Text =
                    state.BarFilter;
            if (AllSettingsSearchBox.Text !=
                state.AllSettingsSearch)
                AllSettingsSearchBox.Text =
                    state.AllSettingsSearch;
            if (DaemonSearchBox.Text !=
                state.DaemonSearch)
                DaemonSearchBox.Text =
                    state.DaemonSearch;
            DaemonRawToggle.IsChecked = state.DaemonRaw;
            AllSettingsExpander.IsExpanded =
                state.AllSettingsExpanded;
            DisabledBarExpander.IsExpanded =
                state.DisabledBarExpanded;
            DaemonStatusExpander.IsExpanded =
                state.DaemonStatusExpanded;
            ModulesExpander.IsExpanded =
                state.ModulesExpanded;
            KeybindsExpander.IsExpanded =
                state.KeybindsExpanded;
            foreach (var pair in state.GroupExpanded)
                if (_groupExpanders.TryGetValue(
                        pair.Key, out var expander))
                    expander.IsExpanded = pair.Value;
            if (ShowDebugCheck.IsChecked == true)
                LoadDebugInfo();
            Dispatcher.BeginInvoke(
                DispatcherPriority.Loaded, new Action(() =>
            {
                if (!IsLoaded) return;
                UpdateLayout();
                OptionsScroll.ScrollToVerticalOffset(
                    state.ScrollOffset);
                AllSettingsScroll
                    .ScrollToVerticalOffset(
                        state.AllSettingsScrollOffset);
                if (_focusAuth) PasscodeBox.Focus();
                else if (_focusFonts)
                    BodyFontCombo.Focus();
            }));
        }

        private void ClearSecretBoxes()
        {
            foreach (var row in _allSettingRows)
                if (row.Row is SettingRow setting)
                    setting.SecretBox?.Clear();
        }

        internal void DrainWindow()
        {
            if (_drained) return;
            _drained = true;
            PasscodeBox.Clear();
            ClearSecretBoxes();
            if (!_everShown && !_closed)
            {
                // never-shown window never raises
                // Closed; show off-screen + close so
                // pin/registry roots drop (la.irc
                // gen 3 zombie shape)
                try
                {
                    Left = -10000;
                    Top = -10000;
                    Opacity = 0;
                    Show();
                }
                catch { /* close still attempted */ }
            }
            try { Close(); }
            catch { /* already closed */ }
            System.Windows.NameScope.SetNameScope(
                this, null);
            Content = null;
        }
    }

    // swap/restart window state (module-owned
    // schema, versioned in the json the module
    // writes). no secret field exists here by
    // construction.
    internal sealed class OptionsWindowState
    {
        public string Focus { get; set; } = "none";
        public bool AllSettingsExpanded { get; set; }
        public bool DisabledBarExpanded { get; set; }
        public bool DaemonStatusExpanded { get; set; }
        public bool ModulesExpanded { get; set; }
        public bool KeybindsExpanded { get; set; }
        public bool ShowDebug { get; set; }
        public Dictionary<string, bool> GroupExpanded
            { get; set; } =
            new Dictionary<string, bool>();
        public string AllSettingsSearch { get; set; } =
            "";
        public string BarFilter { get; set; } = "";
        public string DaemonSearch { get; set; } = "";
        public bool DaemonRaw { get; set; }
        public double ScrollOffset { get; set; }
        public double AllSettingsScrollOffset
            { get; set; }
        public string ApiBase { get; set; } = "";
        public string PlayerBase { get; set; } = "";
        public string Accent { get; set; } = "";
        public string StripWidth { get; set; } = "";
        public string DoubleTapMs { get; set; } = "";
        public string Status { get; set; } = "";
    }
}
