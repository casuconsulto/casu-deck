using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Laplaya.Core;
using Laplaya.Core.Hub;
using LaplayaWpf.Windows;

namespace LaplayaWpf
{
    // mcp dialogues/approvals feed + agent views +
    // audit readout + hub lifecycle actions. queue/
    // card/history windows + presentation live in
    // the la.approvals module (dec 20 2026
    // extraction, contracts v5): the status poll
    // forwards parsed pending dialogues to the
    // loaded generation, shell keeps its own copy
    // for the audit readout, and lends badge/toast
    // chrome + fullscreen probe + bind display.
    // visible-only approve/veto/view routing is
    // module-owned (core ApprovalsQueue guard);
    // dispatch here names the dead module when the
    // generation is down, never a silent chord.
    public partial class MainWindow
    {
        private AuditWindow? _auditWindow;
        private List<PendingDialogue> _pending =
            new List<PendingDialogue>();
        private List<AgentView> _views = new List<AgentView>();
        private List<AuditEntry> _auditTail = new List<AuditEntry>();
        private readonly HashSet<string> _seenViewIds =
            new HashSet<string>();
        private readonly HashSet<string> _loggedParseErrors =
            new HashSet<string>();

        // la.approvals feed sink (contract v5): the
        // loaded generation subscribes; the status
        // poll forwards parsed pending dialogues.
        // shell keeps its own _pending copy for the
        // audit readout + hub actions regardless.
        private Action<IReadOnlyList<object>>?
            _approvalsFeedSink;

        private IDisposable SubscribeApprovalsFeed(
            Action<IReadOnlyList<object>> sink)
        {
            _approvalsFeedSink = sink;
            // present current pending immediately so
            // a fresh generation does not wait a poll
            // (or re-toast: its snapshot carries the
            // seen/toasted state across the swap)
            sink(_pending.Cast<object>().ToList());
            return new ApprovalsFeedSubscription(this,
                sink);
        }

        private sealed class ApprovalsFeedSubscription
            : IDisposable
        {
            private MainWindow? _owner;
            private readonly Action<
                IReadOnlyList<object>> _sink;

            public ApprovalsFeedSubscription(
                MainWindow owner,
                Action<IReadOnlyList<object>> sink)
            {
                _owner = owner;
                _sink = sink;
            }

            public void Dispose()
            {
                if (_owner != null &&
                    ReferenceEquals(
                        _owner._approvalsFeedSink, _sink))
                    _owner._approvalsFeedSink = null;
                _owner = null;
            }
        }

        // la.vault feed sink (contract v24): parsed
        // vault_prompts metadata + degraded readout,
        // forwarded on the same status poll. shell
        // keeps its own copy so a fresh generation
        // presents immediately without re-toasting
        // (its snapshot carries seen state).
        private Action<IReadOnlyList<object>, string>?
            _vaultPromptsSink;
        private List<Laplaya.Core.Hub.VaultPromptNotice>
            _vaultPrompts =
                new List<Laplaya.Core.Hub.VaultPromptNotice>();
        private string _vaultNotifyDegraded = "";

        private IDisposable SubscribeVaultPrompts(
            Action<IReadOnlyList<object>, string> sink)
        {
            _vaultPromptsSink = sink;
            sink(_vaultPrompts.Cast<object>().ToList(),
                _vaultNotifyDegraded);
            return new VaultPromptsSubscription(this, sink);
        }

        private sealed class VaultPromptsSubscription
            : IDisposable
        {
            private MainWindow? _owner;
            private readonly Action<
                IReadOnlyList<object>, string> _sink;

            public VaultPromptsSubscription(
                MainWindow owner,
                Action<IReadOnlyList<object>, string> sink)
            {
                _owner = owner;
                _sink = sink;
            }

            public void Dispose()
            {
                if (_owner != null &&
                    ReferenceEquals(
                        _owner._vaultPromptsSink, _sink))
                    _owner._vaultPromptsSink = null;
                _owner = null;
            }
        }

