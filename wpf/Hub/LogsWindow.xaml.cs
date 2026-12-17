using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // visible logs (oz dec 14 2026): daemon + wpf + daemon
    // stderr + boot markers merged into one live tail, so
    // "what is it doing / did it restart" is a glance, not a
    // folder hunt. ctrl+alt+win+g, tray/bar menu, options.
    // tail is incremental (byte offsets, partial-line carry),
    // capped, filter/search client-side, boot lines loud.
    public partial class LogsWindow : Window
    {
        private const int MaxLines = 3000;
        private const int InitialTailBytes = 256 * 1024;

        private readonly AppServices _services;
        private readonly List<LogLine> _all = new List<LogLine>();
        private readonly ObservableCollection<LogLine> _visible =
            new ObservableCollection<LogLine>();
        private readonly Dictionary<string, TailState> _tails =
            new Dictionary<string, TailState>();
        private readonly DispatcherTimer _timer;
        private bool _paused;
        private bool _polling;

        private sealed class TailState
        {
            public string Source = "";
            public string Path = "";
            public long Offset;
            public string Carry = "";
            public bool Primed;
        }

        public LogsWindow(AppServices services)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            _services = services;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            };
            LogList.ItemsSource = _visible;
            AddTail("daemon", services.Daemon.DaemonLogPath);
            AddTail("wpf", services.Log.FilePath);
            AddTail("stderr", services.Daemon.DaemonStderrPath);
            AddTail("boots", services.Daemon.BootHistoryPath);
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1),
            };
            _timer.Tick += async (_, _) => await PollAsync();
            Loaded += async (_, _) =>
            {
                await PollAsync();
                _timer.Start();
                SearchBox.Focus();
            };
            Closed += (_, _) => _timer.Stop();
        }

        private void AddTail(string source, string path) =>
            _tails[source] = new TailState { Source = source, Path = path };

        private async Task PollAsync()
        {
            if (_paused || _polling) return;
            _polling = true;
            try
            {
                var fresh = await Task.Run(ReadNewLines)
                    .ConfigureAwait(true);
                if (fresh.Count == 0) { UpdateCount(); return; }
                // append-only incremental (oz dec 14: every new
                // line clobbered selection -- RebuildVisible
                // cleared the ObservableCollection each poll).
                // new lines append; selection and scroll are
                // untouched unless follow-tail is on.
                _all.AddRange(fresh);
                if (_all.Count > MaxLines)
                {
                    int drop = _all.Count - MaxLines;
                    var dropped = _all.GetRange(0, drop);
                    _all.RemoveRange(0, drop);
                    foreach (var line in dropped)
                        _visible.Remove(line);
                }
                AppendVisible(fresh);
            }
            catch (Exception ex)
            {
                StatusText.Text = "tail error: " + ex.Message;
                _services.Log.Error("log viewer tail", ex);
            }
            finally { _polling = false; }
        }

        // off-ui: read appended bytes per source. first read
        // primes from the last chunk only (logs grow forever);
        // truncation/rotation (offset > length) restarts at 0.
        private List<LogLine> ReadNewLines()
        {
            var fresh = new List<LogLine>();
            foreach (var tail in _tails.Values)
            {
                try
                {
                    if (!File.Exists(tail.Path)) continue;
                    using var fs = new FileStream(tail.Path,
                        FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);
                    if (!tail.Primed)
                    {
                        tail.Offset = Math.Max(0,
                            fs.Length - InitialTailBytes);
                        tail.Primed = true;
                    }
                    if (fs.Length < tail.Offset)
                    {
                        tail.Offset = 0; // rotated/truncated
                        tail.Carry = "";
                    }
                    if (fs.Length == tail.Offset) continue;
                    fs.Seek(tail.Offset, SeekOrigin.Begin);
                    using var reader = new StreamReader(fs);
                    var text = tail.Carry + reader.ReadToEnd();
                    tail.Offset = fs.Length;
                    var parts = text.Split('\n');
                    tail.Carry = parts[parts.Length - 1];
                    for (int i = 0; i < parts.Length - 1; i++)
                    {
                        var raw = parts[i].TrimEnd('\r');
                        if (raw == "") continue;
                        fresh.Add(tail.Source == "boots"
                            ? LogLines.ParseBootEvent(raw)
                            : LogLines.Parse(tail.Source, raw));
                    }
                }
                catch
                {
                    // a log being written/rotated must never
                    // take the viewer down; next tick retries
                }
            }
            return LogLines.Merge(fresh);
        }

        private string LevelFilter =>
            (LevelBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";

        // live tail: append matching fresh lines only. never
        // Clear() here -- that destroys selection + scroll.
        private void AppendVisible(List<LogLine> fresh)
        {
            var search = SearchBox?.Text ?? "";
            var level = LevelFilter;
            foreach (var line in fresh)
                if (LogLines.Matches(line, level, search))
                    _visible.Add(line);
            UpdateCount();
            if (FollowCheck?.IsChecked == true && _visible.Count > 0)
                LogList.ScrollIntoView(_visible[_visible.Count - 1]);
        }

        // filter/search change only: full rebuild, but the
        // user's selection and scroll offset survive it.
        private void RebuildVisible()
        {
            var search = SearchBox?.Text ?? "";
            var level = LevelFilter;
            var selected = new HashSet<LogLine>(
                LogList.SelectedItems.Cast<LogLine>());
            var scroller = FindScroller(LogList);
            double offset = scroller?.VerticalOffset ?? 0;
            _visible.Clear();
            foreach (var line in LogLines.Merge(_all))
                if (LogLines.Matches(line, level, search))
                    _visible.Add(line);
            foreach (var line in _visible)
                if (selected.Contains(line))
                    LogList.SelectedItems.Add(line);
            UpdateCount();
            if (FollowCheck?.IsChecked == true && _visible.Count > 0)
                LogList.ScrollIntoView(_visible[_visible.Count - 1]);
            else if (scroller != null && offset > 0)
            {
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    var sv = FindScroller(LogList);
                    if (sv != null)
                        sv.ScrollToVerticalOffset(Math.Min(
                            offset, sv.ScrollableHeight));
                }), DispatcherPriority.Loaded);
            }
        }

        private static ScrollViewer? FindScroller(
            DependencyObject root)
        {
            if (root == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is ScrollViewer sv) return sv;
                var found = FindScroller(child);
                if (found != null) return found;
            }
            return null;
        }

        private void UpdateCount()
        {
            int boots = _all.Count(l => l.IsBootMarker);
            CountText.Text = _visible.Count + " shown · " + _all.Count +
                " tailed · " + boots + " boot/restart markers" +
                (_paused ? " · paused" : " · live");
        }

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) RebuildVisible();
        }

        private void CopyVisibleBtn_Click(object sender, RoutedEventArgs e) =>
            Copy(string.Join("\n", _visible.Select(l => l.CopyText)),
                _visible.Count + " visible lines copied");

        private void CopySelectedBtn_Click(object sender, RoutedEventArgs e)
        {
            var sel = LogList.SelectedItems.Cast<LogLine>()
                .OrderBy(l => _visible.IndexOf(l)).ToList();
            Copy(string.Join("\n", sel.Select(l => l.CopyText)),
                sel.Count + " selected lines copied");
        }

        private void Copy(string text, string done)
        {
            try
            {
                Clipboard.SetText(text);
                StatusText.Text = done;
            }
            catch (Exception ex)
            {
                StatusText.Text = "copy failed: " + ex.Message;
            }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) =>
            Close();

        private void PauseBtn_Click(object sender, RoutedEventArgs e)
        {
            _paused = !_paused;
            PauseBtn.Content = _paused ? "resume tail" : "pause tail";
            UpdateCount();
            if (!_paused) _ = PollAsync();
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e)
        {
            _all.Clear();
            _visible.Clear();
            UpdateCount();
            StatusText.Text = "view cleared (files untouched)";
        }

        private void OpenFolderBtn_Click(object sender, RoutedEventArgs e) =>
            OpenFolder(_services.Config.CacheDir);

        private void OpenWpfFolderBtn_Click(object sender, RoutedEventArgs e) =>
            OpenFolder(_services.ExeDir);

        private void OpenFolder(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                StatusText.Text = "could not open " + dir + ": " + ex.Message;
            }
        }
    }
}
