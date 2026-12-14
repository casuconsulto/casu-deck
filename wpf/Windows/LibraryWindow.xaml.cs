using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Laplaya.Core;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // library browser (ctrl+alt+win+l): artist -> tracks,
    // play/queue a track, play/shuffle a whole artist as queue.
    public partial class LibraryWindow : Window
    {
        private readonly AppServices _services;
        private readonly IAppHost _host;
        private List<Track> _library = new List<Track>();
        private CancellationTokenSource? _filterCts;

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
            FilterBox.TextChanged += (_, _) => ScheduleFilter();
            PreviewKeyDown += async (_, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
                else if (e.Key == Key.Enter && TrackList.IsKeyboardFocusWithin)
                {
                    e.Handled = true;
                    await Guard(PlaySelectedAsync);
                }
            };
            Loaded += async (_, _) =>
            {
                FilterBox.Focus();
                await Guard(LoadAsync);
            };
        }

        private async Task LoadAsync()
        {
            StatusText.Text = "loading library…";
            var result = await _services.Library.LoadAsync(force: false);
            _library = result.Tracks;
            StatusText.Text = result.Error != ""
                ? result.Error
                : _library.Count + " tracks · " + result.Source;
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
                        ArtistList.ItemsSource = artists;
                        CountText.Text = artists.Count + " artists";
                        if (artists.Count > 0) ArtistList.SelectedIndex = 0;
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { _services.Log.Error("library filter", ex); }
            });
        }

        private ArtistGroup? SelectedArtist =>
            ArtistList.SelectedItem as ArtistGroup;
        private Track? SelectedTrack => TrackList.SelectedItem as Track;

        private void ArtistList_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            var artist = SelectedArtist;
            TrackList.ItemsSource = artist?.Tracks;
            if (artist != null && artist.Tracks.Count > 0)
                TrackList.SelectedIndex = 0;
        }

        private async Task PlaySelectedAsync()
        {
            var track = SelectedTrack;
            if (track == null) return;
            var error = await _services.SendAsync("play-track",
                Protocol.PlayTrackArgs(track.Id));
            StatusText.Text = error != "" ? error : "playing " + track.Display;
            if (error != "") _host.ShowError(error);
        }

        private async Task QueueSelectedAsync(bool next)
        {
            var track = SelectedTrack;
            if (track == null) return;
            var error = await _services.SendAsync("queue",
                Protocol.QueueArgs(track.Id, next));
            StatusText.Text = error != ""
                ? error
                : (next ? "queued next: " : "queued: ") + track.Display;
            if (error != "") _host.ShowError(error);
        }

        private async Task ArtistQueueAsync(bool shuffle)
        {
            var artist = SelectedArtist;
            if (artist == null) return;
            // sys:artist playlist = exact artist grouping, daemon-side
            var error = await _services.SendAsync("playlist-load",
                Protocol.PlaylistLoadArgs("sys:artist:" + artist.Artist,
                    shuffle, play: true));
            StatusText.Text = error != ""
                ? error
                : (shuffle ? "shuffling " : "playing ") + artist.Artist +
                  " (" + artist.TrackCount + " tracks)";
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
        private void QueueWindowBtn_Click(object sender, RoutedEventArgs e) =>
            _host.ShowQueue();
        private async void TrackList_MouseDoubleClick(object sender,
            MouseButtonEventArgs e) => await Guard(PlaySelectedAsync);
        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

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
