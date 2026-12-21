using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaScreenshots
{
    // screenshot indexer search (oz dec 16 2026;
    // la.screenshots module window dec 20 2026):
    // query hits the box index (GET
    // /screenshots/search, or /recent when empty)
    // with thumbnails from the url; offline/token-
    // missing falls back to the local mirror and
    // says so. enter/double-click copies url
    // through the shell clipboard seam. code-built,
    // no xaml (loose-xaml rule by construction).
    public sealed class ScreenshotsWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly ScreenshotPipeline _service;
        private readonly TextBox _query;
        private readonly TextBlock _status;
        private readonly ListBox _results;
        private List<ScreenshotWire.ServerRow> _rows =
            new List<ScreenshotWire.ServerRow>();
        private CancellationTokenSource? _searchCts;
        private int _searchSeq;

        public ScreenshotsWindow(
            IModuleHostContext host,
            ScreenshotPipeline service)
        {
            _host = host;
            _service = service;
            Title = "casu-deck screenshots";
            Width = 760;
            Height = 640;
            MinWidth = 520;
            MinHeight = 420;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Topmost = false;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;

            var heading = new TextBlock
            {
                Text = "screenshots",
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

            _query = new TextBox
            {
                Style = (Style)FindResource(
                    "DarkTextBox"),
                Margin = new Thickness(0, 10, 0, 6),
                ToolTip = "search the screenshot index; " +
                    "empty = recent; enter copies url",
            };
            _query.TextChanged += (_, _) =>
            {
                if (!_suppressQueryRefresh)
                    _ = RefreshAsync();
            };
            _query.PreviewKeyDown += QueryKeyDown;

            _status = new TextBlock
            {
                Style = (Style)FindResource(
                    "MutedText"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
            };

            _results = new ListBox
            {
                Style = (Style)FindResource(
                    "DarkListBox"),
                ItemContainerStyle = (Style)FindResource(
                    "DarkListBoxItem"),
            };
            ScrollViewer
                .SetHorizontalScrollBarVisibility(
                    _results,
                    ScrollBarVisibility.Disabled);
            _results.MouseDoubleClick += (_, _) =>
                CopySelected();
            _results.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    CopySelected();
                    e.Handled = true;
                }
            };

            var footer = new TextBlock
            {
                Style = (Style)FindResource(
                    "MutedText"),
                Margin = new Thickness(0, 10, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Text = "up/down picks, enter copies " +
                    "the url, esc closes. search is " +
                    "the box index (fts + vectors); " +
                    "local mirror only when offline.",
            };

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition
                { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition
                { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition
                { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition
                { Height = new GridLength(1,
                    GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition
                { Height = GridLength.Auto });
            Grid.SetRow(header, 0);
            Grid.SetRow(_query, 1);
            Grid.SetRow(_status, 2);
            Grid.SetRow(_results, 3);
            Grid.SetRow(footer, 4);
            grid.Children.Add(header);
            grid.Children.Add(_query);
            grid.Children.Add(_status);
            grid.Children.Add(_results);
            grid.Children.Add(footer);

            Content = new Border
            {
                Background = (Brush)FindResource("Bg"),
                BorderBrush = (Brush)FindResource(
                    "Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16),
                Child = grid,
            };

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
            };
            _service.Changed += OnServiceChanged;
            Closed += (_, _) =>
            {
                _service.Changed -= OnServiceChanged;
                _searchCts?.Cancel();
            };
            Loaded += (_, _) =>
            {
                _ = RefreshAsync();
                _query.Focus();
            };
            _host.AttachWindowDrag(this);
        }

        private void OnServiceChanged()
        {
            Dispatcher.BeginInvoke(new Action(() =>
                _ = RefreshAsync()));
        }

        public void FocusQuery()
        {
            _ = RefreshAsync();
            _query.Focus();
            _query.SelectAll();
        }

        private async Task RefreshAsync()
        {
            var seq = ++_searchSeq;
            _searchCts?.Cancel();
            _searchCts = new CancellationTokenSource();
            var ct = _searchCts.Token;
            var text = _query.Text;
            try
            {
                // small debounce: typing should not fire
                // a search per keystroke at the box.
                // explicit dispatcher marshal for the
                // ui half: never rely on a captured
                // synchronization context (ci 389
                // cross-thread refresh).
                await Task.Delay(250, ct)
                    .ConfigureAwait(false);
                var outcome = await _service.SearchAsync(
                        text, ct)
                    .ConfigureAwait(false);
                if (seq != _searchSeq) return;
                await Dispatcher.InvokeAsync(() =>
                {
                if (seq != _searchSeq) return;
                _rows = outcome.Rows;
                _status.Text = _service.StatusText() +
                    "\nresults: " + _rows.Count +
                    (outcome.FromServer
                        ? " (box index)"
                        : " (" + outcome.Note + ")");
                _results.Items.Clear();
                foreach (var row in _rows)
                    _results.Items.Add(Row(row));
                if (_results.Items.Count > 0)
                    _results.SelectedIndex = 0;
                if (_pendingRestore != null)
                {
                    var restore = _pendingRestore;
                    _pendingRestore = null;
                    if (restore.SelectedIndex >= 0 &&
                        restore.SelectedIndex <
                            _results.Items.Count)
                        _results.SelectedIndex =
                            restore.SelectedIndex;
                    var scroll = FindScrollViewer();
                    scroll?.ScrollToVerticalOffset(
                        restore.ScrollOffset);
                }
                });
            }
            catch (OperationCanceledException)
            {
                // superseded by a newer query
            }
            catch (Exception ex)
            {
                // refresh racing teardown must not take
                // the deck down; named, never silent
                _host.LogError(
                    "screenshots search refresh", ex);
            }
        }

        private void QueryKeyDown(object sender,
            KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CopySelected();
                e.Handled = true;
            }
            else if (e.Key == Key.Down &&
                     _results.Items.Count > 0)
            {
                _results.SelectedIndex = Math.Min(
                    _results.Items.Count - 1,
                    _results.SelectedIndex + 1);
                _results.ScrollIntoView(
                    _results.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Up &&
                     _results.Items.Count > 0)
            {
                _results.SelectedIndex = Math.Max(0,
                    _results.SelectedIndex - 1);
                _results.ScrollIntoView(
                    _results.SelectedItem);
                e.Handled = true;
            }
        }

        private void CopySelected()
        {
            var i = _results.SelectedIndex;
            if (i < 0 || i >= _rows.Count) return;
            var row = _rows[i];
            if (row.Url == "")
            {
                _status.Text =
                    (row.FileName == ""
                        ? "screenshot"
                        : row.FileName) +
                    ": no url yet (state " +
                    row.LocalState + ")";
                return;
            }
            _host.CopyScreenshotUrl(row.Url);
            _status.Text = "copied " + row.Url;
        }

        public bool IsOpen => IsVisible;

        // snapshot/restart state: query + caret,
        // selection, scroll. restoring sets the
        // query without a search per keystroke,
        // refreshes once, then re-applies
        // selection/scroll over the fresh rows;
        // it never uploads or copies.
        public ScreenshotsWindowState CaptureState()
        {
            var scroll = FindScrollViewer();
            return new ScreenshotsWindowState
            {
                Query = _query.Text,
                Caret = _query.CaretIndex,
                SelectedIndex =
                    _results.SelectedIndex,
                ScrollOffset =
                    scroll?.VerticalOffset ?? 0,
            };
        }

        private ScreenshotsWindowState?
            _pendingRestore;

        public void RestoreState(
            ScreenshotsWindowState state)
        {
            _pendingRestore = state;
            _suppressQueryRefresh = true;
            try
            {
                _query.Text = state.Query;
                _query.CaretIndex = Math.Min(
                    state.Caret, _query.Text.Length);
            }
            finally
            {
                _suppressQueryRefresh = false;
            }
            _ = RefreshAsync();
        }

        private bool _suppressQueryRefresh;

        private ScrollViewer? FindScrollViewer()
        {
            for (int i = 0; i <
                     VisualTreeHelper
                         .GetChildrenCount(_results);
                 i++)
            {
                var child = VisualTreeHelper
                    .GetChild(_results, i);
                if (child is ScrollViewer sv)
                    return sv;
                var nested = FindScrollViewer(child);
                if (nested != null) return nested;
            }
            return null;
        }

        private static ScrollViewer?
            FindScrollViewer(DependencyObject root)
        {
            for (int i = 0; i <
                     VisualTreeHelper
                         .GetChildrenCount(root);
                 i++)
            {
                var child = VisualTreeHelper
                    .GetChild(root, i);
                if (child is ScrollViewer sv)
                    return sv;
                var nested = FindScrollViewer(child);
                if (nested != null) return nested;
            }
            return null;
        }

        // generation drain: unhook pipeline
        // events + close; a live window left
        // behind would pin the generation.
        public void DrainWindow()
        {
            _service.Changed -= OnServiceChanged;
            _searchCts?.Cancel();
            try { Close(); } catch { }
        }

        private Grid Row(ScreenshotWire.ServerRow row)
        {
            var grid = new Grid
            {
                Margin = new Thickness(2, 4, 2, 4),
            };
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                    { Width = new GridLength(168) });
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                {
                    Width = new GridLength(1,
                        GridUnitType.Star),
                });

            var thumb = new Image
            {
                Width = 160,
                Height = 96,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment =
                    VerticalAlignment.Top,
            };
            try
            {
                // thumbnails from the url (contract);
                // local original when we have it (faster,
                // works offline)
                var source = row.LocalPath != "" &&
                             File.Exists(row.LocalPath)
                    ? new Uri(row.LocalPath)
                    : row.Url != ""
                        ? new Uri(row.Url)
                        : null;
                if (source != null)
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption =
                        BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 320;
                    bmp.UriSource = source;
                    bmp.EndInit();
                    thumb.Source = bmp;
                }
            }
            catch
            {
                // thumbnail optional; row carries text
            }
            grid.Children.Add(thumb);

            var text = new StackPanel();
            var title = row.Title != ""
                ? row.Title
                : row.Slug != ""
                    ? row.Slug
                    : row.FileName;
            text.Children.Add(new TextBlock
            {
                Text = title,
                Style = (Style)FindResource(
                    "BaseText"),
                TextWrapping = TextWrapping.Wrap,
            });
            var meta =
                (row.CapturedAt?.ToLocalTime()
                    .ToString("yyyy-MM-dd HH:mm") ??
                 "") +
                (row.App == ""
                    ? "" : " · " + row.App) +
                (row.Status == ""
                    ? "" : " · " + row.Status) +
                (row.Tags.Count == 0
                    ? ""
                    : " · " + string.Join(", ",
                        row.Tags));
            text.Children.Add(new TextBlock
            {
                Text = meta,
                Style = (Style)FindResource(
                    "MutedText"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
            });
            var body = row.Description != ""
                ? row.Description
                : row.Ocr;
            if (body != "")
                text.Children.Add(new TextBlock
                {
                    Text = body,
                    Style = (Style)FindResource(
                        "MutedText"),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 48,
                    TextTrimming =
                        TextTrimming
                            .CharacterEllipsis,
                });
            text.Children.Add(new TextBlock
            {
                Text = row.Url == ""
                    ? "(no url yet)"
                    : row.Url,
                Style = (Style)FindResource(
                    "MutedText"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
            });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            return grid;
        }
    }
}
