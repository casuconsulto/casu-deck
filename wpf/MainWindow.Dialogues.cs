using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Laplaya.Core;
using LaplayaWpf.Windows;

namespace LaplayaWpf
{
    // mcp dialogues/approvals + agent views + audit readout
    // (oz dec 14 2026, docs/mcp-dialogues.md). the status poll
    // is the only feed: pending_dialogues pop cards (oldest
    // first, close = ~30s snooze), views update panels in
    // place (present:true pops, pinned panels persist with
    // ini layout), audit_tail feeds the readout window.
    // keybinds: ctrl+alt+win+y/n/u act on the top card,
    // ctrl+alt+win+a toggles the audit window.
    public partial class MainWindow
    {
        private DialogueWindow? _dialogueCard;
        private AuditWindow? _auditWindow;
        private readonly DialogueSnooze _snooze = new DialogueSnooze();
        private List<PendingDialogue> _pending =
            new List<PendingDialogue>();
        private List<AgentView> _views = new List<AgentView>();
        private List<AuditEntry> _auditTail = new List<AuditEntry>();
        private readonly HashSet<string> _seenDialogueIds =
            new HashSet<string>();
        private readonly HashSet<string> _seenViewIds =
            new HashSet<string>();
        private readonly HashSet<string> _loggedParseErrors =
            new HashSet<string>();
        private readonly Dictionary<string,
            Dictionary<string, FieldAnswer>> _dialogueDrafts =
            new Dictionary<string, Dictionary<string, FieldAnswer>>();
        // answered locally, not yet confirmed gone by a poll:
        // keeps the queue advancing without re-popping it
        private readonly HashSet<string> _justAnswered =
            new HashSet<string>();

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
                         .Concat(status.HubActionParseErrors))
            {
                if (_loggedParseErrors.Add(error))
                    _services.Log.Write("mcp: " + error);
            }
            _auditTail = status.AuditTail;
            ProcessDialogues(status.PendingDialogues);
            ProcessViews(status.Views);
            ProcessHubActions(status.HubActions);
            if (_auditWindow != null && _auditWindow.IsVisible)
            {
                _auditWindow.Update(_pending, _views, _auditTail,
                    _pinnedViews);
            }
        }

        // ---- dialogue cards ----

        private void ProcessDialogues(
            List<PendingDialogue> pending)
        {
            _pending = pending;
            var pendingIds = new HashSet<string>(
                pending.Select(d => d.Id));
            _justAnswered.RemoveWhere(id => !pendingIds.Contains(id));
            _seenDialogueIds.RemoveWhere(
                id => !pendingIds.Contains(id));
            foreach (var id in _dialogueDrafts.Keys.ToList())
                if (!pendingIds.Contains(id))
                    _dialogueDrafts.Remove(id);
            _snooze.Prune(pendingIds);

            foreach (var d in pending)
            {
                if (_seenDialogueIds.Add(d.Id) &&
                    !_justAnswered.Contains(d.Id))
                {
                    _services.Log.Write("mcp " + d.Kind +
                        " pending: " + d.DisplayTitle +
                        " (" + d.Id + ")");
                    ShowInfo(d.IsApproval
                        ? "mcp approval: " + d.DisplayTitle +
                          " (" + BindDisplay("approve-top") + "/" +
                          BindDisplay("veto-top") + "/" +
                          BindDisplay("other-focus-top") + ")"
                        : "mcp dialogue: " + d.DisplayTitle);
                }
            }

            if (_dialogueCard != null)
            {
                if (!pendingIds.Contains(_dialogueCard.DialogueId) ||
                    _justAnswered.Contains(_dialogueCard.DialogueId))
                {
                    var card = _dialogueCard;
                    _dialogueCard = null;
                    card.CloseResolved();
                }
                else
                {
                    _dialogueCard.UpdateQueue(EffectivePending().Count);
                    return;
                }
            }
            ShowNextCard();
        }

        private List<PendingDialogue> EffectivePending() =>
            _pending.Where(d => !_justAnswered.Contains(d.Id))
                .ToList();

        private void ShowNextCard()
        {
            if (_dialogueCard != null) return;
            var effective = EffectivePending();
            var next = _snooze.NextToShow(effective,
                DateTimeOffset.Now);
            if (next != null) ShowCard(next, effective.Count);
        }

        private void ShowCard(PendingDialogue dialogue, int queueCount)
        {
            _dialogueDrafts.TryGetValue(dialogue.Id, out var draft);
            var card = new DialogueWindow(dialogue, queueCount,
                _services, draft);
            card.Answered += id =>
            {
                _justAnswered.Add(id);
                _dialogueDrafts.Remove(id);
                _snooze.Clear(id);
                if (ReferenceEquals(_dialogueCard, card))
                    _dialogueCard = null;
                ShowInfo("answered: " + dialogue.DisplayTitle);
                ShowNextCard();
            };
            card.Snoozed += (id, answers) =>
            {
                _snooze.Snooze(id, DateTimeOffset.Now);
                _dialogueDrafts[id] = answers;
                if (ReferenceEquals(_dialogueCard, card))
                    _dialogueCard = null;
                _services.Log.Write("mcp card snoozed ~30s: " +
                    dialogue.DisplayTitle + " (" + id + ")");
                ShowNextCard();
            };
            _dialogueCard = card;
            card.Show();
            card.Activate();
        }

        // audit window double-click / other-focus keybind:
        // bring this card up now, snooze or not
        private void OpenDialogueCard(string id)
        {
            var dialogue = EffectivePending()
                .FirstOrDefault(d => d.Id == id);
            if (dialogue == null)
            {
                ShowInfo("that card is no longer pending");
                return;
            }
            _snooze.Clear(id);
            if (_dialogueCard != null &&
                _dialogueCard.DialogueId == id)
            {
                _dialogueCard.Activate();
                return;
            }
            if (_dialogueCard != null)
            {
                // snooze whatever is up so this one can show;
                // it returns after its snooze if still pending
                var current = _dialogueCard;
                _dialogueCard = null;
                _snooze.Snooze(current.DialogueId,
                    DateTimeOffset.Now);
                current.CloseResolved();
            }
            ShowCard(dialogue, EffectivePending().Count);
        }

        // ctrl+alt+win+y / n: answer the top approval card
        // without touching the mouse. a dialogue on top is
        // never blind-answered -- it pops instead.
        private async Task AnswerTopCardAsync(string decision)
        {
            var top = EffectivePending().FirstOrDefault();
            if (top == null)
            {
                ShowInfo("no mcp card pending");
                return;
            }
            if (!top.IsApproval)
            {
                ShowInfo("top mcp card is a dialogue -- " +
                    "answer it in the card");
                OpenDialogueCard(top.Id);
                return;
            }
            var args = Dialogue.BuildApprovalAnswerArgs(
                top, decision, via: "keybind");
            var error = await _services.SendAsync(
                Dialogue.AnswerVerb, args, ensureDaemon: false);
            if (error != "")
            {
                ShowError(error);
                return;
            }
            _services.Log.Write("mcp approval " +
                (decision == Dialogue.DecisionYes
                    ? "approved" : "vetoed") +
                " via keybind: " + top.DisplayTitle +
                " (" + top.Id + ")");
            _justAnswered.Add(top.Id);
            _dialogueDrafts.Remove(top.Id);
            _snooze.Clear(top.Id);
            ShowInfo((decision == Dialogue.DecisionYes
                    ? "approved: " : "vetoed: ") + top.DisplayTitle);
            if (_dialogueCard != null &&
                _dialogueCard.DialogueId == top.Id)
            {
                var card = _dialogueCard;
                _dialogueCard = null;
                card.CloseResolved();
            }
            ShowNextCard();
        }

        // ctrl+alt+win+u: top card up, other text focused
        private void OtherFocusTopCard()
        {
            var top = EffectivePending().FirstOrDefault();
            if (top == null)
            {
                ShowInfo("no mcp card pending");
                return;
            }
            OpenDialogueCard(top.Id);
            _dialogueCard?.FocusOther();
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
                _auditWindow.Closed += (_, _) => _auditWindow = null;
            }
            _auditWindow.Update(_pending, _views, _auditTail,
                _pinnedViews);
            _auditWindow.Show();
            _auditWindow.Activate();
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
            if (!window.IsVisible) window.Show();
            if (activate) window.Activate();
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
            try { _dialogueCard?.CloseResolved(); } catch { }
            try { _auditWindow?.Close(); } catch { }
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
                if (action.IsUpdate)
                    await ExecuteHubUpdateAsync(action);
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

        private async Task ExecuteHubUpdateAsync(HubAction action)
        {
            ShowInfo("mcp hub update: checking edge…");
            var info = await _services.Update.CheckAsync();
            if (info == null)
            {
                await ReportHubDoneAsync(action, false,
                    "update check returned no release info " +
                    "(offline?); still on " +
                    _services.Update.CurrentDescribe);
                ShowError("hub update: no release info");
                return;
            }
            if (!UpdateMath.IsNewer(
                    LaplayaWpf.Services.UpdateService.CurrentBuild,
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
            var error = await _services.Update.DownloadAndApplyAsync(
                info, msg => ShowInfo(msg),
                beforeRestart: async () =>
                {
                    // staged + verified; daemon still up.
                    // this report is the result casu-mcp
                    // waits on -- after it, daemon stops and
                    // the shell restarts into the new build.
                    reported = true;
                    await ReportHubDoneAsync(action, true,
                        "update staged and verified; restarting " +
                        "into " + info.Describe() + " from " +
                        _services.Update.CurrentDescribe +
                        " (config/token preserved, rollback " +
                        "on failure; verify after restart)",
                        phase: "applying");
                });
            if (error != "")
            {
                if (!reported)
                    await ReportHubDoneAsync(action, false, error);
                ShowError(error);
                return;
            }
            Quit(); // staged updater swaps + relaunches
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

            var detail = string.Join("; ", parts);
            await ReportHubDoneAsync(action, ok, detail);
            if (ok) ShowInfo("hub reload done");
            else ShowError("hub reload: " + detail);
        }
}
}
