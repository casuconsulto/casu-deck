using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core;
using Laplaya.Core.Player;
using Microsoft.Win32;

namespace CasuDeck.LaLibrary
{
    // library browser (ctrl+alt+win+l; la.library
    // module dec 20 17:55 cst continue
    // extractions, sequence after la.options):
    // artists tab (term-based filter over the
    // whole catalog -- artist/title/album/slug/
    // diacritic-folded, core LibraryBrowser) +
    // playlists tab (oz dec 14: playlists inside
    // the library viewer; the queue itself is
    // the bar slideout). repeating the keybind
    // toggles closed; the playlists entry
    // switches tab instead of closing.
    //
    // shell lends contracts v9: catalog seam
    // (stale-while-revalidate memory/disk cache,
    // stale 10m, shared with search/pond/bar;
    // daemon resync 15m daemon-side), playlists
    // fetch, typed queue/player verbs (atomic
    // multi-select blocks in display order,
    // delete = queue-only, daemon resolves ids
    // and names unknown tracks), cast action
    // seam (right-click track/selection/
    // playlist; la.cast reroutes it later),
    // queue-slideout request, window drag +
    // registration ceremony/fullscreen + pin,
    // commands/settings/ini/log, toast sink.
    // module owns this surface: filter/counts,
    // multi-select sort/filter actions, tab,
    // build/save/m3u presentation.
    public partial class LibraryWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly Action _stateChanged;
        private List<Track> _library = new List<Track>();
        private List<PlaylistInfo> _playlists =
            new List<PlaylistInfo>();
        private List<PlaylistInfo> _userPlaylists =
            new List<PlaylistInfo>();
        private bool _playlistsFetched;
        private CancellationTokenSource? _filterCts;
        private bool _sortDesc;
        // sort vocabulary is per-tab (oz dec 30 2026):
        // artists tab sorts tracks (TrackSort), playlists
        // tab sorts playlists (PlaylistSort: name/count/
        // type). track sort still rides playlist load.
        private string _trackSortKey = "none";
        private string _playlistSortKey = "none";
        private bool _playlistSortDesc;
        private bool _sortSwap;
        private bool _closed;
        private bool _drained;
        private bool _everShown;
        private string _cacheVersion = "";
        private string _restoredCacheVersion = "";
        // paint/selection suppression + filter
        // result cache (oz dec 29: backspace in
        // library search froze input and raised
        // an unhandled ui exception toast; open
        // dispatch measured 2385ms at 2664
        // tracks). repainting the artist list
        // used to cascade selection handlers
        // (artist null -> track clear -> artist
        // set -> track rebuild, each selected
        // track firing labels+state), and every
        // backspace recomputed grouping over
        // the whole catalog. suppression makes
        // one paint one rebuild; the cache
        // makes backspace to a prior query a
        // lookup; paint runs at Background
        // priority so keystrokes win.
        private bool _suppressSelection;
        private string _paintedFilterKey = "\0";
        private List<Track>? _filterCacheLibrary;
        private readonly Dictionary<string,
            List<ArtistGroup>> _filterCache =
            new Dictionary<string,
                List<ArtistGroup>>();
        private readonly object _filterCacheLock =
            new object();
        private int _playlistMergeGen;
        private ScrollViewer? _artistScroller;
        private ScrollViewer? _trackScroller;
        private ScrollViewer? _playlistScroller;

        // swap/restart restore pending until the
        // catalog + filter repaint lands
        private string? _pendingArtist;
        private HashSet<string>? _pendingTrackIds;
        private string? _pendingPlaylistId;
        private double? _pendingArtistScroll;
        private double? _pendingTrackScroll;
        private double? _pendingPlaylistScroll;
        private int _pendingCaret = -1;
        private string SortSpec =>
            _trackSortKey +
            (_sortDesc ? ":desc" : ":asc");
        private string PlaylistSortSpec =>
            _playlistSortKey +
            (_playlistSortDesc ? ":desc" : ":asc");
        public bool PlaylistsTabActive { get; private set; }
        internal bool IsOpen => IsVisible && !_closed;
        internal string CacheVersion => _cacheVersion;

