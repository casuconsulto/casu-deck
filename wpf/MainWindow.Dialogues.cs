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
    // mcp dialogues/approvals + agent views + audit readout
    // (oz dec 14 + dec 16 2026, docs/mcp-dialogues.md). the
    // status poll is the only feed. approvals land in the
    // approvals queue (canonical surface, ctrl+alt+win+s)
    // and present by daemon-resolved tier (oz dec 16 22:37
    // cst, docs/card-bus.md): queue = queue + persistent
    // bar/tray badge, toast = + windows system toast (click
    // opens queue on that card), card = + modal card pop
    // (fullscreen-respecting config). expiry escalation
    // re-toasts at half-life + final minute. dialogues
    // default card tier. views update panels in place
    // (present:true pops, pinned panels persist with ini
    // layout), audit_tail feeds the readout window.
    // keybinds ctrl+alt+win+y/n/u are the universal
    // approve set (oz dec 18 15:25 cst): any kind, view-
    // first, ONLY on an item visible on screen (queue
    // selection in viewport, card, or toast) -- never a
    // hidden queue head (oz dec 16/17, matrix in core
    // ApprovalsQueue.RouteKeybind). ctrl+alt+win+a audit.
    public partial class MainWindow
    {
        private DialogueWindow? _dialogueCard;
        private AuditWindow? _auditWindow;
        private ApprovalsWindow? _approvalsWindow;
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
        // presentation escalation stage already fired per
        // card id (core ApprovalPresentation schedule)
        private readonly Dictionary<string, int>
            _escalationFired = new Dictionary<string, int>();
        private readonly HashSet<string> _cardDeferredLogged =
            new HashSet<string>();
        // last surface_seq toasted per id: a daemon bump
        // (repeat publish escalated past dedupe) re-toasts
        private readonly Dictionary<string, int>
            _toastedSurfaceSeq = new Dictionary<string, int>();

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
            _approvalsFeedSink?.Invoke(
                status.PendingDialogues
                    .Cast<object>().ToList());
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
            var previousIds = new HashSet<string>(
                _pending.Select(d => d.Id));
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
            foreach (var id in _escalationFired.Keys.ToList())
                if (!pendingIds.Contains(id))
                    _escalationFired.Remove(id);
            _cardDeferredLogged.RemoveWhere(
                id => !pendingIds.Contains(id));
            foreach (var id in _toastedSurfaceSeq.Keys.ToList())
                if (!pendingIds.Contains(id))
                    _toastedSurfaceSeq.Remove(id);
            // resolved/expired/answered elsewhere: clear
            // that card's (possibly persistent) toast;
            // stack moves up. presentation only -- the
            // daemon approval timer already settled it.
            foreach (var id in previousIds)
                if (!pendingIds.Contains(id) ||
                    _justAnswered.Contains(id))
                    _tray?.DismissToastsByRoutePrefix(
                        "approval:" + id + ":");

            foreach (var d in pending)
            {
                if (_seenDialogueIds.Add(d.Id) &&
                    !_justAnswered.Contains(d.Id))
                {
                    _services.Log.Write("mcp " + d.Kind +
                        " pending: " + d.DisplayTitle +
                        " (" + d.Id + ")");
                    ShowInfo(d.IsProposal
                        ? "local-agent proposal: " + d.DisplayTitle +
                          " · sign with passkey (" +
                          BindDisplay("approvals") + " for queue)"
                        : d.IsApproval
                        ? "mcp approval queued: " + d.DisplayTitle +
                          " · " + Dialogue.FormatApprovalCountdown(
                              d, DateTimeOffset.Now) +
                          " (" + BindDisplay("approvals") +
                          " for the queue)"
                        : "mcp dialogue: " + d.DisplayTitle);
                    if (ApprovalPresentation.Toasts(d))
                    {
                        ToastApproval(d, escalated: false);
                        // first sight late in its window:
                        // arrival toast covers this stage,
                        // don't double-toast via escalation
                        _escalationFired[d.Id] =
                            ApprovalPresentation
                                .EscalationStage(d,
                                    DateTimeOffset.Now,
                                    _services.Config
                                        .ApprovalEscalationFinalSecs);
                    }
                    _toastedSurfaceSeq[d.Id] = d.SurfaceSeq;
                }
                else if (!_justAnswered.Contains(d.Id) &&
                    ApprovalPresentation.Toasts(d) &&
                    d.SurfaceSeq > (_toastedSurfaceSeq
                        .TryGetValue(d.Id, out var seq)
                        ? seq : 0))
                {
                    // repeat publish escalated daemon-side
                    // (same id past the dedupe window):
                    // re-surface, don't stay deduped silent
                    _toastedSurfaceSeq[d.Id] = d.SurfaceSeq;
                    _services.Log.Write(
                        "mcp " + d.Kind +
                        " re-surfaced (surface_seq " +
                        d.SurfaceSeq + "): " +
                        d.DisplayTitle + " (" + d.Id + ")");
                    ToastApproval(d, escalated: true);
                }
            }

            UpdateApprovalsBadge();
            EscalateApprovals();
            if (_approvalsWindow != null &&
                _approvalsWindow.IsVisible)
                _approvalsWindow.Update(EffectivePending());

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
            // card tier pops (dialogues default card;
            // approvals only when tier says so -- queue/toast
            // approvals never steal focus). fullscreen
            // config defers the pop, toast+badge carry it,
            // poll re-checks when the screen clears.
            var poppable = effective
                .Where(ApprovalPresentation.PopsCard).ToList();
            var next = _snooze.NextToShow(poppable,
                DateTimeOffset.Now);
            if (next == null) return;
            if (_services.Config
                    .ApprovalCardRespectFullscreen &&
                ForegroundIsFullscreen())
            {
                if (_cardDeferredLogged.Add(next.Id))
                    _services.Log.Write(
                        "approval card pop deferred " +
                        "(fullscreen foreground): " +
                        next.DisplayTitle + " (" + next.Id +
                        ") -- toast + badge carry it");
                return;
            }
            _cardDeferredLogged.Remove(next.Id);
            ShowCard(next, effective.Count);
        }

        private void ShowCard(PendingDialogue dialogue, int queueCount)
        {
            _dialogueDrafts.TryGetValue(dialogue.Id, out var draft);
            var card = new DialogueWindow(dialogue, queueCount,
                _services, draft,
                paused => SetApprovalPaused(dialogue.Id, paused));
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
            Windows.WindowPin.Attach(card,
                _services.Ini, "dialogue");
            _dialogueCard = card;
            Services.TransientFocus.BringToFront(
                card,
                m => _services.Log.Write(m), "card");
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
            if (dialogue.IsProposal)
            {
                // proposals sign from queue detail (canonical
                // bytes + passkey); a dialogue card would
                // render them as a plain dialogue and its
                // submit could only be refused daemon-side
                OpenApprovalsQueue(id);
                return;
            }
            _snooze.Clear(id);
            if (_dialogueCard != null &&
                _dialogueCard.DialogueId == id)
            {
                Services.TransientFocus.BringToFront(
                    _dialogueCard,
                    m => _services.Log.Write(m), "dialogue");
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

        // ---- approval presentation (oz dec 16 22:37) ----

        private void UpdateApprovalsBadge() =>
            SetApprovalsBadge(ApprovalsQueue
                .QueueEntries(EffectivePending()).Count);

        // shell-owned badge chrome (tray count +
        // bar button); la.approvals owns the count
        private void SetApprovalsBadge(int count)
        {
            _tray?.SetApprovalsCount(count);
            // approvals button always on the bar when in
            // [bar] buttons (oz dec 16 22:53 cst); pending
            // count overlays the label, button never hides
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

        // deck-owned toast window (winforms balloon tips
        // become shell toasts whose click event never
        // arrived -- oz dec 16 23:04 cst): click opens the
        // queue focused on this card, or the card itself
        // at card tier. route label logs the click path.
        private void ToastApproval(PendingDialogue d,
            bool escalated)
        {
            var now = DateTimeOffset.Now;
            var title = (escalated ? "still pending: " : "") +
                ApprovalPresentation.ToastTitle(d);
            var body = ApprovalPresentation.ToastBody(d, now);
            var id = d.Id;
            // queue detail only holds approval+proposal;
            // dialogue/unknown kinds view as cards even at
            // toast/queue tier, else the click lands on a
            // queue that cannot select them
            var card = ApprovalPresentation.PopsCard(d) ||
                (!d.IsApproval && !d.IsProposal);
            if (_tray != null)
            {
                // one toast per card: escalation replaces
                // the arrival toast instead of stacking a
                // second persistent copy
                _tray.DismissToastsByRoutePrefix(
                    "approval:" + id + ":", "replaced");
                _tray.ShowClickableBalloon(title, body, () =>
                {
                    _services.Log.Write(
                        "approval toast routing: " +
                        (card ? "open card " : "open queue ") +
                        id);
                    if (card) OpenDialogueCard(id);
                    else OpenApprovalsQueue(id);
                }, route: "approval:" + id + ":" +
                    (card ? "card" : "queue"),
                    kind: d.IsProposal
                        ? "proposal" : "approval");
            }
            else
                ShowInfo(title + " · " + body);
            _services.Log.Write("approval toast" +
                (escalated ? " (escalation)" : "") + ": " +
                d.DisplayTitle + " (" + id + ", tier " +
                ApprovalPresentation.TierOf(d) + ")");
        }

        // la.approvals toast sink (contract v5):
        // click routes by route string, never a
        // module callback, so persistent toasts
        // survive a generation swap unpinned.
        private void ShowApprovalToast(string title,
            string body, string route, string kind)
        {
            if (_tray == null)
            {
                ShowInfo(title + " \u00b7 " + body);
                return;
            }
            _tray.ShowClickableBalloon(title, body, () =>
            {
                _services.Log.Write(
                    "approval toast routing: " + route);
                var rest = route.StartsWith(
                        "approval:",
                        StringComparison.Ordinal)
                    ? route.Substring("approval:".Length)
                    : "";
                var sep = rest.LastIndexOf(':');
                if (sep <= 0) return;
                var id = rest.Substring(0, sep);
                if (rest.Substring(sep + 1) == "card")
                    OpenDialogueCard(id);
                else
                    OpenApprovalsQueue(id);
            }, route: route, kind: kind);
        }

        // half-life + final-minute re-toast (core schedule);
        // final minute also re-pops a snoozed card-tier card
        private void EscalateApprovals()
        {
            if (!_services.Config.ApprovalEscalation) return;
            var now = DateTimeOffset.Now;
            foreach (var d in EffectivePending())
            {
                if (!ApprovalPresentation.Toasts(d)) continue;
                var stage = ApprovalPresentation
                    .EscalationStage(d, now,
                        _services.Config
                            .ApprovalEscalationFinalSecs);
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

        // ---- approvals queue (oz dec 16 2026) ----

        public void ToggleApprovalsQueue()
        {
            if (_approvalsWindow != null &&
                _approvalsWindow.IsVisible)
            {
                _approvalsWindow.Close();
                return;
            }
            OpenApprovalsQueue();
        }

        // open (never toggle-close) the queue, optionally
        // focused on one card -- toast/badge click target
        public void OpenApprovalsQueue(string selectId = "")
        {
            if (_approvalsWindow == null)
            {
                _approvalsWindow = new ApprovalsWindow(
                    _services,
                    (d, decision, otherKind, text) =>
                        AnswerApprovalAsync(d, decision,
                            otherKind, text, via: "wpf"),
                    SetApprovalPaused,
                    OpenDialogueCard);
                Windows.WindowPin.Attach(_approvalsWindow,
                    _services.Ini, "approvals");
                _approvalsWindow.Closed += (_, _) =>
                    _approvalsWindow = null;
            }
            _approvalsWindow.Update(EffectivePending());
            if (selectId != "") _approvalsWindow.Select(selectId);
            Services.TransientFocus.BringToFront(
                _approvalsWindow,
                m => _services.Log.Write(m), "approvalsWindow");
        }

        // what is honestly on screen right now, for the
        // visible-only keybind guard (core ApprovalsQueue)
        private ApprovalVisibility CurrentVisibility() =>
            new ApprovalVisibility
            {
                QueueVisible = _approvalsWindow != null &&
                    _approvalsWindow.QueueOnScreen,
                QueueSelectedId =
                    _approvalsWindow?.SelectedId ?? "",
                QueueVisibleIds = _approvalsWindow != null
                    ? new HashSet<string>(
                        _approvalsWindow.VisibleIds)
                    : new HashSet<string>(),
                CardVisibleId = _dialogueCard != null &&
                    _dialogueCard.IsVisible &&
                    _dialogueCard.WindowState !=
                        System.Windows.WindowState.Minimized
                    ? _dialogueCard.DialogueId : "",
                ToastVisibleIds = _tray != null
                    ? _tray.VisibleApprovalToastIds()
                    : new List<string>(),
            };

        // interacting pauses the timer (other-text focus in
        // queue/card); hiding surfaces never calls this
        private void SetApprovalPaused(string id, bool paused)
        {
            _ = Guard(async () =>
            {
                var error = await _services.SendAsync(
                    Dialogue.PauseVerb,
                    Dialogue.BuildPauseArgs(id, paused),
                    ensureDaemon: false);
                if (error != "")
                    _services.Log.Write(
                        "dialogue-pause failed (" + id + "): " +
                        error);
            });
        }

        private async Task AnswerApprovalAsync(
            PendingDialogue target, string decision,
            string? otherKind, string? text, string via)
        {
            var args = Dialogue.BuildApprovalAnswerArgs(
                target, decision, otherKind, text, via: via);
            var error = await _services.SendAsync(
                Dialogue.AnswerVerb, args, ensureDaemon: false);
            if (error != "")
            {
                ShowError(error);
                return;
            }
            _services.Log.Write("mcp approval " +
                (decision == Dialogue.DecisionYes ? "approved"
                    : decision == Dialogue.DecisionNo ? "vetoed"
                    : "other") +
                " via " + via + ": " + target.DisplayTitle +
                " (" + target.Id + ")");
            _justAnswered.Add(target.Id);
            _dialogueDrafts.Remove(target.Id);
            _snooze.Clear(target.Id);
            ShowInfo((decision == Dialogue.DecisionYes
                    ? "approved: "
                    : decision == Dialogue.DecisionNo
                        ? "vetoed: " : "answered: ") +
                target.DisplayTitle);
            if (_dialogueCard != null &&
                _dialogueCard.DialogueId == target.Id)
            {
                var card = _dialogueCard;
                _dialogueCard = null;
                card.CloseResolved();
            }
            _approvalsWindow?.Update(EffectivePending());
            UpdateApprovalsBadge();
            ShowNextCard();
        }

        // ctrl+alt+win+y / n / u: universal approve
        // keybind (oz dec 18 15:25 cst), routing matrix in
        // core ApprovalsQueue.RouteKeybind. visible-only
        // hard rule unchanged: no visible target = no-op,
        // never fall through to a hidden item of any kind.
        // view-first: toast-only approval opens the queue
        // detail and answers nothing that press; dialogue/
        // unknown kinds open their card, never blind-
        // answered; proposals open queue + canonical bytes
        // before the passkey picker.
        private async Task AnswerTopCardAsync(string decision)
        {
            var key = decision == Dialogue.DecisionYes
                ? ApprovalsQueue.KeybindKey.Approve
                : ApprovalsQueue.KeybindKey.Deny;
            var (target, action, surface) =
                ApprovalsQueue.RouteKeybind(
                    EffectivePending(), CurrentVisibility(),
                    key);
            switch (action)
            {
                case ApprovalsQueue.KeybindAction.SignProposal:
                    OpenApprovalsQueue(target!.Id);
                    _services.Log.Write(
                        "proposal keybind " +
                        (decision == Dialogue.DecisionYes
                            ? "approve" : "deny") +
                        " -> passkey signing: " +
                        target.DisplayTitle +
                        " (" + target.Id + ", " +
                        surface + ")");
                    if (_approvalsWindow != null)
                        await _approvalsWindow
                            .SignSelectedProposalAsync(
                                decision ==
                                    Dialogue.DecisionYes);
                    return;
                case ApprovalsQueue.KeybindAction.Answer:
                    await AnswerApprovalAsync(target!, decision,
                        null, null, via: "keybind");
                    return;
                case ApprovalsQueue.KeybindAction.ViewQueue:
                    // toast-only approval: detail first
                    OpenApprovalsQueue(target!.Id);
                    ShowInfo("viewing: " +
                        target.DisplayTitle + " · " +
                        BindDisplay(decision ==
                                Dialogue.DecisionYes
                            ? "approve-top" : "veto-top") +
                        " again to " +
                        (decision == Dialogue.DecisionYes
                            ? "approve" : "veto"));
                    _services.Log.Write(
                        "approval keybind view-first (toast): " +
                        target.DisplayTitle + " (" +
                        target.Id + ")");
                    return;
                case ApprovalsQueue.KeybindAction.ViewCard:
                    OpenDialogueCard(target!.Id);
                    ShowInfo(target.Kind + ": " +
                        target.DisplayTitle +
                        " · answer on the card");
                    _services.Log.Write(
                        "keybind view-first (" + target.Kind +
                        "): " + target.DisplayTitle + " (" +
                        target.Id + ", " + surface + ")");
                    return;
                default:
                    var pending = EffectivePending().Count;
                    ShowInfo(pending > 0
                        ? "nothing visible to answer -- " +
                          BindDisplay("approvals") +
                          " opens the queue (" + pending +
                          " pending, keybinds never act blind)"
                        : "nothing pending");
                    _services.Log.Write(
                        "approval keybind no-op: no visible " +
                        "target (" + pending +
                        " pending hidden)");
                    return;
            }
        }

        // ctrl+alt+win+u: view/other on the visible entry,
        // same matrix: proposal -> queue detail, approval
        // selected in queue -> its other box (pauses the
        // timer), anything else visible -> its card with
        // other focused. nothing visible = no-op.
        private void OtherFocusTopCard()
        {
            var (target, action, _) =
                ApprovalsQueue.RouteKeybind(
                    EffectivePending(), CurrentVisibility(),
                    ApprovalsQueue.KeybindKey.View);
            switch (action)
            {
                case ApprovalsQueue.KeybindAction.ViewQueue:
                    OpenApprovalsQueue(target!.Id);
                    return;
                case ApprovalsQueue.KeybindAction
                        .FocusOtherQueue:
                    _approvalsWindow?.FocusOther();
                    return;
                case ApprovalsQueue.KeybindAction
                        .FocusOtherCard:
                    OpenDialogueCard(target!.Id);
                    _dialogueCard?.FocusOther();
                    return;
                default:
                    ShowInfo("nothing visible -- " +
                        BindDisplay("approvals") +
                        " opens the queue");
                    return;
            }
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
            try { _dialogueCard?.CloseResolved(); } catch { }
            try { _auditWindow?.Close(); } catch { }
            try { _approvalsWindow?.Close(); } catch { }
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
        // registry; secrets/unknown refused. restart-tier
        // keys restart the daemon once; daemon-reload keys
        // reload-config; live keys refresh shell config.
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
                var def = OptionsRegistry.Find(section, key);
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
            // v1 feed: build number is the whole verdict.
            // v2 feed: hash-diff plan decides (a same-build
            // module drift or a docs-only newer build both
            // resolve by hash, in DownloadAndApplyAsync).
            if (!info.HasComponents &&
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
                moduleOnly: moduleOnly);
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
            Quit(); // staged updater / shell handoff relaunches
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