        private readonly Dictionary<string, ViewWindow> _viewWindows =
            new Dictionary<string, ViewWindow>();
        private List<string> _pinnedViews = new List<string>();
        private Dictionary<string, string> _viewIniSection =
            new Dictionary<string, string>();
        private bool _viewStateLoaded;
        // viewId -> updated_at stamp oz dismissed / we popped
        private readonly Dictionary<string, DateTimeOffset?>
            _dismissedViews = new Dictionary<string, DateTimeOffset?>();
        private readonly Dictionary<string, DateTimeOffset?>
            _presentedViews = new Dictionary<string, DateTimeOffset?>();

        // [views] ini state: pinned ids + per-view layout.
        // loaded once before the poll starts so pinned panels
        // reopen where oz left them.
        private string BindDisplay(string action)
        {
            foreach (var b in _binds)
                if (b.Action == action) return b.Display;
            return "unbound";
        }

        private async Task LoadViewStateAsync()
        {
            try
            {
                _viewIniSection = await _services.Ini
                    .SectionValuesAsync(AgentViews.IniSection);
                _viewIniSection.TryGetValue("pinned", out var csv);
                _pinnedViews = AgentViews.ParsePinned(csv);
                if (_pinnedViews.Count > 0)
                    _services.Log.Write("mcp views pinned: " +
                        string.Join(",", _pinnedViews));
            }
            catch (Exception ex)
            {
                _services.Log.Error("loading view layout state", ex);
            }
            _viewStateLoaded = true;
        }

        // called from ApplyStatus with the freshest non-foreign
        // snapshot (the display gate may hold an older one for
        // anti-flicker; cards must not wait on that)
        private void ProcessDialoguesAndViews(StatusSnapshot status)
        {
            foreach (var error in status.DialogueParseErrors
                         .Concat(status.ViewParseErrors)
                         .Concat(status.HubActionParseErrors)
                         .Concat(status.VaultPromptParseErrors))
            {
                if (_loggedParseErrors.Add(error))
                    _services.Log.Write("mcp: " + error);
            }
            _auditTail = status.AuditTail;
            _pending = status.PendingDialogues;
            _approvalsFeedSink?.Invoke(
                status.PendingDialogues
                    .Cast<object>().ToList());
            _vaultPrompts = status.VaultPrompts;
            _vaultNotifyDegraded =
                status.VaultNotifyDegraded;
            _vaultPromptsSink?.Invoke(
                status.VaultPrompts
                    .Cast<object>().ToList(),
                status.VaultNotifyDegraded);
            ProcessViews(status.Views);
            ProcessHubActions(status.HubActions);
            if (_auditWindow != null && _auditWindow.IsVisible)
            {
                _auditWindow.Update(_pending, _views, _auditTail,
                    _pinnedViews);
            }
        }

        // ---- la.approvals routing (module-owned
        // surface; absent generation is a named
        // dispatch failure, never silent) ----

        public void ToggleApprovalsQueue() =>
            ExecuteModuleAction("approvals");

        public void OpenApprovalsQueue(
            string selectId = "")
        {
            if (!ExecuteModuleActionFor("la.approvals",
                    "approvals-open-queue:" + selectId))
                ShowError("approvals queue unavailable: " +
                    "la.approvals module not loaded " +
                    "(pending cards stay parked " +
                    "daemon-side)");
        }

        private void OpenDialogueCard(string id)
        {
            if (!ExecuteModuleActionFor("la.approvals",
                    "approvals-open-card:" + id))
                ShowError("card unavailable: " +
                    "la.approvals module not loaded");
        }

        // ---- approval badge/toast chrome (shell-owned) ----

        private void UpdateApprovalsBadge() =>
            UpdateBadgeChrome(ApprovalsQueue
                .QueueEntries(_pending).Count);

