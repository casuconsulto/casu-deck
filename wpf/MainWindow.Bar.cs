using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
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

        public void RebuildBarButtons()
        {
            ActionPanel.Children.Clear();
            _approvalsBarBtn = null;
            var commands = Registry.Commands;
            foreach (var id in _services.Config.BarButtonIds)
            {
                var cmd = commands.FirstOrDefault(c =>
                    string.Equals(c.Id, id,
                        StringComparison.OrdinalIgnoreCase));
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
                    await Guard(() =>
                        DispatchActionAsync(action));
                if (string.Equals(cmd.Id, "hub.approvals",
                        StringComparison.OrdinalIgnoreCase))
                    _approvalsBarBtn = btn;
                ActionPanel.Children.Add(btn);
            }
            UpdateApprovalsBadge();
        }
    }
}
