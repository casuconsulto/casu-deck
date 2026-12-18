using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core;
using Laplaya.Core.Cast;
using LaplayaWpf.Services;

namespace LaplayaWpf.Cast
{
    // la.cast surface (docs/la-cast.md slice 1): one
    // small transient window -- youtube url box, channel
    // name box, remote key grid, input row, type-to-tv
    // box. no tv logic here: every button is a daemon
    // verb; the outcome lands as a toast + bar chip via
    // status.cast/message. oz-initiated, so no approval
    // card (agent lane cards daemon-side).
    public sealed class CastWindow : Window
    {
        private readonly Func<string, JsonObject?,
            Task<string>> _send;
        private readonly TextBox _youtube;
        private readonly TextBox _search;
        private readonly ListBox _results;
        private static readonly HttpClient Http =
            new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(15),
            };
        private readonly TextBox _channel;
        private readonly TextBox _text;
        private readonly TextBlock _status;
        private readonly TextBlock _tvState;
        private readonly TextBox _ip;
        private readonly TextBox _finder;
        private readonly ListBox _songs;
        private readonly Func<Task<List<Track>>>? _library;
        private List<Track> _tracks = new List<Track>();

        public CastWindow(
            Func<string, JsonObject?, Task<string>> send,
            string layoutRaw = "",
            Func<Task<List<Track>>>? library = null)
        {
            _send = send;
            _library = library;
            Title = "casu-deck la.cast";
            Width = 420;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true; // manual close only
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;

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
            var header = new Grid();
            header.Children.Add(heading);
            header.Children.Add(close);

            _youtube = Box(
                "youtube url or video id; enter plays");
            _youtube.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    _ = SendAsync("cast-youtube",
                        Protocol.CastYouTubeArgs(
                            _youtube.Text.Trim()));
                    e.Handled = true;
                }
            };
            var youtubeRow = Row(_youtube,
                Btn("play on tv", () => SendAsync(
                    "cast-youtube",
                    Protocol.CastYouTubeArgs(
                        _youtube.Text.Trim()))));

            // youtube search/browse (oz dec 18): fetch
            // only on enter/button, thumbnails lazy for
            // realized rows, click a result casts it.
            _search = Box(
                "search youtube; enter searches");
            _search.PreviewKeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    await SearchAsync();
                }
            };
            var searchRow = Row(_search,
                Btn("search", SearchAsync));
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
                        await SendAsync("cast-youtube",
                            Protocol.CastYouTubeArgs(
                                r.VideoId));
                    }
                }));

            _channel = Box(
                "channel name (youtube, netflix, ...); " +
                "enter launches");
            _channel.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    _ = SendAsync("cast-launch",
                        Protocol.CastLaunchArgs(
                            _channel.Text.Trim()));
                    e.Handled = true;
                }
            };
            var channelRow = Row(_channel,
                Btn("launch", () => SendAsync(
                    "cast-launch",
                    Protocol.CastLaunchArgs(
                        _channel.Text.Trim()))));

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
                ("home", "home"), ("back", "back"),
                ("info", "info"),
                ("", ""), ("up", "up"), ("", ""),
                ("left", "left"), ("ok", "ok"),
                ("right", "right"),
                ("", ""), ("down", "down"), ("", ""),
                ("rev", "rev"), ("play/pause", "play"),
                ("fwd", "fwd"),
                ("replay", "replay"), ("input", "input"),
                ("power", "power"),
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
                            Protocol.CastInputArgs(""))
                        : key == "power"
                            ? SendAsync("cast-power", null)
                            : SendAsync("cast-remote",
                                Protocol.CastRemoteArgs(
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
                SendAsync("cast-volume-down", null)));
            volume.Children.Add(Btn("mute", () =>
                SendAsync("cast-mute", null)));
            volume.Children.Add(Btn("vol +", () =>
                SendAsync("cast-volume-up", null)));

            var inputs = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 6, 0, 0),
            };
            foreach (var input in new[]
            {
                "hdmi1", "hdmi2", "hdmi3", "hdmi4",
                "tuner", "av",
            })
            {
                var name = input;
                inputs.Children.Add(Btn(name, () =>
                    SendAsync("cast-input",
                        Protocol.CastInputArgs(name))));
            }

            _text = Box(
                "type on tv (keyboard up on tv); " +
                "enter sends");
            _text.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    _ = SendAsync("cast-text",
                        Protocol.CastTextArgs(_text.Text));
                    e.Handled = true;
                }
            };
            var textRow = Row(_text,
                Btn("type", () => SendAsync("cast-text",
                    Protocol.CastTextArgs(_text.Text))));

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
                        Protocol.CastPairArgs(
                            _ip.Text.Trim()));
                    e.Handled = true;
                }
            };
            var pairSection = new StackPanel();
            pairSection.Children.Add(_tvState);
            var pairRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 6, 0, 0),
            };
            pairRow.Children.Add(Btn("find tv", () =>
                SendAsync("cast-pair",
                    Protocol.CastPairArgs(""))));
            pairRow.Children.Add(Btn("cast current song",
                () => SendAsync("cast-send",
                    Protocol.CastSendArgs(""))));
            pairRow.Children.Add(Btn("status", () =>
                SendAsync("cast-status", null)));
            pairSection.Children.Add(pairRow);
            pairSection.Children.Add(Row(_ip,
                Btn("connect ip", () =>
                    SendAsync("cast-pair",
                        Protocol.CastPairArgs(
                            _ip.Text.Trim())))));

            // song finder: library search, click casts
            // the song direct (media assistant).
            _finder = Box("find a library song; " +
                "click a result to cast it");
            _finder.TextChanged += async (_, _) =>
                await FinderAsync();
            _songs = new ListBox
            {
                Foreground = (Brush)FindResource("Ink"),
                MaxHeight = 220,
                Margin = new Thickness(0, 6, 0, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Visibility = Visibility.Collapsed,
                HorizontalContentAlignment =
                    HorizontalAlignment.Stretch,
            };
            _songs.AddHandler(
                ListBoxItem.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(
                    async (_, e) =>
                {
                    var item = ItemsControl
                        .ContainerFromElement(_songs,
                            (DependencyObject)e
                                .OriginalSource)
                        as ListBoxItem;
                    if (item?.DataContext is Track t)
                    {
                        e.Handled = true;
                        await SendAsync("cast-send",
                            Protocol.CastSendArgs(t.Id));
                    }
                }));
            var librarySection = new StackPanel();
            librarySection.Children.Add(
                SectionLabel("library songs"));
            librarySection.Children.Add(_finder);
            librarySection.Children.Add(_songs);

            _status = new TextBlock
            {
                Style = (Style)FindResource(
                    "MutedText"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0),
                Text = "layout: [cast] layout in " +
                    "options picks/orders sections.",
            };

            var browse = new StackPanel
            {
                Orientation = Orientation.Horizontal,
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
            searchSection.Children.Add(
                SectionLabel("youtube browse"));
            searchSection.Children.Add(searchRow);
            searchSection.Children.Add(browse);
            searchSection.Children.Add(_results);
            var youtubeSection = new StackPanel();
            youtubeSection.Children.Add(
                SectionLabel("youtube url"));
            youtubeSection.Children.Add(youtubeRow);
            var channelSection = new StackPanel();
            channelSection.Children.Add(
                SectionLabel("channel"));
            channelSection.Children.Add(channelRow);
            var remoteSection = new StackPanel();
            remoteSection.Children.Add(
                SectionLabel("remote"));
            remoteSection.Children.Add(remote);
            var textSection = new StackPanel();
            textSection.Children.Add(
                SectionLabel("type on tv"));
            textSection.Children.Add(textRow);

            var sections =
                new Dictionary<string, UIElement>
            {
                ["pair"] = pairSection,
                ["library"] = librarySection,
                ["youtube"] = youtubeSection,
                ["search"] = searchSection,
                ["channel"] = channelSection,
                ["remote"] = remoteSection,
                ["volume"] = volume,
                ["inputs"] = inputs,
                ["text"] = textSection,
            };
            var stack = new StackPanel();
            stack.Children.Add(header);
            foreach (var name in
                CastLayout.Parse(layoutRaw))
                stack.Children.Add(sections[name]);
            stack.Children.Add(_status);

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

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
            };
            WindowDrag.Attach(this);
        }

        // focus: youtube | launch | remote | input
        public void FocusSection(string focus)
        {
            switch (focus)
            {
                case "pair":
                    _ip.Focus();
                    break;
                case "library":
                    _finder.Focus();
                    _finder.SelectAll();
                    break;
                case "search":
                    _search.Focus();
                    _search.SelectAll();
                    break;
                case "launch":
                    _channel.Focus();
                    _channel.SelectAll();
                    break;
                case "remote":
                case "input":
                    Focus();
                    break;
                default:
                    _youtube.Focus();
                    _youtube.SelectAll();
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
        public void UpdateState(bool known,
            string device, string baseUrl, string label,
            string last, string error)
        {
            _tvState.Text = !known
                ? "no tv associated yet -- find tv " +
                  "discovers it; association is saved"
                : (device == "" ? "tv" : device) +
                  (baseUrl == "" ? "" : " @ " + baseUrl) +
                  " -- " + (label == "" ? "idle" : label) +
                  (error != "" ? "\n" + error
                      : last == "" ? "" : "\n" + last);
        }

        private async Task FinderAsync()
        {
            var query = _finder.Text.Trim();
            if (query.Length < 2 || _library == null)
            {
                _songs.Visibility =
                    Visibility.Collapsed;
                return;
            }
            if (_tracks.Count == 0)
            {
                _status.Text = "loading library...";
                _tracks = await _library();
            }
            var terms = query.ToLowerInvariant()
                .Split(new[] { ' ' },
                    StringSplitOptions
                        .RemoveEmptyEntries);
            var hits = new List<Track>();
            foreach (var t in _tracks)
            {
                var hay = (t.Title + " " + t.Artist +
                    " " + t.Album).ToLowerInvariant();
                var ok = true;
                foreach (var term in terms)
                    if (!hay.Contains(term)) ok = false;
                if (ok) hits.Add(t);
                if (hits.Count >= 50) break;
            }
            _songs.ItemsSource = hits;
            _songs.DisplayMemberPath = "Display";
            _songs.Visibility = hits.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            _status.Text = hits.Count + " songs; " +
                "click one to cast it";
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
            _status.Text = "searching youtube...";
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
                    await Http.SendAsync(req);
                var html = await resp.Content
                    .ReadAsStringAsync();
                var results =
                    YouTubeSearch.Parse(html);
                _results.ItemsSource = results;
                _results.Visibility = results.Count > 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                _status.Text = results.Count > 0
                    ? results.Count +
                      " results; click one to cast it"
                    : "no results parsed (youtube may " +
                      "have served a consent/block " +
                      "page); paste a url above instead";
            }
            catch (Exception ex)
            {
                _status.Text = "search failed: " +
                    ex.Message;
            }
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
                    Converter = LazyThumb.Instance,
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
            public static readonly LazyThumb Instance =
                new LazyThumb();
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
            JsonObject? args)
        {
            _status.Text = "sending " + cmd + "...";
            var error = await _send(cmd, args);
            _status.Text = error != ""
                ? error
                : cmd + " sent; outcome as toast + " +
                  "tv chip";
        }
    }
}
