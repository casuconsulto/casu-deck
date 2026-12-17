using System;

namespace Laplaya.Core.Hub
{
    // approval presentation tiers (oz dec 16 2026 22:37 cst:
    // cards never pop, queue forgotten, bar line not
    // notable). daemon resolves queue|toast|card (proposer
    // metadata within class floors, daemon presentation.go);
    // this is the pure desktop half: tier reading, expiry
    // escalation schedule, badge text. shell does the
    // toasting/popping.
    public static class ApprovalPresentation
    {
        public const string Queue = "queue";
        public const string Toast = "toast";
        public const string Card = "card";

        // older daemons send no tier: approvals were
        // queue-only (the bug), dialogues popped. default
        // toast/card so an old daemon still surfaces.
        public static string TierOf(PendingDialogue d)
        {
            var tier = (d.Presentation ?? "").Trim()
                .ToLowerInvariant();
            if (tier == Queue || tier == Toast || tier == Card)
                return tier;
            return d.IsProposal ? Toast
                : d.IsApproval ? Toast : Card;
        }

        public static bool Toasts(PendingDialogue d) =>
            TierOf(d) != Queue;

        public static bool PopsCard(PendingDialogue d) =>
            TierOf(d) == Card;

        // escalation stages: 0 none, 1 half-life re-toast,
        // 2 final-minute re-toast. pure schedule over the
        // card's own window; shell tracks what already
        // fired per id and only fires on a stage increase.
        // paused = timer held, no escalation (oz is already
        // interacting). short windows skip half-life when
        // it would land inside the final minute (one
        // escalation, not two back to back).
        public const int StageNone = 0;
        public const int StageHalfLife = 1;
        public const int StageFinalMinute = 2;

        public static int EscalationStage(PendingDialogue d,
            DateTimeOffset now, int finalMinuteSecs = 60)
        {
            if (d.Paused || d.CreatedAt == null ||
                d.ExpiresAt == null)
                return StageNone;
            var total = d.ExpiresAt.Value - d.CreatedAt.Value;
            if (total <= TimeSpan.Zero) return StageNone;
            var left = d.ExpiresAt.Value - now;
            if (left <= TimeSpan.Zero) return StageNone;
            if (left <= TimeSpan.FromSeconds(
                    Math.Max(1, finalMinuteSecs)))
                return StageFinalMinute;
            var half = d.CreatedAt.Value +
                TimeSpan.FromTicks(total.Ticks / 2);
            // half-life only counts when it leaves more
            // than the final minute after it
            if (now >= half &&
                d.ExpiresAt.Value - half >
                    TimeSpan.FromSeconds(
                        Math.Max(1, finalMinuteSecs)))
                return StageHalfLife;
            return StageNone;
        }

        // persistent badge (bar + tray) until the queue
        // empties: "⚠ 2" / "" when none
        public static string BadgeText(int count) =>
            count <= 0 ? "" : "⚠ " + count;

        // toast title/body: what, silence semantics,
        // countdown. click target handled by shell.
        public static string ToastTitle(PendingDialogue d) =>
            (d.IsProposal ? "local-agent proposal: "
                : d.IsApproval ? "approval: " : "dialogue: ") +
            d.DisplayTitle;

        public static string ToastBody(PendingDialogue d,
            DateTimeOffset now)
        {
            var countdown = Dialogue.FormatApprovalCountdown(
                d, now);
            var parts = new System.Collections.Generic
                .List<string>();
            if (d.ApprovalClass != "")
                parts.Add(d.ApprovalClass);
            if (countdown != "") parts.Add(countdown);
            parts.Add(d.IsProposal
                ? "sign on phone · click for scope + link"
                : TierOf(d) == Card
                ? "click to open the card"
                : "click to open the approvals queue");
            return string.Join(" · ", parts);
        }
    }
}
