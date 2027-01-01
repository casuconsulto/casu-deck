using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core.Hub;
using LaplayaWpf.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // in-deck device auth (oz jan 1 2027): pair,
    // status, and revoke from the deck, no cli.
    // deck-auth.exe beside the shell owns the
    // credential; this window runs its json verbs
    // through DeviceAuthService. pairing_url /
    // account_url open in oz's default browser
    // (browser handoff, oz jan 1 2027: embedded
    // webview flow is a candidate for later, not
    // scope) where step-up and server revoke
    // happen; pair-wait polls the claim while the
    // window shows the waiting state. code-built,
    // theme resources only, topmost, single
    // instance (MainWindow holds the reference).
    public sealed class DeviceAuthWindow : Window
    {
        private readonly DeviceAuthService _auth;
        private readonly Action<string> _showInfo;
        private readonly Action<string> _showError;
        private readonly TextBlock _statusText;
        private readonly TextBlock _deviceText;
        private readonly TextBlock _scopesText;
        private readonly Button _pairBtn;
        private readonly Button _refreshBtn;
        private readonly Button _accountBtn;
        private readonly Button _revokeBtn;
        private DeviceAuthStatus? _status;
        private bool _busy;
        private bool _loaded;

        public DeviceAuthWindow(
            DeviceAuthService auth,
            Action<string> showInfo,
            Action<string> showError)
        {
            _auth = auth;
            _showInfo = showInfo;
            _showError = showError;
            Title = "device auth";
            Width = 520;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;
            WindowDrag.Attach(this);
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
            };

            var panel = new StackPanel();

            var header = new Grid
            {
                Background = Brushes.Transparent,
            };
            header.Children.Add(new TextBlock
            {
                Text = "device auth",
                Style = (Style)FindResource(
                    "HeadingText"),
                VerticalAlignment =
                    VerticalAlignment.Center,
            });
            var closeBtn = new Button
            {
                Content = "close (esc)",
                Style = (Style)FindResource(
                    "ChipButton"),
                HorizontalAlignment =
                    HorizontalAlignment.Right,
            };
            closeBtn.Click += (_, _) => Close();
            header.Children.Add(closeBtn);
            header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState ==
                    MouseButtonState.Pressed)
                {
                    try { DragMove(); }
                    catch (InvalidOperationException) { }
                }
            };
            panel.Children.Add(header);

            _statusText = new TextBlock
            {
                Text = "checking auth status…",
                Style = (Style)FindResource("BaseText"),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 14, 0, 0),
            };
            panel.Children.Add(_statusText);

            _deviceText = DetailLine();
            _scopesText = DetailLine();
            panel.Children.Add(_deviceText);
            panel.Children.Add(_scopesText);

            var buttons = new WrapPanel
            {
                Margin = new Thickness(0, 16, 0, 0),
            };
            _pairBtn = ActionButton("pair",
                "PrimaryButton",
                async () => await PairAsync());
            _refreshBtn = ActionButton("refresh status",
                "ChipButton",
                async () => await RefreshAsync());
            _accountBtn = ActionButton("open account",
                "ChipButton",
                async () => await OpenAccountAsync());
            _revokeBtn = ActionButton("revoke",
                "ChipButton",
                async () => await RevokeAsync());
            _revokeBtn.Foreground =
                (Brush)FindResource("Pink");
            buttons.Children.Add(_pairBtn);
            buttons.Children.Add(_refreshBtn);
            buttons.Children.Add(_accountBtn);
            buttons.Children.Add(_revokeBtn);
            panel.Children.Add(buttons);

            panel.Children.Add(new TextBlock
            {
                Text = "pairing and server revoke " +
                    "finish on the account page in " +
                    "your browser, with step-up " +
                    "there. revoke here forgets the " +
                    "local credential only.",
                Style = (Style)FindResource(
                    "MutedText"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 14, 0, 0),
            });

            var border = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(18),
                Child = panel,
            };
            border.SetResourceReference(
                Border.BackgroundProperty, "Bg");
            border.SetResourceReference(
                Border.BorderBrushProperty, "Line");
            Content = border;

            Loaded += async (_, _) =>
            {
                if (_loaded) return;
                _loaded = true;
                await RefreshAsync();
            };
        }

        private TextBlock DetailLine() => new TextBlock
        {
            Style = (Style)FindResource("MutedText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        };

        private Button ActionButton(string label,
            string style, Func<Task> action)
        {
            var btn = new Button
            {
                Content = label,
                Style = (Style)FindResource(style),
                Margin = new Thickness(0, 0, 8, 8),
            };
            btn.Click += async (_, _) =>
            {
                try { await action(); }
                catch (Exception ex)
                {
                    _showError("device auth: " +
                        ex.Message);
                }
            };
            return btn;
        }

        // palette hub.auth.pair: window opens, then
        // pairing starts without another click
        public async Task StartPairAsync()
        {
            _loaded = true; // pair flow reads status
            await PairAsync();
        }

        // palette hub.auth.revoke: window opens at
        // the confirm, not at a status screen
        public async Task BeginRevokeAsync()
        {
            _loaded = true;
            await RevokeAsync();
        }

        public async Task RefreshAsync()
        {
            if (_busy) return;
            SetBusy(true, "checking auth status…");
            try
            {
                Apply(await _auth.StatusAsync());
            }
            finally { SetBusy(false); }
        }

        private async Task PairAsync()
        {
            if (_busy) return;
            SetBusy(true, "starting pairing…");
            try
            {
                var started = await _auth
                    .PairStartAsync();
                Apply(started);
                if (started.IsError)
                {
                    _showError(DeviceAuth
                        .StatusText(started));
                    return;
                }
                if (DeviceAuth.AlreadyPaired(started))
                {
                    _showInfo(DeviceAuth
                        .StatusText(started));
                    return;
                }
                var openError = _auth.OpenPairingUrl(
                    started.PairingUrl);
                if (openError != "")
                {
                    // no usable pairing link: fall
                    // back to the account page
                    // rather than dead-ending on
                    // the refusal
                    var fallback = DeviceAuth
                        .AccountFallbackUrl(started);
                    var fallbackError = fallback == ""
                        ? openError
                        : _auth.OpenAccountUrl(
                            fallback);
                    if (fallbackError != "")
                    {
                        ShowProblem(fallbackError);
                        return;
                    }
                    _showError(openError +
                        " -- opened the account " +
                        "page instead; finish " +
                        "pairing there");
                }
                SetBusyText("pairing pending -- " +
                    "finish on the account page " +
                    "in your browser; waiting " +
                    "for the claim…");
                var waited = await _auth
                    .PairWaitAsync();
                Apply(waited);
                if (waited.State == "paired")
                    _showInfo(DeviceAuth
                        .StatusText(waited));
                else
                    _showError(DeviceAuth
                        .StatusText(waited));
            }
            finally { SetBusy(false); }
        }

        private async Task OpenAccountAsync()
        {
            var url = _status?.AccountUrl ?? "";
            if (url == "" && !_busy)
            {
                await RefreshAsync();
                url = _status?.AccountUrl ?? "";
            }
            var error = _auth.OpenAccountUrl(url);
            if (error != "") ShowProblem(error);
        }

        private async Task RevokeAsync()
        {
            if (_busy) return;
            var answer = TopmostMessageBox.ShowYesNo(
                "forget this device's local " +
                "credential?\n\n" +
                "the local credential is forgotten " +
                "immediately. server revoke is not " +
                "done here -- it finishes on the " +
                "account page, which opens next, " +
                "with step-up there.\n\n" +
                "until you finish there, the " +
                "server still lists this device.",
                "revoke device auth");
            if (answer != MessageBoxResult.Yes)
                return;
            var priorAccountUrl =
                _status?.AccountUrl ?? "";
            SetBusy(true,
                "forgetting local credential…");
            try
            {
                var forgotten = await _auth
                    .ForgetAsync();
                Apply(forgotten);
                var url = forgotten.AccountUrl != ""
                    ? forgotten.AccountUrl
                    : priorAccountUrl;
                var openError =
                    _auth.OpenAccountUrl(url);
                if (forgotten.IsError)
                {
                    _showError(DeviceAuth
                        .StatusText(forgotten));
                    if (openError != "")
                        ShowProblem(openError);
                    return;
                }
                if (openError != "")
                {
                    ShowProblem(openError);
                    _showError("local credential " +
                        "forgotten, but the account " +
                        "page did not open -- server " +
                        "revoke is still owed there");
                    return;
                }
                _showInfo("local credential " +
                    "forgotten -- finish server " +
                    "revoke on the account page");
            }
            finally { SetBusy(false); }
        }

        private void Apply(DeviceAuthStatus status)
        {
            _status = status;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.InvokeAsync(
                    () => Apply(status));
                return;
            }
            _statusText.Text =
                DeviceAuth.StatusText(status);
            _statusText.Foreground =
                (Brush)FindResource(
                    status.State == "paired"
                        ? "Accent"
                        : status.IsError ||
                          status.State == "revoked"
                            ? "Pink" : "Ink");
            _deviceText.Text =
                DeviceAuth.DeviceLine(status);
            _scopesText.Text =
                DeviceAuth.ScopesLine(status);
            UpdateButtons();
        }

        private void ShowProblem(string error)
        {
            _statusText.Text = error;
            _statusText.Foreground =
                (Brush)FindResource("Pink");
            _showError(error);
        }

        private void SetBusy(bool busy,
            string? text = null)
        {
            _busy = busy;
            if (text != null) SetBusyText(text);
            UpdateButtons();
        }

        private void SetBusyText(string text)
        {
            _statusText.Text = text;
            _statusText.Foreground =
                (Brush)FindResource("Ink");
        }

        private void UpdateButtons()
        {
            _pairBtn.IsEnabled = !_busy;
            _refreshBtn.IsEnabled = !_busy;
            _accountBtn.IsEnabled = true;
            _revokeBtn.IsEnabled = !_busy &&
                _status?.State != "unpaired";
        }
    }
}
