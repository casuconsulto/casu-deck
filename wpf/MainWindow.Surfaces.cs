using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CasuDeck.Contracts;
using Laplaya.Core.Hub.Modules;
using LaplayaWpf.Services;

namespace LaplayaWpf
{
    // declared surfaces shell side (contract v20,
    // surfaces spec slice 1): the shell is also a
    // surface provider under shell. -- its tray
    // items declare through the same registry as
    // module tray items, so menu order, checked
    // state, and the badge claim have one
    // mechanism. the chip row renders whatever
    // status-chips active generations declared
    // and set; no chip is hardcoded shell chrome
    // (KeyboardChip/CastChip deleted). module
    // absence collapses its surfaces: chips hide,
    // tray items withdraw, badge claim releases.
    public partial class MainWindow
    {
        private IDisposable? _surfacesSub;

        // shell tray declarations. priorities leave
        // the module slots where they always sat:
        // logs 110 (la.logia), approvals 120
        // (la.approvals, badge claim), irc 140
        // (la.irc), pet 150 (la.pet), screenshots
        // 160/170 (la.screenshots) -- menu content
        // and order identical to the hardcoded
        // table this replaces, built from
        // declarations.
        private List<SurfaceDescriptor>
            ShellSurfaceDeclarations()
        {
            SurfaceDescriptor Item(string id,
                string title, int priority,
                Action invoke,
                Func<bool>? isChecked = null,
                bool separatorBefore = false) =>
                new SurfaceDescriptor
                {
                    Id = id,
                    Kind = SurfaceKinds.TrayItem,
                    Title = title,
                    Priority = priority,
                    OnInvoke = invoke,
                    IsChecked = isChecked,
                    SeparatorBefore = separatorBefore,
                };
            return new List<SurfaceDescriptor>
            {
                Item("shell.show-hide",
                    "show / hide bar", 10, ToggleBar),
                Item("shell.search", "search tracks",
                    20, ShowSearch),
                Item("shell.queue", "queue slideout",
                    30, ShowQueue),
                Item("shell.library",
                    "library browser", 40, ShowLibrary),
                Item("shell.pond", "retention-pond",
                    50, ShowPond),
                Item("shell.eq", "eq", 60, ShowEq),
                Item("shell.keybinds", "keybinds", 70,
                    ToggleCheatSheet),
                Item("shell.options", "options", 80,
                    () => ShowOptions()),
                Item("shell.updates",
                    "check for updates", 90,
                    () => _ = Guard(
                        () => CheckForUpdatesAsync())),
                // oz dec 25 2026: half-applied update
                // says "restart casu-deck to finish"
                // -- the tray must offer that restart,
                // not just quit/kill.
                Item("shell.restart",
                    "restart casu-deck (finish update)",
                    100, () => _ = Guard(
                        () => RestartDeckAsync())),
                Item("shell.audit",
                    "mcp audit + views", 130,
                    ToggleAudit),
                Item("shell.appbar",
                    "appbar strip (reserve space)", 180,
                    () => _ = Guard(() =>
                        ApplyAppbarAsync(!_appbar)),
                    isChecked: () => _appbar),
                Item("shell.daemon-start",
                    "daemon start", 190,
                    () => _ = Guard(DaemonStartAsync),
                    separatorBefore: true),
                Item("shell.daemon-stop",
                    "daemon stop", 200,
                    () => _ = Guard(DaemonStopAsync)),
                Item("shell.daemon-status",
                    "daemon status", 210,
                    () => _ = Guard(
                        DaemonStatusAsync)),
                Item("shell.quit", "quit (ui only)",
                    220, Quit, separatorBefore: true),
                Item("shell.kill", "kill player", 230,
                    () => _ = Guard(KillPlayerAsync)),
            };
        }

