using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaLogia
{
    // viewer window (slice 3, oz dec 26 2026):
    // source tab panes, level floor / module /
    // kind / text-or-regex / errors-only filter,
    // follow-tail (scroll up pauses, badge counts
    // new errors), entry detail expand, copy +
    // export, crash banner with per-entry dismiss
    // persisted beside the store. entries come from
    // the daemon sink through the logia-query local
    // protocol verb (host QueryDaemonVerbAsync); the
    // viewer never opens the store itself. remote
    // query stays diagnostics cursor. level = shape
    // + label.
    public sealed class LogiaWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly TabControl _tabs;
        private readonly ComboBox _levelFloor;
        private readonly TextBox _filterBox;
        private readonly TextBox _kindBox;
        private readonly CheckBox _errorsOnly;
        private readonly CheckBox _regex;
        private readonly ListBox _list;
        private readonly TextBlock _detail;
        private readonly TextBlock _status;
        private readonly StackPanel _banner;
        private readonly DispatcherTimer _timer;
        private readonly LogiaFollowTail _tail =
            new LogiaFollowTail();
        private List<LogiaEntry> _entries =
            new List<LogiaEntry>();
        private List<LogiaEntry> _shown =
            new List<LogiaEntry>();
        private long _maxSeqSeen;
        private bool _rebuildingTabs;
        private bool _reloading;
        private bool _queryFailed;
        private string _pendingFilter = "";

        public string Filter => _filterBox.Text.Trim();

        public LogiaWindow(IModuleHostContext host)
        {
            _host = host;
            Title = "la.logia";
            Width = 920;
            Height = 620;
            var root = new DockPanel();

            _banner = new StackPanel
            {
                Margin = new Thickness(6, 6, 6, 0),
            };
            DockPanel.SetDock(_banner, Dock.Top);
            root.Children.Add(_banner);

            _tabs = new TabControl
            {
                Margin = new Thickness(6, 6, 6, 0),
            };
            _tabs.SelectionChanged += (_, _) =>
            {
                if (!_rebuildingTabs) ApplyFilter();
            };
            DockPanel.SetDock(_tabs, Dock.Top);
            root.Children.Add(_tabs);

            var bar = new WrapPanel
            {
                Margin = new Thickness(6),
            };
            _levelFloor = new ComboBox
            {
                ItemsSource = new[]
                {
                    "debug", "info", "warn",
                    "error", "fatal",
                },
                SelectedIndex = 0,
                ToolTip = "level floor",
                Margin = new Thickness(0, 0, 6, 0),
            };
            _levelFloor.SelectionChanged +=
                (_, _) => ApplyFilter();
            bar.Children.Add(_levelFloor);
            _filterBox = new TextBox
            {
                Width = 220,
                ToolTip = "filter text (module, kind, " +
                    "level, message)",
                Margin = new Thickness(0, 0, 6, 0),
            };
            _filterBox.TextChanged +=
                (_, _) => ApplyFilter();
            bar.Children.Add(_filterBox);
            _kindBox = new TextBox
            {
                Width = 110,
                ToolTip = "kind filter",
                Margin = new Thickness(0, 0, 6, 0),
            };
            _kindBox.TextChanged +=
                (_, _) => ApplyFilter();
            bar.Children.Add(_kindBox);
            _errorsOnly = new CheckBox
            {
                Content = "errors only",
                Margin = new Thickness(0, 2, 6, 0),
            };
            _errorsOnly.Checked +=
                (_, _) => ApplyFilter();
            _errorsOnly.Unchecked +=
                (_, _) => ApplyFilter();
            bar.Children.Add(_errorsOnly);
            _regex = new CheckBox
            {
                Content = "regex",
                Margin = new Thickness(0, 2, 6, 0),
            };
            _regex.Checked += (_, _) => ApplyFilter();
            _regex.Unchecked += (_, _) => ApplyFilter();
            bar.Children.Add(_regex);
            bar.Children.Add(MakeButton("refresh",
                () => Reload(scrollToEnd: true)));
            bar.Children.Add(MakeButton("copy entry",
                CopySelected));
            bar.Children.Add(MakeButton("copy filtered",
                () => Copy(LogiaViewer.ExportText(_shown))));
            bar.Children.Add(MakeButton("export jsonl",
                () => Export(jsonl: true)));
            bar.Children.Add(MakeButton("export text",
                () => Export(jsonl: false)));
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            _status = new TextBlock
            {
                Margin = new Thickness(6, 0, 6, 6),
            };
            DockPanel.SetDock(_status, Dock.Bottom);
            root.Children.Add(_status);

            _detail = new TextBlock
            {
                Margin = new Thickness(6),
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                MaxHeight = 140,
            };
            var detailScroll = new ScrollViewer
            {
                Content = _detail,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
            };
            DockPanel.SetDock(detailScroll, Dock.Bottom);
            root.Children.Add(detailScroll);

            _list = new ListBox
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                SelectionMode = SelectionMode.Extended,
            };
            _list.SelectionChanged += (_, _) =>
            {
                var e = SelectedEntry();
                _detail.Text = e?.DetailText() ?? "";
            };
            _list.AddHandler(
                ScrollViewer.ScrollChangedEvent,
                new ScrollChangedEventHandler(
                    (_, args) =>
                    {
                        if (args.OriginalSource is
                                ScrollViewer sv)
                            _tail.OnScroll(
                                sv.VerticalOffset >=
                                    sv.ScrollableHeight - 4);
                    }));
            root.Children.Add(_list);
            Content = root;

            // follow-tail poll: query the sink tail
            // window, badge new errors while paused.
            // closed/hidden = no poll.
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2),
            };
            _timer.Tick += (_, _) =>
            {
                if (IsVisible) Reload(
                    scrollToEnd: _tail.Following);
            };
            _timer.Start();
            Closed += (_, _) => _timer.Stop();
        }

        private Button MakeButton(string label,
            Action onClick)
        {
            var b = new Button
            {
                Content = label,
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(10, 2, 10, 2),
            };
            b.Click += (_, _) =>
            {
                try { onClick(); }
                catch (Exception ex)
                {
                    _status.Text = label + " failed: " +
                        ex.Message;
                    _host.LogError(
                        "la.logia viewer " + label, ex);
                }
            };
            return b;
        }

        public void ShowFiltered(string filter)
        {
            Show();
            // toast click lands filtered to the
            // module; the sink query is async now, so
            // the filter applies when the window
            // lands (ApplyPendingFilter) as well as
            // against whatever is already loaded.
            _pendingFilter = filter ?? "";
            Reload(scrollToEnd: true);
            ApplyPendingFilter();
            ScrollToEnd();
        }

        private void ApplyPendingFilter()
        {
            if (string.IsNullOrEmpty(_pendingFilter))
                return;
            var pane = "module:" + _pendingFilter;
            var idx = _tabs.Items.Cast<TabItem>()
                .ToList().FindIndex(t =>
                    (t.Tag as string) == pane);
            if (idx >= 0)
            {
                _tabs.SelectedIndex = idx;
                _pendingFilter = "";
            }
            else if (_entries.Count > 0)
            {
                _filterBox.Text = _pendingFilter;
                _pendingFilter = "";
            }
            ApplyFilter();
        }

        private string DismissedPath => Path.Combine(
            _host.CacheDir, "logia",
            "banner-dismissed.json");

        // query the sink through the daemon. the
        // daemon ingests the shell spool before
        // answering, so a just-shown toast is in the
        // window. failure (daemon down, older daemon
        // without the verb) names itself in the
        // status line and keeps the last good window;
        // it logs once per failure stretch, not per
        // 2s poll.
        private async void Reload(bool scrollToEnd)
        {
            if (_reloading) return;
            _reloading = true;
            try
            {
                var resp = await _host.QueryDaemonVerbAsync(
                    "logia-query", "{\"limit\":2000}");
                var parsed = resp.Ok
                    ? LogiaViewer.ParseQueryResponse(
                        resp.RawJson)
                    : null;
                if (parsed == null)
                {
                    var why = resp.Ok
                        ? "daemon answered without entries " +
                            "(older daemon?)"
                        : resp.Error;
                    _status.Text =
                        "sink query failed: " + why;
                    if (!_queryFailed)
                    {
                        _queryFailed = true;
                        _host.Log(
                            "la.logia viewer sink query " +
                            "failed: " + why);
                    }
                    return;
                }
                _queryFailed = false;
                // progress collapse + retention
                // window are viewer settings rows
                // ([logia] in ini)
                if (IniBool("progress_collapse", true))
                    parsed = parsed
                        .Where(e => e.Kind != "progress")
                        .ToList();
                var days = IniInt("retention_days", 0);
                if (days > 0)
                {
                    var cutoff = DateTime.UtcNow
                        .AddDays(-days);
                    parsed = parsed.Where(e =>
                        !DateTime.TryParse(e.Ts,
                            out var ts) ||
                        ts.ToUniversalTime() >= cutoff)
                        .ToList();
                }
                var fresh = parsed
                    .Where(e => e.Seq > _maxSeqSeen)
                    .ToList();
                if (_maxSeqSeen > 0)
                    _tail.OnNewEntries(fresh);
                if (parsed.Count > 0)
                    _maxSeqSeen = Math.Max(_maxSeqSeen,
                        parsed.Max(e => e.Seq));
                _entries = parsed;
                RebuildTabs();
                ApplyPendingFilter();
                RebuildBanner();
                ApplyFilter();
                if (scrollToEnd) ScrollToEnd();
            }
            catch (Exception ex)
            {
                _status.Text = "read failed: " +
                    ex.Message;
                if (!_queryFailed)
                {
                    _queryFailed = true;
                    _host.LogError(
                        "la.logia viewer read", ex);
                }
            }
            finally { _reloading = false; }
        }

        private bool IniBool(string key, bool fallback)
        {
            var v = _host.GetIniValue("logia", key);
            if (v == null) return fallback;
            return v == "1" ||
                v.Equals("true",
                    StringComparison.OrdinalIgnoreCase);
        }

        private int IniInt(string key, int fallback)
        {
            var v = _host.GetIniValue("logia", key);
            return int.TryParse(v, out var n)
                ? n : fallback;
        }

        private void RebuildTabs()
        {
            var selected =
                (_tabs.SelectedItem as TabItem)?.Tag
                    as string ?? "all";
            _rebuildingTabs = true;
            try
            {
                _tabs.Items.Clear();
                foreach (var pane in
                    LogiaViewer.Panes(_entries))
                {
                    _tabs.Items.Add(new TabItem
                    {
                        Header = pane.StartsWith(
                                "module:",
                                StringComparison.Ordinal)
                            ? pane.Substring(7) : pane,
                        Tag = pane,
                    });
                }
                var idx = _tabs.Items.Cast<TabItem>()
                    .ToList().FindIndex(t =>
                        (t.Tag as string) == selected);
                _tabs.SelectedIndex = idx >= 0 ? idx : 0;
            }
            finally { _rebuildingTabs = false; }
        }

        private HashSet<long> LoadDismissed()
        {
            try
            {
                return File.Exists(DismissedPath)
                    ? LogiaViewer.DismissedFromJson(
                        File.ReadAllText(DismissedPath))
                    : new HashSet<long>();
            }
            catch { return new HashSet<long>(); }
        }

        private void RebuildBanner()
        {
            _banner.Children.Clear();
            var dismissed = LoadDismissed();
            foreach (var item in LogiaViewer.CrashBanner(
                _entries, dismissed))
            {
                var row = new DockPanel
                {
                    Margin = new Thickness(0, 0, 0, 4),
                    Background = new SolidColorBrush(
                        Color.FromRgb(70, 30, 30)),
                };
                var dismiss = new Button
                {
                    Content = "dismiss",
                    Margin = new Thickness(6, 2, 6, 2),
                    Padding = new Thickness(8, 1, 8, 1),
                };
                var seq = item.Entry.Seq;
                dismiss.Click += (_, _) =>
                {
                    var set = LoadDismissed();
                    set.Add(seq);
                    try
                    {
                        Directory.CreateDirectory(
                            Path.GetDirectoryName(
                                DismissedPath)!);
                        File.WriteAllText(DismissedPath,
                            LogiaViewer.DismissedToJson(
                                set));
                    }
                    catch (Exception ex)
                    {
                        _host.LogError(
                            "la.logia banner dismiss",
                            ex);
                    }
                    RebuildBanner();
                };
                DockPanel.SetDock(dismiss, Dock.Right);
                row.Children.Add(dismiss);
                row.Children.Add(new TextBlock
                {
                    Text = "✕ crash: " + item.Label,
                    Foreground = Brushes.White,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(6, 3, 6, 3),
                });
                _banner.Children.Add(row);
            }
        }

        private LogiaFilter CurrentFilter() =>
            new LogiaFilter
            {
                Pane = (_tabs.SelectedItem as TabItem)
                    ?.Tag as string ?? "all",
                LevelFloor = _levelFloor.SelectedItem
                    as string ?? "debug",
                Kind = _kindBox.Text.Trim(),
                Text = Filter,
                Regex = _regex.IsChecked == true,
                ErrorsOnly =
                    _errorsOnly.IsChecked == true,
            };

        private void ApplyFilter()
        {
            var f = CurrentFilter();
            _shown = _entries.Where(f.Matches).ToList();
            if (_shown.Count > 500)
                _shown.RemoveRange(0,
                    _shown.Count - 500);
            _list.ItemsSource =
                _shown.Select(e => e.RowText()).ToList();
            var regexNote = "";
            if (f.Regex && f.Text.Length > 0)
            {
                try
                {
                    _ = new System.Text.RegularExpressions
                        .Regex(f.Text);
                }
                catch (Exception ex)
                {
                    regexNote = " · bad regex: " +
                        ex.Message;
                }
            }
            _status.Text = _shown.Count + " shown / " +
                _entries.Count + " entries · " +
                _tail.BadgeText() + regexNote;
        }

        private LogiaEntry? SelectedEntry()
        {
            var i = _list.SelectedIndex;
            return i >= 0 && i < _shown.Count
                ? _shown[i] : null;
        }

        private void ScrollToEnd()
        {
            if (_list.Items.Count > 0)
                _list.ScrollIntoView(
                    _list.Items[_list.Items.Count - 1]);
        }

        private void Copy(string text)
        {
            Clipboard.SetText(text);
            _status.Text = "copied " + text.Length +
                " chars";
        }

        private void CopySelected()
        {
            var e = SelectedEntry();
            if (e == null)
            {
                _status.Text = "no entry selected";
                return;
            }
            Copy(e.DetailText());
        }

        private void Export(bool jsonl)
        {
            var dlg = new Microsoft.Win32
                .SaveFileDialog
            {
                FileName = jsonl
                    ? "logia-export.jsonl"
                    : "logia-export.txt",
                Filter = jsonl
                    ? "jsonl|*.jsonl|all|*.*"
                    : "text|*.txt|all|*.*",
            };
            if (dlg.ShowDialog(this) != true) return;
            File.WriteAllText(dlg.FileName, jsonl
                ? LogiaViewer.ExportJsonl(_shown)
                : LogiaViewer.ExportText(_shown));
            _status.Text = "exported " + _shown.Count +
                " entries to " + dlg.FileName;
        }
    }
}
