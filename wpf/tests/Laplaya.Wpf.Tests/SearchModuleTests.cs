using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CasuDeck.Contracts;
using CasuDeck.LaSearch;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.search extraction (oz dec 20 17:55 cst
    // continue extractions): entry contract
    // v12, command ownership, no baml, window
    // toggle/filter/verb dispatch over the v12
    // seam, playlist merge, snapshot handoff
    // with query+selection, legacy seed,
    // restart restore.
    public sealed class SearchModuleTests
    {
        [Fact]
        public void ManifestEntryResolves()
        {
            var entry = typeof(SearchModule).Assembly
                .GetType("CasuDeck.LaSearch.SearchModule",
                    throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV12Commands()
        {
            var module = new SearchModule();
            Assert.Equal("la.search", module.Id);
            Assert.Equal(12, module.ContractVersion);
            Assert.Equal(18, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(1, out _));
            Assert.True(ContractVersion
                .IsCompatible(11, out _));
            Assert.False(ContractVersion
                .IsCompatible(19, out var error));
            Assert.Contains("18", error);
            Assert.StartsWith("0.1.", module.Version);
            Assert.DoesNotContain("snapshot",
                module.Version);
            var command = Assert.Single(
                module.Commands);
            Assert.Equal("player.search",
                command.Id);
            Assert.Equal("search", command.Module);
            Assert.Equal("search tracks",
                command.Title);
            Assert.Equal("search", command.Action);
            // no ini knobs of its own: restore.json
            // is written state, registry-excluded
            Assert.Empty(module.SettingsRows);
        }

        [Fact]
        public void ReferencesContractsCoreOnlyNoBaml()
        {
            var asm = typeof(SearchModule).Assembly;
            var refs = asm.GetReferencedAssemblies()
                .Select(a => a.Name).ToList();
            Assert.Contains("CasuDeck.Contracts",
                refs);
            Assert.Contains("Laplaya.Core", refs);
            Assert.DoesNotContain("LaplayaWpf", refs);
            var resources =
                asm.GetManifestResourceNames();
            Assert.DoesNotContain(resources, r =>
                r.EndsWith(".baml",
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void DrainedRefusesByName()
        {
            var module = new SearchModule();
            module.Initialize(new FakeHost());
            module.Drain();
            var ex = Assert.Throws<
                InvalidOperationException>(() =>
                module.ExecuteCommand("search"));
            Assert.Contains("la.search", ex.Message);
        }

        [Fact]
        public void IncompatibleSnapshotFreshStart()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new SearchModule();
                module.Initialize(host);
                module.RestoreSnapshot(
                    "{\"v\":99,\"open\":true}");
                module.Activate();
                Assert.Null(host.RegisteredWindow);
                Assert.Contains(host.Logs, l =>
                    l.Contains("incompatible"));
                module.Drain();
                module.Dispose();
            });
        }

        private static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new Action(() =>
                    frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        private static void WaitFor(
            Func<bool> condition, string what,
            FakeHost? host = null)
        {
            for (int i = 0; i < 400; i++)
            {
                if (condition()) return;
                Pump();
                Thread.Sleep(25);
            }
            var logs = host == null ? ""
                : " logs: " + string.Join(" | ",
                    host.Logs.TakeLast(12));
            Assert.True(condition(),
                "timed out waiting for " + what +
                logs);
        }

        internal static IEnumerable<T>
            Descendants<T>(DependencyObject root)
            where T : DependencyObject
        {
            for (var i = 0; i <
                    VisualTreeHelper
                        .GetChildrenCount(root);
                i++)
            {
                var child = VisualTreeHelper
                    .GetChild(root, i);
                if (child is T hit) yield return hit;
                foreach (var d in
                        Descendants<T>(child))
                    yield return d;
            }
        }

        private static TextBox QueryBox(
            SearchWindow window) =>
            Descendants<TextBox>(window).Single();

        private static ListBox Results(
            SearchWindow window) =>
            Descendants<ListBox>(window).Single();

        private static Button Btn(
            SearchWindow window, string label) =>
            Descendants<Button>(window).Single(b =>
                (b.Content as string) == label);

        private static List<SearchHit> Hits(
            SearchWindow window) =>
            Results(window).ItemsSource is
                    IEnumerable<SearchHit> hits
                ? hits.ToList()
                : new List<SearchHit>();

        [Fact]
        public void ToggleFilterPlayQueueVerbs()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new SearchModule();
                module.Initialize(host);
                module.Activate();
                // activate alone plays nothing,
                // loads nothing
                Assert.Empty(host.Verbs);
                Assert.Equal(0, host.CatalogLoads);

                module.ExecuteCommand("search");
                var window = host.RegisteredWindow;
                Assert.NotNull(window);
                Assert.True(window!.IsVisible);
                Assert.NotNull(host.Descriptor);
                Assert.Equal("search",
                    host.Descriptor!.Key);
                Assert.False(
                    host.Descriptor.DefaultPinned);
                Assert.False(
                    host.Descriptor.HideOnFullscreen);

                // catalog + playlists land, empty
                // query = tracks only
                WaitFor(() =>
                    Results(window).Items.Count == 3,
                    "catalog paint", host);
                Assert.All(Hits(window), h =>
                    Assert.False(h.IsPlaylist));

                // query filters tracks + playlists,
                // playlists rank first (system
                // artist list + user list, then
                // the two morbid tracks)
                QueryBox(window).Text = "morbid";
                WaitFor(() =>
                    Hits(window).Count == 4 &&
                    Hits(window)[0].IsPlaylist &&
                    Hits(window)[1].IsPlaylist,
                    "morbid filter", host);

                // queue next on the user playlist
                Results(window).SelectedIndex =
                    Hits(window).FindIndex(h =>
                        h.Playlist?.Id == "pl-user");
                Btn(window, "queue next")
                    .RaiseEvent(new RoutedEventArgs(
                        Button.ClickEvent));
                WaitFor(() => host.Verbs.Contains(
                    ("playlist-load",
                        "pl-user:append:next")),
                    "playlist queue next", host);
                Assert.True(window.IsVisible);

                // play a track hit: verb + info +
                // window closes (compiled-in parity)
                var trackIdx = Hits(window)
                    .FindIndex(h => !h.IsPlaylist);
                Results(window).SelectedIndex =
                    trackIdx;
                var trackId = Hits(window)[trackIdx]
                    .Track!.Id;
                Btn(window, "play").RaiseEvent(
                    new RoutedEventArgs(
                        Button.ClickEvent));
                WaitFor(() => host.Verbs.Contains(
                    ("play-track", trackId)),
                    "play track", host);
                WaitFor(() => !window.IsVisible,
                    "play closes", host);
                Assert.Contains(host.Logs, l =>
                    l.StartsWith("info: playing "));

                // toggle reopens fresh, queue-all
                // builds unshuffled from the query
                // and asks for the queue slideout
                module.ExecuteCommand("search");
                var window2 = host.RegisteredWindow;
                Assert.NotNull(window2);
                WaitFor(() =>
                    Results(window2!).Items.Count ==
                        3,
                    "reopen paint", host);
                QueryBox(window2!).Text = "blue";
                WaitFor(() =>
                    Hits(window2!).Count == 1,
                    "blue filter", host);
                Btn(window2!, "queue all results")
                    .RaiseEvent(new RoutedEventArgs(
                        Button.ClickEvent));
                WaitFor(() => host.Verbs.Contains(
                    ("queue-build", "search:blue")),
                    "queue build", host);
                Assert.True(host.QueueShown);

                // toggle closes
                module.ExecuteCommand("search");
                Pump();
                Assert.False(window2!.IsVisible);
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void SnapshotHandoffQuerySelection()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new SearchModule();
                module.Initialize(host);
                module.Activate();
                module.ExecuteCommand("search");
                var window = host.RegisteredWindow!;
                WaitFor(() =>
                    Results(window).Items.Count == 3,
                    "catalog paint", host);
                QueryBox(window).Text = "morbid";
                WaitFor(() =>
                    Hits(window).Count == 4,
                    "morbid filter", host);
                var idx = Hits(window).FindIndex(
                    h => h.Track?.Id == "t-hands");
                Results(window).SelectedIndex = idx;
                Pump();

                var snapshot =
                    module.CaptureSnapshot();
                Assert.NotNull(snapshot);
                Assert.Contains("\"open\":true",
                    snapshot);
                Assert.Contains("morbid", snapshot);
                Assert.Contains("tr:t-hands",
                    snapshot);
                module.Drain();
                module.Dispose();
                // drain persisted restart restore
                Assert.Contains(host.IniWrites, w =>
                    w.Section == "search" &&
                    w.Key == "restore.json" &&
                    (w.Value ?? "").Contains(
                        "morbid"));

                // next generation restores open +
                // query + selection by id, plays
                // nothing on the way
                var host2 = new FakeHost();
                var module2 = new SearchModule();
                module2.Initialize(host2);
                module2.RestoreSnapshot(snapshot);
                module2.Activate();
                var window2 = host2.RegisteredWindow;
                Assert.NotNull(window2);
                WaitFor(() =>
                    QueryBox(window2!).Text ==
                        "morbid" &&
                    (Results(window2!).SelectedItem
                        as SearchHit)?.Track?.Id ==
                        "t-hands",
                    "restored query/selection",
                    host2);
                Assert.Empty(host2.Verbs);
                module2.Drain();
                module2.Dispose();
            });
        }

        [Fact]
        public void LegacySeedAndRestartRestore()
        {
            WpfTestHost.Run(() =>
            {
                // legacy shell ui-snapshot seed:
                // geometry + query, open
                var host = new FakeHost();
                var module = new SearchModule();
                module.Initialize(host);
                module.Activate();
                module.ExecuteCommand(
                    "search-restore-legacy:" +
                    "{\"open\":true,\"query\":" +
                    "\"blue\",\"left\":10," +
                    "\"top\":10,\"width\":580," +
                    "\"height\":440}");
                var window = host.RegisteredWindow;
                Assert.NotNull(window);
                WaitFor(() =>
                    QueryBox(window!).Text == "blue" &&
                    Hits(window!).Count == 1,
                    "legacy query filter", host);
                Assert.Empty(host.Verbs);
                module.Drain();
                module.Dispose();
                var restore = host.IniWrites.Last(w =>
                    w.Section == "search" &&
                    w.Key == "restore.json").Value;
                Assert.NotNull(restore);

                // restart: ini restore.json reopens
                // with the query, still no verbs
                var host2 = new FakeHost();
                host2.Ini["search.restore.json"] =
                    restore!;
                var module2 = new SearchModule();
                module2.Initialize(host2);
                module2.Activate();
                var window2 = host2.RegisteredWindow;
                Assert.NotNull(window2);
                WaitFor(() =>
                    QueryBox(window2!).Text == "blue",
                    "restart query", host2);
                Assert.Empty(host2.Verbs);
                module2.Drain();
                module2.Dispose();
            });
        }

        internal sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.search";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => "";
            public List<string> Logs { get; } =
                new List<string>();
            public List<(string Verb, string Arg)>
                Verbs { get; } =
                new List<(string, string)>();
            public List<ModuleIniWrite> IniWrites
                { get; } = new List<ModuleIniWrite>();
            public Dictionary<string, string> Ini
                { get; } =
                new Dictionary<string, string>();
            public int CatalogLoads;
            public bool QueueShown;
            public SearchWindow? RegisteredWindow
                { get; private set; }
            public ModuleWindowDescriptor?
                Descriptor { get; private set; }
            private bool _pinned;

            private Task<string> Verb(string verb,
                string arg = "")
            {
                Verbs.Add((verb, arg));
                return Task.FromResult("");
            }

            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) =>
                Logs.Add(message + ": " +
                    error?.Message);
            public string? GetIniValue(
                string section, string key) =>
                Ini.TryGetValue(
                    section + "." + key, out var v)
                    ? v : null;
            public IReadOnlyDictionary<string,
                    string>
                GetIniSection(string section) =>
                new Dictionary<string, string>();
            public Task SetIniValuesAsync(
                IReadOnlyList<ModuleIniWrite> writes)
            {
                IniWrites.AddRange(writes);
                foreach (var w in writes)
                    Ini[w.Section + "." + w.Key] =
                        w.Value ?? "";
                return Task.CompletedTask;
            }
            public IModuleWindowHandle
                RegisterWindow(object window,
                    ModuleWindowDescriptor descriptor,
                    Action<bool>?
                        onFullscreenChanged = null)
            {
                _pinned = descriptor.DefaultPinned;
                Descriptor = descriptor;
                RegisteredWindow =
                    window as SearchWindow;
                return new DeadHandle(
                    descriptor.Key);
            }
            public void RequestOptions(
                string focusGroup) { }
            public void RequestPalette(
                string mode) { }
            public IDisposable SubscribeAudio(
                Action<AudioBandsFrame> cb) =>
                new NoopDisposable();
            public bool CeremonyActive => false;
            public IDisposable SubscribeKeycaps(
                Action<KeycapEvent> cb,
                Action<bool> ceremony) =>
                new NoopDisposable();
            public void ShowInfo(string message) =>
                Logs.Add("info: " + message);
            public void ShowError(string message) =>
                Logs.Add("error: " + message);
            public void AttachWindowDrag(
                object window) { }
            public void AttachWindowPin(
                object window, string key) =>
                AttachWindowPin(window, key, false);
            public void AttachWindowPin(
                object window, string key,
                bool pinned)
            {
                _pinned = pinned;
                if (window is Window w)
                    w.Topmost = pinned;
            }
            public bool IsWindowPinned(
                object window) => _pinned;
            public void BringWindowToFront(
                object window, string label)
            {
                if (window is Window w &&
                        w.IsVisible)
                    w.Activate();
            }

            public SearchConfigSnapshot
                GetSearchConfig() =>
                new SearchConfigSnapshot
                {
                    CatalogSourceUrl =
                        "https://example.test/" +
                        "data.json",
                    RestoreState = true,
                };

            public Task<LibraryCatalogSnapshot>
                LoadSearchCatalogAsync(bool force,
                    Action<LibraryCatalogSnapshot>?
                        onUpdated)
            {
                CatalogLoads++;
                return Task.FromResult(
                    new LibraryCatalogSnapshot
                    {
                        Snapshot =
                            new LibrarySnapshot
                            {
                                Tracks = Tracks(),
                                Source =
                                    "https://example" +
                                    ".test/data.json",
                                LoadedAt =
                                    DateTime.UtcNow,
                            },
                        SourceUrl =
                            "https://example.test/" +
                            "data.json",
                        CacheVersion =
                            "test-cache-v1",
                    });
            }

            public Task<LibraryPlaylistsSnapshot>
                FetchSearchPlaylistsAsync() =>
                Task.FromResult(
                    new LibraryPlaylistsSnapshot
                    {
                        Playlists = new List<object>
                        {
                            new PlaylistInfo
                            {
                                Id = "pl-user",
                                Name = "morbid mix",
                                TrackCount = 2,
                            },
                        },
                    });

            public Task<string>
                PlaySearchTrackAsync(
                    string trackId) =>
                Verb("play-track", trackId);
            public Task<string>
                QueueSearchTrackAsync(
                    string trackId, bool next) =>
                Verb("queue", trackId + ":" +
                    (next ? "next" : "last"));
            public Task<string>
                LoadSearchPlaylistAsync(
                    string playlistId, bool append,
                    bool next) =>
                Verb("playlist-load", playlistId +
                    (append ? ":append" : ":play") +
                    (next ? ":next" : ""));
            public Task<string>
                BuildSearchQueueAsync(
                    string source, string query) =>
                Verb("queue-build",
                    source + ":" + query);
            public void ShowSearchQueue() =>
                QueueShown = true;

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
                };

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
                public bool IsFullscreenHidden =>
                    false;
                public void SetPinned(bool pinned)
                { }
                public void Dispose() { }
            }
        }
    }
}
