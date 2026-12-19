using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Laplaya.Core;
using Laplaya.Core.Player;
using LaplayaWpf.Services;
using Microsoft.Win32;

namespace LaplayaWpf.Windows
{
    // library browser (ctrl+alt+win+l): artists tab (artist
    // -> tracks) + playlists tab (oz dec 14: playlists inside
    // the library viewer; the queue itself is the bar
    // slideout). repeating the keybind toggles closed; the
    // playlists entry switches tab instead of closing.
    public partial class LibraryWindow : Window
    {
        private readonly AppServices _services;
        private readonly IAppHost _host;
        private List<Track> _library = new List<Track>();
        private List<PlaylistInfo> _playlists =
            new List<PlaylistInfo>();
        private CancellationTokenSource? _filterCts;
        private bool _sortDesc;
        private string SortSpec =>
            (SortCombo.SelectedItem as string ?? "none") +
            (_sortDesc ? ":desc" : ":asc");
        public bool PlaylistsTabActive { get; private set; }

        public LibraryWindow(AppServices services, IAppHost host)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            _services = services;
            _host = host;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            FilterBox.TextChanged += (_, _) =>
            {
                ScheduleFilter();
                ApplyPlaylistFilter();
            };
            PreviewKeyDown += async (_, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
                else if (e.Key == Key.Enter &&
                    PlaylistList.IsKeyboardFocusWithin)
                {
                    e.Handled = true;
                    await Guard(() => LoadPlaylistAsync(shuffle: false));
                }
                else if (e.Key == Key.Enter && TrackList.IsKeyboardFocusWithin)
                {
                    e.Handled = true;
                    await Guard(PlaySelectedAsync);
                }
                else if (e.Key == Key.Delete && TrackList.IsKeyboardFocusWithin)
                {
                    e.Handled = true;
                    await Guard(RemoveSelectedAsync);
                }
            };
            SortCombo.ItemsSource = TrackSort.Keys;
            var def = TrackSort.Normalize(
                _services.Config.SortDefault);
            SortCombo.SelectedItem = def.Split(':')[0];
            _sortDesc = def.EndsWith(":desc");
            SortDirBtn.Content = _sortDesc ? "desc ↓" : "asc ↑";
            Loaded += async (_, _) =>
            {
                FilterBox.Focus();
                await Guard(() => LoadAsync());
            };
        }

        private async void RefreshBtn_Click(object sender,
            System.Windows.RoutedEventArgs e) =>
            await Guard(async () =>
            {
                await _services.SendAsync("library-refresh");
                await LoadAsync(force: true);
            });

        private int _loadGen;

