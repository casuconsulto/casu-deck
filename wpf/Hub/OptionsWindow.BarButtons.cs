using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Laplaya.Core;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Windows
{
    // bar buttons checklist (oz dec 16 22:53 cst): which
    // registry commands sit on the main bar, in what
    // order. writes [bar] buttons csv; drag the grip to
    // reorder live (oz dec 16 23:08 cst), arrows remain.
    public partial class OptionsWindow
    {
        private readonly List<(string Id, CheckBox Box)>
            _barRows = new List<(string, CheckBox)>();

        private void BuildBarButtonRows(AppConfig cfg)
        {
            BarButtonsPanel.Children.Clear();
            BarButtonsPanel.AllowDrop = true;
            BarButtonsPanel.DragOver -= BarPanelDragOver;
            BarButtonsPanel.DragOver += BarPanelDragOver;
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
                var grip = new TextBlock
                {
                    Text = "⠿",
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.SizeAll,
                    ToolTip = "drag to reorder",
                };
                Point gripStart = default;
                grip.PreviewMouseLeftButtonDown += (_, e) =>
                    gripStart = e.GetPosition(null);
                grip.PreviewMouseMove += (_, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed)
                        return;
                    var pos = e.GetPosition(null);
                    if (Math.Abs(pos.X - gripStart.X) < 4 &&
                        Math.Abs(pos.Y - gripStart.Y) < 4) return;
                    DragDrop.DoDragDrop(row,
                        new DataObject("bar-row", row),
                        DragDropEffects.Move);
                };
                row.Children.Add(grip);
                row.Children.Add(box);
                row.Children.Add(up);
                row.Children.Add(down);
                row.Tag = cmd.Id;
                BarButtonsPanel.Children.Add(row);
                _barRows.Add((cmd.Id, box));
            }
        }

        private void BarPanelDragOver(
            object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent("bar-row")) return;
            var row = (StackPanel)e.Data.GetData("bar-row");
            var y = e.GetPosition(BarButtonsPanel).Y;
            var target = BarButtonsPanel.Children.Count - 1;
            for (var i = 0;
                i < BarButtonsPanel.Children.Count; i++)
            {
                var child = (FrameworkElement)
                    BarButtonsPanel.Children[i];
                var top = child.TranslatePoint(
                    new Point(0, 0), BarButtonsPanel).Y;
                if (y < top + child.ActualHeight / 2)
                { target = i; break; }
            }
            var from = BarButtonsPanel.Children.IndexOf(row);
            if (from >= 0 && from != target)
            {
                BarButtonsPanel.Children.RemoveAt(from);
                BarButtonsPanel.Children.Insert(target, row);
            }
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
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
