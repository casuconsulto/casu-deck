using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace CasuDeck.LaTrackist
{
    // la.trackist surface (oz dec 21 2026
    // 01:04 + 02:57 cst: palette search
    // "trackist" matched only pet-preview/
    // themes; embed trackist.casuconsulto
    // .click, don't rebuild it): slide-out
    // from the right work-area edge holding
    // a webview2 embed of the configured
    // url. code-built, no xaml/baml; theme
    // styles resolve from shell application
    // resources by name.
    //
    // embed proof = navigation completes +
    // document title in the status line.
    // playback is NOT claimed: trackist's
    // demo.xrms module loading is broken
    // elsewhere (known, not this module's
    // bug to hide). webview2 runtime missing
    // = named fallback panel + open-in-
    // browser, never a blank slide-out.
    //
    // toggle hides, never closes: the
    // webview (and whatever song state the
    // page holds) survives toggle cycles.
    // drain disposes the webview and closes.
    // navigation stays on the configured
    // host; anything else (and new-window
    // requests) goes to the system browser.
    public sealed class TrackistWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly Action _onChanged;
        private readonly WebView2 _web;
        private readonly TextBlock _status;
        private readonly Border _fallback;
        private readonly TextBlock _fallbackText;
        private readonly DispatcherTimer _slide =
            new DispatcherTimer
            {
                Interval = TimeSpan
                    .FromMilliseconds(16),
            };
        private string _url;
        private bool _initStarted;
        private bool _initFailed;
        private bool _drained;
        private bool _closed;
        private double _slideFrom;
        private double _slideTo;
        private DateTime _slideStart;
        private bool _hideAfterSlide;

        internal bool IsOpen => IsVisible &&
            !_closed;
        internal string StatusText =>
            _status.Text;
        internal bool FallbackShown =>
            _fallback.Visibility ==
            Visibility.Visible;

        // test seam: ci must not navigate the
        // real site (or depend on a webview2
        // runtime existing on the runner)
        internal bool SuppressWebViewInit;

        public TrackistWindow(
            IModuleHostContext host,
            Action onChanged)
        {
            _host = host;
            _onChanged = onChanged;
            _url = host.GetTrackistConfig().Url;
            Title = "trackist";
            Width = 720;
            MinWidth = 480;
            MinHeight = 420;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode =
                ResizeMode.CanResizeWithGrip;
            ShowInTaskbar = false;
            Topmost = false;

            var heading = new TextBlock
            {
                Text = "trackist",
                Style = (Style)FindResource(
                    "HeadingText"),
                VerticalAlignment =
                    VerticalAlignment.Center,
            };
            var reload = MakeButton("reload",
                "reload the embed", Reload);
            var browser = MakeButton("browser",
                "open in system browser",
                OpenInBrowser);
            var closeX = MakeButton("×",
                "hide (esc); the page keeps " +
                "its state", HideSlideOut);
            closeX.MinWidth = 34;
            var headerButtons = new StackPanel
            {
                Orientation =
                    Orientation.Horizontal,
                HorizontalAlignment =
                    HorizontalAlignment.Right,
            };
            headerButtons.Children.Add(reload);
            headerButtons.Children.Add(browser);
            headerButtons.Children.Add(closeX);
            var header = new Grid
            {
                Background = Brushes.Transparent,
            };
            header.Children.Add(heading);
            header.Children.Add(headerButtons);
            header.MouseLeftButtonDown +=
                (_, e) =>
                {
                    if (e.ButtonState ==
                            MouseButtonState
                                .Pressed &&
                        e.OriginalSource is not
                            Button)
                        DragMove();
                };

            _status = new TextBlock
            {
                Margin = new Thickness(0, 6, 0, 8),
                Style = (Style)FindResource(
                    "MutedText"),
                TextTrimming =
                    TextTrimming.CharacterEllipsis,
                Text = "not loaded yet",
            };

            _web = new WebView2();
            _fallbackText = new TextBlock
            {
                Style = (Style)FindResource(
                    "MutedText"),
                TextWrapping = TextWrapping.Wrap,
            };
            var fallbackButton = MakeButton(
                "open in browser",
                "open the trackist url in the " +
                "system browser", OpenInBrowser);
            fallbackButton.HorizontalAlignment =
                HorizontalAlignment.Left;
            fallbackButton.Margin =
                new Thickness(0, 10, 0, 0);
            var fallbackStack = new StackPanel();
            fallbackStack.Children.Add(
                _fallbackText);
            fallbackStack.Children.Add(
                fallbackButton);
            _fallback = new Border
            {
                Padding = new Thickness(16),
                Visibility = Visibility.Collapsed,
                Child = fallbackStack,
            };
            _fallback.SetResourceReference(
                Border.BackgroundProperty, "Bg");
            var body = new Grid();
            body.Children.Add(_web);
            body.Children.Add(_fallback);

            var stack = new DockPanel();
            DockPanel.SetDock(header, Dock.Top);
            DockPanel.SetDock(_status, Dock.Top);
            stack.Children.Add(header);
            stack.Children.Add(_status);
            stack.Children.Add(body);
            var border = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness =
                    new Thickness(1),
                Padding = new Thickness(16),
                Child = stack,
            };
            border.SetResourceReference(
                Border.BackgroundProperty, "Bg");
            border.SetResourceReference(
                Border.BorderBrushProperty, "Line");
            Content = border;

            _slide.Tick += (_, _) => SlideTick();
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    HideSlideOut();
                    e.Handled = true;
                }
            };
            Closed += (_, _) => _closed = true;
            LocationChanged += (_, _) =>
                _onChanged();
            SizeChanged += (_, _) => _onChanged();
        }

        private Button MakeButton(string text,
            string tip, Action onClick)
        {
            var b = new Button
            {
                Content = text,
                ToolTip = tip,
                MinWidth = 64,
                Margin = new Thickness(6, 0, 0, 0),
                Style = (Style)FindResource(
                    "ChipButton"),
            };
            b.Click += (_, _) => onClick();
            return b;
        }

        // slide in from the right work-area
        // edge; geometry restore (snapshot)
        // overrides width, height stays the
        // work area unless restored
        internal void ShowSlideOut(
            double? restoreWidth = null,
            double? restoreHeight = null,
            double? restoreTop = null)
        {
            var work = SystemParameters.WorkArea;
            Width = Math.Min(
                restoreWidth ?? Width, work.Width);
            Height = Math.Min(
                restoreHeight ?? work.Height,
                work.Height);
            Top = Math.Min(
                Math.Max(restoreTop ?? work.Top,
                    work.Top),
                Math.Max(work.Top,
                    work.Bottom - Height));
            var target = work.Right - Width;
            if (!IsVisible)
            {
                Left = work.Right;
                Show();
            }
            BeginSlide(target, hideAfter: false);
            _ = InitWebViewAsync();
            _onChanged();
        }

        internal void HideSlideOut()
        {
            if (!IsVisible) return;
            var work = SystemParameters.WorkArea;
            BeginSlide(work.Right,
                hideAfter: true);
            _onChanged();
        }

        private void BeginSlide(double to,
            bool hideAfter)
        {
            _slideFrom = Left;
            _slideTo = to;
            _hideAfterSlide = hideAfter;
            _slideStart = DateTime.UtcNow;
            _slide.Start();
        }

        private void SlideTick()
        {
            var t = (DateTime.UtcNow -
                _slideStart).TotalMilliseconds /
                220.0;
            if (t >= 1)
            {
                _slide.Stop();
                Left = _slideTo;
                if (_hideAfterSlide)
                {
                    Hide();
                    _onChanged();
                }
                return;
            }
            // ease-out cubic
            var e = 1 - Math.Pow(1 - t, 3);
            Left = _slideFrom +
                (_slideTo - _slideFrom) * e;
        }

        internal void Reload()
        {
            if (_initFailed ||
                _web.CoreWebView2 == null)
            {
                _initFailed = false;
                _initStarted = false;
                _fallback.Visibility =
                    Visibility.Collapsed;
                _ = InitWebViewAsync();
                return;
            }
            _status.Text = "reloading " + _url;
            _web.CoreWebView2.Reload();
        }

        internal void OpenInBrowser()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _url,
                    UseShellExecute = true,
                });
                _host.Log("la.trackist opened " +
                    "in browser: " + _url);
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.trackist browser open",
                    ex);
                _status.Text =
                    "browser open failed: " +
                    ex.Message;
            }
        }

        // config url changed live: navigate
        // the embed to the new host
        internal void ApplyConfigUrl(string url)
        {
            if (url == _url) return;
            _url = url;
            if (_web.CoreWebView2 != null)
            {
                _status.Text = "loading " + _url;
                _web.CoreWebView2.Navigate(_url);
            }
        }

        private async System.Threading.Tasks.Task
            InitWebViewAsync()
        {
            if (_initStarted || _drained ||
                SuppressWebViewInit)
                return;
            _initStarted = true;
            _status.Text = "loading " + _url;
            try
            {
                var userData = Path.Combine(
                    _host.CacheDir,
                    "webview2-trackist");
                var env = await
                    CoreWebView2Environment
                        .CreateAsync(null, userData);
                await _web
                    .EnsureCoreWebView2Async(env);
                var core = _web.CoreWebView2;
                core.Settings
                    .AreDefaultContextMenusEnabled =
                    false;
                core.Settings
                    .AreDevToolsEnabled = false;
                core.Settings
                    .IsStatusBarEnabled = false;
                core.NavigationStarting +=
                    OnNavigationStarting;
                core.NewWindowRequested +=
                    (_, e) =>
                    {
                        e.Handled = true;
                        OpenExternal(e.Uri);
                    };
                core.NavigationCompleted +=
                    (_, e) =>
                    {
                        if (e.IsSuccess)
                        {
                            var title =
                                core.DocumentTitle;
                            _status.Text =
                                "loaded: " +
                                (string.IsNullOrEmpty(
                                        title)
                                    ? _url
                                    : title + " · " +
                                      _url);
                            _host.Log(
                                "la.trackist " +
                                "navigation " +
                                "completed title=\"" +
                                title + "\" url=" +
                                _url);
                        }
                        else
                        {
                            _status.Text =
                                "navigation failed " +
                                "(" +
                                e.WebErrorStatus +
                                "): " + _url +
                                " -- reload or " +
                                "open in browser";
                            _host.Log(
                                "la.trackist " +
                                "navigation " +
                                "failed " +
                                e.WebErrorStatus +
                                " url=" + _url);
                        }
                    };
                core.Navigate(_url);
            }
            catch (Exception ex)
            {
                // named fallback: missing
                // webview2 runtime is the usual
                // cause; never a blank window
                _initFailed = true;
                _fallbackText.Text =
                    "webview2 embed unavailable " +
                    "(runtime missing?): " +
                    ex.Message +
                    "\n\ntrackist still opens " +
                    "in your browser:";
                _fallback.Visibility =
                    Visibility.Visible;
                _status.Text =
                    "webview2 unavailable; " +
                    "browser fallback shown";
                _host.LogError(
                    "la.trackist webview2 init",
                    ex);
            }
        }

        private void OnNavigationStarting(
            object? sender,
            CoreWebView2NavigationStartingEventArgs
                e)
        {
            if (IsAllowed(e.Uri)) return;
            e.Cancel = true;
            OpenExternal(e.Uri);
        }

        // embed stays on the configured host;
        // about/data/blob are page-internal
        internal bool IsAllowed(string uri)
        {
            if (uri.StartsWith("about:",
                    StringComparison.Ordinal) ||
                uri.StartsWith("data:",
                    StringComparison.Ordinal) ||
                uri.StartsWith("blob:",
                    StringComparison.Ordinal))
                return true;
            if (!Uri.TryCreate(uri,
                    UriKind.Absolute, out var target) ||
                !Uri.TryCreate(_url,
                    UriKind.Absolute, out var home))
                return false;
            return string.Equals(target.Host,
                home.Host,
                StringComparison
                    .OrdinalIgnoreCase);
        }

        private void OpenExternal(string uri)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = uri,
                    UseShellExecute = true,
                });
                _status.Text =
                    "external link opened in " +
                    "browser: " + uri;
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.trackist external open",
                    ex);
            }
        }

        internal void DrainWindow()
        {
            _drained = true;
            _slide.Stop();
            try { _web.Dispose(); } catch { }
            try { Close(); } catch { }
        }
    }
}