        // stale-while-revalidate (oz dec 19): cached list
        // paints instantly, background refresh repaints
        // when it lands; force keeps the current list
        // visible while rechecking, never blanks it.
        private async Task LoadAsync(bool force = false)
        {
            int gen = ++_loadGen;
            if (_library.Count == 0)
                StatusText.Text = "loading library from " +
                    _services.Library.SourceUrl + "…";
            else if (force)
                StatusText.Text = "rechecking library…";
            var result = await _services.Library.LoadAsync(
                force, fresh => Dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        if (gen == _loadGen)
                            ApplyLibrary(fresh);
                    })));
            if (gen != _loadGen) return;
            ApplyLibrary(result);
        }

        private void ApplyLibrary(LibrarySnapshot result)
        {
            _library = result.Tracks;
            StatusText.Text =
                result.StatusLine(DateTime.UtcNow);
            ScheduleFilter(immediate: true);
        }

        private void ScheduleFilter(bool immediate = false)
        {
            _filterCts?.Cancel();
            var cts = new CancellationTokenSource();
            _filterCts = cts;
            var query = FilterBox.Text;
            var library = _library;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (!immediate) await Task.Delay(80, cts.Token);
                    var artists = LibraryBrowser.Artists(library, query);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (cts.IsCancellationRequested) return;
                        // preserve the selected artist across
                        // repaints (background refresh landing
                        // must not yank the list to the top);
                        // track multi-selection already
                        // survives by id in the selection
                        // handler.
                        var keepArtist = SelectedArtist?.Artist;
                        ArtistList.ItemsSource = artists;
                        CountText.Text = artists.Count + " artists";
                        int idx = keepArtist == null ? -1
                            : artists.FindIndex(a =>
                                a.Artist == keepArtist);
                        if (artists.Count > 0)
                            ArtistList.SelectedIndex =
                                idx >= 0 ? idx : 0;
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { _services.Log.Error("library filter", ex); }
            });
        }

        private ArtistGroup? SelectedArtist =>
            ArtistList.SelectedItem as ArtistGroup;

        private void ArtistList_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            var artist = SelectedArtist;
            // multi-selection survives sort/filter rebuilds
            // by track id (queue parity); switching artist
            // finds none of them and lands on the first row.
            var keep = new HashSet<string>(
                SelectedTracks.Select(t => t.Id));
            var tracks = artist == null ? null
                : TrackSort.Apply(artist.Tracks, SortSpec);
            TrackList.ItemsSource = tracks;
            TrackList.SelectedItems.Clear();
            if (tracks != null)
                foreach (var t in tracks)
                    if (keep.Contains(t.Id))
                        TrackList.SelectedItems.Add(t);
            if (TrackList.SelectedItems.Count == 0 &&
                tracks != null && tracks.Count > 0)
                TrackList.SelectedIndex = 0;
            UpdateSelectionLabels();
        }

        // selection in display order (oz dec 18 2026
        // 14:51 cst shift/ctrl like queue)
        private List<Track> SelectedTracks =>
            LibrarySelection.Ordered(
                TrackList.ItemsSource as IEnumerable<Track>
                    ?? Enumerable.Empty<Track>(),
                TrackList.SelectedItems.Cast<Track>());

        private void TrackList_SelectionChanged(object sender,
            SelectionChangedEventArgs e) =>
            UpdateSelectionLabels();

        private void UpdateSelectionLabels()
        {
            int n = TrackList.SelectedItems.Count;
            PlayBtn.Content = LibrarySelection.PlayLabel(n);
            QueueNextBtn.Content =
                LibrarySelection.QueueNextLabel(n);
            QueueLastBtn.Content =
                LibrarySelection.QueueLastLabel(n);
            RemoveBtn.Content =
                LibrarySelection.RemoveLabel(n);
            MenuPlay.Header = LibrarySelection.PlayLabel(n);
            MenuQueueNext.Header =
                LibrarySelection.QueueNextLabel(n);
            MenuQueueLast.Header =
                LibrarySelection.QueueLastLabel(n);
            MenuCast.Header = LibrarySelection.CastLabel(n);
            MenuRemove.Header =
                LibrarySelection.RemoveLabel(n);
        }

        private void SortCombo_SelectionChanged(object sender,
            SelectionChangedEventArgs e) =>
            ArtistList_SelectionChanged(sender, e);
        private void SortDirBtn_Click(object sender,
            RoutedEventArgs e)
        {
            _sortDesc = !_sortDesc;
            SortDirBtn.Content = _sortDesc ? "desc ↓" : "asc ↑";
            ArtistList_SelectionChanged(sender, null!);
        }
        private async Task PlaySelectedAsync()
        {
            var tracks = SelectedTracks;
            if (tracks.Count == 0) return;
            var error = await _services.SendAsync("play-track",
                Protocol.PlayTracksArgs(
                    tracks.Select(t => t.Id)));
            StatusText.Text = error != "" ? error
                : tracks.Count == 1
                    ? "playing " + tracks[0].Display
                    : "playing " + tracks.Count +
                      " selected tracks";
            if (error != "") _host.ShowError(error);
        }

        private async Task QueueSelectedAsync(bool next)
        {
            var tracks = SelectedTracks;
            if (tracks.Count == 0) return;
            var error = await _services.SendAsync("queue",
                Protocol.QueueTracksArgs(
                    tracks.Select(t => t.Id), next));
            StatusText.Text = error != ""
                ? error
                : tracks.Count == 1
                    ? (next ? "queued next: " : "queued: ") +
                      tracks[0].Display
                    : (next ? "queued next: " : "queued: ") +
                      tracks.Count + " selected tracks";
            if (error != "") _host.ShowError(error);
        }

        // delete key / remove button: removes selected
        // from the QUEUE (queue parity); library tracks
        // themselves are never deleted here.
        private async Task RemoveSelectedAsync()
        {
            var tracks = SelectedTracks;
            if (tracks.Count == 0) return;
            var error = await _services.SendAsync(
                "queue-remove-tracks",
                Protocol.QueueRemoveTracksArgs(
                    tracks.Select(t => t.Id)));
            StatusText.Text = error != "" ? error
                : "removed selected from queue";
            if (error != "") _host.ShowError(error);
        }
        private async void RemoveBtn_Click(object sender,
            RoutedEventArgs e) =>
            await Guard(RemoveSelectedAsync);

        private async Task ArtistQueueAsync(bool shuffle)
        {
            var artist = SelectedArtist;
            if (artist == null) return;
            // sys:artist playlist = exact artist grouping, daemon-side
            var error = await _services.SendAsync("playlist-load",
                Protocol.PlaylistLoadArgs("sys:artist:" + artist.Artist,
                    shuffle, play: true,
                    sort: shuffle ? "" : SortSpec));
            StatusText.Text = error != ""
                ? error
                : (shuffle ? "shuffling " : "playing ") + artist.Artist +
                  " (" + artist.TotalTrackCount + " tracks)";
            if (error != "") _host.ShowError(error);
        }

        private async void PlayBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(PlaySelectedAsync);
        private async void QueueNextBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => QueueSelectedAsync(next: true));
        private async void QueueBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => QueueSelectedAsync(next: false));
        private async void PlayArtistBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => ArtistQueueAsync(shuffle: false));
        private async void ShuffleArtistBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => ArtistQueueAsync(shuffle: true));
        private void QueueSlideoutBtn_Click(object sender, RoutedEventArgs e) =>
            _host.ShowQueue();
        // right-click on an unselected row selects just
        // it; right-click inside a multi-selection keeps
        // it so the menu acts on all of it (queue parity)
        private void TrackList_PreviewMouseRightButtonDown(
            object sender, MouseButtonEventArgs e)
        {
            var item = ItemsControl.ContainerFromElement(
                TrackList,
                (DependencyObject)e.OriginalSource)
                as ListBoxItem;
            if (item != null && !item.IsSelected)
            {
                TrackList.SelectedItems.Clear();
                item.IsSelected = true;
            }
        }
        // cast specific song (oz dec 18 13:43 cst)
        private async void CastTrackBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var tracks = SelectedTracks;
                if (tracks.Count == 0) return;
                string error;
                if (tracks.Count == 1)
                {
                    error = await _services.SendAsync(
                        "cast-send",
                        Protocol.CastSendArgs(tracks[0].Id));
                }
                else
                {
                    error = await _services.SendAsync(
                        "cast-playlist",
                        Protocol.CastTracksArgs(
                            tracks.Select(t => t.Id),
                            "selection"));
                }
                StatusText.Text = error != "" ? error
                    : tracks.Count == 1
                        ? "casting " + tracks[0].Display +
                          " to tv"
                        : "casting " + tracks.Count +
                          " selected tracks to tv";
                if (error != "") _host.ShowError(error);
            });
        private async void TrackList_MouseDoubleClick(object sender,
            MouseButtonEventArgs e) => await Guard(PlaySelectedAsync);
        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();


        public void SetTab(bool playlists)
        {
            PlaylistsTabActive = playlists;
            ArtistsTab.IsChecked = !playlists;
            PlaylistsTab.IsChecked = playlists;
            ArtistsPanel.Visibility = playlists
                ? Visibility.Collapsed : Visibility.Visible;
            PlaylistsPanel.Visibility = playlists
                ? Visibility.Visible : Visibility.Collapsed;
            if (playlists && _playlists.Count == 0)
                _ = Guard(RefreshPlaylistsAsync);
            ApplyPlaylistFilter();
        }

        private void ArtistsTab_Click(object sender,
            RoutedEventArgs e) => SetTab(false);
        private void PlaylistsTab_Click(object sender,
            RoutedEventArgs e) => SetTab(true);

        private void ApplyPlaylistFilter()
        {
            if (!PlaylistsTabActive) return;
            var q = FilterBox.Text.Trim();
            var terms = q.ToLowerInvariant().Split(
                new[] { ' ', '\t' },
                StringSplitOptions.RemoveEmptyEntries)
                .Select(ArtistNames.NormalizeTerm).ToArray();
            PlaylistList.ItemsSource = q == ""
                ? _playlists
                : _playlists.Where(pl =>
                    ArtistNames.AllTermsMatch(
                        pl.Name + " " + pl.Id, terms))
                    .ToList();
            CountText.Text = _playlists.Count + " playlists";
        }

        private PlaylistInfo? SelectedPlaylist =>
            PlaylistList.SelectedItem as PlaylistInfo;

        private async Task RefreshPlaylistsAsync()
        {
            using var http = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(8),
            };
            var json = await http.GetStringAsync(
                _services.Config.Api + "/playlists");
            if (_library.Count == 0)
            {
                var lib = await _services.Library
                    .LoadAsync(force: false);
                _library = lib.Tracks;
            }
            _playlists = Playlists.Merge(
                Playlists.SystemFromLibrary(_library),
                Playlists.ParseList(json));
            ApplyPlaylistFilter();
            StatusText.Text = _playlists.Count + " playlists (" +
                _playlists.Count(pl => pl.System) + " system)";
        }

        private async Task PlaylistSendAsync(string cmd,
            System.Text.Json.Nodes.JsonObject args, string okText)
        {
            var error = await _services.SendAsync(cmd, args);
            StatusText.Text = error != "" ? error : okText;
            if (error != "") _host.ShowError(error);
        }

        private async Task LoadPlaylistAsync(bool shuffle,
            bool append = false, bool next = false)
        {
            var pl = SelectedPlaylist;
            if (pl == null) { StatusText.Text = "pick a playlist first"; return; }
            await PlaylistSendAsync("playlist-load",
                Protocol.PlaylistLoadArgs(pl.Id, shuffle,
                    play: !append, append: append, next: next,
                    sort: shuffle ? "" : SortSpec),
                (append ? "queueing playlist "
                    : shuffle ? "shuffling playlist "
                    : "loading playlist ") + pl.Name + "…");
        }

        private async Task BuildAsync(string source)
        {
            var query = BuildQueryBox.Text.Trim();
            if (source != "all" && query == "")
            {
                StatusText.Text = "type an artist / search terms first";
                BuildQueryBox.Focus();
                return;
            }
            await PlaylistSendAsync("queue-build",
                Protocol.QueueBuildArgs(source, query,
                    shuffle: true, limit: 200),
                "building shuffled " + source + " queue…");
        }

        private async void PlayPlaylistBtn_Click(object sender,
            RoutedEventArgs e) =>
            await Guard(() => LoadPlaylistAsync(shuffle: false));
        private async void ShufflePlaylistBtn_Click(object sender,
            RoutedEventArgs e) =>
            await Guard(() => LoadPlaylistAsync(shuffle: true));
        private async void QueuePlaylistNextBtn_Click(object sender,
            RoutedEventArgs e) =>
            await Guard(() => LoadPlaylistAsync(shuffle: false,
                append: true, next: true));
        private async void RefreshPlaylistsBtn_Click(object sender,
            RoutedEventArgs e) => await Guard(RefreshPlaylistsAsync);
        private async void SavePlaylistBtn_Click(object sender,
            RoutedEventArgs e) => await Guard(async () =>
            {
                var name = SaveNameBox.Text.Trim();
                if (name == "")
                {
                    StatusText.Text = "name the playlist first";
                    SaveNameBox.Focus();
                    return;
                }
                await PlaylistSendAsync("playlist-save",
                    Protocol.PlaylistSaveArgs(name),
                    "saving playlist " + name + "…");
                await Task.Delay(1500);
                await RefreshPlaylistsAsync();
            });
        private async void BuildArtistBtn_Click(object sender,
            RoutedEventArgs e) => await Guard(() => BuildAsync("artist"));
        private async void BuildSearchBtn_Click(object sender,
            RoutedEventArgs e) => await Guard(() => BuildAsync("search"));
        private async void BuildAllBtn_Click(object sender,
            RoutedEventArgs e) => await Guard(() => BuildAsync("all"));
        private async void M3uBtn_Click(object sender,
            RoutedEventArgs e) => await Guard(async () =>
            {
                var dlg = new OpenFileDialog
                {
                    Filter = "playlists (*.m3u;*.m3u8)|*.m3u;*.m3u8|all files|*.*",
                    Title = "open playlist",
                };
                if (dlg.ShowDialog() != true) return;
                await PlaylistSendAsync("m3u-load",
                    Protocol.M3uLoadArgs(dlg.FileName),
                    "loading " + dlg.FileName + "…");
            });
        private void PlaylistList_PreviewMouseRightButtonDown(
            object sender, MouseButtonEventArgs e)
        {
            var item = ItemsControl.ContainerFromElement(
                PlaylistList,
                (DependencyObject)e.OriginalSource)
                as ListBoxItem;
            if (item != null) item.IsSelected = true;
        }
        // right-click cast playlist (oz dec 18 14:29 cst);
        // sys: ids cast directly, api playlists load
        // first then cast queue (daemon names it)
        private async void CastPlaylistBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var pl = SelectedPlaylist;
                if (pl == null) return;
                string error;
                if (pl.Id.StartsWith("sys:"))
                {
                    error = await _services.SendAsync(
                        "cast-playlist",
                        Protocol.CastPlaylistArgs(pl.Id));
                }
                else
                {
                    error = await _services.SendAsync(
                        "playlist-load",
                        Protocol.PlaylistLoadArgs(pl.Id,
                            false, play: false));
                    if (error == "")
                        error = await _services.SendAsync(
                            "cast-playlist",
                            Protocol.CastPlaylistArgs(""));
                }
                StatusText.Text = error != "" ? error
                    : "casting playlist " + pl.Name +
                      " to tv";
                if (error != "") _host.ShowError(error);
            });
        private async void PlaylistList_MouseDoubleClick(
            object sender, MouseButtonEventArgs e) =>
            await Guard(() => LoadPlaylistAsync(shuffle: false));

        private async Task Guard(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                _services.Log.Error("library window", ex);
                StatusText.Text = ex.Message;
            }
        }
    }
}
