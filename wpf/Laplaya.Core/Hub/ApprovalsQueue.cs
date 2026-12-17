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
    // ONLY on an approval currently visible on screen -- the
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
        // the one entry a keybind may act on, or null. queue
        // selection wins over the card when both are visible
        // (the queue is the canonical surface oz is looking
        // at); a selected-but-off-viewport entry does not
        // count, and neither does a visible-but-unselected
        // row -- the keybind must never guess which of several
        // visible approvals oz meant.
        public static PendingDialogue? VisibleTarget(
            IReadOnlyList<PendingDialogue> pending,
            ApprovalVisibility visibility)
        {
            if (visibility == null) return null;
            if (visibility.QueueVisible &&
                visibility.QueueSelectedId != "" &&
                visibility.QueueVisibleIds.Contains(
                    visibility.QueueSelectedId))
            {
                var selected = pending.FirstOrDefault(
                    d => d.Id == visibility.QueueSelectedId);
                if (selected != null) return selected;
            }
            if (visibility.CardVisibleId != "")
            {
                var card = pending.FirstOrDefault(
                    d => d.Id == visibility.CardVisibleId);
                if (card != null) return card;
            }
            // toast on screen = approval on screen; most
            // recent visible toast wins, stale ids skipped
            foreach (var id in visibility.ToastVisibleIds)
            {
                var toast = pending.FirstOrDefault(
                    d => d.Id == id);
                if (toast != null) return toast;
            }
            return null;
        }

        // approve/veto target: visible AND an approval. a
        // visible dialogue is never blind-answered by y/n.
        public static PendingDialogue? VisibleApprovalTarget(
            IReadOnlyList<PendingDialogue> pending,
            ApprovalVisibility visibility)
        {
            var target = VisibleTarget(pending, visibility);
            return target != null && target.IsApproval
                ? target : null;
            // note: VisibleTarget precedence queue > card >
            // toast means a visible dialogue in queue/card
            // still blocks blind-answering a toast behind it
        }

        // y/n keybind routing (oz dec 17 14:17 cst: exec
        // approvals too): visible approval -> plain answer,
        // visible local-agent proposal -> passkey signing
        // flow (never a plain yes), visible dialogue ->
        // never blind-answered. precedence unchanged:
        // queue > card > most recent toast.
        public enum KeybindAction { None, Answer, SignProposal }

        public static (PendingDialogue? Target, KeybindAction Action)
            VisibleKeybindTarget(
                IReadOnlyList<PendingDialogue> pending,
                ApprovalVisibility visibility)
        {
            var target = VisibleTarget(pending, visibility);
            if (target == null)
                return (null, KeybindAction.None);
            if (target.IsProposal)
                return (target, KeybindAction.SignProposal);
            if (target.IsApproval)
                return (target, KeybindAction.Answer);
            return (null, KeybindAction.None);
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
            parts.Add(ApprovalPresentation.TierOf(d));
            var countdown = Dialogue.FormatApprovalCountdown(d, now);
            if (countdown != "") parts.Add(countdown);
            return string.Join(" · ", parts);
        }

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
            if (d.CreatedAt.HasValue)
                parts.Add("requested " + d.CreatedAt.Value
                    .ToLocalTime().ToString("HH:mm:ss"));
            var countdown = Dialogue.FormatApprovalCountdown(d, now);
            if (countdown != "") parts.Add(countdown);
            return string.Join(" · ", parts);
        }
    }
}
