using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf
{
    // customizable bar buttons (oz dec 16 22:53 cst):
    // the actions zone renders from [bar] buttons csv
    // of registry command ids; labels/tooltips from
    // the registry, click dispatches the command
    // action. approvals is in the default set and
    // always visible; pending count overlays its
    // label (⚠ N) instead of the button only
    // existing while pending. surfaces slice 2: the
    // buttons are allocator cells in the actions
    // zone -- ctrl+drag reorders them with the
    // segments in one gesture (MainWindow.Surfaces.cs),
    // and a bar too narrow for every button collapses
    // the lowest-priority ones into overflow instead
    // of clipping them off the edge. approvals is
    // pinned: it collapses last, and if it ever
    // overflows the affordance carries its count.
    public partial class MainWindow
    {
        private Button? _approvalsBarBtn;
        private bool _barVertical;
        private bool _barDragSuppressClick;
        private DateTime _barDragSuppressAt;
        private List<(CommandDef Cmd, Button Btn)>
            _actionButtons =
            new List<(CommandDef, Button)>();

        public void RebuildBarButtons()
        {
            _actionButtons.Clear();
            _approvalsBarBtn = null;
            var commands = Registry.Commands;
            foreach (var id in _services.Config
                         .BarButtonIds)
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
                    _services.Log.Write(
                        "warning: [bar] buttons: '" +
                        id + "' not in live registry, " +
                        "skipped");
                    continue;
                }
                var btn = new Button
                {
                    Content = BarButtons.Label(cmd),
                    Style = (Style)FindResource(
                        "ChipButton"),
                    Tag = cmd,
                    VerticalAlignment =
                        VerticalAlignment.Center,
                    HorizontalAlignment =
                        HorizontalAlignment.Center,
                };
                ShortcutTooltip.Apply(btn, cmd.Title +
                    (cmd.Description != ""
                        ? " -- " + cmd.Description : ""),
                    cmd.Action, _binds);
                var action = cmd.Action;
                btn.Click += async (_, _) =>
                {
                    if (ConsumeDragSuppress()) return;
                    await Guard(() =>
                        DispatchActionAsync(action));
                };
                if (string.Equals(cmd.Id,
                        "hub.approvals",
                        StringComparison.OrdinalIgnoreCase))
                    _approvalsBarBtn = btn;
                _actionButtons.Add((cmd, btn));
            }
            RenderBar();
            UpdateApprovalsBadge();
        }

        // action buttons as allocator cells: order is
        // the [bar] buttons order (priority = index),
        // collapse band after chips, approvals pinned.
        private List<BarCell> ActionButtonCells()
        {
            var cells = new List<BarCell>();
            for (int i = 0; i < _actionButtons.Count;
                 i++)
            {
                var (cmd, btn) = _actionButtons[i];
                btn.Margin = _barVertical
                    ? new Thickness(0, 0, 0, 5)
                    : new Thickness(0, 0, 5, 0);
                var action = cmd.Action;
                var cell = new BarCell
                {
                    Id = cmd.Id,
                    Content = btn,
                    OverflowLabel = cmd.Title,
                    CommandId = cmd.Id,
                    Invoke = () => _ = Guard(() =>
                        DispatchActionAsync(action)),
                };
                cell.Input = new BarSegmentInput
                {
                    Id = cmd.Id,
                    ModuleId = "shell",
                    Zone = "actions",
                    Priority = i,
                    CollapseRank = 70 + i,
                    Pinned = string.Equals(cmd.Id,
                        "hub.approvals",
                        StringComparison
                            .OrdinalIgnoreCase),
                    Steps = new List<BarSegmentStep>
                    {
                        new BarSegmentStep
                        {
                            Name = "full",
                            Size = MeasureLongAxis(btn),
                        },
                        new BarSegmentStep
                        {
                            Name = "hidden", Size = 0,
                        },
                    },
                };
                cells.Add(cell);
            }
            return cells;
        }
    }
}
