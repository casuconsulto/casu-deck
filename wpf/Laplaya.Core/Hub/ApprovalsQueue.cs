using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Hub
{
    // approvals queue (oz dec 16 2026 ~02:21 cst, borrowing
    // meta's approvals view): every pending approval lives in
    // one hub queue surface with its class, policy, and
    // countdown. this file is the pure half: queue rows and
    // the visible-only keybind guard.
    //
    // hard rule, oz explicit: approve/veto/other keybinds act
    // ONLY on an item currently visible on screen -- the
    // queue open with that entry selected and in the viewport,
    // or its card window visible, or its notification toast
    // on screen (oz dec 17 14:08 cst: a toast on screen
    // counts as the approval being on screen). never a
    // hidden queue head,
    // a snoozed/hidden/minimized surface, or an off-viewport
    // entry. no visible target = no-op, never fall through
    // to the next hidden approval. the shell reports what is
    // actually visible; this guard decides, and tests pin it.

    // what the shell can honestly claim is on screen right now
    public sealed class ApprovalVisibility
    {
        // queue window visible and not minimized
        public bool QueueVisible { get; set; }
        // selected entry in the queue ("" = none)
        public string QueueSelectedId { get; set; } = "";
        // entries whose rows are inside the queue viewport
        public HashSet<string> QueueVisibleIds { get; set; } =
            new HashSet<string>();
        // approval/dialogue whose card window is visible and
        // not minimized/snoozed ("" = none)
        public string CardVisibleId { get; set; } = "";
        // approvals whose notification toast is on screen,
        // most recently shown first (persistent toasts stay
        // targets until dismissed/resolved)
        public List<string> ToastVisibleIds { get; set; } =
            new List<string>();
    }

    public static class ApprovalsQueue
    {
        // which on-screen surface made the target visible;
        // precedence queue selection > card > most recent
        // toast (build 169, oz dec 17 14:08 cst)
        public enum KeybindSurface
        { None, Queue, Card, Toast }

        // the one entry a keybind may act on, or null, plus
        // the surface that made it visible. queue selection
        // wins over the card when both are visible (the
        // queue is the canonical surface oz is looking at);
        // a selected-but-off-viewport entry does not count,
        // and neither does a visible-but-unselected row --
        // the keybind must never guess which of several
        // visible approvals oz meant.
        public static (PendingDialogue? Target,
            KeybindSurface Surface) VisibleTargetWithSurface(
            IReadOnlyList<PendingDialogue> pending,
            ApprovalVisibility visibility)
        {
            if (visibility == null)
                return (null, KeybindSurface.None);
            if (visibility.QueueVisible &&
                visibility.QueueSelectedId != "" &&
                visibility.QueueVisibleIds.Contains(
                    visibility.QueueSelectedId))
            {
                var selected = pending.FirstOrDefault(
                    d => d.Id == visibility.QueueSelectedId);
                if (selected != null)
                    return (selected, KeybindSurface.Queue);
            }
            if (visibility.CardVisibleId != "")
            {
                var card = pending.FirstOrDefault(
                    d => d.Id == visibility.CardVisibleId);
                if (card != null)
                    return (card, KeybindSurface.Card);
            }
            // toast on screen = approval on screen; most
            // recent visible toast wins, stale ids skipped
            foreach (var id in visibility.ToastVisibleIds)
            {
                var toast = pending.FirstOrDefault(
                    d => d.Id == id);
                if (toast != null)
                    return (toast, KeybindSurface.Toast);
            }
            return (null, KeybindSurface.None);
        }

        public static PendingDialogue? VisibleTarget(
            IReadOnlyList<PendingDialogue> pending,
            ApprovalVisibility visibility) =>
            VisibleTargetWithSurface(pending, visibility)
                .Target;

        // approve/veto plain-answer target: visible, queue/
        // card surface (detail on screen), AND an approval.
        // a toast-only approval is view-first (see routing
        // below), a visible dialogue/proposal is never a
        // plain answer.
        public static PendingDialogue? VisibleApprovalTarget(
            IReadOnlyList<PendingDialogue> pending,
            ApprovalVisibility visibility)
        {
            var (target, surface) = VisibleTargetWithSurface(
                pending, visibility);
            return target != null && target.IsApproval &&
                surface != KeybindSurface.Toast
                ? target : null;
        }

        // universal approve keybind (oz dec 18 15:25 cst):
        // one y/n/u set for ANY deck thing that needs a
        // decision -- hub approvals, local-agent proposals
        // (grant/update/exec/ssh/future proposal kinds),
        // dialogues, card-bus cards (they arrive as
        // approval/dialogue pending entries), future kinds.
        // view-first, visible-only hard rule unchanged:
        // - nothing visible: None, never fall through to a
        //   hidden item (any kind, any tier).
        // - approval, queue/card surface: Answer (detail
        //   already on screen).
        // - approval, toast only: ViewQueue -- the toast
        //   shows title/class/countdown, not body/args, so
        //   first press brings the detail into view and
        //   answers nothing; second press (queue selected
        //   in viewport) answers.
        // - proposal, any surface: SignProposal -- shell
        //   opens the queue on it, renders canonical bytes,
        //   then the passkey picker is the confirm step;
        //   never a plain answer, any proposal_kind.
        // - dialogue / unknown future kind, approve/deny:
        //   ViewCard -- never blind-answered (fields may
        //   be required); the card is where y/n/o + submit
        //   live. already-card surface = bring to front.
        // - view (u): proposal -> ViewQueue; approval in
        //   queue -> FocusOtherQueue; anything else visible
        //   -> FocusOtherCard (shell opens/brings the card).
        public enum KeybindKey { Approve, Deny, View }

        public enum KeybindAction
        {
            None, Answer, SignProposal, ViewQueue, ViewCard,
            FocusOtherQueue, FocusOtherCard,
        }

        public static (PendingDialogue? Target,
            KeybindAction Action, KeybindSurface Surface)
            RouteKeybind(
                IReadOnlyList<PendingDialogue> pending,
                ApprovalVisibility visibility,
                KeybindKey key)
        {
            var (target, surface) = VisibleTargetWithSurface(
                pending, visibility);
            if (target == null)
                return (null, KeybindAction.None,
                    KeybindSurface.None);
            if (key == KeybindKey.View)
            {
                if (target.IsProposal)
                    return (target, KeybindAction.ViewQueue,
                        surface);
                if (target.IsApproval &&
                    surface == KeybindSurface.Queue)
                    return (target,
                        KeybindAction.FocusOtherQueue, surface);
                return (target,
                    KeybindAction.FocusOtherCard, surface);
            }
            if (target.IsProposal)
                return (target, KeybindAction.SignProposal,
                    surface);
            if (target.IsApproval)
                return surface == KeybindSurface.Toast
                    ? (target, KeybindAction.ViewQueue, surface)
                    : (target, KeybindAction.Answer, surface);
            // dialogue + unknown/future kinds
            return (target, KeybindAction.ViewCard, surface);
        }

        // y/n-only compat wrapper over RouteKeybind
        public static (PendingDialogue? Target,
            KeybindAction Action) VisibleKeybindTarget(
                IReadOnlyList<PendingDialogue> pending,
                ApprovalVisibility visibility)
        {
            var (target, action, _) = RouteKeybind(pending,
                visibility, KeybindKey.Approve);
            return (target, action);
        }

        public static List<PendingDialogue> ApprovalsOnly(
            IReadOnlyList<PendingDialogue> pending) =>
            pending.Where(d => d.IsApproval).ToList();

        // queue surface: approvals + notification-only
        // local-agent proposals (never answerable here)
        public static List<PendingDialogue> QueueEntries(
            IReadOnlyList<PendingDialogue> pending) =>
            pending.Where(d => d.IsApproval || d.IsProposal)
                .ToList();

        // glanceable count for tray/bar: "2 approvals pending"
        // / "1 approval pending" / "" when none
        public static string CountLabel(int count) =>
            count <= 0 ? ""
            : count == 1 ? "1 approval pending"
            : count + " approvals pending";

        // one queue row's text: title, class/policy, countdown.
        // full detail (body/args/requested-at) rides the
        // detail pane; the row must still say what silence does.
        public static string RowText(PendingDialogue d,
            DateTimeOffset now)
        {
            var parts = new List<string> { d.DisplayTitle };
            if (d.ApprovalClass != "") parts.Add(d.ApprovalClass);
            if (d.Policy != "") parts.Add(d.Policy);
            if (d.AskCount > 1)
                parts.Add("asked again \u00d7" + d.AskCount);
            parts.Add(ApprovalPresentation.TierOf(d));
            var countdown = Dialogue.FormatApprovalCountdown(d, now);
            if (countdown != "") parts.Add(countdown);
            return string.Join(" · ", parts);
        }

        // queue window lifecycle (oz dec 25 2026:
        // approvals window only while pending --
        // appear for pending, vanish when none,
        // findable any time via palette/keybind/bar).
        // vanish only on the >0 -> 0 transition while
        // the pending tab is showing: a window oz
        // opened himself on an empty queue (history
        // lookback) is his to close, and the history
        // tab never auto-closes under him.
        public static bool ShouldVanish(
            bool queueVisible, bool historyShowing,
            int previousPending, int pending) =>
            queueVisible && !historyShowing &&
            previousPending > 0 && pending <= 0;

        // detail header lines: class, policy, requested-at,
        // countdown -- everything oz needs to decide, in the
        // order he reads it
        public static string DetailMeta(PendingDialogue d,
            DateTimeOffset now)
        {
            var parts = new List<string>();
            if (d.Cmd != "") parts.Add(d.Cmd);
            if (d.ApprovalClass != "")
                parts.Add("class " + d.ApprovalClass);
            if (d.Policy != "") parts.Add("policy " + d.Policy);
            parts.Add("presentation " +
                ApprovalPresentation.TierOf(d));
            if (d.Origin != "") parts.Add("from " + d.Origin);
            if (d.AskCount > 1)
                parts.Add("asked " + d.AskCount + " times" +
                    (d.LastAskedAt != ""
                        ? ", last " + d.LastAskedAt : ""));
            if (d.CreatedAt.HasValue)
                parts.Add("requested " + d.CreatedAt.Value
                    .ToLocalTime().ToString("HH:mm:ss"));
            var countdown = Dialogue.FormatApprovalCountdown(d, now);
            if (countdown != "") parts.Add(countdown);
            return string.Join(" · ", parts);
        }
    }
}
