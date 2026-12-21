using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Laplaya.Core;
using Laplaya.Core.Hub;
using CasuDeck.Contracts;

namespace CasuDeck.LaOptions
{
    // bar buttons checklist (oz dec 16 22:53 cst): which
    // registry commands sit on the main bar, in what
    // order. writes [bar] buttons csv; drag the grip to
    // reorder live (oz dec 16 23:08 cst). no arrows, drag
    // only; enabled bubble to top in bar order, disabled
    // faded + alphabetical below (oz dec 16 23:36 cst).
    public partial class OptionsWindow
    {
        private readonly List<(string Id, CheckBox Box)>
            _barRows = new List<(string, CheckBox)>();

        private void BuildBarButtonRows(
            OptionsSnapshot snapshot)
        {
            BarButtonsPanel.Children.Clear();
            DisabledBarButtonsPanel.Children.Clear();
            BarButtonsPanel.AllowDrop = true;
            BarButtonsPanel.DragOver -= BarPanelDragOver;
            BarButtonsPanel.DragOver += BarPanelDragOver;
            _barRows.Clear();
            var selected = snapshot.BarButtonIds;
            var commands = (snapshot.Registry as
                    CommandRegistry)?.Commands ??
                new List<CommandDef>();
            var byId = commands.ToDictionary(c => c.Id,
                StringComparer.OrdinalIgnoreCase);
            var ordered = BarButtons.OptionsOrder(
                    commands.Select(c => c.Id).ToList(),
                    selected)
                .Select(id => byId[id]).ToList();
            foreach (var cmd in ordered)
            {
                var isOn = selected.Any(id =>
                    string.Equals(id, cmd.Id,
                        StringComparison.OrdinalIgnoreCase));
                // grid, not a horizontal stack: a stack
                // measures the checkbox at infinite width,
                // so long "label · id -- title" content
                // clipped flush at the right border (same
                // class as the all-settings rows, dec 19).
                // star column + ellipsis + right padding;
                // full text in the tooltip.
                var rowText = BarButtons.Label(cmd) +
                    "  ·  " + cmd.Id + " -- " + cmd.Title;
                var row = new Grid
                {
                    Margin = new Thickness(0, 2,
                        SettingRow.RightPadding, 0),
                    Opacity = isOn ? 1.0 : 0.45,
                };
                row.ColumnDefinitions.Add(new ColumnDefinition
                    { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition
                    { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition
                    { Width = new GridLength(1,
                        GridUnitType.Star) });
                var box = new CheckBox
                {
                    ToolTip = rowText,
                    IsChecked = isOn,
                    Style = (Style)FindResource("DarkCheckBox"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                // label beside the box, not checkbox
                // content: the checkbox template's
                // horizontal stack measures content at
                // infinite width, so ellipsis inside it
                // would never engage. star column here
                // truncates for real; click toggles.
                var label = new TextBlock
                {
                    Text = rowText,
                    Style = (Style)FindResource("MutedText"),
                    FontSize = 12,
                    TextTrimming =
                        TextTrimming.CharacterEllipsis,
                    TextWrapping = TextWrapping.NoWrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(7, 0, 0, 0),
                    ToolTip = rowText,
                    Cursor = Cursors.Hand,
                };
                label.MouseLeftButtonDown += (_, _) =>
                    box.IsChecked = box.IsChecked != true;
                var grip = new TextBlock
                {
                    Text = "⠿",
                    Style = (Style)FindResource("MutedText"),
                    FontSize = 14,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.SizeAll,
                    ToolTip = "drag to reorder",
                    Visibility = isOn
                        ? Visibility.Visible
                        : Visibility.Hidden,
                };
                Point gripStart = default;
                grip.PreviewMouseLeftButtonDown += (_, e) =>
                    gripStart = e.GetPosition(null);
                grip.PreviewMouseMove += (_, e) =>
                {
                    if (box.IsChecked != true) return;
                    if (e.LeftButton != MouseButtonState.Pressed)
                        return;
                    var pos = e.GetPosition(null);
                    if (Math.Abs(pos.X - gripStart.X) < 4 &&
                        Math.Abs(pos.Y - gripStart.Y) < 4) return;
                    DragDrop.DoDragDrop(row,
                        new DataObject("bar-row", row),
                        DragDropEffects.Move);
                };
                box.Checked += (_, _) =>
                    BarRowToggled(row, grip, true);
                box.Unchecked += (_, _) =>
                    BarRowToggled(row, grip, false);
                Grid.SetColumn(box, 1);
                Grid.SetColumn(label, 2);
                row.Children.Add(grip);
                row.Children.Add(box);
                row.Children.Add(label);
                row.Tag = cmd.Id;
                (isOn ? BarButtonsPanel : DisabledBarButtonsPanel).Children.Add(row);
                _barRows.Add((cmd.Id, box));
            }
        }

        private void BarPanelDragOver(
            object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent("bar-row")) return;
            var row = (FrameworkElement)e.Data.GetData("bar-row");
            var y = e.GetPosition(BarButtonsPanel).Y;
            var enabledCount = BarButtonsPanel.Children.Count;
            var target = Math.Max(0, enabledCount - 1);
            for (var i = 0; i < enabledCount; i++)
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

        // toggle moves row between sections: enabling
        // appends to enabled (bar) order, disabling drops
        // into alphabetical disabled section. faded =
        // disabled, full = enabled.
        private void BarRowToggled(
            FrameworkElement row, TextBlock grip, bool on)
        {
            row.Opacity = on ? 1.0 : 0.45;
            grip.Visibility = on
                ? Visibility.Visible : Visibility.Hidden;
            var from = on ? DisabledBarButtonsPanel : BarButtonsPanel;
            var to = on ? BarButtonsPanel : DisabledBarButtonsPanel;
            if (from.Children.Contains(row))
            {
                from.Children.Remove(row);
                to.Children.Add(row);
            }
            ResortBarRows();
        }

        private void ResortBarRows()
        {
            var rows = BarButtonsPanel.Children
                .Cast<FrameworkElement>().ToList();
            bool IsOn(FrameworkElement r) => _barRows
                .FirstOrDefault(x => x.Id == (string)r.Tag)
                .Box?.IsChecked == true;
            var ordered = rows.Where(IsOn)
                .Concat(rows.Where(r => !IsOn(r))
                    .OrderBy(r => (string)r.Tag,
                        StringComparer.OrdinalIgnoreCase))
                .ToList();
            BarButtonsPanel.Children.Clear();
            DisabledBarButtonsPanel.Children.Clear();
            foreach (var r in ordered)
                BarButtonsPanel.Children.Add(r);
        }

        private void BarButtonsFilter_TextChanged(
            object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            var q = (BarButtonsFilterBox.Text ?? "")
                .Trim().ToLowerInvariant();
            foreach (var panel in new[]
                { BarButtonsPanel, DisabledBarButtonsPanel })
                foreach (FrameworkElement row in panel.Children)
                {
                    var text = string.Join(" ",
                        ((row as Panel)?.Children
                            .OfType<TextBlock>()
                            .Select(t => t.Text) ??
                            Enumerable.Empty<string>()))
                        .ToLowerInvariant();
                    row.Visibility = q == "" || text.Contains(q)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                }
            _stateChanged();
        }

        private async void SaveBarButtonsBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var ids = new List<string>();
                foreach (UIElement child in
                    BarButtonsPanel.Children)
                {
                    if (child is FrameworkElement row &&
                        row.Tag is string id)
                    {
                        var entry = _barRows.FirstOrDefault(
                            r => r.Id == id);
                        if (entry.Box?.IsChecked == true)
                            ids.Add(id);
                    }
                }
                await _host.SetIniValuesAsync(new[]
                {
                    new ModuleIniWrite
                    {
                        Section = "bar",
                        Key = "buttons",
                        Value = ids.Count == 0
                            ? "none"
                            : BarButtons.ToCsv(ids),
                    },
                });
                _host.RefreshOptionsFromConfig();
                SetStatus("bar buttons saved: " +
                    (ids.Count == 0 ? "none"
                        : string.Join(", ", ids)));
            });

        private async void ResetBarButtonsBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                await _host.SetIniValuesAsync(new[]
                {
                    new ModuleIniWrite
                    {
                        Section = "bar",
                        Key = "buttons",
                        Value = null,
                    },
                });
                _snapshot = await _host
                    .GetOptionsSnapshotAsync();
                BuildBarButtonRows(_snapshot);
                _host.RefreshOptionsFromConfig();
                SetStatus("bar buttons reset to defaults");
            });
    }
}