        // called from InitModules once the host
        // exists: shell declarations in, render
        // subscription on. chip/badge changes
        // marshal to the ui thread; the registry
        // callback itself never blocks the swap.
        private void InitSurfaces()
        {
            if (_moduleHost == null) return;
            _moduleHost.DeclareShellSurfaces(
                ShellSurfaceDeclarations());
            _surfacesSub = _moduleHost
                .SubscribeSurfaces(() =>
                    Dispatcher.BeginInvoke(new Action(
                        () =>
                        {
                            RenderChips();
                            SyncTrayBadge();
                        })));
            RenderChips();
            SyncTrayBadge();
        }

        // chip row from the snapshot: one button
        // per visible declared chip, in declared
        // order, ChipButton style from the theme
        // dictionary. click dispatches the
        // declared action or opens the declared
        // settings group.
        private void RenderChips()
        {
            ChipPanel.Children.Clear();
            if (_moduleHost == null) return;
            foreach (var entry in _moduleHost
                         .SurfacesSnapshot().Chips)
            {
                var surface = entry.Surface;
                var button = new Button
                {
                    Content = entry.ChipLabel,
                    ToolTip = entry.ChipTooltip,
                    Style = (Style)FindResource(
                        "ChipButton"),
                };
                button.Click += (_, _) =>
                {
                    if (surface.OptionsGroup != "")
                        ShowOptions(focusPet:
                            surface.OptionsGroup ==
                            "pet");
                    else
                        ExecuteModuleAction(
                            surface.Action);
                };
                ChipPanel.Children.Add(button);
            }
        }

        // tray badge chrome from the resolved
        // claim: count + nouns render on the icon
        // and tooltip; no claim clears both.
        private void SyncTrayBadge()
        {
            if (_tray == null || _moduleHost == null)
                return;
            var snap = _moduleHost.SurfacesSnapshot();
            var claim = snap.BadgeClaim;
            _tray.SetBadge(
                claim == null ? 0 : snap.BadgeCount,
                claim?.Surface.BadgeNounSingular
                    ?? "",
                claim?.Surface.BadgeNounPlural ?? "");
        }

        // tray menu model, resolved at open time
        // from the surface snapshot (shell-only
        // before modules init, so the tray works
        // during load). checked probes read live;
        // a probe that throws is named in the log
        // and the item collapses for that open.
        // the badge claim's item text carries the
        // count, as the hardcoded approvals item
        // did.
        private IReadOnlyList<TrayService.MenuEntry>
            TrayMenuModel()
        {
            var entries =
                new List<TrayService.MenuEntry>();
            if (_moduleHost == null)
            {
                foreach (var s in
                         ShellSurfaceDeclarations()
                             .OrderBy(s => s.Priority))
                {
                    var resolved = TrayEntry(
                        new SurfaceSnapshotEntry
                        {
                            ModuleId = "shell",
                            Surface = s,
                        }, null, 0);
                    if (resolved != null)
                        entries.Add(resolved);
                }
                return entries;
            }
            var snap = _moduleHost.SurfacesSnapshot();
            foreach (var entry in snap.TrayItems)
            {
                var resolved = TrayEntry(entry,
                    snap.BadgeClaim, snap.BadgeCount);
                if (resolved != null)
                    entries.Add(resolved);
            }
            return entries;
        }

        private TrayService.MenuEntry? TrayEntry(
            SurfaceSnapshotEntry entry,
            SurfaceSnapshotEntry? badgeClaim,
            int badgeCount)
        {
            var surface = entry.Surface;
            bool? isChecked = null;
            if (surface.IsChecked != null)
            {
                try { isChecked = surface.IsChecked(); }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "tray item " + surface.Id +
                        " checked probe", ex);
                    return null;
                }
            }
            var text = surface.Title;
            if (badgeClaim != null &&
                badgeClaim.Surface.Id == surface.Id &&
                badgeClaim.ModuleId ==
                    entry.ModuleId &&
                badgeCount > 0)
                text += " (" + badgeCount +
                    " pending)";
            return new TrayService.MenuEntry
            {
                Text = text,
                Checked = isChecked,
                SeparatorBefore =
                    surface.SeparatorBefore,
                Invoke = surface.OnInvoke ??
                    (() => ExecuteModuleAction(
                        surface.Action)),
            };
        }
    }
}
