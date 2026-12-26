using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using CasuDeck.Contracts;

namespace CasuDeck.LaLogia
{
    // viewer window: tail of the daemon sink store
    // (cache/logia/entries.jsonl, slice-1 substrate
    // behind the entry/cursor contract), newest
    // last, substring filter across
    // module/kind/level/message. read-only: the
    // viewer never writes the store; remote query
    // stays diagnostics cursor. level shown as
    // text, never color alone. refresh on open +
    // button; live tail subscription is slice 3+.
    public sealed class LogiaWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly TextBox _filterBox;
        private readonly ListBox _list;
        private readonly TextBlock _status;

        public string Filter => _filterBox.Text.Trim();

        public LogiaWindow(IModuleHostContext host)
        {
            _host = host;
            Title = "la.logia";
            Width = 860;
            Height = 560;
            var root = new DockPanel();
            var bar = new DockPanel
            {
                Margin = new Thickness(6),
            };
            var refresh = new Button
            {
                Content = "refresh",
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(10, 2, 10, 2),
            };
            refresh.Click += (_, _) => Reload();
            DockPanel.SetDock(refresh, Dock.Right);
            bar.Children.Add(refresh);
            _filterBox = new TextBox
            {
                ToolTip =
                    "filter: module, kind, level, text",
            };
            _filterBox.TextChanged += (_, _) => Reload();
            bar.Children.Add(_filterBox);
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);
            _status = new TextBlock
            {
                Margin = new Thickness(6, 0, 6, 6),
            };
            DockPanel.SetDock(_status, Dock.Bottom);
            root.Children.Add(_status);
            _list = new ListBox
            {
                FontFamily =
                    new System.Windows.Media.FontFamily(
                        "Consolas"),
                FontSize = 12,
            };
            root.Children.Add(_list);
            Content = root;
        }

        public void ShowFiltered(string filter)
        {
            if (!string.IsNullOrEmpty(filter))
                _filterBox.Text = filter;
            Show();
            Reload();
            if (_list.Items.Count > 0)
                _list.ScrollIntoView(
                    _list.Items[_list.Items.Count - 1]);
        }

        private void Reload()
        {
            var path = Path.Combine(_host.CacheDir,
                "logia", "entries.jsonl");
            var rows = new List<string>();
            try
            {
                if (!File.Exists(path))
                {
                    _status.Text =
                        "sink store not found: " + path;
                    _list.ItemsSource = rows;
                    return;
                }
                var filter = Filter;
                string[] lines;
                using (var fs = new FileStream(path,
                    FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite))
                using (var sr = new StreamReader(fs))
                    lines = sr.ReadToEnd()
                        .Split('\n');
                foreach (var line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;
                    var row = Format(line);
                    if (row == null) continue;
                    if (filter.Length > 0 &&
                        row.IndexOf(filter,
                            StringComparison
                                .OrdinalIgnoreCase) < 0)
                        continue;
                    rows.Add(row);
                }
                if (rows.Count > 500)
                    rows.RemoveRange(0,
                        rows.Count - 500);
                _status.Text = rows.Count +
                    " entries (tail 500) · " + path;
            }
            catch (Exception ex)
            {
                _status.Text =
                    "read failed: " + ex.Message;
                _host.LogError("la.logia viewer read", ex);
            }
            _list.ItemsSource = rows;
        }

        private static string? Format(string line)
        {
            try
            {
                var o = JsonNode.Parse(line) as JsonObject;
                if (o == null) return null;
                var src = o["source"] as JsonObject;
                return "#" +
                    (o["seq"]?.ToString() ?? "?") + " " +
                    (o["ts"]?.GetValue<string>() ?? "") +
                    " [" +
                    (o["level"]?.GetValue<string>() ??
                        "?") + "] " +
                    (src?["module"]?.GetValue<string>() ??
                        src?["component"]
                            ?.GetValue<string>() ?? "?") +
                    " " +
                    (o["kind"]?.GetValue<string>() ??
                        "") + " " +
                    (o["message"]?.GetValue<string>() ??
                        "");
            }
            catch
            {
                return null;
            }
        }
    }
}