        public LibraryWindow(IModuleHostContext host,
            Action stateChanged)
        {
            _host = host;
            _stateChanged = stateChanged;
            LoadLooseXaml();
            _host.AttachWindowDrag(this);
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            FilterBox.TextChanged += (_, _) =>
            {
                // input path never throws to the
                // dispatcher: a filter/state fault
                // logs named, typing continues
                try
                {
                    ScheduleFilter();
                    ApplyPlaylistFilter();
                    _stateChanged();
                }
                catch (Exception ex)
                {
                    _host.LogError(
                        "library filter input", ex);
                }
            };
            SaveNameBox.TextChanged += (_, _) =>
                _stateChanged();
            BuildQueryBox.TextChanged += (_, _) =>
                _stateChanged();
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
            var def = TrackSort.Normalize(
                _host.GetLibraryConfig().SortDefault);
            _trackSortKey = def.Split(':')[0];
            _sortDesc = def.EndsWith(":desc");
            RefreshSortCombo();
            foreach (var list in new[]
                     { ArtistList, TrackList,
                       PlaylistList })
                list.AddHandler(
                    ScrollViewer.ScrollChangedEvent,
                    new ScrollChangedEventHandler(
                        (_, _) =>
                        {
                            if (!_suppressSelection)
                                _stateChanged();
                        }));
            Loaded += async (_, _) =>
            {
                _everShown = true;
                FilterBox.Focus();
                if (_pendingCaret >= 0)
                {
                    FilterBox.SelectionStart = Math.Min(
                        _pendingCaret,
                        FilterBox.Text.Length);
                    _pendingCaret = -1;
                }
                await Guard(() => LoadAsync());
            };
            Closed += (_, _) =>
            {
                _closed = true;
                _filterCts?.Cancel();
            };
        }

        private async void RefreshBtn_Click(object sender,
            RoutedEventArgs e) =>
            await Guard(RecheckAsync);

