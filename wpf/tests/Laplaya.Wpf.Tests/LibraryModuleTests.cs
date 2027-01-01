using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CasuDeck.Contracts;
using CasuDeck.LaLibrary;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.library extraction (oz dec 20 17:55 cst
    // continue extractions): entry contract v9,
    // commands/settings ownership, loose xaml,
    // window filter/counts/multi-select actions/
    // recheck/cast/playlists over the v9 seam,
    // snapshot handoff with cache version.
    public sealed class LibraryModuleTests
    {
        [Fact]
        public void ManifestEntryResolves()
        {
            var entry = typeof(LibraryModule).Assembly
                .GetType(
                    "CasuDeck.LaLibrary.LibraryModule",
                    throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV9CommandsSettings()
        {
            var module = new LibraryModule();
            Assert.Equal("la.library", module.Id);
            Assert.Equal(21, module.ContractVersion);
            Assert.Equal(25, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(1, out _));
            Assert.True(ContractVersion
                .IsCompatible(8, out _));
            Assert.False(ContractVersion
                .IsCompatible(26, out var error));
            Assert.Contains("25", error);
            Assert.StartsWith("0.1.", module.Version);
            Assert.DoesNotContain("snapshot",
                module.Version);
            Assert.Equal(
                new[] { "player.library",
                    "player.library-refresh" },
                module.Commands.Select(c => c.Id));
            Assert.All(module.Commands, c =>
                Assert.Equal("library", c.Module));
            Assert.Equal(
                new[] { "library",
                    "library-refresh" },
                module.Commands.Select(c => c.Action));
            var row = Assert.Single(
                module.SettingsRows);
            Assert.Equal("player", row.Section);
            Assert.Equal("sort_default", row.Key);
        }

        [Fact]
        public void ReferencesContractsCoreOnlyLooseXaml()
        {
            var asm = typeof(LibraryModule).Assembly;
            var refs = asm.GetReferencedAssemblies()
                .Select(a => a.Name).ToList();
            Assert.Contains("CasuDeck.Contracts", refs);
            Assert.Contains("Laplaya.Core", refs);
            Assert.DoesNotContain("LaplayaWpf", refs);
            var resources =
                asm.GetManifestResourceNames();
            Assert.Contains(
                "CasuDeck.LaLibrary.LibraryWindow.xaml",
                resources);
            Assert.DoesNotContain(resources, r =>
                r.EndsWith(".baml",
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void DrainedRefusesByName()
        {
            var module = new LibraryModule();
            module.Initialize(new FakeHost());
            module.Drain();
            var ex = Assert.Throws<
                InvalidOperationException>(() =>
                module.ExecuteCommand("library"));
            Assert.Contains("la.library", ex.Message);
        }

        [Fact]
        public void IncompatibleSnapshotFreshStart()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new LibraryModule();
                module.Initialize(host);
                module.RestoreSnapshot(
                    "{\"v\":99,\"open\":true}");
                module.Activate();
                Assert.Null(host.RegisteredWindow);
                Assert.Contains(host.Logs, l =>
                    l.Contains("incompatible"));
                module.Dispose();
            });
        }

        private static void Flush(Window window)
        {
            window.Dispatcher.Invoke(() => { },
                DispatcherPriority.Background);
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { },
                DispatcherPriority.Background);
            window.UpdateLayout();
        }

        private static void WaitFor(Window window,
            Func<bool> condition, string what)
        {
            for (int i = 0; i < 100; i++)
            {
                Flush(window);
                if (condition()) return;
                Thread.Sleep(20);
            }
            Flush(window);
            Assert.True(condition(),
                "timed out waiting: " + what);
        }

        private static ListBox List(Window window,
            string name) =>
            (ListBox)window.FindName(name);

        [Fact]
        public void WindowFilterSelectActionsRecheck()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new LibraryModule();
                module.Initialize(host);
                module.ExecuteCommand("library");
                var window = host.RegisteredWindow;
                Assert.NotNull(window);
                try
                {
                    WaitFor(window!, () =>
                        List(window!, "ArtistList")
                            .Items.Count == 3,
                        "artists load");
                    Assert.Equal("3 artists",
                        ((TextBlock)window!.FindName(
                            "CountText")).Text);

                    // slug/diacritic fold: ozmos
                    // finds ożmøs whole catalog
                    var filter = (TextBox)window
                        .FindName("FilterBox");
                    filter.Text = "ozmos";
                    WaitFor(window, () =>
                        List(window, "ArtistList")
                            .Items.Count == 1 &&
                        List(window, "TrackList")
                            .Items.Count == 2,
                        "ozmos filter");
                    // title term filters tracks,
                    // not the whole artist
                    filter.Text = "such small hands";
                    WaitFor(window, () =>
                        List(window, "TrackList")
                            .Items.Count == 1,
                        "title filter");
                    filter.Text = "";
                    WaitFor(window, () =>
                        List(window, "ArtistList")
                            .Items.Count == 3,
                        "filter clear");

                    // multi-select actions act on
                    // the selection in display order
                    var artists = List(window,
                        "ArtistList");
                    artists.SelectedIndex =
                        artists.Items
                            .Cast<ArtistGroup>()
                            .ToList().FindIndex(a =>
                                a.Artist == "ożmøs");
                    Flush(window);
                    var tracks = List(window,
                        "TrackList");
                    Assert.Equal(2, tracks.Items.Count);
                    tracks.SelectedItems.Clear();
                    foreach (var item in tracks.Items)
                        tracks.SelectedItems.Add(item);
                    Flush(window);
                    Assert.Equal("play 2 tracks",
                        ((Button)window.FindName(
                            "PlayBtn")).Content);
                    ((Button)window.FindName("PlayBtn"))
                        .RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                    WaitFor(window, () =>
                        host.Played.Count == 1,
                        "play selected");
                    Assert.Equal(
                        new[] { "t-blue", "t-red" },
                        host.Played[0]);
                    ((Button)window.FindName(
                            "QueueNextBtn"))
                        .RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                    WaitFor(window, () =>
                        host.Queued.Count == 1,
                        "queue next");
                    Assert.True(host.Queued[0].Next);
                    ((MenuItem)window.FindName(
                            "MenuCast"))
                        .RaiseEvent(new RoutedEventArgs(
                            MenuItem.ClickEvent));
                    WaitFor(window, () =>
                        host.CastTracks.Count == 1,
                        "cast selection");
                    Assert.Equal(
                        new[] { "t-blue", "t-red" },
                        host.CastTracks[0]);
                    ((Button)window.FindName(
                            "RemoveBtn"))
                        .RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                    WaitFor(window, () =>
                        host.Removed.Count == 1,
                        "queue-only remove");
                    Assert.Equal(
                        new[] { "t-blue", "t-red" },
                        host.Removed[0]);

                    // button recheck: daemon resync
                    // + cache refresh behind seam
                    ((Button)window.FindName(
                            "RefreshBtn"))
                        .RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                    WaitFor(window, () =>
                        host.Rechecks == 1 &&
                        ((TextBlock)window.FindName(
                            "StatusText")).Text
                            .Contains("tracks"),
                        "button recheck");

                    // palette recheck toasts outcome
                    module.ExecuteCommand(
                        "library-refresh");
                    WaitFor(window, () =>
                        host.Rechecks == 2 &&
                        host.Infos.Any(i =>
                            i.StartsWith("library:")),
                        "palette recheck");
                }
                finally
                {
                    module.Drain();
                    module.Dispose();
                }
            });
        }

        [Fact]
        public void PlaylistsTabCastAndToggle()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new LibraryModule();
                module.Initialize(host);
                module.ExecuteCommand(
                    "library-playlists");
                var window = host.RegisteredWindow;
                Assert.NotNull(window);
                try
                {
                    WaitFor(window!, () =>
                        List(window!, "PlaylistList")
                            .Items.Count > 1,
                        "playlists load");
                    var playlists = List(window!,
                        "PlaylistList");
                    var user = playlists.Items
                        .Cast<PlaylistInfo>()
                        .First(pl => pl.Id == "user-1");
                    playlists.SelectedItem = user;
                    Flush(window!);
                    ((MenuItem)window!.FindName(
                            "MenuCastPlaylist"))
                        .RaiseEvent(new RoutedEventArgs(
                            MenuItem.ClickEvent));
                    WaitFor(window!, () =>
                        host.CastPlaylists.Count == 1,
                        "cast playlist");
                    Assert.Equal("user-1",
                        host.CastPlaylists[0]);
                    ((Button)window!.FindName(
                            "PlayPlaylistBtn"))
                        .RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                    WaitFor(window!, () =>
                        host.LoadedPlaylists.Count == 1,
                        "play playlist");
                    // same tab again toggles closed
                    module.ExecuteCommand(
                        "library-playlists");
                    Flush(window!);
                    Assert.False(window!.IsVisible);
                }
                finally
                {
                    module.Drain();
                    module.Dispose();
                }
            });
        }

        [Fact]
        public void SnapshotCarriesQuerySelectionCache()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new LibraryModule();
                module.Initialize(host);
                module.ExecuteCommand("library");
                var window = host.RegisteredWindow!;
                WaitFor(window, () =>
                    List(window, "ArtistList")
                        .Items.Count == 3,
                    "artists load");
                ((TextBox)window.FindName(
                    "FilterBox")).Text = "ozmos";
                WaitFor(window, () =>
                    List(window, "TrackList")
                        .Items.Count == 2,
                    "ozmos filter");
                var tracks = List(window, "TrackList");
                tracks.SelectedItems.Clear();
                tracks.SelectedItems.Add(
                    tracks.Items[1]);
                Flush(window);
                var snapshot = module.CaptureSnapshot();
                Assert.NotNull(snapshot);
                Assert.Contains("\"open\":true",
                    snapshot);
                Assert.Contains("ozmos", snapshot);
                Assert.Contains("t-red", snapshot);
                Assert.Contains("cache_version",
                    snapshot);
                Assert.Contains("test-cache-v1",
                    snapshot);
                module.Drain();
                module.Dispose();
                // drain persisted restart restore
                Assert.Contains(host.IniWrites, w =>
                    w.Section == "library" &&
                    w.Key == "restore.json" &&
                    (w.Value ?? "").Contains("ozmos"));

                // next generation restores open +
                // query + selection by id
                var host2 = new FakeHost();
                var module2 = new LibraryModule();
                module2.Initialize(host2);
                module2.RestoreSnapshot(snapshot);
                module2.Activate();
                var window2 = host2.RegisteredWindow;
                Assert.NotNull(window2);
                WaitFor(window2!, () =>
                    ((TextBox)window2!.FindName(
                        "FilterBox")).Text == "ozmos" &&
                    List(window2!, "TrackList")
                        .SelectedItems.Count == 1,
                    "restored query/selection");
                var selected = List(window2!,
                        "TrackList").SelectedItems
                    .Cast<Track>().Single();
                Assert.Equal("t-red", selected.Id);
                module2.Drain();
                module2.Dispose();
            });
        }


        // oz dec 29: backspace in library
        // search froze input at 2664 tracks
        // (open dispatch 2385ms). lists must
        // virtualize+recycle, backspace
        // widening must repaint correctly
        // stepwise and rapid-fire, and track
        // multi-selection survives the paint.
        [Fact]
        public void LargeCatalogBackspaceSearch()
        {
            WpfTestHost.Run(() =>
            {
                var tracks = new List<Track>();
                for (int a = 0; a < 222; a++)
                    for (int t = 0; t < 12; t++)
                        tracks.Add(new Track
                        {
                            Id = "t-" + a + "-" + t,
                            Title = "song " + t,
                            Artist = "artist-" +
                                a.ToString("000"),
                            Account = "artist-" +
                                a.ToString("000"),
                        });
                Assert.Equal(2664, tracks.Count);
                var host = new FakeHost(tracks);
                var module = new LibraryModule();
                module.Initialize(host);
                module.ExecuteCommand("library");
                var window = host.RegisteredWindow!;
                try
                {
                    WaitFor(window, () =>
                        List(window, "ArtistList")
                            .Items.Count == 222,
                        "2664-track artists load");
                    foreach (var name in new[]
                             { "ArtistList",
                               "TrackList",
                               "PlaylistList" })
                    {
                        var list = List(window, name);
                        Assert.True(VirtualizingPanel
                            .GetIsVirtualizing(list),
                            name + " virtualizing");
                        Assert.Equal(
                            VirtualizationMode
                                .Recycling,
                            VirtualizingPanel
                                .GetVirtualizationMode(
                                    list));
                        Assert.True(ScrollViewer
                            .GetCanContentScroll(
                                list),
                            name + " content scroll");
                    }
                    var filter = (TextBox)window
                        .FindName("FilterBox");
                    filter.Text = "artist-199";
                    WaitFor(window, () =>
                        List(window, "ArtistList")
                            .Items.Count == 1 &&
                        List(window, "TrackList")
                            .Items.Count == 12,
                        "narrow search");
                    // multi-selection survives a
                    // repaint to a wider query
                    var trackList = List(window,
                        "TrackList");
                    trackList.SelectedItems.Clear();
                    trackList.SelectedItems.Add(
                        trackList.Items[1]);
                    trackList.SelectedItems.Add(
                        trackList.Items[3]);
                    Flush(window);
                    Assert.Equal(2, trackList
                        .SelectedItems.Count);
                    // backspace stepwise: each
                    // widening paints, no throw,
                    // selection kept by id while
                    // the artist stays selected
                    filter.Text = "artist-19";
                    WaitFor(window, () =>
                        List(window, "ArtistList")
                            .Items.Count == 10,
                        "backspace widen 19");
                    filter.Text = "artist-1";
                    WaitFor(window, () =>
                        List(window, "ArtistList")
                            .Items.Count == 100,
                        "backspace widen 1");
                    // rapid backspace to empty:
                    // intermediate paints coalesce,
                    // final state is the catalog
                    filter.Text = "artist-";
                    filter.Text = "artist";
                    filter.Text = "artis";
                    filter.Text = "";
                    WaitFor(window, () =>
                        List(window, "ArtistList")
                            .Items.Count == 222,
                        "backspace to empty");
                    Assert.Equal("222 artists",
                        ((TextBlock)window.FindName(
                            "CountText")).Text);
                    Assert.DoesNotContain(host.Logs,
                        l => l.Contains(
                            "library filter"));
                }
                finally
                {
                    module.Drain();
                    module.Dispose();
                }
            });
        }

        internal sealed class FakeHost :
            IModuleHostContext
        {
            private readonly List<Track>? _tracks;
            public FakeHost(List<Track>? tracks = null)
            {
                _tracks = tracks;
            }

            public string ModuleId => "la.library";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => "";
            public List<string> Logs { get; } =
                new List<string>();
            public List<string> Infos { get; } =
                new List<string>();
            public List<string[]> Played { get; } =
                new List<string[]>();
            public List<(string[] Ids, bool Next)>
                Queued { get; } =
                new List<(string[], bool)>();
            public List<string[]> Removed { get; } =
                new List<string[]>();
            public List<string[]> CastTracks { get; } =
                new List<string[]>();
            public List<string> CastPlaylists
                { get; } = new List<string>();
            public List<string> LoadedPlaylists
                { get; } = new List<string>();
            public List<ModuleIniWrite> IniWrites
                { get; } = new List<ModuleIniWrite>();
            public int Rechecks;
            public LibraryWindow? RegisteredWindow
                { get; private set; }
            private bool _pinned;

            private static List<Track> Tracks() =>
                new List<Track>
                {
                    new Track
                    {
                        Id = "t-blue",
                        Title = "blue",
                        Artist = "ożmøs",
                        Account = "ozmos",
                    },
                    new Track
                    {
                        Id = "t-red",
                        Title = "red",
                        Artist = "ożmøs",
                        Account = "ozmos",
                    },
                    new Track
                    {
                        Id = "t-hands",
                        Title = "such small hands",
                        Artist = "morbid",
                        Account = "morbid",
                    },
                    new Track
                    {
                        Id = "t-other",
                        Title = "other song",
                        Artist = "morbid",
                        Account = "morbid",
                    },
                    new Track
                    {
                        Id = "t-ankal",
                        Title = "bad",
                        Artist = "A N . K A L × B A D",
                        Account = "an-kal-x-bad",
                    },
                };

            private LibraryCatalogSnapshot
                Catalog() =>
                new LibraryCatalogSnapshot
                {
                    Snapshot = new LibrarySnapshot
                    {
                        Tracks = _tracks ?? Tracks(),
                        Source =
                            "https://example.test/" +
                            "data.json",
                        LoadedAt = DateTime.UtcNow,
                    },
                    SourceUrl =
                        "https://example.test/data.json",
                    CacheVersion = "test-cache-v1",
                };

            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) => Logs.Add(message);
            public string? GetIniValue(string section,
                string key) => null;
            public IReadOnlyDictionary<string, string>
                GetIniSection(string section) =>
                new Dictionary<string, string>();
            public Task SetIniValuesAsync(
                IReadOnlyList<ModuleIniWrite> writes)
            {
                IniWrites.AddRange(writes);
                return Task.CompletedTask;
            }
            public IModuleWindowHandle RegisterWindow(
                object window,
                ModuleWindowDescriptor descriptor,
                Action<bool>? onFullscreenChanged = null)
            {
                _pinned = descriptor.DefaultPinned;
                RegisteredWindow =
                    window as LibraryWindow;
                return new DeadHandle(descriptor.Key);
            }
            public void RequestOptions(string focusGroup)
                { }
            public void RequestPalette(string mode) { }
            public IDisposable SubscribeAudio(
                Action<AudioBandsFrame> cb) =>
                new NoopDisposable();
            public bool CeremonyActive => false;
            public IDisposable SubscribeKeycaps(
                Action<KeycapEvent> cb,
                Action<bool> ceremony) =>
                new NoopDisposable();
            public void ShowInfo(string message) =>
                Infos.Add(message);
            public void ShowError(string message) =>
                Logs.Add("error: " + message);
            public void AttachWindowDrag(object window)
                { }
            public void AttachWindowPin(object window,
                string key) =>
                AttachWindowPin(window, key, false);
            public void AttachWindowPin(object window,
                string key, bool pinned)
            {
                _pinned = pinned;
                if (window is Window w)
                    w.Topmost = pinned;
            }
            public bool IsWindowPinned(object window) =>
                _pinned;
            public void BringWindowToFront(
                object window, string label)
            {
                if (window is Window w && w.IsVisible)
                    w.Activate();
            }

            public LibraryConfigSnapshot
                GetLibraryConfig() =>
                new LibraryConfigSnapshot
                {
                    SortDefault = "none:asc",
                    CatalogSourceUrl =
                        "https://example.test/data.json",
                    RestoreState = true,
                };

            public Task<LibraryCatalogSnapshot>
                LoadLibraryCatalogAsync(bool force,
                    Action<LibraryCatalogSnapshot>?
                        onUpdated) =>
                Task.FromResult(Catalog());

            public Task<LibraryCatalogSnapshot>
                RecheckLibraryAsync()
            {
                Rechecks++;
                return Task.FromResult(Catalog());
            }

            public Task<LibraryPlaylistsSnapshot>
                FetchLibraryPlaylistsAsync() =>
                Task.FromResult(
                    new LibraryPlaylistsSnapshot
                    {
                        Playlists = new object[]
                        {
                            new PlaylistInfo
                            {
                                Id = "user-1",
                                Name = "favorites",
                                TrackCount = 2,
                            },
                        },
                    });

            public Task<string> PlayLibraryTracksAsync(
                string[] trackIds)
            {
                Played.Add(trackIds);
                return Task.FromResult("");
            }
            public Task<string> QueueLibraryTracksAsync(
                string[] trackIds, bool next)
            {
                Queued.Add((trackIds, next));
                return Task.FromResult("");
            }
            public Task<string>
                RemoveLibraryTracksFromQueueAsync(
                    string[] trackIds)
            {
                Removed.Add(trackIds);
                return Task.FromResult("");
            }
            public Task<string> LoadLibraryPlaylistAsync(
                string playlistId, bool shuffle,
                bool append, bool next, string sort)
            {
                LoadedPlaylists.Add(playlistId);
                return Task.FromResult("");
            }
            public Task<string> CastLibraryTracksAsync(
                string[] trackIds)
            {
                CastTracks.Add(trackIds);
                return Task.FromResult("");
            }
            public Task<string> CastLibraryPlaylistAsync(
                string playlistId)
            {
                CastPlaylists.Add(playlistId);
                return Task.FromResult("");
            }

            private sealed class NoopDisposable :
                IDisposable
            {
                public void Dispose() { }
            }

            private sealed class DeadHandle :
                IModuleWindowHandle
            {
                public DeadHandle(string key) =>
                    Key = key;
                public string Key { get; }
                public bool IsFullscreenHidden => false;
                public void SetPinned(bool pinned) { }
                public void Dispose() { }
            }
        }
    }
}
