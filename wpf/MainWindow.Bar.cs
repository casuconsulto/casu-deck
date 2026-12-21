using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf
{
    // customizable bar buttons (oz dec 16 22:53 cst): the
    // action cluster renders from [bar] buttons csv of
    // registry command ids; labels/tooltips from the
    // registry, click dispatches the command action.
    // approvals is in the default set and always visible;
    // pending count overlays its label (⚠ N) instead of
    // the button only existing while pending.
    public partial class MainWindow
    {
        private Button? _approvalsBarBtn;
        private bool _barVertical;
        private bool _barDragSuppressClick;

        public void RebuildBarButtons()
        {
            ActionPanel.Children.Clear();
            ActionPanel.AllowDrop = true;
            ActionPanel.DragOver -= BarDragOver;
            ActionPanel.DragOver += BarDragOver;
            ActionPanel.Drop -= BarDrop;
            ActionPanel.Drop += BarDrop;
            _approvalsBarBtn = null;
            var commands = Registry.Commands;
            foreach (var id in _services.Config.BarButtonIds)
            {
                // declared module commands keep
                // their bar button across a module
                // failure (hub.palette/hub.irc/
                // hub.approvals): click dispatch
                // names the dead module instead of
                // the button vanishing
                var cmd = commands.FirstOrDefault(c =>
                    string.Equals(c.Id, id,
                        StringComparison.OrdinalIgnoreCase))
                    ?? CommandRegistry
                        .DeclaredModuleCommands
                        .FirstOrDefault(c =>
                            string.Equals(c.Id, id,
                                StringComparison
                                    .OrdinalIgnoreCase));
                if (cmd == null)
                {
                    _services.Log.Write("warning: [bar] buttons: '" +
                        id + "' not in live registry, skipped");
                    continue;
                }
                var btn = new Button
                {
                    Content = BarButtons.Label(cmd),
                    Margin = _barVertical
                        ? new Thickness(0, 0, 0, 5)
                        : new Thickness(0, 0, 5, 0),
                    Style = (Style)FindResource("ChipButton"),
                    Tag = cmd,
                };
                ShortcutTooltip.Apply(btn, cmd.Title +
                    (cmd.Description != ""
                        ? " -- " + cmd.Description : ""),
                    cmd.Action, _binds);
                var action = cmd.Action;
                btn.Click += async (_, _) =>
                {
                    if (_barDragSuppressClick)
                    { _barDragSuppressClick = false; return; }
                    await Guard(() =>
                        DispatchActionAsync(action));
                };
                // ctrl+drag reorders on the bar itself
                // (oz dec 16 23:08 cst); plain click dispatches
                Point dragStart = default;
                btn.PreviewMouseLeftButtonDown += (_, e) =>
                    dragStart = e.GetPosition(null);
                btn.PreviewMouseMove += (_, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed ||
                        (Keyboard.Modifiers &
                            ModifierKeys.Control) == 0) return;
                    var pos = e.GetPosition(null);
                    if (Math.Abs(pos.X - dragStart.X) < 5 &&
                        Math.Abs(pos.Y - dragStart.Y) < 5) return;
                    _barDragSuppressClick = true;
                    DragDrop.DoDragDrop(btn,
                        new DataObject("bar-btn", btn),
                        DragDropEffects.Move);
                };
                if (string.Equals(cmd.Id, "hub.approvals",
                        StringComparison.OrdinalIgnoreCase))
                    _approvalsBarBtn = btn;
                ActionPanel.Children.Add(btn);
            }
            UpdateApprovalsBadge();
        }

        private void BarDragOver(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent("bar-btn")) return;
            var btn = (Button)e.Data.GetData("bar-btn");
            var pos = e.GetPosition(ActionPanel);
            var target = ActionPanel.Children.Count - 1;
            for (var i = 0; i < ActionPanel.Children.Count; i++)
            {
                var child = (FrameworkElement)
                    ActionPanel.Children[i];
                var origin = child.TranslatePoint(
                    new Point(0, 0), ActionPanel);
                var mid = _barVertical
                    ? origin.Y + child.ActualHeight / 2
                    : origin.X + child.ActualWidth / 2;
                if ((_barVertical ? pos.Y : pos.X) < mid)
                { target = i; break; }
            }
            var from = ActionPanel.Children.IndexOf(btn);
            if (from >= 0 && from != target)
            {
                ActionPanel.Children.RemoveAt(from);
                ActionPanel.Children.Insert(target, btn);
            }
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }

        private async void BarDrop(object sender, DragEventArgs e)
        {
            var ids = ActionPanel.Children
                .OfType<Button>()
                .Select(b => (b.Tag as CommandDef)?.Id)
                .Where(id => id != null).Cast<string>()
                .ToList();
            if (ids.Count == 0) return;
            _services.Config.BarButtonIds = ids;
            await _services.Ini.SetAsync("bar", "buttons",
                BarButtons.ToCsv(ids));
            _services.Log.Write("bar buttons reordered: " +
                string.Join(",", ids));
        }
    }
}