        // button recheck: daemon resync + shell
        // cache force-refresh to completion behind
        // the v9 seam; the current list stays
        // visible while rechecking, never blanks.
        internal async Task<LibraryCatalogSnapshot?>
            RecheckAsync()
        {
            StatusText.Text = "rechecking library…";
            var result = await _host.RecheckLibraryAsync();
            if (_drained) return null;
            ApplyCatalog(result);
            if (result.DaemonError != "")
            {
                StatusText.Text =
                    "daemon resync failed: " +
                    result.DaemonError + " · " +
                    StatusText.Text;
                _host.ShowError(result.DaemonError);
            }
            _stateChanged();
            return result;
        }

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
                    _host.GetLibraryConfig()
                        .CatalogSourceUrl + "…";
            else if (force)
                StatusText.Text = "rechecking library…";
            var result = await _host
                .LoadLibraryCatalogAsync(force,
                    fresh => Dispatcher.BeginInvoke(
                        new Action(() =>
                        {
                            if (gen == _loadGen &&
                                !_drained)
                                ApplyCatalog(fresh);
                        })));
            if (gen != _loadGen || _drained) return;
            ApplyCatalog(result);
        }

        private void ApplyCatalog(
            LibraryCatalogSnapshot result)
        {
            if (result.Snapshot is not LibrarySnapshot
                    snapshot)
            {
                if (result.DaemonError != "")
                    StatusText.Text =
                        result.DaemonError;
                return;
            }
            _library = snapshot.Tracks;
            _cacheVersion = result.CacheVersion;
            StatusText.Text =
                snapshot.StatusLine(DateTime.UtcNow);
            if (_restoredCacheVersion != "" &&
                _restoredCacheVersion != _cacheVersion)
                _host.Log("la.library catalog " +
                    "changed across handoff (" +
                    _restoredCacheVersion + " -> " +
                    _cacheVersion +
                    "); selection re-applied by id");
            _restoredCacheVersion = "";
            // system playlist counts derive from
            // the catalog: a fresher catalog
            // re-merges so counts never go stale
            // behind a recheck
            if (_playlistsFetched)
            {
                // system playlists derive from the
                // whole catalog (grouping + id-set
                // joins at 2664 tracks): compute
                // off the ui thread, repaint at
                // Background; a newer catalog
                // supersedes by generation
                var library = _library;
                var user = _userPlaylists;
                int mergeGen = ++_playlistMergeGen;
                _ = Task.Run(() =>
                {
                    var merged = Playlists.Merge(
                        Playlists.SystemFromLibrary(
                            library),
                        user);
                    Dispatcher.BeginInvoke(
                        DispatcherPriority.Background,
                        new Action(() =>
                        {
                            if (_drained ||
                                mergeGen !=
                                    _playlistMergeGen)
                                return;
                            _playlists = merged;
                            ApplyPlaylistFilter();
                        }));
                });
            }
            ScheduleFilter(immediate: true);
        }

        private void ScheduleFilter(bool immediate = false)
        {
            _filterCts?.Cancel();
            var cts = new CancellationTokenSource();
            _filterCts = cts;
            var query = FilterBox.Text ?? "";
            var library = _library;
            var cacheVersion = _cacheVersion;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (!immediate) await Task.Delay(80, cts.Token);
                    if (cts.IsCancellationRequested)
                        return;
                    // backspace returns to a query
                    // already computed for this
                    // catalog: lookup, not a regroup
                    // of 2664 tracks
                    List<ArtistGroup>? artists;
                    lock (_filterCacheLock)
                    {
                        if (!ReferenceEquals(
                                _filterCacheLibrary,
                                library))
                        {
                            _filterCache.Clear();
                            _filterCacheLibrary =
                                library;
                        }
                        _filterCache.TryGetValue(
                            query, out artists);
                    }
                    if (artists == null)
                    {
                        artists = LibraryBrowser
                            .Artists(library, query);
                        lock (_filterCacheLock)
                        {
                            if (ReferenceEquals(
                                    _filterCacheLibrary,
                                    library))
                            {
                                // bounded: typing
                                // history, not a
                                // catalog copy farm
                                if (_filterCache.Count
                                        >= 64)
                                    _filterCache.Clear();
                                _filterCache[query] =
                                    artists;
                            }
                        }
                    }
                    if (cts.IsCancellationRequested)
                        return;
                    // Background: keystrokes (Input)
                    // and rendering win over the
                    // repaint; rapid backspace
                    // coalesces to the latest query
                    // instead of freezing input
                    // behind each widening paint
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (cts.IsCancellationRequested)
                            return;
                        try
                        {
                            PaintArtists(artists,
                                cacheVersion, query);
                        }
                        catch (Exception ex)
                        {
                            _host.LogError(
                                "library filter paint",
                                ex);
                        }
                    }, DispatcherPriority.Background);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    _host.LogError(
                        "library filter", ex);
                }
            });
        }

        private void PaintArtists(
            List<ArtistGroup> artists,
            string cacheVersion, string query)
        {
            if (_drained) return;
            // hidden tab: defer the paint;
            // SetTab(false) reschedules immediate
            // and pending restore stays pending
            if (PlaylistsTabActive) return;
            var key = cacheVersion + "\n" + query;
            if (key == _paintedFilterKey &&
                ArtistList.ItemsSource != null &&
                _pendingArtist == null &&
                _pendingTrackIds == null &&
                _pendingArtistScroll == null &&
                _pendingTrackScroll == null)
                return;
            _paintedFilterKey = key;
            // preserve the selected artist across
            // repaints (background refresh landing
            // must not yank the list to the top);
            // track multi-selection survives by id
            var keepArtist =
                _pendingArtist ??
                SelectedArtist?.Artist;
            _pendingArtist = null;
            var keepTracks = _pendingTrackIds ??
                new HashSet<string>(
                    SelectedTracks.Select(t => t.Id)
                        .Where(id => id != null));
            _pendingTrackIds = null;
            // one paint, one track rebuild:
            // selection handlers suppressed while
            // ItemsSource/selection churn, labels
            // + state update once in the rebuild
            _suppressSelection = true;
            try
            {
                ArtistList.ItemsSource = artists;
                CountText.Text =
                    artists.Count + " artists";
                int idx = keepArtist == null ? -1
                    : artists.FindIndex(a =>
                        a.Artist == keepArtist);
                if (artists.Count > 0)
                    ArtistList.SelectedIndex =
                        idx >= 0 ? idx : 0;
                else
                    ArtistList.SelectedIndex = -1;
            }
            finally
            {
                _suppressSelection = false;
            }
            RebuildTrackList(keepTracks);
            RestoreScroll(ArtistList,
                ref _pendingArtistScroll,
                ref _artistScroller);
            RestoreScroll(TrackList,
                ref _pendingTrackScroll,
                ref _trackScroller);
        }

        private ArtistGroup? SelectedArtist =>
            ArtistList.SelectedItem as ArtistGroup;

        private void ArtistList_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            if (_suppressSelection) return;
            try { RebuildTrackList(null); }
            catch (Exception ex)
            {
                _host.LogError(
                    "library artist selection", ex);
            }
        }

        private void RebuildTrackList(
            HashSet<string>? keep)
        {
            var artist = SelectedArtist;
            // multi-selection survives sort/filter
            // rebuilds by track id (queue parity);
            // switching artist finds none of them
            // and lands on the first row
            keep ??= _pendingTrackIds ??
                new HashSet<string>(
                    SelectedTracks.Select(t => t.Id)
                        .Where(id => id != null));
            _pendingTrackIds = null;
            var tracks = artist == null ? null
                : TrackSort.Apply(artist.Tracks,
                    SortSpec);
            _suppressSelection = true;
            try
            {
                TrackList.ItemsSource = tracks;
                TrackList.SelectedItems.Clear();
                if (tracks != null)
                    foreach (var t in tracks)
                        if (t.Id != null &&
                            keep.Contains(t.Id))
                            TrackList.SelectedItems
                                .Add(t);
                if (TrackList.SelectedItems.Count
                        == 0 &&
                    tracks != null &&
                    tracks.Count > 0)
                    TrackList.SelectedIndex = 0;
            }
            finally
            {
                _suppressSelection = false;
            }
            UpdateSelectionLabels();
            _stateChanged();
        }

        // selection in display order (oz dec 18 2026
        // 14:51 cst shift/ctrl like queue)
        private List<Track> SelectedTracks =>
            LibrarySelection.Ordered(
                TrackList.ItemsSource as IEnumerable<Track>
                    ?? Enumerable.Empty<Track>(),
                TrackList.SelectedItems.Cast<Track>());

        private void TrackList_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            if (_suppressSelection) return;
            try
            {
                UpdateSelectionLabels();
                _stateChanged();
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "library track selection", ex);
            }
        }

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

        // combo shows the active tab's sort vocabulary;
        // swapping items fires SelectionChanged, guarded.
        private void RefreshSortCombo()
        {
            _sortSwap = true;
            try
            {
                SortCombo.ItemsSource = PlaylistsTabActive
                    ? PlaylistSort.Keys : TrackSort.Keys;
                SortCombo.SelectedItem = PlaylistsTabActive
                    ? _playlistSortKey : _trackSortKey;
                var desc = PlaylistsTabActive
                    ? _playlistSortDesc : _sortDesc;
                SortDirBtn.Content =
                    desc ? "desc ↓" : "asc ↑";
                SortCombo.ToolTip = PlaylistsTabActive
                    ? "sort playlists by"
                    : "sort tracks / playlist load by";
            }
            finally { _sortSwap = false; }
        }
        private void SortCombo_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            if (_sortSwap) return;
            var key = SortCombo.SelectedItem as string
                ?? "none";
            if (PlaylistsTabActive)
            {
                _playlistSortKey = key;
                ApplyPlaylistFilter();
            }
            else
            {
                _trackSortKey = key;
                ArtistList_SelectionChanged(sender, e);
            }
            _stateChanged();
        }
        private void SortDirBtn_Click(object sender,
            RoutedEventArgs e)
        {
            if (PlaylistsTabActive)
            {
                _playlistSortDesc = !_playlistSortDesc;
                ApplyPlaylistFilter();
            }
            else
            {
                _sortDesc = !_sortDesc;
                ArtistList_SelectionChanged(sender, null!);
            }
            RefreshSortCombo();
            _stateChanged();
        }
        private async Task PlaySelectedAsync()
        {
            var tracks = SelectedTracks;
            if (tracks.Count == 0) return;
            var error = await _host
                .PlayLibraryTracksAsync(
                    tracks.Select(t => t.Id).ToArray());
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
            var error = await _host
                .QueueLibraryTracksAsync(
                    tracks.Select(t => t.Id).ToArray(),
                    next);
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
            var error = await _host
                .RemoveLibraryTracksFromQueueAsync(
                    tracks.Select(t => t.Id).ToArray());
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
            var error = await _host
                .PlayLibraryArtistAsync(artist.Artist,
                    shuffle, SortSpec);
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
            _host.ShowLibraryQueue();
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
        // cast specific song(s) (oz dec 18
        // 13:43 cst) through the v9 cast seam
        private async void CastTrackBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var tracks = SelectedTracks;
                if (tracks.Count == 0) return;
                var error = await _host
                    .CastLibraryTracksAsync(tracks
                        .Select(t => t.Id).ToArray());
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
            RefreshSortCombo();
            ArtistsPanel.Visibility = playlists
                ? Visibility.Collapsed : Visibility.Visible;
            PlaylistsPanel.Visibility = playlists
                ? Visibility.Visible : Visibility.Collapsed;
            if (playlists && !_playlistsFetched)
                _ = Guard(RefreshPlaylistsAsync);
            ApplyPlaylistFilter();
            if (!playlists)
                ScheduleFilter(immediate: true);
            _stateChanged();
        }

        private void ArtistsTab_Click(object sender,
            RoutedEventArgs e) => SetTab(false);
        private void PlaylistsTab_Click(object sender,
            RoutedEventArgs e) => SetTab(true);

        private void ApplyPlaylistFilter()
        {
            if (!PlaylistsTabActive) return;
            try
            {
                var keepId = _pendingPlaylistId ??
                    SelectedPlaylist?.Id;
                _pendingPlaylistId = null;
                var q = (FilterBox.Text ?? "")
                    .Trim();
                var terms = q.ToLowerInvariant()
                    .Split(new[] { ' ', '\t' },
                        StringSplitOptions
                            .RemoveEmptyEntries)
                    .Select(ArtistNames
                        .NormalizeTerm).ToArray();
                var shown = PlaylistSort.Apply(q == ""
                    ? _playlists
                    : _playlists.Where(pl =>
                        ArtistNames.AllTermsMatch(
                            (pl.Name ?? "") + " " +
                            (pl.Id ?? ""), terms))
                        .ToList(), PlaylistSortSpec);
                _suppressSelection = true;
                try
                {
                    if (!ReferenceEquals(
                            PlaylistList.ItemsSource,
                            shown))
                        PlaylistList.ItemsSource =
                            shown;
                    CountText.Text =
                        _playlists.Count +
                        " playlists";
                    if (keepId != null)
                    {
                        var keep = shown
                            .FirstOrDefault(pl =>
                                pl.Id == keepId);
                        if (keep != null &&
                            !ReferenceEquals(
                                PlaylistList
                                    .SelectedItem,
                                keep))
                            PlaylistList
                                .SelectedItem = keep;
                    }
                }
                finally
                {
                    _suppressSelection = false;
                }
                RestoreScroll(PlaylistList,
                    ref _pendingPlaylistScroll,
                    ref _playlistScroller);
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "library playlist filter", ex);
            }
        }

        private PlaylistInfo? SelectedPlaylist =>
            PlaylistList.SelectedItem as PlaylistInfo;

        private async Task RefreshPlaylistsAsync()
        {
            if (_library.Count == 0)
            {
                var lib = await _host
                    .LoadLibraryCatalogAsync(
                        force: false, onUpdated: null);
                ApplyCatalog(lib);
            }
            var fetched = await _host
                .FetchLibraryPlaylistsAsync();
            if (_drained) return;
            _userPlaylists = fetched.Playlists
                .OfType<PlaylistInfo>().ToList();
            _playlistsFetched = true;
            // whole-catalog grouping off ui
            var library = _library;
            var user = _userPlaylists;
            _playlists = await Task.Run(() =>
                Playlists.Merge(
                    Playlists.SystemFromLibrary(
                        library),
                    user));
            if (_drained) return;
            ApplyPlaylistFilter();
            // identity gate: api playlists hidden
            // until paired; pair affordance in
            // their place, local system lists stay
            PairDeviceBtn.Visibility =
                fetched.IdentityGated
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            SaveNameBox.IsEnabled =
                !fetched.IdentityGated;
            SavePlaylistBtn.IsEnabled =
                !fetched.IdentityGated;
            StatusText.Text = fetched.IdentityGated
                ? "🔑 your playlists are hidden: " +
                  fetched.Error +
                  " (local system playlists shown)"
                : fetched.Error != ""
                ? "playlists fetch failed: " +
                  fetched.Error +
                  " (system playlists shown)"
                : _playlists.Count + " playlists (" +
                  _playlists.Count(pl => pl.System) +
                  " system)";
            _stateChanged();
        }

        private async Task PlaylistSendAsync(
            Task<string> send, string okText)
        {
            var error = await send;
            StatusText.Text = error != "" ? error : okText;
            if (error != "") _host.ShowError(error);
        }

        private async Task LoadPlaylistAsync(bool shuffle,
            bool append = false, bool next = false)
        {
            var pl = SelectedPlaylist;
            if (pl == null) { StatusText.Text = "pick a playlist first"; return; }
            await PlaylistSendAsync(
                _host.LoadLibraryPlaylistAsync(pl.Id,
                    shuffle, append, next, SortSpec),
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
            await PlaylistSendAsync(
                _host.BuildLibraryQueueAsync(source,
                    query),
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
        private void PairDeviceBtn_Click(
            object sender, RoutedEventArgs e)
        {
            StatusText.Text =
                "pairing device: approval opens " +
                "in your browser — then refresh " +
                "playlists";
            _host.DispatchCommand("auth-pair");
        }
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
                await PlaylistSendAsync(
                    _host.SaveLibraryPlaylistAsync(name),
                    "saving playlist " + name + "…");
                await Task.Delay(1500);
                if (!_drained)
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
                await PlaylistSendAsync(
                    _host.LoadLibraryM3uAsync(
                        dlg.FileName),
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
        // right-click cast playlist (oz dec 18
        // 14:29 cst) through the v9 cast seam:
        // sys: ids cast directly, api playlists
        // load first then cast queue (daemon
        // names it) -- that split is shell-side
        // behind the seam now.
        private async void CastPlaylistBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var pl = SelectedPlaylist;
                if (pl == null) return;
                var error = await _host
                    .CastLibraryPlaylistAsync(pl.Id);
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
                if (_drained) return;
                _host.LogError("library window", ex);
                StatusText.Text = ex.Message;
            }
        }

        // ---- swap/restart state ----

        internal LibraryWindowState CaptureState() =>
            new LibraryWindowState
            {
                PlaylistsTab = PlaylistsTabActive,
                Query = FilterBox.Text ?? "",
                QueryCaret = FilterBox.SelectionStart,
                Artist = SelectedArtist?.Artist ?? "",
                TrackIds = SelectedTracks
                    .Select(t => t.Id)
                    .Where(id => id != null)
                    .ToArray(),
                PlaylistId =
                    SelectedPlaylist?.Id ?? "",
                Sort = SortSpec,
                PlaylistSort = PlaylistSortSpec,
                ArtistScroll = ScrollOffset(
                    ArtistList, ref _artistScroller),
                TrackScroll = ScrollOffset(
                    TrackList, ref _trackScroller),
                PlaylistScroll = ScrollOffset(
                    PlaylistList,
                    ref _playlistScroller),
                SaveName = SaveNameBox.Text ?? "",
                BuildQuery =
                    BuildQueryBox.Text ?? "",
                Status = StatusText.Text ?? "",
                Count = CountText.Text ?? "",
                CacheVersion = _cacheVersion,
            };

        internal void RestoreState(
            LibraryWindowState state)
        {
            _restoredCacheVersion =
                state.CacheVersion;
            _cacheVersion = state.CacheVersion;
            var sort = TrackSort.Normalize(state.Sort);
            _trackSortKey = sort.Split(':')[0];
            _sortDesc = sort.EndsWith(":desc");
            var plSort = PlaylistSort.Normalize(
                state.PlaylistSort);
            _playlistSortKey = plSort.Split(':')[0];
            _playlistSortDesc =
                plSort.EndsWith(":desc");
            RefreshSortCombo();
            _pendingArtist = state.Artist == ""
                ? null : state.Artist;
            _pendingTrackIds =
                state.TrackIds != null &&
                state.TrackIds.Length > 0
                ? new HashSet<string>(state.TrackIds)
                : null;
            _pendingPlaylistId =
                state.PlaylistId == ""
                    ? null : state.PlaylistId;
            _pendingArtistScroll = state.ArtistScroll;
            _pendingTrackScroll = state.TrackScroll;
            _pendingPlaylistScroll =
                state.PlaylistScroll;
            _pendingCaret = state.QueryCaret;
            SaveNameBox.Text = state.SaveName;
            BuildQueryBox.Text = state.BuildQuery;
            if (state.Status != "")
                StatusText.Text = state.Status;
            if (state.Count != "")
                CountText.Text = state.Count;
            // query last: its TextChanged schedules
            // the filter repaint the pending
            // selection/scroll apply onto; the
            // catalog load repaints again when it
            // lands, selection by id either way
            FilterBox.Text = state.Query;
            SetTab(state.PlaylistsTab);
            if (IsLoaded)
            {
                FilterBox.Focus();
                FilterBox.SelectionStart = Math.Min(
                    Math.Max(state.QueryCaret, 0),
                    FilterBox.Text.Length);
                _pendingCaret = -1;
            }
        }

        private static ScrollViewer? FindScroller(
            DependencyObject root)
        {
            if (root is ScrollViewer sv) return sv;
            for (int i = 0;
                 i < VisualTreeHelper
                     .GetChildrenCount(root); i++)
            {
                var found = FindScroller(
                    VisualTreeHelper.GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }

        private double ScrollOffset(ListBox list,
            ref ScrollViewer? cached)
        {
            // cached: persist capture runs on a
            // timer while typing; walking the
            // visual tree of three lists each
            // capture is ui-thread waste
            if (cached == null || !cached.IsLoaded)
                cached = FindScroller(list);
            return cached?.VerticalOffset ?? 0;
        }

        private void RestoreScroll(ListBox list,
            ref double? pending,
            ref ScrollViewer? cached)
        {
            if (pending == null) return;
            var offset = pending.Value;
            pending = null;
            var scroller = cached;
            Dispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new Action(() =>
                {
                    if (_drained) return;
                    // no UpdateLayout: forcing full
                    // layout of a 2664-track list
                    // on open froze input; the
                    // virtualizing panel knows its
                    // extent without realizing rows
                    scroller ??= FindScroller(list);
                    scroller
                        ?.ScrollToVerticalOffset(
                            offset);
                }));
            cached = scroller;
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
            NameScope.SetNameScope(this, null);
            Content = null;
        }
    }

    // swap/restart window state (module-owned
    // schema, versioned in the json the module
    // writes): open/tab/query+caret/selection
    // (artist, track ids display order, playlist
    // id)/sort/scrolls/save+build text/status/
    // count/cache version. catalog tracks
    // themselves never ride it -- the shell
    // cache re-serves them (stale-while-
    // revalidate) and selection re-applies by id.
    internal sealed class LibraryWindowState
    {
        public bool PlaylistsTab { get; set; }
        public string Query { get; set; } = "";
        public int QueryCaret { get; set; }
        public string Artist { get; set; } = "";
        public string[] TrackIds { get; set; } =
            Array.Empty<string>();
        public string PlaylistId { get; set; } = "";
        public string Sort { get; set; } = "none:asc";
        public string PlaylistSort { get; set; } =
            "none:asc";
        public double ArtistScroll { get; set; }
        public double TrackScroll { get; set; }
        public double PlaylistScroll { get; set; }
        public string SaveName { get; set; } = "";
        public string BuildQuery { get; set; } = "";
        public string Status { get; set; } = "";
        public string Count { get; set; } = "";
        public string CacheVersion { get; set; } = "";
    }
}
