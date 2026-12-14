using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core;
using LaplayaWpf.Services;
using Microsoft.Win32;

namespace LaplayaWpf.Windows
{
    // queue + playlists popup (ctrl+alt+win+q / ctrl+win+kp8).
    // queue state comes from the daemon status file (polled 1s);
    // edits go over the local protocol. playlist list is fetched
    // from the api directly; load/save are daemon verbs (async
    // there, feedback via status.message).
    public partial class QueueWindow : Window
    {
        private readonly AppServices _services;
        private readonly IAppHost _host;
        private readonly DispatcherTimer _timer;
        private int _currentIndex = -1;
        private string _lastMessage = "";
        private readonly QueueGate _gate = new QueueGate();
        private string _lastRowsSignature = "";
        private List<QueueRow> _rows = new List<QueueRow>();
        private bool _refreshing;

        public sealed class QueueRow : INotifyPropertyChanged
        {
            public int Index { get; set; }
            public string Number { get; set; } = "";
            public string Title { get; set; } = "";
            public string Artist { get; set; } = "";
            public string ArtistText =>
                Artist == "" ? "" : "— " + Artist;
            private string _marker = "";
            public string Marker
            {
                get => _marker;
                set
                {
                    if (_marker == value) return;
                    _marker = value;
                    PropertyChanged?.Invoke(this,
                        new PropertyChangedEventArgs(nameof(Marker)));
                }
            }
            public event PropertyChangedEventHandler? PropertyChanged;
        }

        public QueueWindow(AppServices services, IAppHost host)
        {
            InitializeComponent();
            _services = services;
            _host = host;
            WindowDrag.Attach(this);
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
                else if (e.Key == Key.Enter && QueueList.IsKeyboardFocusWithin)
                {
                    e.Handled = true;
                    _ = Guard(PlaySelectedAsync);
                }
                else if (e.Key == Key.Delete && QueueList.IsKeyboardFocusWithin)
                {
                    e.Handled = true;
                    _ = Guard(RemoveSelectedAsync);
                }
            };
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += async (_, _) => await Guard(RefreshQueueAsync);
            Loaded += async (_, _) =>
            {
                _timer.Start();
                await Guard(RefreshQueueAsync);
                await Guard(RefreshPlaylistsAsync);
            };
            Closed += (_, _) => _timer.Stop();
        }

        private async Task RefreshQueueAsync()
        {
            // no overlapping polls: a slow status read must not
            // stack timer ticks that then apply out of order
            if (_refreshing) return;
            _refreshing = true;
            try
            {
                await RefreshQueueInnerAsync();
            }
            finally
            {
                _refreshing = false;
            }
        }