        // badge chrome (contract v20): the count
        // source stays the shell daemon poll --
        // approval visibility never depends on a
        // module surface -- and renders on the
        // declared tray badge claim (la.approvals)
        // plus the always-visible bar button. a
        // pre-v20 approvals generation pushing
        // SetApprovalsBadge lands here too.
        private void UpdateBadgeChrome(int count)
        {
            _moduleHost?.SetShellBadgeCount(count);
            SyncTrayBadge();
            bool changed = count != _approvalsPending;
            _approvalsPending = count;
            // approvals button always on the bar when in
            // [bar] buttons (oz dec 16 22:53 cst); pending
            // count overlays the label. surfaces slice
            // 2: the button is a pinned allocator cell
            // (collapses last; if it ever overflows, the
            // affordance carries the count)
            if (_approvalsBarBtn != null)
            {
                _approvalsBarBtn.Content = count > 0
                    ? ApprovalPresentation.BadgeText(count)
                    : "approvals";
                _approvalsBarBtn.ToolTip = count > 0
                    ? ApprovalsQueue.CountLabel(count) +
                      " -- open queue (" +
                      BindDisplay("approvals") + ")"
                    : "approvals queue (" +
                      BindDisplay("approvals") + ")";
            }
        }

        // la.approvals toast sink (contract v5,
        // rerouted v14): route-encoded click
        // target through the la.toasts bridge --
        // queue/card dispatch shell-side by route
        // string, never a module callback, so
        // persistent toasts survive both the
        // approvals and toasts generation swaps.
        // module absent = named log + status
        // segment flash; queue/badge/card untouched.
        private void ShowApprovalToast(string title,
            string body, string route, string kind) =>
            RaiseToast(title, body, route, kind);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd,
            out NativeRect rect);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(
            IntPtr hWnd, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll",
            CharSet = System.Runtime.InteropServices
                .CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMon,
            ref NativeMonitorInfo info);

        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential,
            CharSet = System.Runtime.InteropServices
                .CharSet.Auto)]
        private struct NativeMonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public uint Flags;
        }

        // foreground window covering its whole monitor
        // (game/video fullscreen), maximized excluded --
        // a maximized browser covers its monitor too and
        // must not defer the card (same rect-only bug
        // that hid the pet behind Dia, oz dec 20 2026;
        // verdict in core WindowTopmost). our own
        // windows never count; any probe failure = not
        // fullscreen (pop rather than silently swallow
        // the card).
        private bool ForegroundIsFullscreen()
        {
            try
            {
                var fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                bool own = false;
                foreach (var w in System.Windows.Application
                             .Current.Windows)
                {
                    var helper = new System.Windows.Interop
                        .WindowInteropHelper(
                            (System.Windows.Window)w);
                    if (helper.Handle == fg) own = true;
                }
                if (!GetWindowRect(fg, out var rect))
                    return false;
                var mon = MonitorFromWindow(fg, 2);
                var info = new NativeMonitorInfo
                {
                    Size = System.Runtime.InteropServices
                        .Marshal.SizeOf<NativeMonitorInfo>(),
                };
                if (mon == IntPtr.Zero ||
                    !GetMonitorInfo(mon, ref info))
                    return false;
                return WindowTopmost
                    .IsFullscreenForeground(
                        WindowTopmost.CoversMonitor(
                            rect.Left, rect.Top,
                            rect.Right, rect.Bottom,
                            info.Monitor.Left,
                            info.Monitor.Top,
                            info.Monitor.Right,
                            info.Monitor.Bottom),
                        IsZoomed(fg), own);
            }
            catch { return false; }
        }

        // ---- audit window ----

        public void ToggleAudit()
        {
            if (_auditWindow != null && _auditWindow.IsVisible)
            {
                _auditWindow.Close();
                return;
            }
            if (_auditWindow == null)
            {
                _auditWindow = new AuditWindow(_services,
                    OpenDialogueCard, OpenViewPanelById);
                Windows.WindowPin.Attach(_auditWindow,
                    _services.Ini, "audit");
                _auditWindow.Closed += (_, _) => _auditWindow = null;
            }
            _auditWindow.Update(_pending, _views, _auditTail,
                _pinnedViews);
            Services.TransientFocus.BringToFront(
                _auditWindow,
                m => _services.Log.Write(m), "auditWindow");
        }

        // ---- agent views ----

        private void ProcessViews(List<AgentView> views)
        {
            _views = views;
            var viewIds = new HashSet<string>(
                views.Select(v => v.ViewId));
            _seenViewIds.RemoveWhere(id => !viewIds.Contains(id));
            foreach (var id in _dismissedViews.Keys.ToList())
                if (!viewIds.Contains(id)) _dismissedViews.Remove(id);
            foreach (var id in _presentedViews.Keys.ToList())
                if (!viewIds.Contains(id)) _presentedViews.Remove(id);

            // panels for views the daemon closed/expired go away
            foreach (var id in _viewWindows.Keys.ToList())
            {
                if (viewIds.Contains(id)) continue;
                var window = _viewWindows[id];
                _viewWindows.Remove(id);
                window.CloseGone();
                _services.Log.Write("mcp view gone: " + id);
            }

            foreach (var view in views)
            {
                bool isNew = _seenViewIds.Add(view.ViewId);
                if (isNew)
                {
                    _services.Log.Write("mcp view presented: " +
                        view.DisplayTitle + " (" + view.ViewId + ")");
                    ShowInfo("mcp view: " + view.DisplayTitle +
                        (view.Present
                            ? ""
                            : " (" + BindDisplay("audit") +
                              " to open)"));
                }

                if (_viewWindows.TryGetValue(view.ViewId,
                        out var window))
                    window.Update(view);

                bool presentPop = view.Present &&
                    (!_presentedViews.TryGetValue(view.ViewId,
                         out var stamp) ||
                     stamp != view.UpdatedAt);
                if (presentPop)
                {
                    _presentedViews[view.ViewId] = view.UpdatedAt;
                    _dismissedViews.Remove(view.ViewId);
                    OpenViewPanel(view, activate: true);
                    continue;
                }

                // pinned panels reopen on ui restart / agent
                // re-post after expiry; a panel oz closed stays
                // closed until present:true or manual open
                if (_viewStateLoaded &&
                    _pinnedViews.Contains(view.ViewId) &&
                    !_viewWindows.ContainsKey(view.ViewId) &&
                    !_dismissedViews.ContainsKey(view.ViewId))
                {
                    OpenViewPanel(view, activate: false);
                }
            }
        }

        private void OpenViewPanelById(string viewId)
        {
            var view = _views.FirstOrDefault(v => v.ViewId == viewId);
            if (view == null)
            {
                ShowInfo("that view is no longer presented");
                return;
            }
            _dismissedViews.Remove(viewId);
            OpenViewPanel(view, activate: true);
        }

        private void OpenViewPanel(AgentView view, bool activate)
        {
            if (!_viewWindows.TryGetValue(view.ViewId, out var window))
            {
                var layout = AgentViews.ParseLayout(
                    _viewIniSection, view.ViewId);
                layout.Pinned = _pinnedViews.Contains(view.ViewId);
                window = new ViewWindow(view, layout, _services);
                Windows.WindowPin.Attach(window,
                    _services.Ini, "view");
                window.PinChanged += OnViewPinChanged;
                window.LayoutChanged += OnViewLayoutChanged;
                window.Dismissed += id =>
                {
                    _viewWindows.Remove(id);
                    var current = _views.FirstOrDefault(
                        v => v.ViewId == id);
                    _dismissedViews[id] = current?.UpdatedAt;
                };
                _viewWindows[view.ViewId] = window;
            }
            else
            {
                window.Update(view);
            }
            if (activate)
                Services.TransientFocus.BringToFront(window,
                    m => _services.Log.Write(m), "view");
            else if (!window.IsVisible) window.Show();
        }

        private void OnViewPinChanged(string viewId, bool pinned)
        {
            if (pinned && !_pinnedViews.Contains(viewId))
                _pinnedViews.Add(viewId);
            if (!pinned) _pinnedViews.Remove(viewId);
            _services.Log.Write("mcp view " +
                (pinned ? "pinned" : "unpinned") + ": " + viewId);
            PersistViewIni(new[]
            {
                (AgentViews.IniSection, "pinned",
                    (string?)AgentViews.FormatPinned(_pinnedViews)),
            });
        }

        private void OnViewLayoutChanged(string viewId,
            ViewLayout layout)
        {
            // keep the in-memory section current so a reopened
            // panel lands where oz left it even before the
            // ini write lands
            foreach (var (key, value) in
                     AgentViews.LayoutEntries(viewId, layout))
            {
                if (value == null) _viewIniSection.Remove(key);
                else _viewIniSection[key] = value;
            }
            PersistViewIni(AgentViews.LayoutEntries(viewId, layout)
                .Select(e => (AgentViews.IniSection, e.Key, e.Value))
                .ToArray());
        }

        private void PersistViewIni(
            (string Section, string Key, string? Value)[] changes)
        {
            _ = Guard(async () =>
            {
                await _services.Ini.SetManyAsync(changes);
            });
        }

        private void CloseDialogueWindows()
        {
            try { _auditWindow?.Close(); } catch { }
            // queue/card windows are la.approvals-
            // owned; DrainModules closes them
            foreach (var window in _viewWindows.Values.ToList())
            {
                try { window.CloseGone(); } catch { }
            }
            _viewWindows.Clear();
        }
    
        // ---- hub lifecycle actions (oz dec 15 2026 ~17:07) ----
        // approved mcp hub_update/hub_reload, daemon-queued in
        // status. claim by id, execute serially, report
        // hub-action-done. no second confirm: the approval
        // card was the consent. oz never touches the tray.
        private readonly HashSet<string> _claimedHubActions =
            new HashSet<string>();
        private readonly Queue<HubAction> _hubActionQueue =
            new Queue<HubAction>();
        private bool _hubActionRunning;

        private void ProcessHubActions(List<HubAction> actions)
        {
            var present = new HashSet<string>(
                actions.Select(a => a.Id));
            _claimedHubActions.RemoveWhere(
                id => !present.Contains(id) &&
                      _hubActionQueue.All(a => a.Id != id));
            foreach (var action in actions)
            {
                if (_claimedHubActions.Add(action.Id))
                {
                    _services.Log.Write("hub action claimed: hub-" +
                        action.Action + " (" + action.Id + ")" +
                        (action.Reason != ""
                            ? " reason: " + action.Reason : ""));
                    _hubActionQueue.Enqueue(action);
                }
            }
            if (_hubActionRunning || _hubActionQueue.Count == 0)
                return;
            _hubActionRunning = true;
            _ = Guard(async () =>
            {
                try
                {
                    while (_hubActionQueue.Count > 0)
                        await ExecuteHubActionAsync(
                            _hubActionQueue.Dequeue());
                }
                finally { _hubActionRunning = false; }
            });
        }

        private async Task ReportHubDoneAsync(HubAction action,
            bool ok, string detail, string phase = "")
        {
            var error = await _services.SendAsync(
                HubAction.DoneVerb,
                HubAction.BuildDoneArgs(action.Id, ok, detail, phase),
                ensureDaemon: false);
            if (error != "")
                _services.Log.Write("hub-action-done report failed (" +
                    action.Id + "): " + error);
        }

        private async Task ExecuteHubActionAsync(HubAction action)
        {
            try
            {
                if (action.IsUpdate || action.IsModuleUpdate)
                    await ExecuteHubUpdateAsync(action,
                        moduleOnly: action.IsModuleUpdate);
                else if (action.IsConfigSet)
                    await ExecuteHubConfigSetAsync(action);
                else
                    await ExecuteHubReloadAsync(action);
            }
            catch (Exception ex)
            {
                _services.Log.Error("hub-" + action.Action, ex);
                ShowError("hub-" + action.Action + " failed: " +
                    ex.Message);
                await ReportHubDoneAsync(action, false,
                    "hub-" + action.Action + " failed: " + ex.Message);
            }
        }


        // remote config-set (oz dec 17 2026): approval-gated
        // ini writes, validated against the options
        // registry merged with active modules' declared
        // settings rows (external modules included, oz
        // dec 26); secrets/unknown refused. restart-tier
        // keys restart the daemon once; daemon-reload keys
        // reload-config; live keys refresh shell config.
        // supervisor cutover (dec 28 2026):
        // supervisor_enabled=true also starts
        // casu-supervisor after that daemon restart (the
        // new daemon's shell watchdog is already off by
        // config; the supervisor adopts this shell
        // in-process, shell tray stays). supervised
        // shell: restart-tier
        // daemon restarts go through the supervisor
        // intent verb, never a shell spawn racing it.
        private async Task ExecuteHubConfigSetAsync(
            HubAction action)
        {
            var changes =
                new List<(string, string, string?)>();
            var restart = false;
            var daemonReload = false;
            foreach (var (section, key, value) in
                     action.Settings)
            {
                var def = ModuleSettings.Find(section,
                    key, ModuleSettingsRows());
                if (def == null ||
                    def.Kind == OptionKind.Secret)
                {
                    await ReportHubDoneAsync(action, false,
                        "config-set refused unknown/secret " +
                        "key [" + section + "] " + key);
                    return;
                }
                if (!OptionsRegistry.TryValidate(def, value,
                        out var normalized, out var error))
                {
                    await ReportHubDoneAsync(action, false,
                        "config-set invalid [" + section +
                        "] " + key + ": " + error);
                    return;
                }
                changes.Add((def.Section, key, normalized));
                restart |= def.Apply == OptionApply.Restart;
                daemonReload |=
                    def.Apply == OptionApply.DaemonReload;
            }
            await _services.Ini.SetManyAsync(changes.ToArray());
            RefreshFromConfig();
            var detail = "config set: " + string.Join(", ",
                changes.Select(c => "[" + c.Item1 + "] " +
                    c.Item2 + "=" + c.Item3));
            var supervisorFlip = changes.Any(c =>
                c.Item1 == "hub" &&
                c.Item2 == "supervisor_enabled" &&
                c.Item3 == "true");
            var supervised = Laplaya.Core.SupervisorMode
                .IsSupervised();
            if (supervised && changes.Any(c =>
                    c.Item1 == "hub" &&
                    c.Item2 == "supervisor_enabled" &&
                    c.Item3 == "false"))
                detail += "; quit casu-supervisor and " +
                    "relaunch casu-deck.exe to leave " +
                    "supervised mode (shell tray stays " +
                    "either way)";
            if (restart && supervised)
            {
                // the supervisor owns daemon spawn: queue
                // the restart with it instead of spawning
                // a daemon that races its reconcile.
                await ReportHubDoneAsync(action, true,
                    detail + "; daemon restart queued " +
                    "with casu-supervisor",
                    phase: "applying");
                var queued = await Services
                    .SupervisorLauncher.IntentAsync(
                        _services.ExeDir,
                        "restart-daemon",
                        _services.Log);
                if (!queued)
                {
                    // named fallback: supervisor verb
                    // unreachable, shell restart stands
                    // (supervisor adopts the result).
                    _services.Log.Write(
                        "config-set: supervisor intent " +
                        "verb failed; restarting daemon " +
                        "from shell");
                    var upFallback = await _services
                        .Daemon.RestartAsync();
                    _services.Log.Write(
                        "config-set daemon restart up=" +
                        upFallback);
                }
                ShowInfo(detail +
                    "; daemon restart queued");
                return;
            }
            if (restart)
            {
                // report before restart: daemon stops, result
                // channel with it. phase applying = verify
                // after (diagnostics generation).
                await ReportHubDoneAsync(action, true,
                    detail + "; restarting daemon once",
                    phase: "applying");
                var up = await _services.Daemon.RestartAsync();
                _services.Log.Write("config-set daemon " +
                    "restart up=" + up);
                if (supervisorFlip)
                {
                    var started = Services
                        .SupervisorLauncher.Start(
                            _services.ExeDir,
                            _services.Log);
                    _services.Log.Write(
                        "config-set supervisor flip: " +
                        "casu-supervisor start " +
                        (started ? "spawned" : "FAILED"));
                    ShowInfo(detail + "; daemon " +
                        "restarted; casu-supervisor " +
                        (started
                            ? "starting (lifecycle moves " +
                              "to it, shell tray stays)"
                            : "failed to start, see log"));
                    return;
                }
                ShowInfo(detail + "; daemon restarted");
                return;
            }
            if (daemonReload)
            {
                var err = await _services.SendAsync(
                    "reload-config", null,
                    ensureDaemon: false);
                detail += err == ""
                    ? "; daemon config reloaded"
                    : "; daemon reload failed: " + err;
            }
            await ReportHubDoneAsync(action, true, detail);
            ShowInfo(detail);
        }

        private async Task ExecuteHubUpdateAsync(HubAction action,
            bool moduleOnly = false)
        {
            if (!_services.Update.Enabled)
            {
                await ReportHubDoneAsync(action, false,
                    Services.UpdateService.DisabledReason);
                ShowError(Services.UpdateService.DisabledReason);
                return;
            }
            // per-module scope (oz dec 28 2026): the
            // modules oz approved on the card are the
            // modules applied; empty = all modules.
            var scoped = action.IsModuleUpdate &&
                action.Modules.Count > 0;
            var scope = scoped
                ? " (modules: " +
                  string.Join(", ", action.Modules) +
                  " only)"
                : "";
            ShowInfo("mcp hub update" + scope +
                ": checking edge…");
            var info = await _services.Update.CheckAsync();
            if (info == null)
            {
                await ReportHubDoneAsync(action, false,
                    "update check returned no release info " +
                    "(offline?); still on " +
                    _services.Update.CurrentDescribe +
                    scope);
                ShowError("hub update: no release info");
                return;
            }
            // v1 feed: build number is the whole verdict.
            // v2 feed: hash-diff plan decides (a same-build
            // module drift or a docs-only newer build both
            // resolve by hash, in DownloadAndApplyAsync).
            // a scoped pull never takes the build-number
            // shortcut: the requested modules must be
            // verified in the feed, so it falls through
            // to the named refusal in DownloadAndApplyAsync.
            if (!scoped && !info.HasComponents &&
                !UpdateMath.IsNewer(
                    LaplayaWpf.Services.UpdateService.CurrentSnapshot,
                    info))
            {
                var detail = "already current: " +
                    _services.Update.CurrentDescribe +
                    " (edge is " + info.Describe() + ")";
                await ReportHubDoneAsync(action, true, detail);
                ShowInfo(detail);
                return;
            }
            var reported = false;
            var result = await _services.Update.DownloadAndApplyAsync(
                info, msg => ShowUpdateProgress(msg),
                beforeRestart: async () =>
                {
                    // ui state flush while everything is
                    // still open; the new build restores
                    // it. beforeRestart runs off the ui
                    // thread (ConfigureAwait(false) in
                    // DownloadAndApplyAsync) -- await the
                    // marshaled flush, capture reads live
                    // windows (build 112 died here)
                    await FlushUiSnapshotAsync();
                    // staged + verified; daemon still up.
                    // this report is the result casu-mcp
                    // waits on -- after it, daemon stops and
                    // the shell restarts into the new build.
                    reported = true;
                    await ReportHubDoneAsync(action, true,
                        "update staged and verified; applying " +
                        info.Describe() + " from " +
                        _services.Update.CurrentDescribe +
                        " (in place via holder handoff when " +
                        "the split is live, restart fallback; " +
                        "config/token preserved, rollback " +
                        "on failure; verify after)",
                        phase: "applying");
                },
                moduleOnly: moduleOnly,
                moduleIds: scoped ? action.Modules : null);
            ClearUpdateProgress();
            if (result.Error != "")
            {
                if (!reported)
                    await ReportHubDoneAsync(action, false,
                        result.Error);
                ShowError(result.Error);
                return;
            }
            if (!result.QuitShell)
            {
                // selective apply landed in this shell
                // (module-only / daemon-only / hash-current):
                // final report, no quit. when beforeRestart
                // already reported applying (daemon tier),
                // that report stands as the result.
                if (!reported)
                    await ReportHubDoneAsync(action, true,
                        result.Detail);
                ShowInfo(result.Detail);
                return;
            }
            Quit("handoff"); // staged updater / shell handoff relaunches
        }

        private async Task ExecuteHubReloadAsync(HubAction action)
        {
            ShowInfo("mcp hub reload…");
            var parts = new List<string>();
            var ok = true;

            if (_manifests == null)
            {
                _manifests = new LaplayaWpf.Services.ManifestService(
                    _services.Log);
                _manifests.Initialize(_services.ExeDir,
                    System.IO.Path.GetDirectoryName(
                        _services.Ini.IniPath) ?? _services.ExeDir,
                    _services.Config.ManifestDirRaw);
            }
            var manifest = _manifests.ReloadNow();
            if (manifest.Ok)
            {
                parts.Add("manifests reloaded (" +
                    _manifests.SourceLabel + ", generation " +
                    _manifests.Slot.Generation + ")");
            }
            else
            {
                ok = false;
                parts.Add("manifest reload rejected, last good " +
                    "stays up: " + _manifests.Slot.LastError);
            }

            await _services.Ini.LoadAsync();
            RefreshFromConfig();
            parts.Add("config reloaded");
            // la.irc OnConfigChanged (notified by
            // RefreshFromConfig) retries a parked ini
            // session on reload (oz dec 17)
            var binds = await RebindHotkeysAsync();
            parts.Add("keybinds: " +
                binds.Replace("\n", "; "));

            var daemonError = await _services.SendAsync(
                "reload-config", null, ensureDaemon: false);
            if (daemonError == "")
                parts.Add("daemon config reloaded");
            else
            {
                ok = false;
                parts.Add("daemon reload-config failed: " +
                    daemonError);
            }

            // holder process split (docs/hot-swap.md
            // slice 3): attempt the brain handoff. Only a
            // split holder intercepts __holder-reload; an
            // inline daemon answers not-enabled and the
            // restart path stands -- reported as a part,
            // never a reload failure. Long timeout: the
            // handoff spawns + health-gates a process.
            var handoff = await _services.Protocol.SendAsync(
                "__holder-reload", null, quiet: true,
                timeoutOverride: TimeSpan.FromSeconds(90));
            if (handoff.Ok)
            {
                string generation = "unknown";
                try
                {
                    var node = JsonNode.Parse(handoff.Raw);
                    var gen = node?["generation"];
                    if (gen != null)
                        generation = gen.GetValue<long>()
                            .ToString();
                }
                catch { }
                parts.Add("brain hot-swapped (generation " +
                    generation + ")");
            }
            else
            {
                parts.Add("brain handoff unavailable, " +
                    "restart path stands: " + handoff.Error);
            }

            var detail = string.Join("; ", parts);
            await ReportHubDoneAsync(action, ok, detail);
            if (ok) ShowInfo("hub reload done");
            else ShowError("hub reload: " + detail);
        }
}
}
