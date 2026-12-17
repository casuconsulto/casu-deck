using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Laplaya.Core;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Windows
{
    // bar buttons checklist (oz dec 16 22:53 cst): which
    // registry commands sit on the main bar, in what
    // order. writes [bar] buttons csv; drag-reorder later,
    // up/down for now.
    public partial class OptionsWindow
    {
        private readonly List<(string Id, CheckBox Box)>
            _barRows = new List<(string, CheckBox)>();

        private void BuildBarButtonRows(AppConfig cfg)
        {
            BarButtonsPanel.Children.Clear();
            _barRows.Clear();
            var selected = cfg.BarButtonIds;
            var commands = _host.Registry.Commands;
            var ordered = selected
                .Select(id => commands.FirstOrDefault(c =>
                    string.Equals(c.Id, id,
                        StringComparison.OrdinalIgnoreCase)))
                .Where(c => c != null)
                .Cast<CommandDef>()
                .Concat(commands.Where(c => !selected.Any(id =>
                    string.Equals(id, c.Id,
                        StringComparison.OrdinalIgnoreCase))))
                .ToList();
            foreach (var cmd in ordered)
            {
                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(0, 2, 0, 0),
                };
                var box = new CheckBox
                {
                    Content = BarButtons.Label(cmd) + "  ·  " +
                        cmd.Id + " -- " + cmd.Title,
                    IsChecked = selected.Any(id =>
                        string.Equals(id, cmd.Id,
                            StringComparison.OrdinalIgnoreCase)),
                    Style = (Style)FindResource("DarkCheckBox"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var up = new Button
                {
                    Content = "↑",
                    Margin = new Thickness(8, 0, 0, 0),
                    Style = (Style)FindResource("ChipButton"),
                    ToolTip = "move up",
                };
                var down = new Button
                {
                    Content = "↓",
                    Margin = new Thickness(4, 0, 0, 0),
                    Style = (Style)FindResource("ChipButton"),
                    ToolTip = "move down",
                };
                up.Click += (_, _) => MoveBarRow(row, -1);
                down.Click += (_, _) => MoveBarRow(row, 1);
                row.Children.Add(box);
                row.Children.Add(up);
                row.Children.Add(down);
                row.Tag = cmd.Id;
                BarButtonsPanel.Children.Add(row);
                _barRows.Add((cmd.Id, box));
            }
        }

        private void MoveBarRow(StackPanel row, int delta)
        {
            var i = BarButtonsPanel.Children.IndexOf(row);
            var j = i + delta;
            if (i < 0 || j < 0 ||
                j >= BarButtonsPanel.Children.Count) return;
            BarButtonsPanel.Children.RemoveAt(i);
            BarButtonsPanel.Children.Insert(j, row);
        }

        private async void SaveBarButtonsBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var ids = new List<string>();
                foreach (UIElement child in
                    BarButtonsPanel.Children)
                {
                    if (child is StackPanel row &&
                        row.Tag is string id)
                    {
                        var entry = _barRows.FirstOrDefault(
                            r => r.Id == id);
                        if (entry.Box?.IsChecked == true)
                            ids.Add(id);
                    }
                }
                await _services.Ini.SetAsync("bar", "buttons",
                    ids.Count == 0
                        ? "none" : BarButtons.ToCsv(ids));
                _host.RefreshFromConfig();
                SetStatus("bar buttons saved: " +
                    (ids.Count == 0 ? "none"
                        : string.Join(", ", ids)));
            });

        private async void ResetBarButtonsBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                await _services.Ini.SetAsync(
                    "bar", "buttons", null);
                var cfg = await _services.Ini.LoadAsync();
                BuildBarButtonRows(cfg);
                _host.RefreshFromConfig();
                SetStatus("bar buttons reset to defaults");
            });
    }
}