        private async Task RefreshQueueInnerAsync()
        {
            // gated: stale/torn/transient-empty polls never clear
            // a populated queue (oz dec 14 flicker); daemon
            // restarts are a new boot epoch, accepted immediately
            // (the viewer used to freeze on the old queue because
            // seq/version reset under the gate's high-water mark)
            var status = _gate.Accept(
                await _services.Daemon.ReadStatusAsync());
            if (status == null)
            {
                StatusText.Text = "daemon offline -- no queue to show";
                return;
            }
            _currentIndex = status.Index;
            TitleText.Text = status.QueueName == ""
                ? "queue" : "queue · " + status.QueueName;
            CountText.Text = status.QueueTotal == 0
                ? "empty"
                : (status.Index + 1) + " / " + status.QueueTotal;
            if (status.Message != "" && status.Message != _lastMessage)
            {
                _lastMessage = status.Message;
                StatusText.Text = status.Message;
            }
            var rowsSignature = QueueGate.RowsSignature(status);
            if (rowsSignature == _lastRowsSignature &&
                _rows.Count == status.Queue.Count)
            {
                // contents unchanged: update current markers in
                // place. replacing ItemsSource here reset scroll
                // and blanked the list on every track change.
                UpdateMarkers(status);
                return;
            }
            _lastRowsSignature = rowsSignature;
            int selected = (QueueList.SelectedItem as QueueRow)?.Index ?? -1;
            var scroller = FindScroller(QueueList);
            double scrollOffset = scroller?.VerticalOffset ?? 0;
            var rows = new List<QueueRow>();
            for (int i = 0; i < status.Queue.Count; i++)
            {
                var q = status.Queue[i];
                rows.Add(new QueueRow
                {
                    Index = i,
                    Number = (i + 1).ToString(),
                    Title = q.Title,
                    Artist = q.Artist,
                });
            }
            _rows = rows;
            UpdateMarkers(status);
            QueueList.ItemsSource = rows;
            if (selected >= 0 && selected < rows.Count)
                QueueList.SelectedIndex = selected;
            else if (status.Index >= 0 && status.Index < rows.Count)
                QueueList.SelectedIndex = status.Index;
            // keep the user's place in a long queue across a
            // contents change instead of jumping to the top
            if (scroller != null && scrollOffset > 0)
            {
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    var sv = FindScroller(QueueList);
                    if (sv != null)
                        sv.ScrollToVerticalOffset(Math.Min(
                            scrollOffset, sv.ScrollableHeight));
                }), DispatcherPriority.Loaded);
            }
            if (status.QueueTotal == 0 && status.Message == "")
            {
                StatusText.Text =
                    "queue empty -- build one below, or find tracks (shift+enter queues next)";
            }
        }

        private void UpdateMarkers(StatusSnapshot status)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].Marker = i == status.Index
                    ? (status.IsPlaying ? "▶" : "⏸") : "";
            }
        }

        private static ScrollViewer? FindScroller(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is ScrollViewer sv) return sv;
                var found = FindScroller(child);
                if (found != null) return found;
            }
            return null;
        }

        private async Task RefreshPlaylistsAsync()
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                var url = _services.Config.Api + "/playlists";
                var json = await http.GetStringAsync(url);
                var user = Playlists.ParseList(json);
                var lib = await _services.Library.LoadAsync(force: false);
                var lists = Playlists.Merge(
                    Playlists.SystemFromLibrary(lib.Tracks), user);
                PlaylistList.ItemsSource = lists;
                StatusText.Text = lists.Count + " playlists (" +
                    lists.Count(p => p.System) + " system)";
            }
            catch (Exception ex)
            {
                _services.Log.Error("playlists fetch", ex);
                StatusText.Text = "playlists fetch failed: " + ex.Message;
            }
        }

        private QueueRow? SelectedRow => QueueList.SelectedItem as QueueRow;
        private PlaylistInfo? SelectedPlaylist =>
            PlaylistList.SelectedItem as PlaylistInfo;

        private async Task Send(string cmd, System.Text.Json.Nodes.JsonObject args,
            string okText)
        {
            var error = await _services.SendAsync(cmd, args);
            StatusText.Text = error != "" ? error : okText;
            if (error != "") _host.ShowError(error);
            await RefreshQueueAsync();
        }

        private async Task PlaySelectedAsync()
        {
            var row = SelectedRow;
            if (row == null) return;
            await Send("queue-play", Protocol.QueueIndexArgs(row.Index),
                "playing " + row.Title);
        }

        private async Task RemoveSelectedAsync()
        {
            var row = SelectedRow;
            if (row == null) return;
            await Send("queue-remove", Protocol.QueueIndexArgs(row.Index),
                "removed " + row.Title);
        }

        private async Task MoveSelectedAsync(int delta)
        {
            var row = SelectedRow;
            if (row == null) return;
            int to = row.Index + delta;
            if (to < 0) return;
            await Send("queue-move", Protocol.QueueMoveArgs(row.Index, to),
                "moved " + row.Title);
            if (to < QueueList.Items.Count) QueueList.SelectedIndex = to;
        }

        private async Task LoadPlaylistAsync(bool shuffle)
        {
            var pl = SelectedPlaylist;
            if (pl == null) { StatusText.Text = "pick a playlist first"; return; }
            await Send("playlist-load",
                Protocol.PlaylistLoadArgs(pl.Id, shuffle, play: true),
                (shuffle ? "shuffling playlist " : "loading playlist ") + pl.Name + "…");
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
            await Send("queue-build",
                Protocol.QueueBuildArgs(source, query, shuffle: true, limit: 200),
                "building shuffled " + source + " queue…");
        }

        private async void PlaySelBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(PlaySelectedAsync);
        private async void RemoveBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(RemoveSelectedAsync);
        private async void MoveUpBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => MoveSelectedAsync(-1));
        private async void MoveDownBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => MoveSelectedAsync(1));
        private async void ClearBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => Send("queue-clear",
                Protocol.QueueClearArgs(keepCurrent: true),
                "queue cleared (kept current)"));
        private void FindBtn_Click(object sender, RoutedEventArgs e) =>
            _host.ShowSearch();
        private async void BuildArtistBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => BuildAsync("artist"));
        private async void BuildSearchBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => BuildAsync("search"));
        private async void BuildAllBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => BuildAsync("all"));
        private async void PlayPlaylistBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => LoadPlaylistAsync(shuffle: false));
        private async void ShufflePlaylistBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(() => LoadPlaylistAsync(shuffle: true));
        private async void RefreshPlaylistsBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(RefreshPlaylistsAsync);
        private async void SavePlaylistBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var name = SaveNameBox.Text.Trim();
                if (name == "")
                {
                    StatusText.Text = "name the playlist first";
                    SaveNameBox.Focus();
                    return;
                }
                await Send("playlist-save", Protocol.PlaylistSaveArgs(name),
                    "saving playlist " + name + "…");
                await Task.Delay(1500);
                await RefreshPlaylistsAsync();
            });
        private async void M3uBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var dlg = new OpenFileDialog
                {
                    Filter = "playlists (*.m3u;*.m3u8)|*.m3u;*.m3u8|all files|*.*",
                    Title = "open playlist",
                };
                if (dlg.ShowDialog() != true) return;
                await Send("m3u-load", Protocol.M3uLoadArgs(dlg.FileName),
                    "loading " + dlg.FileName + "…");
            });
        private async void QueueList_MouseDoubleClick(object sender,
            MouseButtonEventArgs e) => await Guard(PlaySelectedAsync);
        private async void PlaylistList_MouseDoubleClick(object sender,
            MouseButtonEventArgs e) => await Guard(() => LoadPlaylistAsync(false));
        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private async Task Guard(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                _services.Log.Error("queue window", ex);
                StatusText.Text = ex.Message;
            }
        }
    }
}
