using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using CasuDeck.Contracts;
using Laplaya.Core;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaApprovals
{
    // la.approvals entry (oz dec 19 15:43 boundary
    // rule: own window/interface = own hotswappable
    // module; dec 20 17:55 cst continue extractions,
    // sequence after la.irc). naming: la.* module
    // namespace + the surface's own vocabulary --
    // queue, ini [approval], policy classes, and
    // hub.approvals all say approvals, so the
    // module does too (not la.signoffs).
    //
    // owns queue/card/history windows + proposal
    // surfacing ui + presentation (tiers queue|
    // toast|card floors, escalation re-toasts,
    // visible-only approve/veto/view routing).
    // shell/daemon lend contracts v5: daemon
    // pending feed + verb send/query (daemon owns
    // the cards, policy ask/veto/always, timers),
    // tray/bar badge, route-routed toast sink
    // (persistent toasts are the toasts slice
    // later; this seam is its coordinate -- clicks
    // route by string shell-side so toasts survive
    // a swap unpinned), ceremony/topmost via
    // window registration + pin chrome, passkey
    // signing seam (canonical bytes render before
    // the picker, hash mismatch refuses; secrets
    // never snapshot or log), commands/settings/
    // ini/log, keybind dispatch visible-target
    // registration (declared ids stay bindable
    // when the generation is down).
    //
    // channel proof (dec 20 2026): this comment-only
    // change ships snapshot-free on the la.approvals
    // channel.
    //
    // swap: snapshot carries queue open/selected/
    // tab/other-draft, card id + draft, seen/
    // just-answered/escalation/toasted/snooze
    // state, so pending cards persist across the
    // swap without re-toast or re-pop; drafts are
    // in-memory handoff only, never ini or log.
    // restart restore: ini [approval] restore.json
    // (queue open/selected/tab only). fallback:
    // bundled artifact + host last-good; module
    // absent = named dispatch failure, approve
    // chords never silent dead. audit readout
    // stays shell (views + audit tail span more
    // than approvals; it opens cards through this
    // module's action).
    public sealed class ApprovalsModule : ICasuModule
    {
        public string Id => "la.approvals";
        public string Version =>
            typeof(ApprovalsModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: approvals speaks
        // v20 (declared surfaces: tray item +
        // badge claim); a shell contract bump must
        // not silently re-version it
        // v21: commands declared in-module
        // (core-extraction step 3); floor 21
        // refuses pre-move generations by name
        public int ContractVersion => 21;

        // declared surfaces (contract v20): the
        // tray item, claiming the tray badge. the
        // count source stays the shell daemon poll
        // (approval visibility never depends on
        // this module pushing); declaring the
        // badge changes who renders it, not who
        // counts it.
        public IReadOnlyList<SurfaceDescriptor>
            Surfaces { get; } = new[]
        {
            new SurfaceDescriptor
            {
                Id = "approvals.queue",
                Kind = SurfaceKinds.TrayItem,
                Title = "approvals queue",
                Priority = 120,
                Action = "approvals",
                ClaimsBadge = true,
                BadgeNounSingular = "approval",
                BadgeNounPlural = "approvals",
                HidePolicy = "never",
            },
        };

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = ApprovalsCommands.All
            .Select(c => new ModuleCommandDescriptor
            {
                Id = c.Id,
                Module = c.Module,
                Title = c.Title,
                Description = c.Description,
                Action = c.Action,
                Keywords = c.Keywords,
                    // legacy hub./player. spelling,
                    // declared explicitly (v21)
                    LegacyId =
                        c.Id.StartsWith("hub.") ||
                        c.Id.StartsWith("player."),
            }).ToList();

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } = OptionsRegistry.All
            .Where(o => o.Group == "approvals")
            .Select(o => new ModuleSettingsRowDescriptor
            {
                Section = o.Section,
                Key = o.Key,
                Label = o.Label,
                Group = o.Group,
                Kind = o.Kind.ToString()
                    .ToLowerInvariant(),
                Default = o.Default,
                Help = o.Help,
                Min = o.Min,
                Max = o.Max,
                Step = o.Step,
                Choices = o.Choices,
            }).ToList();

        private IModuleHostContext? _host;
        private IDisposable? _feedSub;
        private bool _drained;
        private bool _activated;
        private List<PendingDialogue>? _bufferedFeed;

        private ApprovalsWindow? _queue;
        private IDisposable? _queueHandle;
        private DialogueWindow? _card;
        private IDisposable? _cardHandle;

        private List<PendingDialogue> _pending =
            new List<PendingDialogue>();
        private int _lastEffectivePending;
        private readonly DialogueSnooze _snooze =
            new DialogueSnooze();
        private readonly HashSet<string> _seen =
            new HashSet<string>();
        private readonly Dictionary<string, string>
            _drafts = new Dictionary<string, string>();
        private readonly HashSet<string> _justAnswered =
            new HashSet<string>();
        private readonly Dictionary<string, int>
            _escalationFired = new Dictionary<string, int>();
        private readonly HashSet<string>
            _cardDeferredLogged = new HashSet<string>();
        private readonly Dictionary<string, int>
            _toastedSurfaceSeq =
                new Dictionary<string, int>();

        // snapshot/restore state
        private bool _snapshotRestored;
        private bool _restoreQueueOpen;
        private string _restoreSelected = "";
        private bool _restoreHistory;
        private string _restoreOtherText = "";
        private string _restoreOtherKind = "";
        private string _lastRestoreJson = "";

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            // feed buffers until Activate: host order
            // is initialize -> restore snapshot ->
            // activate, and processing before restore
            // would re-toast/re-pop pending cards
            _feedSub = host.SubscribeApprovalsFeed(
                pending =>
                {
                    var list = pending
                        .OfType<PendingDialogue>()
                        .ToList();
                    if (!_activated || _drained)
                    {
                        _bufferedFeed = list;
                        return;
                    }
                    ProcessDialogues(list);
                });
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            _activated = true;
            if (!_snapshotRestored)
                LoadRestartRestore();
            if (_bufferedFeed != null)
            {
                var feed = _bufferedFeed;
                _bufferedFeed = null;
                ProcessDialogues(feed);
            }
            if (_restoreQueueOpen)
            {
                OpenApprovalsQueue(_restoreSelected);
                _queue?.RestoreQueueState(
                    _restoreHistory, _restoreOtherText,
                    _restoreOtherKind);
            }
        }

        public void OnConfigChanged()
        {
            // config is read live through the seam on
            // every presentation decision; nothing
            // cached to refresh
        }

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.approvals generation not active");
            switch (action)
            {
                case "approvals":
                    ToggleApprovalsQueue();
                    return null;
                case "approve-top":
                    _ = AnswerTopCardAsync(
                        Dialogue.DecisionYes);
                    return null;
                case "veto-top":
                    _ = AnswerTopCardAsync(
                        Dialogue.DecisionNo);
                    return null;
                case "other-focus-top":
                    OtherFocusTopCard();
                    return null;
                default:
                    if (action.StartsWith(
                            "approvals-open-queue:",
                            StringComparison.Ordinal))
                    {
                        OpenApprovalsQueue(action.Substring(
                            "approvals-open-queue:"
                                .Length));
                        return null;
                    }
                    if (action.StartsWith(
                            "approvals-open-card:",
                            StringComparison.Ordinal))
                    {
                        OpenDialogueCard(action.Substring(
                            "approvals-open-card:"
                                .Length));
                        return null;
                    }
                    if (action.StartsWith(
                            "approvals-restore-legacy:",
                            StringComparison.Ordinal))
                    {
                        RestoreLegacy(action.Substring(
                            "approvals-restore-legacy:"
                                .Length));
                        return null;
                    }
                    throw new InvalidOperationException(
                        "unknown la.approvals action " +
                        action);
            }
        }

        private void RestoreLegacy(string json)
        {
            var obj = JsonNode.Parse(json) as JsonObject
                ?? throw new InvalidOperationException(
                    "legacy approvals snapshot is not " +
                    "an object");
            bool open = obj["open"]?.GetValue<bool>()
                ?? false;
            _host!.Log("la.approvals legacy ui snapshot " +
                "seeded (queue open=" + open + ")");
            if (open && !_drained)
            {
                OpenApprovalsQueue();
                var left = obj["left"]?.GetValue<double>();
                var top = obj["top"]?.GetValue<double>();
                var width =
                    obj["width"]?.GetValue<double>();
                var height =
                    obj["height"]?.GetValue<double>();
                if (_queue != null && left != null &&
                    top != null && width != null &&
                    height != null)
                {
                    _queue.Left = left.Value;
                    _queue.Top = top.Value;
                    _queue.Width = width.Value;
                    _queue.Height = height.Value;
                }
            }
            PersistRestore();
        }

        // ---- feed / presentation ----

        private List<PendingDialogue> EffectivePending() =>
            _pending.Where(d =>
                !_justAnswered.Contains(d.Id)).ToList();

        private void ProcessDialogues(
            List<PendingDialogue> pending)
        {
            if (_host == null || _drained) return;
            var previousIds = new HashSet<string>(
                _pending.Select(d => d.Id));
            _pending = pending;
            var pendingIds = new HashSet<string>(
                pending.Select(d => d.Id));
            _justAnswered.RemoveWhere(
                id => !pendingIds.Contains(id));
            _seen.RemoveWhere(
                id => !pendingIds.Contains(id));
            foreach (var id in _drafts.Keys.ToList())
                if (!pendingIds.Contains(id))
                    _drafts.Remove(id);
            _snooze.Prune(pendingIds);
            foreach (var id in _escalationFired.Keys
                         .ToList())
                if (!pendingIds.Contains(id))
                    _escalationFired.Remove(id);
            _cardDeferredLogged.RemoveWhere(
                id => !pendingIds.Contains(id));
            foreach (var id in _toastedSurfaceSeq.Keys
                         .ToList())
                if (!pendingIds.Contains(id))
                    _toastedSurfaceSeq.Remove(id);
            foreach (var id in previousIds)
                if (!pendingIds.Contains(id) ||
                    _justAnswered.Contains(id))
                    _host.DismissApprovalToasts(
                        "approval:" + id + ":");

            foreach (var d in pending)
            {
                if (_seen.Add(d.Id) &&
                    !_justAnswered.Contains(d.Id))
                {
                    _host.Log("mcp " + d.Kind +
                        " pending: " + d.DisplayTitle +
                        " (" + d.Id + ")");
                    _host.ShowInfo(d.IsProposal
                        ? "local-agent proposal: " +
                          d.DisplayTitle +
                          " · sign with passkey (" +
                          _host.GetBindDisplay(
                              "approvals") +
                          " for queue)"
                        : d.IsApproval
                        ? "mcp approval queued: " +
                          d.DisplayTitle + " · " +
                          Dialogue
                              .FormatApprovalCountdown(
                                  d, DateTimeOffset.Now) +
                          " (" + _host.GetBindDisplay(
                              "approvals") +
                          " for the queue)"
                        : "mcp dialogue: " +
                          d.DisplayTitle);
                    if (ApprovalPresentation.Toasts(d))
                    {
                        ToastApproval(d, escalated: false);
                        _escalationFired[d.Id] =
                            ApprovalPresentation
                                .EscalationStage(d,
                                    DateTimeOffset.Now,
                                    _host
                                        .GetApprovalsConfig()
                                        .EscalationFinalSecs);
                    }
                    _toastedSurfaceSeq[d.Id] = d.SurfaceSeq;
                }
                else if (!_justAnswered.Contains(d.Id) &&
                    ApprovalPresentation.Toasts(d) &&
                    d.SurfaceSeq > (_toastedSurfaceSeq
                        .TryGetValue(d.Id, out var seq)
                        ? seq : 0))
                {
                    _toastedSurfaceSeq[d.Id] = d.SurfaceSeq;
                    _host.Log("mcp " + d.Kind +
                        " re-surfaced (surface_seq " +
                        d.SurfaceSeq + "): " +
                        d.DisplayTitle + " (" + d.Id + ")");
                    ToastApproval(d, escalated: true);
                }
            }

            EscalateApprovals();
            if (_queue != null && _queue.IsVisible)
            {
                var effective = EffectivePending();
                _queue.Update(effective);
                // vanish when pending empties (oz dec
                // 25 2026): the queue window exists
                // for pending; findable any time via
                // palette hub.approvals / keybind /
                // bar badge. history tab and a
                // hand-opened empty queue stay
                // (core ShouldVanish).
                if (ApprovalsQueue.ShouldVanish(
                        _queue.QueueOnScreen,
                        _queue.HistoryShowing,
                        _lastEffectivePending,
                        effective.Count))
                {
                    _host.Log("approvals queue " +
                        "vanished: no pending");
                    _queue.Close();
                }
            }
            _lastEffectivePending =
                EffectivePending().Count;

            if (_card != null)
            {
                if (!pendingIds.Contains(_card.DialogueId) ||
                    _justAnswered.Contains(
                        _card.DialogueId))
                {
                    var card = _card;
                    _card = null;
                    _cardHandle?.Dispose();
                    _cardHandle = null;
                    card.CloseResolved();
                }
                else
                {
                    _card.UpdateQueue(
                        EffectivePending().Count);
                    return;
                }
            }
            ShowNextCard();
        }

        private void ToastApproval(PendingDialogue d,
            bool escalated)
        {
            if (_host == null) return;
            var now = DateTimeOffset.Now;
            var title = (escalated ? "still pending: " : "") +
                ApprovalPresentation.ToastTitle(d);
            var body = ApprovalPresentation.ToastBody(d, now);
            var card = ApprovalPresentation.PopsCard(d) ||
                (!d.IsApproval && !d.IsProposal);
            _host.DismissApprovalToasts(
                "approval:" + d.Id + ":");
            _host.ShowApprovalToast(title, body,
                "approval:" + d.Id + ":" +
                (card ? "card" : "queue"),
                d.IsProposal ? "proposal" : "approval");
            _host.Log("approval toast" +
                (escalated ? " (escalation)" : "") + ": " +
                d.DisplayTitle + " (" + d.Id + ", tier " +
                ApprovalPresentation.TierOf(d) + ")");
        }

        private void EscalateApprovals()
        {
            if (_host == null) return;
            var cfg = _host.GetApprovalsConfig();
            if (!cfg.Escalation) return;
            var now = DateTimeOffset.Now;
            foreach (var d in EffectivePending())
            {
                if (!ApprovalPresentation.Toasts(d))
                    continue;
                var stage = ApprovalPresentation
                    .EscalationStage(d, now,
                        cfg.EscalationFinalSecs);
                _escalationFired.TryGetValue(d.Id,
                    out var fired);
                if (stage <= fired) continue;
                _escalationFired[d.Id] = stage;
                ToastApproval(d, escalated: true);
                if (stage == ApprovalPresentation
                        .StageFinalMinute &&
                    ApprovalPresentation.PopsCard(d))
                    _snooze.Clear(d.Id);
            }
        }

        // ---- card ----

        private void ShowNextCard()
        {
            if (_card != null || _host == null ||
                _drained)
                return;
            var effective = EffectivePending();
            var poppable = effective
                .Where(ApprovalPresentation.PopsCard)
                .ToList();
            var next = _snooze.NextToShow(poppable,
                DateTimeOffset.Now);
            if (next == null) return;
            if (_host.GetApprovalsConfig()
                    .CardRespectFullscreen &&
                _host.ForegroundIsFullscreen())
            {
                if (_cardDeferredLogged.Add(next.Id))
                    _host.Log(
                        "approval card pop deferred " +
                        "(fullscreen foreground): " +
                        next.DisplayTitle + " (" +
                        next.Id +
                        ") -- toast + badge carry it");
                return;
            }
            _cardDeferredLogged.Remove(next.Id);
            ShowCard(next, effective.Count);
        }

        private void ShowCard(PendingDialogue dialogue,
            int queueCount)
        {
            if (_host == null) return;
            _drafts.TryGetValue(dialogue.Id, out var draft);
            var card = new DialogueWindow(dialogue,
                queueCount, _host, draft,
                paused => SetApprovalPaused(
                    dialogue.Id, paused));
            card.Answered += id =>
            {
                _justAnswered.Add(id);
                _drafts.Remove(id);
                _snooze.Clear(id);
                if (ReferenceEquals(_card, card))
                {
                    _card = null;
                    _cardHandle?.Dispose();
                    _cardHandle = null;
                }
                _host?.ShowInfo(
                    "answered: " + dialogue.DisplayTitle);
                ShowNextCard();
            };
            card.Snoozed += (id, draftJson) =>
            {
                _snooze.Snooze(id, DateTimeOffset.Now);
                _drafts[id] = draftJson;
                if (ReferenceEquals(_card, card))
                {
                    _card = null;
                    _cardHandle?.Dispose();
                    _cardHandle = null;
                }
                _host?.Log("mcp card snoozed ~30s: " +
                    dialogue.DisplayTitle + " (" + id +
                    ")");
                ShowNextCard();
            };
            _cardHandle = _host.RegisterWindow(card,
                new ModuleWindowDescriptor
                {
                    Key = "dialogue",
                    Title = "mcp request",
                    DefaultPinned = false,
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _host.AttachWindowPin(card, "dialogue");
            _card = card;
            _host.BringWindowToFront(card, "card");
        }

        private void OpenDialogueCard(string id)
        {
            if (_host == null) return;
            var dialogue = EffectivePending()
                .FirstOrDefault(d => d.Id == id);
            if (dialogue == null)
            {
                _host.ShowInfo(
                    "that card is no longer pending");
                return;
            }
            if (dialogue.IsProposal)
            {
                // proposals sign from queue detail
                // (canonical bytes + passkey)
                OpenApprovalsQueue(id);
                return;
            }
            _snooze.Clear(id);
            if (_card != null && _card.DialogueId == id)
            {
                _host.BringWindowToFront(_card,
                    "dialogue");
                return;
            }
            if (_card != null)
            {
                var current = _card;
                _card = null;
                _cardHandle?.Dispose();
                _cardHandle = null;
                _snooze.Snooze(current.DialogueId,
                    DateTimeOffset.Now);
                _drafts[current.DialogueId] =
                    current.DraftJson;
                current.CloseResolved();
            }
            ShowCard(dialogue, EffectivePending().Count);
        }

        // ---- queue ----

        private void ToggleApprovalsQueue()
        {
            if (_queue != null && _queue.IsVisible)
            {
                _queue.Close();
                return;
            }
            OpenApprovalsQueue();
        }

        private void OpenApprovalsQueue(
            string selectId = "")
        {
            if (_host == null || _drained) return;
            if (_queue == null)
            {
                _queue = new ApprovalsWindow(_host,
                    (d, decision, otherKind, text) =>
                        AnswerApprovalAsync(d, decision,
                            otherKind, text, via: "wpf"),
                    SetApprovalPaused,
                    OpenDialogueCard);
                _queueHandle = _host.RegisterWindow(
                    _queue,
                    new ModuleWindowDescriptor
                    {
                        Key = "approvals",
                        Title = "casu-deck approvals",
                        DefaultPinned = false,
                        HideOnFullscreen = false,
                        ClickThrough = false,
                    });
                _host.AttachWindowPin(_queue,
                    "approvals");
                var queue = _queue;
                _queue.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_queue, queue))
                    {
                        _queue = null;
                        _queueHandle?.Dispose();
                        _queueHandle = null;
                    }
                    if (!_drained) PersistRestore();
                };
            }
            _queue.Update(EffectivePending());
            if (selectId != "") _queue.Select(selectId);
            _host.BringWindowToFront(_queue,
                "approvalsWindow");
            PersistRestore();
        }

        // ---- visible-only keybinds ----

        private ApprovalVisibility CurrentVisibility() =>
            new ApprovalVisibility
            {
                QueueVisible = _queue != null &&
                    _queue.QueueOnScreen,
                QueueSelectedId = _queue?.SelectedId ?? "",
                QueueVisibleIds = _queue != null
                    ? new HashSet<string>(
                        _queue.VisibleIds)
                    : new HashSet<string>(),
                CardVisibleId = _card != null &&
                    _card.IsVisible &&
                    _card.WindowState !=
                        WindowState.Minimized
                    ? _card.DialogueId : "",
                ToastVisibleIds = _host != null
                    ? _host.VisibleApprovalToastIds()
                        .ToList()
                    : new List<string>(),
            };

        private void SetApprovalPaused(string id,
            bool paused)
        {
            if (_host == null) return;
            _ = Task.Run(async () =>
            {
                var error = await _host
                    .SendDaemonVerbAsync(
                        Dialogue.PauseVerb,
                        Dialogue.BuildPauseArgs(id, paused)
                            .ToJsonString());
                if (error != "")
                    _host.Log("dialogue-pause failed (" +
                        id + "): " + error);
            });
        }

        private async Task AnswerApprovalAsync(
            PendingDialogue target, string decision,
            string? otherKind, string? text, string via)
        {
            if (_host == null) return;
            var args = Dialogue.BuildApprovalAnswerArgs(
                target, decision, otherKind, text,
                via: via);
            var error = await _host.SendDaemonVerbAsync(
                Dialogue.AnswerVerb, args.ToJsonString());
            if (error != "")
            {
                _host.ShowError(error);
                return;
            }
            _host.Log("mcp approval " +
                (decision == Dialogue.DecisionYes
                    ? "approved"
                    : decision == Dialogue.DecisionNo
                    ? "vetoed" : "other") +
                " via " + via + ": " +
                target.DisplayTitle + " (" + target.Id +
                ")");
            _justAnswered.Add(target.Id);
            _drafts.Remove(target.Id);
            _snooze.Clear(target.Id);
            _host.ShowInfo((decision ==
                    Dialogue.DecisionYes
                    ? "approved: "
                    : decision == Dialogue.DecisionNo
                    ? "vetoed: " : "answered: ") +
                target.DisplayTitle);
            if (_card != null &&
                _card.DialogueId == target.Id)
            {
                var card = _card;
                _card = null;
                _cardHandle?.Dispose();
                _cardHandle = null;
                card.CloseResolved();
            }
            _queue?.Update(EffectivePending());
            ShowNextCard();
        }

        private async Task AnswerTopCardAsync(
            string decision)
        {
            if (_host == null) return;
            var key = decision == Dialogue.DecisionYes
                ? ApprovalsQueue.KeybindKey.Approve
                : ApprovalsQueue.KeybindKey.Deny;
            var (target, action, surface) =
                ApprovalsQueue.RouteKeybind(
                    EffectivePending(),
                    CurrentVisibility(), key);
            switch (action)
            {
                case ApprovalsQueue.KeybindAction
                    .SignProposal:
                    OpenApprovalsQueue(target!.Id);
                    _host.Log("proposal keybind " +
                        (decision == Dialogue.DecisionYes
                            ? "approve" : "deny") +
                        " -> passkey signing: " +
                        target.DisplayTitle + " (" +
                        target.Id + ", " + surface + ")");
                    if (_queue != null)
                        await _queue
                            .SignSelectedProposalAsync(
                                decision ==
                                    Dialogue.DecisionYes);
                    return;
                case ApprovalsQueue.KeybindAction.Answer:
                    await AnswerApprovalAsync(target!,
                        decision, null, null,
                        via: "keybind");
                    return;
                case ApprovalsQueue.KeybindAction
                    .ViewQueue:
                    OpenApprovalsQueue(target!.Id);
                    _host.ShowInfo("viewing: " +
                        target.DisplayTitle + " · " +
                        _host.GetBindDisplay(decision ==
                                Dialogue.DecisionYes
                            ? "approve-top" : "veto-top") +
                        " again to " +
                        (decision == Dialogue.DecisionYes
                            ? "approve" : "veto"));
                    _host.Log(
                        "approval keybind view-first " +
                        "(toast): " + target.DisplayTitle +
                        " (" + target.Id + ")");
                    return;
                case ApprovalsQueue.KeybindAction
                    .ViewCard:
                    OpenDialogueCard(target!.Id);
                    _host.ShowInfo(target.Kind + ": " +
                        target.DisplayTitle +
                        " · answer on the card");
                    _host.Log("keybind view-first (" +
                        target.Kind + "): " +
                        target.DisplayTitle + " (" +
                        target.Id + ", " + surface + ")");
                    return;
                default:
                    var pending = EffectivePending().Count;
                    _host.ShowInfo(pending > 0
                        ? "nothing visible to answer -- " +
                          _host.GetBindDisplay(
                              "approvals") +
                          " opens the queue (" + pending +
                          " pending, keybinds never act " +
                          "blind)"
                        : "nothing pending");
                    _host.Log(
                        "approval keybind no-op: no " +
                        "visible target (" + pending +
                        " pending hidden)");
                    return;
            }
        }

        private void OtherFocusTopCard()
        {
            if (_host == null) return;
            var (target, action, _) =
                ApprovalsQueue.RouteKeybind(
                    EffectivePending(),
                    CurrentVisibility(),
                    ApprovalsQueue.KeybindKey.View);
            switch (action)
            {
                case ApprovalsQueue.KeybindAction
                    .ViewQueue:
                    OpenApprovalsQueue(target!.Id);
                    return;
                case ApprovalsQueue.KeybindAction
                    .FocusOtherQueue:
                    _queue?.FocusOther();
                    return;
                case ApprovalsQueue.KeybindAction
                    .FocusOtherCard:
                    OpenDialogueCard(target!.Id);
                    _card?.FocusOther();
                    return;
                default:
                    _host.ShowInfo(
                        "nothing visible -- " +
                        _host.GetBindDisplay("approvals") +
                        " opens the queue");
                    return;
            }
        }

        // ---- snapshot / restart restore ----

        public string? CaptureSnapshot()
        {
            var drafts = new JsonObject();
            foreach (var kv in _drafts)
                drafts[kv.Key] = kv.Value;
            if (_card != null)
                drafts[_card.DialogueId] =
                    _card.DraftJson;
            var escalation = new JsonObject();
            foreach (var kv in _escalationFired)
                escalation[kv.Key] = kv.Value;
            var toasted = new JsonObject();
            foreach (var kv in _toastedSurfaceSeq)
                toasted[kv.Key] = kv.Value;
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["queue_open"] =
                    _queue != null && _queue.IsVisible,
                ["queue_selected"] =
                    _queue?.SelectedId ?? "",
                ["queue_history"] =
                    _queue?.HistoryShowing ?? false,
                ["queue_other_text"] =
                    _queue?.OtherText ?? "",
                ["queue_other_kind"] =
                    _queue?.OtherKind ?? "",
                ["card_id"] = _card?.DialogueId ?? "",
                ["drafts"] = drafts,
                ["seen"] = new JsonArray(_seen
                    .Select(id => (JsonNode)id).ToArray()),
                ["just_answered"] = new JsonArray(
                    _justAnswered
                        .Select(id => (JsonNode)id)
                        .ToArray()),
                ["escalation"] = escalation,
                ["toasted"] = toasted,
            };
            return obj.ToJsonString();
        }

        public void RestoreSnapshot(string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(snapshotJson))
                return;
            try
            {
                var obj = JsonNode.Parse(snapshotJson)
                    as JsonObject;
                if (obj == null ||
                    (obj["v"]?.GetValue<int>() ?? 0) != 1)
                {
                    _host?.Log("la.approvals snapshot " +
                        "incompatible; fresh start");
                    return;
                }
                _restoreQueueOpen =
                    obj["queue_open"]?.GetValue<bool>()
                    ?? false;
                _restoreSelected =
                    obj["queue_selected"]
                        ?.GetValue<string>() ?? "";
                _restoreHistory =
                    obj["queue_history"]
                        ?.GetValue<bool>() ?? false;
                _restoreOtherText =
                    obj["queue_other_text"]
                        ?.GetValue<string>() ?? "";
                _restoreOtherKind =
                    obj["queue_other_kind"]
                        ?.GetValue<string>() ?? "";
                if (obj["drafts"] is JsonObject drafts)
                    foreach (var kv in drafts)
                        _drafts[kv.Key] =
                            kv.Value?.GetValue<string>()
                            ?? "";
                if (obj["seen"] is JsonArray seen)
                    foreach (var id in seen)
                        if (id?.GetValue<string>()
                            is string s)
                            _seen.Add(s);
                if (obj["just_answered"] is JsonArray ja)
                    foreach (var id in ja)
                        if (id?.GetValue<string>()
                            is string s)
                            _justAnswered.Add(s);
                if (obj["escalation"] is JsonObject esc)
                    foreach (var kv in esc)
                        _escalationFired[kv.Key] =
                            kv.Value?.GetValue<int>() ?? 0;
                if (obj["toasted"] is JsonObject toasted)
                    foreach (var kv in toasted)
                        _toastedSurfaceSeq[kv.Key] =
                            kv.Value?.GetValue<int>() ?? 0;
                _snapshotRestored = true;
                _host?.Log("la.approvals snapshot " +
                    "restored (queue_open=" +
                    _restoreQueueOpen + ", seen=" +
                    _seen.Count + ")");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.approvals snapshot restore", ex);
            }
        }

        private void LoadRestartRestore()
        {
            if (_host == null ||
                !_host.GetApprovalsConfig()
                    .RestoreState)
                return;
            var json = _host.GetIniValue("approval",
                "restore.json");
            if (string.IsNullOrWhiteSpace(json)) return;
            try
            {
                var obj = JsonNode.Parse(json)
                    as JsonObject;
                if (obj == null) return;
                _restoreQueueOpen =
                    obj["queue_open"]?.GetValue<bool>()
                    ?? false;
                _restoreSelected =
                    obj["selected"]?.GetValue<string>()
                    ?? "";
                _restoreHistory =
                    obj["history"]?.GetValue<bool>()
                    ?? false;
                _lastRestoreJson = json;
                if (_restoreQueueOpen)
                    _host.Log("la.approvals restart " +
                        "restore: reopening queue");
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.approvals restart restore", ex);
            }
        }

        private void PersistRestore()
        {
            if (_host == null || _drained ||
                !_host.GetApprovalsConfig()
                    .RestoreState)
                return;
            var obj = new JsonObject
            {
                ["queue_open"] =
                    _queue != null && _queue.IsVisible,
                ["selected"] = _queue?.SelectedId ?? "",
                ["history"] =
                    _queue?.HistoryShowing ?? false,
            };
            var json = obj.ToJsonString();
            if (json == _lastRestoreJson) return;
            _lastRestoreJson = json;
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "approval",
                    Key = "restore.json",
                    Value = json,
                },
            });
        }

        public void Drain()
        {
            _drained = true;
            _feedSub?.Dispose();
            _feedSub = null;
            // real close paths even for never-shown
            // windows; pin entries detach shell-side
            // at context dispose (la.irc zombie
            // lesson). badge/toasts are shell chrome
            // and stay: pending cards are daemon-
            // owned, next generation re-presents.
            _card?.DrainWindow();
            _card = null;
            _cardHandle?.Dispose();
            _cardHandle = null;
            _queue?.DrainWindow();
            _queue = null;
            _queueHandle?.Dispose();
            _queueHandle = null;
        }

        public void Dispose()
        {
            Drain();
            _host = null;
        }
    }
}
