using System;
using System.Collections.Generic;
using System.Threading;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Laplaya.Core;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    public partial class SearchWindow : Window
    {
        private readonly AppServices _services;
        private readonly IAppHost _host;
        private List<Track> _library = new List<Track>();
        private List<PlaylistInfo> _playlists = new List<PlaylistInfo>();
        private CancellationTokenSource? _filterCts;
        private int _loadGen;

        // ui state restore (oz dec 16 2026 21:32 cst):
        // the query survives restart/update; setting it
        // re-filters through the normal TextChanged path
        public string Query
        {
            get => QueryBox.Text;
            set
            {
                if (QueryBox.Text != value)
                    QueryBox.Text = value;
                QueryBox.CaretIndex = QueryBox.Text.Length;
            }
        }

        public SearchWindow(AppServices services, IAppHost host)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            _services = services;
            _host = host;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            QueryBox.TextChanged += (_, _) => ScheduleFilter();
            PreviewKeyDown += OnPreviewKeyDown;
            Loaded += async (_, _) =>
            {
                QueryBox.Focus();
                await LoadLibraryAsync(force: false);
            };
        }

        private LibrarySnapshot? _lastSnapshot;

        // stale-while-revalidate (oz dec 19): cached
        // library paints + filters instantly; background
        // refresh and the playlists api fetch land after
        // and repaint, neither blocks first paint.
        private async Task LoadLibraryAsync(bool force)
        {
            int gen = ++_loadGen;
            try
            {
                if (_library.Count == 0)
                    StatusText.Text =
                        "loading library from " +
                        _services.Library.SourceUrl + "…";
                else if (force)
                    StatusText.Text = "rechecking library…";
                var result = await _services.Library
                    .LoadAsync(force, fresh =>
                        Dispatcher.BeginInvoke(new Action(
                            () =>
                            {
                                if (gen != _loadGen) return;
                                ApplyLibrary(fresh);
                                _ = LoadPlaylistsAsync(gen);
                            })));
                if (gen != _loadGen) return; // newer load owns the ui
                ApplyLibrary(result);
                await LoadPlaylistsAsync(gen);
            }
            catch (Exception ex)
            {
                _services.Log.Error("search library load", ex);
                StatusText.Text = "library load failed: " + ex.Message;
            }
        }

        private void ApplyLibrary(LibrarySnapshot result)
        {
            _lastSnapshot = result;
            _library = result.Tracks;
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
            StatusText.Text = line;
        }

        // system playlists from library groupings + user
        // playlists from the api, merged/deduped like queue window
        private async Task LoadPlaylistsAsync(int gen)
        {
            var system = Playlists.SystemFromLibrary(_library);
            try
            {
                using var http = new HttpClient
                    { Timeout = TimeSpan.FromSeconds(8) };
                var json = await http.GetStringAsync(
                    _services.Config.Api + "/playlists");
                if (gen != _loadGen) return;
                _playlists = Playlists.Merge(system,
                    Playlists.ParseList(json));
            }
            catch (Exception ex)
            {
                _services.Log.Error("search playlists fetch", ex);
                if (gen != _loadGen) return;
                _playlists = system; // system lists still searchable
            }
            RenderStatus();
            ScheduleFilter(immediate: true);
        }

        private void ScheduleFilter(bool immediate = false)
        {
            _filterCts?.Cancel();
            var cts = new CancellationTokenSource();
            _filterCts = cts;
            var query = QueryBox.Text;
            var library = _library;
            var playlists = _playlists;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (!immediate) await Task.Delay(80, cts.Token);
                    var results = UnifiedSearch.Filter(library, playlists, query, cap: 200);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (cts.IsCancellationRequested) return;
                        // keep selection across repaints
                        // (refresh/playlists landing) by
                        // track/playlist id when still shown
                        var keep = Selected;
                        string keepId = keep == null ? ""
                            : keep.IsPlaylist
                                ? "pl:" + keep.Playlist!.Id
                                : "tr:" + keep.Track!.Id;
                        ResultsList.ItemsSource = results;
                        CountText.Text = results.Count +
                            (results.Count >= 200 ? "+ shown" : " shown");
                        int idx = keepId == "" ? -1
                            : results.FindIndex(h =>
                                (h.IsPlaylist
                                    ? "pl:" + h.Playlist!.Id
                                    : "tr:" + h.Track!.Id)
                                == keepId);
                        if (results.Count > 0)
                            ResultsList.SelectedIndex =
                                idx >= 0 ? idx : 0;
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    _services.Log.Error("search filter", ex);
                }
            });
        }

        private SearchHit? Selected => ResultsList.SelectedItem as SearchHit;

        private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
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
                        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                            await QueueSelectedAsync(next: true);
                        else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                            await QueueSelectedAsync(next: false);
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
                _services.Log.Error("search key", ex);
            }
        }

        private void MoveSelection(int delta)
        {
            if (ResultsList.Items.Count == 0) return;
            int next = Math.Min(ResultsList.Items.Count - 1,
                Math.Max(0, ResultsList.SelectedIndex + delta));
            ResultsList.SelectedIndex = next;
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
        }

        private async Task PlaySelectedAsync()
        {
            var hit = Selected;
            if (hit == null) return;
            string error;
            string info;
            if (hit.IsPlaylist)
            {
                error = await _services.SendAsync("playlist-load",
                    Protocol.PlaylistLoadArgs(hit.Playlist!.Id,
                        shuffle: false, play: true));
                info = "loading playlist " + hit.Playlist.Name;
            }
            else
            {
                error = await _services.SendAsync("play-track",
                    Protocol.PlayTrackArgs(hit.Track!.Id));
                info = "playing " + hit.Track.Display;
            }
            if (error != "")
            {
                StatusText.Text = error;
                _host.ShowError(error);
                return;
            }
            _host.ShowInfo(info);
            Close();
        }

        private async Task QueueSelectedAsync(bool next)
        {
            var hit = Selected;
            if (hit == null) return;
            string error;
            if (hit.IsPlaylist)
            {
                error = await _services.SendAsync("playlist-load",
                    Protocol.PlaylistLoadArgs(hit.Playlist!.Id,
                        shuffle: false, play: false,
                        append: true, next: next));
            }
            else
            {
                error = await _services.SendAsync("queue",
                    Protocol.QueueArgs(hit.Track!.Id, next));
            }
            StatusText.Text = error != ""
                ? error
                : (next ? "queued next: " : "queued: ") + hit.Display;
            if (error != "") _host.ShowError(error);
        }

        private async void PlayBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(PlaySelectedAsync);

        private async void QueueNextBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => QueueSelectedAsync(next: true));

        private async void QueueBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => QueueSelectedAsync(next: false));

        private async void QueueAllBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var query = QueryBox.Text.Trim();
                var error = await _services.SendAsync("queue-build",
                    Protocol.QueueBuildArgs(
                        query == "" ? "all" : "search", query,
                        shuffle: false, limit: 200));
                StatusText.Text = error != ""
                    ? error
                    : "queue built from search" +
                      (query == "" ? " (all tracks)" : ": " + query);
                if (error != "") _host.ShowError(error);
                else _host.ShowQueue();
            });

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => LoadLibraryAsync(force: true));

        private async void ResultsList_MouseDoubleClick(object sender,
            MouseButtonEventArgs e) => await Guard(PlaySelectedAsync);

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private async Task Guard(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                _services.Log.Error("search action", ex);
                StatusText.Text = ex.Message;
            }
        }
    }
}
