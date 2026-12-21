using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CasuDeck.Contracts;
using Laplaya.Core.Cast;

namespace CasuDeck.LaCast
{
    // la.cast surface (docs/la-cast.md slice 1;
    // extracted dec 20 2026, contracts v10): one
    // small remote-shaped window -- association
    // header, youtube omnibox + results, remote
    // key grid, type-on-tv keyboard, volume,
    // channel/input dropdowns. code-built, no
    // xaml at all (loose-xaml rule satisfied by
    // construction: no baml can root module
    // types in the default context); theme
    // styles resolve from shell application
    // resources by name. no tv logic here: every
    // button is a typed daemon verb behind the
    // v10 host seam; discovery/dlna/player stay
    // daemon-side, outcome lands as toast + bar
    // chip via status.cast/message. oz-initiated,
    // so no approval card (agent lane cards
    // daemon-side under policy.cast).
    // always-on-top, manual close only (oz dec
    // 18 13:35 cst): descriptor default-pinned,
    // ceremony drop still clears it, fullscreen
    // does not hide it.
    public sealed partial class CastWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly Action _onChanged;
        private readonly TextBox _search; // omnibox
        private readonly ListBox _results;
        // instance, not static: a static client
        // would outlive the generation that made
        // it; disposed on close/drain.
        private readonly HttpClient _http =
            new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(15),
            };
        private readonly TextBlock _status;
        private readonly TextBlock _tvState;
        private readonly TextBox _ip;
        private readonly StackPanel _ipRow;
        private string _continuation = "";
        private string _apiKey = "";
        private bool _loadingMore;
        private List<YouTubeResult> _found =
            new List<YouTubeResult>();
        private readonly Button _ipToggle;
        private const string StatusHint =
            "layout: [cast] layout in options " +
            "picks/orders sections.";
        private System.Windows.Threading
            .DispatcherTimer? _statusTimer;
        private int _statusGen;
        private TextBox _typeBox = null!;
        private StackPanel _stack = null!;
        private Grid _header = null!;
        private Dictionary<string, UIElement>
            _sections = new Dictionary<
                string, UIElement>();
        private string _layoutRaw = "";
        private string _channelId = "";
        private string _channelTitle = "";
        private string _focusSection = "remote";
        private bool _suppressChanged;
        private bool _drained;
        public bool IsOpen { get; private set; }

        public CastWindow(IModuleHostContext host,
            Action onChanged)
        {
            _host = host;
            _onChanged = onChanged;
            var layoutRaw = host.GetCastConfig()
                .Layout;
            _layoutRaw = layoutRaw;
            Title = "casu-deck la.cast";
            Width = 320; // remote-shaped
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true; // manual close only
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;
            // never hang off a screen side (oz dec 18
            // 13:51 cst: popout cut off at the side) --
            // saved geometry / drag can strand it there
            Loaded += (_, _) => ClampToWorkArea();

            var heading = new TextBlock
            {
                Text = "la.cast -- tv",
                Style = (Style)FindResource(
                    "HeadingText"),
            };
            var close = new Button
            {
                Content = "close (esc)",
                Style = (Style)FindResource(
                    "ChipButton"),
                HorizontalAlignment =
                    HorizontalAlignment.Right,
            };
            close.Click += (_, _) => Close();
            var header = _header = new Grid();
            header.ColumnDefinitions.Add(
                new ColumnDefinition
                {
                    Width = new GridLength(1,
                        GridUnitType.Star),
                });
            header.ColumnDefinitions.Add(
                new ColumnDefinition
                {
                    Width = GridLength.Auto,
                });
            Grid.SetColumn(close, 1);
            header.Children.Add(heading);
            header.Children.Add(close);


            // youtube search/browse (oz dec 18): fetch
            // only on enter/button, thumbnails lazy for
            // realized rows, click a result casts it.
            _search = Box(
                "youtube: search, or paste a url / id");
            _search.PreviewKeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    await SearchAsync();
                }
            };
            var searchRow = Row(_search,
                Btn("go", SearchAsync));
            _results = new ListBox
            {
                Foreground = (Brush)FindResource("Ink"),
                MaxHeight = 300,
                Margin = new Thickness(0, 6, 0, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Visibility = Visibility.Collapsed,
                HorizontalContentAlignment =
                    HorizontalAlignment.Stretch,
            };
            VirtualizingPanel.SetIsVirtualizing(
                _results, true);
            VirtualizingPanel.SetVirtualizationMode(
                _results,
                VirtualizationMode.Recycling);
            _results.ItemTemplate = ResultTemplate();
            _results.AddHandler(
                ListBoxItem.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(
                    async (_, e) =>
                {
                    var item = ItemsControl
                        .ContainerFromElement(_results,
                            (DependencyObject)e
                                .OriginalSource)
                        as ListBoxItem;
                    if (item?.DataContext is
                            YouTubeResult r)
                    {
                        e.Handled = true;
                        if (r.Kind == "channel")
                        {
                            // that channel's videos
                            // only (oz dec 18 13:52)
                            await BrowseChannelAsync(r);
                        }
                        else await SendAsync(
                            "cast-youtube",
                            () => _host.CastYouTubeAsync(
                                r.VideoId));
                    }
                }));


            _results.AddHandler(
                ScrollViewer.ScrollChangedEvent,
                new ScrollChangedEventHandler(
                    async (_, e) =>
                {
                    NotifyChanged();
                    // lazy load more near the end
                    if (e.ExtentHeight > 0 &&
                        e.VerticalOffset +
                            e.ViewportHeight >=
                            e.ExtentHeight - 80)
                        await LoadMoreAsync();
                }));

            var remote = new Grid
            {
                Margin = new Thickness(0, 10, 0, 0),
            };
            for (var i = 0; i < 3; i++)
                remote.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(1,
                            GridUnitType.Star),
                    });
            var keys = new[]
            {
                ("\u2302 home", "home"), ("\u2190 back", "back"),
                ("info", "info"),
                ("", ""), ("\u25b2", "up"), ("", ""),
                ("\u25c0", "left"), ("ok", "ok"),
                ("\u25b6", "right"),
                ("", ""), ("\u25bc", "down"), ("", ""),
                ("\u23ea", "rev"), ("\u23ef", "play"),
                ("\u23e9", "fwd"),
                ("replay", "replay"), ("input", "input"),
                ("\u23fb power", "power"),
            };
            for (var i = 0; i < keys.Length; i++)
            {
                var row = i / 3;
                if (i % 3 == 0)
                    remote.RowDefinitions.Add(
                        new RowDefinition
                        {
                            Height = GridLength.Auto,
                        });
                if (keys[i].Item2 == "") continue;
                var key = keys[i].Item2;
                var b = Btn(keys[i].Item1, () =>
                    key == "input"
                        ? SendAsync("cast-input",
                            () => _host.CastInputAsync(""))
                        : key == "power"
                            ? SendAsync("cast-power",
                                () => _host
                                    .CastPowerAsync())
                            : SendAsync("cast-remote",
                                () => _host
                                    .CastRemoteAsync(
                                        key)));
                b.Margin = new Thickness(2);
                Grid.SetRow(b, row);
                Grid.SetColumn(b, i % 3);
                remote.Children.Add(b);
            }

            var volume = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 6, 0, 0),
            };
            volume.Children.Add(Btn("vol -", () =>
                SendAsync("cast-volume-down",
                    () => _host.CastVolumeAsync(
                        "down"))));
            volume.Children.Add(Btn("mute", () =>
                SendAsync("cast-mute",
                    () => _host.CastVolumeAsync(
                        "mute"))));
            volume.Children.Add(Btn("vol +", () =>
                SendAsync("cast-volume-up",
                    () => _host.CastVolumeAsync(
                        "up"))));

            // hdmi input dropdown at the bottom (oz dec
            // 18 13:51 cst): six chips overflowed the
            // remote width and cut off at the side
            var inputs = Dropdown("input \u25be",
                new[]
                {
                    "hdmi1", "hdmi2", "hdmi3", "hdmi4",
                    "tuner", "av",
                },
                name => SendAsync("cast-input",
                    () => _host.CastInputAsync(
                        name)));


            // association header (oz dec 18 13:27 cst:
            // buttons did nothing, no way to tell why):
            // state line + find-tv + manual ip, always
            // first, whatever the layout says.
            _tvState = new TextBlock
            {
                Style = (Style)FindResource("MutedText"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Text = "no tv associated yet -- find tv " +
                    "discovers it (ssdp, then subnet " +
                    "scan); association is saved",
            };
            _ip = Box("tv ip (tv: settings > network " +
                "> about); enter connects");
            _ip.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    _ = SendAsync("cast-pair",
                        () => _host.CastPairAsync(
                            _ip.Text.Trim()));
                    e.Handled = true;
                }
            };
            var pairSection = new StackPanel();
            pairSection.Children.Add(_tvState);
            var pairRow = new WrapPanel
            {
                Margin = new Thickness(0, 6, 0, 0),
            };
            pairRow.Children.Add(Btn("find tv", () =>
                SendAsync("cast-pair",
                    () => _host.CastPairAsync(""))));
            pairRow.Children.Add(Btn("status", () =>
                SendAsync("cast-status",
                    () => _host.CastStatusAsync())));
            _ipToggle = Btn("ip \u25b8", () =>
            {
                var show = _ipRow!.Visibility !=
                    Visibility.Visible;
                _ipRow!.Visibility = show
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                _ipToggle!.Content = show
                    ? "ip \u25be" : "ip \u25b8";
                if (show) _ip.Focus();
                NotifyChanged();
                return Task.CompletedTask;
            });
            pairRow.Children.Add(_ipToggle);
            pairSection.Children.Add(pairRow);
            // connect-by-ip is reveal-only (oz dec 18
            // 13:43): hidden until asked, pre-filled
            // with the determined address (UpdateState)
            _ipRow = new StackPanel
            {
                Visibility = Visibility.Collapsed,
            };
            _ipRow.Children.Add(Row(_ip,
                Btn("connect", () =>
                    SendAsync("cast-pair",
                        () => _host.CastPairAsync(
                            _ip.Text.Trim())))));
            pairSection.Children.Add(_ipRow);


            _status = new TextBlock
            {
                Style = (Style)FindResource(
                    "MutedText"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0),
                Text = StatusHint,
            };

            var browse = new WrapPanel
            {
                Margin = new Thickness(0, 6, 0, 0),
            };
            foreach (var q in new[]
            {
                "lofi", "music video", "live session",
                "documentary",
            })
            {
                var query = q;
                browse.Children.Add(Btn(query,
                    async () =>
                    {
                        _search.Text = query;
                        await SearchAsync();
                    }));
            }
            var searchSection = new StackPanel();
            searchSection.Children.Add(searchRow);
            searchSection.Children.Add(browse);
            searchSection.Children.Add(_results);
            // app launcher dropdown at the bottom (oz
            // dec 18 13:51 cst), no chip row / text field
            var channelSection = Dropdown(
                "launch app \u25be",
                new[]
                {
                    "youtube", "netflix", "hulu",
                    "prime video", "spotify",
                },
                name => SendAsync("cast-launch",
                    () => _host.CastLaunchAsync(
                        name)));
            var remoteSection = new StackPanel();
            remoteSection.Children.Add(SectionLabel(
                "remote -- arrows + enter drive the tv " +
                "while this window is focused"));
            remoteSection.Children.Add(remote);

            // type-on-tv keyboard, restored (oz dec 18
            // 14:24 cst): enter/button types the text
            // into the tv's keyboard via cast-text
            // (Lit_ keypresses daemon-side), ⌫ is one
            // backspace on the tv.
            var typeBox = _typeBox = Box(
                "type on the tv; enter sends");
            async Task TypeAsync()
            {
                var text = typeBox.Text;
                if (text == "") return;
                typeBox.Text = "";
                await SendAsync("cast-text",
                    () => _host.CastTextAsync(text));
            }
            typeBox.PreviewKeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    await TypeAsync();
                }
            };
            var keyboardSection = new StackPanel();
            keyboardSection.Children.Add(
                SectionLabel("type on tv"));
            var typeRow = Row(typeBox,
                Btn("type", TypeAsync));
            typeRow.Margin = new Thickness(0, 2, 0, 0);
            keyboardSection.Children.Add(typeRow);
            var backspace = Btn("\u232b backspace", () =>
                SendAsync("cast-remote",
                    () => _host.CastRemoteAsync(
                        "backspace")));
            backspace.Margin = new Thickness(0, 6, 0, 0);
            backspace.HorizontalAlignment =
                HorizontalAlignment.Left;
            keyboardSection.Children.Add(backspace);

            var sections = _sections =
                new Dictionary<string, UIElement>
            {
                ["pair"] = pairSection,
                ["omnibox"] = searchSection,
                ["channel"] = channelSection,
                ["remote"] = remoteSection,
                ["keyboard"] = keyboardSection,
                ["volume"] = volume,
                ["inputs"] = inputs,
            };
            var stack = _stack = new StackPanel();
            RebuildLayout(layoutRaw);

            Content = new Border
            {
                Background = (Brush)FindResource("Bg"),
                BorderBrush = (Brush)FindResource(
                    "Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16),
                Child = stack,
            };

            PreviewKeyDown += async (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                    return;
                }
                // arrows + enter are the tv d-pad/ok
                // while the remote is focused (oz dec
                // 18 14:24 cst) -- except where they
                // mean something local: text fields
                // (omnibox/type/ip), dropdowns, and
                // the results list keep theirs.
                var remoteKey = CastRemoteNav.KeyFor(
                    e.Key.ToString());
                if (remoteKey == null ||
                    LocalKeyFocus()) return;
                e.Handled = true;
                await SendAsync("cast-remote",
                    () => _host.CastRemoteAsync(
                        remoteKey));
            };
            host.AttachWindowDrag(this);
            IsOpen = true;
            Closed += (_, _) =>
            {
                IsOpen = false;
                _statusTimer?.Stop();
                _http.Dispose();
            };
            LocationChanged += (_, _) =>
                NotifyChanged();
            _search.TextChanged += (_, _) =>
                NotifyChanged();
            _ip.TextChanged += (_, _) =>
                NotifyChanged();
            _typeBox.TextChanged += (_, _) =>
                NotifyChanged();
        }

        private void NotifyChanged()
        {
            if (!_suppressChanged && !_drained)
                _onChanged();
        }

        // [cast] layout is a live row: config
        // change reorders the same section
        // controls in place, state intact
        // (compiled-in read it at construct
        // only; extraction keeps the row live).
        public void ApplyLayout(string layoutRaw)
        {
            if (layoutRaw == _layoutRaw) return;
            _layoutRaw = layoutRaw;
            RebuildLayout(layoutRaw);
            NotifyChanged();
        }

        private void RebuildLayout(string layoutRaw)
        {
            _stack.Children.Clear();
            _stack.Children.Add(_header);
            foreach (var name in
                CastLayout.Parse(layoutRaw))
                _stack.Children.Add(_sections[name]);
            _stack.Children.Add(_status);
        }

        // drain: close without persisting again
        // (module persisted restart state and
        // the host captured the swap snapshot
        // before drain).
        public void DrainWindow()
        {
            _drained = true;
            _statusTimer?.Stop();
            if (IsOpen) Close();
            IsOpen = false;
        }

        // transient status reverts to the hint (oz dec
        // 18 13:51 cst): outcome lines used to stick
        // forever, replacing the layout hint
        private void SetStatus(string text,
            bool transient = true)
        {
            _status.Text = text;
            var gen = ++_statusGen;
            _statusTimer?.Stop();
            if (!transient) return;
            _statusTimer = new System.Windows
                .Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(4),
            };
            _statusTimer.Tick += (_, _) =>
            {
                _statusTimer?.Stop();
                if (gen == _statusGen)
                    _status.Text = StatusHint;
            };
            _statusTimer.Start();
        }

        // true when arrows/enter belong to a local
        // control, not the tv: text editing, dropdown
        // selection, results-list navigation
        private static bool LocalKeyFocus()
        {
            var el = Keyboard.FocusedElement
                as DependencyObject;
            while (el != null)
            {
                if (el is TextBox || el is ComboBox ||
                    el is ListBox)
                    return true;
                el = VisualTreeHelper.GetParent(el) ??
                    LogicalTreeHelper.GetParent(el);
            }
            return false;
        }

        private void ClampToWorkArea()
        {
            var area = SystemParameters.WorkArea;
            if (Left < area.Left) Left = area.Left;
            if (Top < area.Top) Top = area.Top;
            if (Left + ActualWidth > area.Right)
                Left = Math.Max(area.Left,
                    area.Right - ActualWidth);
            if (Top + ActualHeight > area.Bottom)
                Top = Math.Max(area.Top,
                    area.Bottom - ActualHeight);
        }

        // labeled dropdown: placeholder first, picking
        // an entry fires and resets to placeholder
        private Grid Dropdown(string placeholder,
            string[] options,
            Func<string, Task> pick)
        {
            var combo = new ComboBox
            {
                Style = (Style)FindResource(
                    "DarkComboBox"),
                HorizontalAlignment =
                    HorizontalAlignment.Stretch,
            };
            combo.Items.Add(placeholder);
            foreach (var o in options)
                combo.Items.Add(o);
            combo.SelectedIndex = 0;
            combo.SelectionChanged += async (_, _) =>
            {
                if (combo.SelectedIndex <= 0) return;
                var name = (string)combo.SelectedItem;
                combo.SelectedIndex = 0;
                await pick(name);
            };
            var grid = new Grid
            {
                Margin = new Thickness(0, 8, 0, 0),
            };
            grid.Children.Add(combo);
            return grid;
        }

        // focus: omnibox | remote | pair
        public void FocusSection(string focus)
        {
            _focusSection = focus;
            switch (focus)
            {
                case "pair":
                    _ipRow.Visibility = Visibility.Visible;
                    _ipToggle.Content = "ip \u25be";
                    _ip.Focus();
                    _ip.SelectAll();
                    break;
                case "remote":
                case "input":
                case "launch":
                    Focus();
                    break;
                default:
                    _search.Focus();
                    _search.SelectAll();
                    break;
            }
        }

        private TextBlock SectionLabel(string text) =>
            new TextBlock
            {
                Text = text,
                Style = (Style)FindResource(
                    "MutedText"),
                FontSize = 11,
                Margin = new Thickness(0, 12, 0, 2),
            };

        // live association readout from daemon status:
        // name + address + last outcome/error, in the
        // window, not only a toast that already left.
        public void UpdateState(
            CastStateSnapshot state)
        {
            bool known = state.Known;
            string device = state.Device;
            string baseUrl = state.Base;
            string label = state.Label;
            string last = state.Last;
            string error = state.Error;
            // reveal row pre-fills with the determined
            // address; never clobber a typed edit
            if (baseUrl != "" && !_ip.IsKeyboardFocused)
            {
                var host = baseUrl
                    .Replace("http://", "")
                    .Replace("https://", "")
                    .TrimEnd('/');
                var colon = host.LastIndexOf(':');
                if (colon > 0) host =
                    host.Substring(0, colon);
                _ip.Text = host;
            }
            _tvState.Text = !known
                ? "no tv associated yet -- find tv " +
                  "discovers it; association is saved"
                : (device == "" ? "tv" : device) +
                  (baseUrl == "" ? "" : " @ " + baseUrl) +
                  " -- " + (label == "" ? "idle" : label) +
                  (error != "" ? "\n" + error
                      : last == "" ? "" : "\n" + last);
        }

        private TextBox Box(string tooltip) => new TextBox
        {
            Style = (Style)FindResource("DarkTextBox"),
            ToolTip = tooltip,
        };

        private Grid Row(TextBox box, Button button)
        {
            var grid = new Grid
            {
                Margin = new Thickness(0, 10, 0, 0),
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1,
                    GridUnitType.Star),
            });
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = GridLength.Auto,
            });
            Grid.SetColumn(box, 0);
            Grid.SetColumn(button, 1);
            button.Margin = new Thickness(6, 0, 0, 0);
            grid.Children.Add(box);
            grid.Children.Add(button);
            return grid;
        }

        private Button Btn(string label,
            Func<Task> action)
        {
            var b = new Button
            {
                Content = label,
                Style = (Style)FindResource(
                    "ChipButton"),
                Margin = new Thickness(0, 0, 6, 0),
            };
            b.Click += async (_, _) => await action();
            return b;
        }

        private async Task SearchAsync()
        {
            var query = _search.Text.Trim();
            if (query == "") return;
            if (YouTubeSearch.IsVideoRef(query))
            {
                await SendAsync("cast-youtube",
                    () => _host.CastYouTubeAsync(
                        query));
                return;
            }
            _channelId = "";
            _channelTitle = "";
            SetStatus("searching youtube...", false);
            try
            {
                using var req = new HttpRequestMessage(
                    HttpMethod.Get,
                    YouTubeSearch.SearchUrl(query));
                req.Headers.UserAgent.ParseAdd(
                    "Mozilla/5.0 (Windows NT 10.0; " +
                    "Win64; x64) AppleWebKit/537.36 " +
                    "(KHTML, like Gecko) " +
                    "Chrome/131.0 Safari/537.36");
                req.Headers.AcceptLanguage.ParseAdd(
                    "en-US,en;q=0.9");
                using var resp =
                    await _http.SendAsync(req);
                var html = await resp.Content
                    .ReadAsStringAsync();
                var results =
                    YouTubeSearch.Parse(html, 40);
                _found = results;
                _continuation = YouTubeSearch
                    .PageContinuation(html);
                _apiKey = YouTubeSearch.ApiKey(html);
                _results.ItemsSource = _found;
                NotifyChanged();
                _results.Visibility = results.Count > 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                SetStatus(results.Count > 0
                    ? results.Count +
                      " results; click one to cast it"
                    : "no results parsed (youtube may " +
                      "have served a consent/block " +
                      "page); paste a url in the box " +
                      "instead");
            }
            catch (Exception ex)
            {
                SetStatus("search failed: " +
                    ex.Message);
            }
        }

        private async Task BrowseChannelAsync(
            YouTubeResult channel)
        {
            if (channel.ChannelId == "") return;
            _channelId = channel.ChannelId;
            _channelTitle = channel.Title;
            SetStatus("loading " + channel.Title +
                " videos...", false);
            try
            {
                using var req = new HttpRequestMessage(
                    HttpMethod.Get,
                    YouTubeSearch.ChannelVideosUrl(
                        channel.ChannelId));
                req.Headers.UserAgent.ParseAdd(
                    "Mozilla/5.0 (Windows NT 10.0; " +
                    "Win64; x64) AppleWebKit/537.36 " +
                    "(KHTML, like Gecko) " +
                    "Chrome/131.0 Safari/537.36");
                req.Headers.AcceptLanguage.ParseAdd(
                    "en-US,en;q=0.9");
                using var resp =
                    await _http.SendAsync(req);
                var html = await resp.Content
                    .ReadAsStringAsync();
                _found = YouTubeSearch
                    .ParseChannelVideos(html,
                        channel.Title);
                // search continuation does not apply
                // to a channel browse
                _continuation = "";
                _results.ItemsSource = _found;
                NotifyChanged();
                _results.Visibility = _found.Count > 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                SetStatus(_found.Count > 0
                    ? _found.Count + " videos from " +
                      channel.Title +
                      "; click one to cast it"
                    : "no videos parsed for " +
                      channel.Title +
                      " (consent/block page?)");
            }
            catch (Exception ex)
            {
                SetStatus("channel load failed: " +
                    ex.Message);
            }
        }

        private async Task LoadMoreAsync()
        {
            if (_loadingMore || _continuation == "" ||
                _apiKey == "") return;
            _loadingMore = true;
            try
            {
                var body = new JsonObject
                {
                    ["context"] = new JsonObject
                    {
                        ["client"] = new JsonObject
                        {
                            ["clientName"] = "WEB",
                            ["clientVersion"] =
                                "2.20241201.00.00",
                        },
                    },
                    ["continuation"] = _continuation,
                };
                using var req = new HttpRequestMessage(
                    HttpMethod.Post,
                    "https://www.youtube.com/youtubei" +
                    "/v1/search?key=" + _apiKey)
                {
                    Content = new StringContent(
                        body.ToJsonString(),
                        System.Text.Encoding.UTF8,
                        "application/json"),
                };
                req.Headers.UserAgent.ParseAdd(
                    "Mozilla/5.0 (Windows NT 10.0; " +
                    "Win64; x64) AppleWebKit/537.36 " +
                    "(KHTML, like Gecko) " +
                    "Chrome/131.0 Safari/537.36");
                using var resp =
                    await _http.SendAsync(req);
                var json = await resp.Content
                    .ReadAsStringAsync();
                var seen = new HashSet<string>();
                foreach (var r in _found)
                    seen.Add(r.Kind + ":" +
                        (r.VideoId != "" ? r.VideoId
                            : r.ChannelId));
                var added = 0;
                foreach (var r in
                    YouTubeSearch.ParseMore(json, 40))
                    if (seen.Add(r.Kind + ":" +
                        (r.VideoId != "" ? r.VideoId
                            : r.ChannelId)))
                    {
                        _found.Add(r);
                        added++;
                    }
                _continuation = YouTubeSearch
                    .ContinuationToken(json);
                if (added > 0)
                {
                    // refresh without losing scroll:
                    // rebind same list instance
                    _results.ItemsSource = null;
                    _results.ItemsSource = _found;
                NotifyChanged();
                    SetStatus(_found.Count +
                        " results; click one to cast it");
                }
            }
            catch (Exception ex)
            {
                SetStatus("load more failed: " +
                    ex.Message);
                _continuation = "";
            }
            finally { _loadingMore = false; }
        }

        // row: lazy thumbnail (delay-creation bitmap,
        // decoded at display width, only realized rows
        // under virtualization) + title + channel/length
        private static DataTemplate ResultTemplate()
        {
            var template = new DataTemplate(
                typeof(YouTubeResult));
            var grid = new FrameworkElementFactory(
                typeof(Grid));
            var colImg = new FrameworkElementFactory(
                typeof(ColumnDefinition));
            colImg.SetValue(
                ColumnDefinition.WidthProperty,
                new GridLength(104));
            var colText = new FrameworkElementFactory(
                typeof(ColumnDefinition));
            colText.SetValue(
                ColumnDefinition.WidthProperty,
                new GridLength(1,
                    GridUnitType.Star));
            grid.AppendChild(colImg);
            grid.AppendChild(colText);
            var img = new FrameworkElementFactory(
                typeof(Image));
            img.SetValue(Image.WidthProperty, 96.0);
            img.SetValue(Image.HeightProperty, 54.0);
            img.SetValue(Image.StretchProperty,
                Stretch.UniformToFill);
            img.SetValue(FrameworkElement.MarginProperty,
                new Thickness(0, 2, 8, 2));
            img.SetBinding(Image.SourceProperty,
                new System.Windows.Data.Binding(
                    nameof(YouTubeResult.ThumbnailUrl))
                {
                    Converter = new LazyThumb(),
                });
            grid.AppendChild(img);
            var texts = new FrameworkElementFactory(
                typeof(StackPanel));
            texts.SetValue(Grid.ColumnProperty, 1);
            texts.SetValue(
                FrameworkElement.VerticalAlignmentProperty,
                VerticalAlignment.Center);
            var title = new FrameworkElementFactory(
                typeof(TextBlock));
            title.SetBinding(TextBlock.TextProperty,
                new System.Windows.Data.Binding(
                    nameof(YouTubeResult.Title)));
            title.SetValue(
                TextBlock.ForegroundProperty,
                new SolidColorBrush(
                    Color.FromRgb(0xE8, 0xE8, 0xE8)));
            title.SetValue(
                TextBlock.TextWrappingProperty,
                TextWrapping.Wrap);
            title.SetValue(TextBlock.MaxHeightProperty,
                36.0);
            title.SetValue(
                TextBlock.TextTrimmingProperty,
                TextTrimming.CharacterEllipsis);
            var sub = new FrameworkElementFactory(
                typeof(TextBlock));
            sub.SetBinding(TextBlock.TextProperty,
                new System.Windows.Data.Binding(
                    nameof(YouTubeResult.Subtitle)));
            sub.SetValue(
                TextBlock.ForegroundProperty,
                new SolidColorBrush(
                    Color.FromRgb(0xE8, 0xE8, 0xE8)));
            sub.SetValue(TextBlock.FontSizeProperty,
                11.0);
            sub.SetValue(TextBlock.OpacityProperty, 0.7);
            texts.AppendChild(title);
            texts.AppendChild(sub);
            grid.AppendChild(texts);
            template.VisualTree = grid;
            return template;
        }

        private sealed class LazyThumb :
            System.Windows.Data.IValueConverter
        {
            public object? Convert(object value,
                Type targetType, object parameter,
                System.Globalization.CultureInfo culture)
            {
                if (value is not string url ||
                    url == "") return null;
                var bmp = new System.Windows.Media
                    .Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(url);
                bmp.DecodePixelWidth = 96;
                bmp.CreateOptions = System.Windows.Media
                    .Imaging.BitmapCreateOptions
                    .IgnoreColorProfile;
                bmp.CacheOption = System.Windows.Media
                    .Imaging.BitmapCacheOption.OnLoad;
                bmp.EndInit();
                return bmp;
            }
            public object ConvertBack(object value,
                Type targetType, object parameter,
                System.Globalization.CultureInfo culture) =>
                throw new NotSupportedException();
        }

        private async Task SendAsync(string cmd,
            Func<Task<string>> verb)
        {
            SetStatus("sending " + cmd + "...", false);
            string error;
            try { error = await verb(); }
            catch (Exception ex) { error = ex.Message; }
            if (_drained) return;
            SetStatus(error != ""
                ? error
                : cmd + " sent; outcome as toast + " +
                  "tv chip");
        }
    }
}
