using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CasuDeck.Contracts;
using Laplaya.Core;

namespace CasuDeck.LaSearch
{
    // la.search surface (oz dec 20 2026 continue
    // extractions, sequence after
    // la.screenshots): find tracks + playlists,
    // enter plays/loads, shift+enter queues
    // next, ctrl+enter queues last, queue-all
    // builds from the query. code-built, no
    // xaml at all (loose-xaml rule satisfied by
    // construction: no baml can root module
    // types in the default context); theme
    // styles resolve from shell application
    // resources by name. no catalog logic here:
    // the shell lends the shared catalog cache
    // + playlists fetch + typed verbs behind
    // the v12 host seam; filtering is core
    // UnifiedSearch, exactly as the compiled-in
    // window ran it, so ranking/cap cannot
    // drift from library/queue.
    public sealed partial class SearchWindow :
        Window
    {
        private readonly IModuleHostContext _host;
        private readonly Action _onChanged;
        private readonly TextBox _query;
        private readonly ListBox _results;
        private readonly TextBlock _count;
        private readonly TextBlock _status;
        private List<Track> _library =
            new List<Track>();
        private List<PlaylistInfo> _playlists =
            new List<PlaylistInfo>();
        private LibrarySnapshot? _lastSnapshot;
        private CancellationTokenSource?
            _filterCts;
        private int _loadGen;
        private bool _drained;
        private bool _closed;
        private bool _everShown;
        // selection/scroll a snapshot or restart
        // restore asked for, applied on the
        // first filter repaint that contains it
        private string _restoreSelectionId = "";
        private double _restoreScroll;
        internal bool IsOpen => IsVisible &&
            !_closed;

        public SearchWindow(
            IModuleHostContext host,
            Action onChanged)
        {
            _host = host;
            _onChanged = onChanged;
            Title = "la.playa find";
            Width = 580;
            Height = 440;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            MinWidth = 580;
            MinHeight = 440;
            Topmost = false;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;
            _host.AttachWindowDrag(this);

            var heading = new TextBlock
            {
                Text = "find",
                Style = (Style)FindResource(
                    "HeadingText"),
            };
            _count = new TextBlock
            {
                Style = (Style)FindResource(
                    "MutedText"),
                HorizontalAlignment =
                    HorizontalAlignment.Right,
                VerticalAlignment =
                    VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 44, 0),
            };
            var closeX = new Button
            {
                Content = "×",
                ToolTip = "close (esc)",
                HorizontalAlignment =
                    HorizontalAlignment.Right,
                VerticalAlignment =
                    VerticalAlignment.Center,
                MinWidth = 34,
                Style = (Style)FindResource(
                    "ChipButton"),
            };
            closeX.Click += (_, _) => Close();
            var header = new Grid
            {
                Background = Brushes.Transparent,
            };
            header.Children.Add(heading);
            header.Children.Add(_count);
            header.Children.Add(closeX);
            header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState ==
                        MouseButtonState.Pressed)
                    DragMove();
            };

            _query = new TextBox
            {
                Margin = new Thickness(0, 10, 0, 10),
                Style = (Style)FindResource(
                    "DarkTextBox"),
                FontSize = 14,
                ToolTip = "search tracks + " +
                    "playlists; enter plays/loads, " +
                    "shift+enter queues next, " +
                    "ctrl+enter queues last",
            };
            _query.TextChanged += (_, _) =>
            {
                ScheduleFilter();
                _onChanged();
            };

            _results = new ListBox
            {
                Style = (Style)FindResource(
                    "DarkListBox"),
                ItemTemplate = HitTemplate(),
            };
            _results.MouseDoubleClick +=
                async (_, _) =>
                    await Guard(PlaySelectedAsync);
            _results.SelectionChanged += (_, _) =>
                _onChanged();

            _status = new TextBlock
            {
                Margin = new Thickness(0, 8, 0, 0),
                Style = (Style)FindResource(
                    "MutedText"),
                TextTrimming =
                    TextTrimming.CharacterEllipsis,
            };

            var buttons = new WrapPanel
            {
                Margin = new Thickness(0, 10, 0, 0),
            };
            buttons.Children.Add(MakeButton(
                "play", "PrimaryButton", null,
                async () => await Guard(
                    PlaySelectedAsync)));
            buttons.Children.Add(MakeButton(
                "queue next", "ChipButton", null,
                async () => await Guard(
                    () => QueueSelectedAsync(
                        next: true))));
            buttons.Children.Add(MakeButton(
                "queue last", "ChipButton", null,
                async () => await Guard(
                    () => QueueSelectedAsync(
                        next: false))));
            buttons.Children.Add(MakeButton(
                "queue all results", "ChipButton",
                "build queue from current " +
                    "search results",
                async () => await Guard(
                    QueueAllAsync)));
            buttons.Children.Add(MakeButton(
                "refresh library", "ChipButton",
                null,
                async () => await Guard(
                    () => LoadLibraryAsync(
                        force: true))));
            var closeBtn = new Button
            {
                Content = "close (esc)",
                Style = (Style)FindResource(
                    "ChipButton"),
            };
            closeBtn.Click += (_, _) => Close();
            buttons.Children.Add(closeBtn);

            var grid = new Grid();
            grid.RowDefinitions.Add(
                new RowDefinition
                {
                    Height = GridLength.Auto,
                });
            grid.RowDefinitions.Add(
                new RowDefinition
                {
                    Height = GridLength.Auto,
                });
            grid.RowDefinitions.Add(
                new RowDefinition
                {
                    Height = new GridLength(1,
                        GridUnitType.Star),
                });
            grid.RowDefinitions.Add(
                new RowDefinition
                {
                    Height = GridLength.Auto,
                });
            grid.RowDefinitions.Add(
                new RowDefinition
                {
                    Height = GridLength.Auto,
                });
            Grid.SetRow(header, 0);
            Grid.SetRow(_query, 1);
            Grid.SetRow(_results, 2);
            Grid.SetRow(_status, 3);
            Grid.SetRow(buttons, 4);
            grid.Children.Add(header);
            grid.Children.Add(_query);
            grid.Children.Add(_results);
            grid.Children.Add(_status);
            grid.Children.Add(buttons);

            var border = new Border
            {
                BorderThickness =
                    new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16),
                Child = grid,
            };
            border.SetResourceReference(
                Border.BackgroundProperty, "Bg");
            border.SetResourceReference(
                Border.BorderBrushProperty, "Line");
            Content = border;

            PreviewKeyDown += OnPreviewKeyDown;
            LocationChanged += (_, _) =>
                _onChanged();
            Loaded += async (_, _) =>
            {
                _everShown = true;
                _query.Focus();
                await LoadLibraryAsync(
                    force: false);
            };
            Closed += (_, _) => _closed = true;
        }

        private Button MakeButton(string label,
            string style, string? tooltip,
            Func<Task> action)
        {
            var button = new Button
            {
                Content = label,
                Margin = new Thickness(0, 0, 6, 0),
                Style = (Style)FindResource(style),
                ToolTip = tooltip,
            };
            button.Click += async (_, _) =>
                await action();
            return button;
        }

        // title — subtitle, subtitle muted;
        // factory-built so no baml roots the
        // module generation
        private DataTemplate HitTemplate()
        {
            var panel = new FrameworkElementFactory(
                typeof(StackPanel));
            panel.SetValue(
                StackPanel.OrientationProperty,
                Orientation.Horizontal);
            var title = new FrameworkElementFactory(
                typeof(TextBlock));
            title.SetBinding(TextBlock.TextProperty,
                new Binding("Title"));
            title.SetValue(
                TextBlock.TextTrimmingProperty,
                TextTrimming.CharacterEllipsis);
            var dash = new FrameworkElementFactory(
                typeof(TextBlock));
            dash.SetValue(TextBlock.TextProperty,
                " — ");
            dash.SetResourceReference(
                TextBlock.ForegroundProperty,
                "Muted");
            var subtitle =
                new FrameworkElementFactory(
                    typeof(TextBlock));
            subtitle.SetBinding(
                TextBlock.TextProperty,
                new Binding("Subtitle"));
            subtitle.SetValue(
                TextBlock.TextTrimmingProperty,
                TextTrimming.CharacterEllipsis);
            subtitle.SetResourceReference(
                TextBlock.ForegroundProperty,
                "Muted");
            panel.AppendChild(title);
            panel.AppendChild(dash);
            panel.AppendChild(subtitle);
            return new DataTemplate
            {
                VisualTree = panel,
            };
        }

        // stale-while-revalidate (oz dec 19):
        // cached library paints + filters
        // instantly; background refresh and the
        // playlists api fetch land after and
        // repaint, neither blocks first paint.
        private async Task LoadLibraryAsync(
            bool force)
        {
            int gen = ++_loadGen;
            try
            {
                if (_library.Count == 0)
                    _status.Text =
                        "loading library from " +
                        _host.GetSearchConfig()
                            .CatalogSourceUrl + "…";
                else if (force)
                    _status.Text =
                        "rechecking library…";
                var result = await _host
                    .LoadSearchCatalogAsync(force,
                        fresh =>
                            Dispatcher.BeginInvoke(
                                new Action(() =>
                                {
                                    if (gen !=
                                            _loadGen ||
                                        _drained)
                                        return;
                                    ApplyLibrary(
                                        fresh);
                                    _ = LoadPlaylistsAsync(
                                        gen);
                                })));
                if (gen != _loadGen || _drained)
                    return; // newer load owns ui
                if (result.Snapshot is
                        LibrarySnapshot snapshot)
                    ApplyLibrary(result);
                else if (result.DaemonError != "")
                    _status.Text =
                        "library load failed: " +
                        result.DaemonError;
                await LoadPlaylistsAsync(gen);
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "search library load", ex);
                if (!_drained)
                    _status.Text =
                        "library load failed: " +
                        ex.Message;
            }
        }

        private void ApplyLibrary(
            LibraryCatalogSnapshot result)
        {
            if (result.Snapshot is not
                    LibrarySnapshot snapshot)
                return;
            _lastSnapshot = snapshot;
            _library = snapshot.Tracks;
            RenderStatus();
            ScheduleFilter(immediate: true);
        }

        private void RenderStatus()
        {
            if (_lastSnapshot == null) return;
            var line = _lastSnapshot.StatusLine(
                DateTime.UtcNow);
            if (_playlists.Count > 0 &&
                _lastSnapshot.HasTracks)
                line += " · " + _playlists.Count +
                    " playlists";
            _status.Text = line;
        }

        // system playlists from library
        // groupings + user playlists from the
        // api, merged/deduped like queue window;
        // api down = system lists still
        // searchable (shell logs the fetch)
        private async Task LoadPlaylistsAsync(
            int gen)
        {
            var system = Playlists
                .SystemFromLibrary(_library);
            var result = await _host
                .FetchSearchPlaylistsAsync();
            if (gen != _loadGen || _drained)
                return;
            _playlists = result.Error != ""
                ? system
                : Playlists.Merge(system,
                    result.Playlists
                        .Cast<PlaylistInfo>()
                        .ToList());
            RenderStatus();
            ScheduleFilter(immediate: true);
        }

        private void ScheduleFilter(
            bool immediate = false)
        {
            _filterCts?.Cancel();
            var cts = new CancellationTokenSource();
            _filterCts = cts;
            var query = _query.Text;
            var library = _library;
            var playlists = _playlists;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (!immediate)
                        await Task.Delay(80,
                            cts.Token);
                    var results = UnifiedSearch
                        .Filter(library, playlists,
                            query, cap: 200);
                    await Dispatcher.InvokeAsync(
                        () =>
                        {
                            if (cts
                                    .IsCancellationRequested ||
                                _drained)
                                return;
                            RepaintResults(results);
                        });
                }
                catch (OperationCanceledException)
                { }
                catch (Exception ex)
                {
                    _host.LogError(
                        "search filter", ex);
                }
            });
        }

        private void RepaintResults(
            List<SearchHit> results)
        {
            // keep selection across repaints
            // (refresh/playlists landing) by
            // track/playlist id when still
            // shown; a restored selection wins
            // the first repaint that holds it
            var keep = Selected;
            string keepId = _restoreSelectionId !=
                    ""
                ? _restoreSelectionId
                : keep == null ? ""
                : HitId(keep);
            _results.ItemsSource = results;
            _count.Text = results.Count +
                (results.Count >= 200
                    ? "+ shown" : " shown");
            int idx = keepId == "" ? -1
                : results.FindIndex(h =>
                    HitId(h) == keepId);
            if (results.Count > 0)
                _results.SelectedIndex =
                    idx >= 0 ? idx : 0;
            if (_restoreSelectionId != "" &&
                idx >= 0)
            {
                _restoreSelectionId = "";
                if (_restoreScroll > 0)
                {
                    var scroller = FindScroller(
                        _results);
                    scroller?.ScrollToVerticalOffset(
                        _restoreScroll);
                    _restoreScroll = 0;
                }
            }
        }

        internal static string HitId(
            SearchHit hit) => hit.IsPlaylist
            ? "pl:" + hit.Playlist!.Id
            : "tr:" + hit.Track!.Id;

        private static ScrollViewer?
            FindScroller(DependencyObject root)
        {
            for (int i = 0; i <
                    VisualTreeHelper
                        .GetChildrenCount(root);
                i++)
            {
                var child = VisualTreeHelper
                    .GetChild(root, i);
                if (child is ScrollViewer scroller)
                    return scroller;
                var found = FindScroller(child);
                if (found != null) return found;
            }
            return null;
        }

        private SearchHit? Selected =>
            _results.SelectedItem as SearchHit;

        private async void OnPreviewKeyDown(
            object sender, KeyEventArgs e)
        {
            try
            {
                switch (e.Key)
                {
                    case Key.Escape:
                        Close();
                        e.Handled = true;
                        break;
                    case Key.Enter:
                        e.Handled = true;
                        if ((Keyboard.Modifiers &
                                ModifierKeys.Shift)
                            != 0)
                            await QueueSelectedAsync(
                                next: true);
                        else if ((Keyboard.Modifiers &
                                ModifierKeys.Control)
                            != 0)
                            await QueueSelectedAsync(
                                next: false);
                        else
                            await PlaySelectedAsync();
                        break;
                    case Key.Down:
                        MoveSelection(1);
                        e.Handled = true;
                        break;
                    case Key.Up:
                        MoveSelection(-1);
                        e.Handled = true;
                        break;
                }
            }
            catch (Exception ex)
            {
                _host.LogError("search key", ex);
            }
        }

        private void MoveSelection(int delta)
        {
            if (_results.Items.Count == 0)
                return;
            int next = Math.Min(
                _results.Items.Count - 1,
                Math.Max(0,
                    _results.SelectedIndex +
                        delta));
            _results.SelectedIndex = next;
            _results.ScrollIntoView(
                _results.SelectedItem);
        }

        private async Task PlaySelectedAsync()
        {
            var hit = Selected;
            if (hit == null) return;
            string error;
            string info;
            if (hit.IsPlaylist)
            {
                error = await _host
                    .LoadSearchPlaylistAsync(
                        hit.Playlist!.Id,
                        append: false, next: false);
                info = "loading playlist " +
                    hit.Playlist.Name;
            }
            else
            {
                error = await _host
                    .PlaySearchTrackAsync(
                        hit.Track!.Id);
                info = "playing " +
                    hit.Track.Display;
            }
            if (_drained) return;
            if (error != "")
            {
                _status.Text = error;
                _host.ShowError(error);
                return;
            }
            _host.ShowInfo(info);
            Close();
        }

        private async Task QueueSelectedAsync(
            bool next)
        {
            var hit = Selected;
            if (hit == null) return;
            string error;
            if (hit.IsPlaylist)
            {
                error = await _host
                    .LoadSearchPlaylistAsync(
                        hit.Playlist!.Id,
                        append: true, next: next);
            }
            else
            {
                error = await _host
                    .QueueSearchTrackAsync(
                        hit.Track!.Id, next);
            }
            if (_drained) return;
            _status.Text = error != ""
                ? error
                : (next ? "queued next: "
                    : "queued: ") + hit.Display;
            if (error != "")
                _host.ShowError(error);
        }

        private async Task QueueAllAsync()
        {
            var query = _query.Text.Trim();
            var error = await _host
                .BuildSearchQueueAsync(
                    query == "" ? "all" : "search",
                    query);
            if (_drained) return;
            _status.Text = error != ""
                ? error
                : "queue built from search" +
                  (query == ""
                      ? " (all tracks)"
                      : ": " + query);
            if (error != "")
                _host.ShowError(error);
            else
                _host.ShowSearchQueue();
        }

        private async Task Guard(
            Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                _host.LogError(
                    "search action", ex);
                if (!_drained)
                    _status.Text = ex.Message;
            }
        }

        internal void DrainWindow()
        {
            if (_drained) return;
            _drained = true;
            _filterCts?.Cancel();
            _loadGen++;
            if (!_everShown && !_closed)
            {
                // never-shown window never raises
                // Closed; show off-screen + close
                // so pin/registry roots drop
                // (la.irc gen 3 zombie shape)
                try
                {
                    Left = -10000;
                    Top = -10000;
                    Opacity = 0;
                    Show();
                }
                catch { /* close still tried */ }
            }
            if (!_closed) Close();
        }
    }
}
