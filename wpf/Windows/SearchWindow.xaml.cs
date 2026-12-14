using System;
using System.Collections.Generic;
using System.Threading;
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
        private CancellationTokenSource? _filterCts;

        public SearchWindow(AppServices services, IAppHost host)
        {
            InitializeComponent();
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

        private async Task LoadLibraryAsync(bool force)
        {
            try
            {
                StatusText.Text = "loading library…";
                var result = await _services.Library.LoadAsync(force);
                _library = result.Tracks;
                StatusText.Text = result.Error != ""
                    ? result.Error
                    : _library.Count + " tracks · " + result.Source;
                ScheduleFilter(immediate: true);
            }
            catch (Exception ex)
            {
                _services.Log.Error("search library load", ex);
                StatusText.Text = "library load failed: " + ex.Message;
            }
        }

        private void ScheduleFilter(bool immediate = false)
        {
            _filterCts?.Cancel();
            var cts = new CancellationTokenSource();
            _filterCts = cts;
            var query = QueryBox.Text;
            var library = _library;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (!immediate) await Task.Delay(80, cts.Token);
                    var results = Library.Filter(library, query, cap: 200);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (cts.IsCancellationRequested) return;
                        ResultsList.ItemsSource = results;
                        CountText.Text = results.Count +
                            (results.Count >= 200 ? "+ shown" : " shown");
                        if (results.Count > 0) ResultsList.SelectedIndex = 0;
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    _services.Log.Error("search filter", ex);
                }
            });
        }

        private Track? Selected => ResultsList.SelectedItem as Track;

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
            var track = Selected;
            if (track == null) return;
            var error = await _services.SendAsync("play-track",
                Protocol.PlayTrackArgs(track.Id));
            if (error != "")
            {
                StatusText.Text = error;
                _host.ShowError(error);
                return;
            }
            _host.ShowInfo("playing " + track.Display);
            Close();
        }

        private async Task QueueSelectedAsync(bool next)
        {
            var track = Selected;
            if (track == null) return;
            var error = await _services.SendAsync("queue",
                Protocol.QueueArgs(track.Id, next));
            StatusText.Text = error != ""
                ? error
                : (next ? "queued next: " : "queued: ") + track.Display;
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
