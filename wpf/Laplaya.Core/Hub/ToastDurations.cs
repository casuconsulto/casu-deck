using System;

namespace Laplaya.Core.Hub
{
    // toast durations (oz dec 17 13:52 cst): configurable
    // per kind, persistent by default. 0 = persistent
    // (stays in the stack until clicked/dismissed, or --
    // approvals/proposals -- until the card resolves);
    // per-kind -1 inherits [hub] toast_secs. toast expiry
    // is presentation only: approval countdowns/veto
    // timers live in the daemon and are untouched. a
    // toast on screen counts as its approval being on
    // screen for y/n/u (oz dec 17 14:08 cst).
    public static class ToastDurations
    {
        public const string Approval = "approval";
        public const string Proposal = "proposal";
        public const string Irc = "irc";
        public const string Screenshot = "screenshot";
        public const string Info = "info";
        public const string Error = "error";

        public static string NormalizeKind(string? kind,
            string? route = null)
        {
            var k = (kind ?? "").Trim().ToLowerInvariant();
            if (k == Approval || k == Proposal ||
                k == Irc || k == Screenshot ||
                k == Info || k == Error)
                return k;
            var rt = (route ?? "").Trim()
                .ToLowerInvariant();
            if (rt.StartsWith("approval:")) return Approval;
            if (rt.StartsWith("proposal:")) return Proposal;
            if (rt == Irc || rt.StartsWith("irc:"))
                return Irc;
            if (rt == Screenshot ||
                rt.StartsWith("screenshot:"))
                return Screenshot;
            if (rt == Error) return Error;
            return Info;
        }

        public static int Resolve(AppConfig cfg,
            string? kind, string? route = null)
        {
            int specific = NormalizeKind(kind, route) switch
            {
                Approval => cfg.ToastApprovalSecs,
                Proposal => cfg.ToastProposalSecs,
                Irc => cfg.ToastIrcSecs,
                Screenshot => cfg.ToastScreenshotSecs,
                Error => cfg.ToastErrorSecs,
                _ => cfg.ToastInfoSecs,
            };
            // approval/proposal cards dwell by default
            // (oz dec 17 14:36 cst): they never inherit a
            // generic expiry -- only an explicit per-kind
            // duration makes one expire. irc aggregates
            // into one dwelling toast (ToastRouter).
            var kind2 = NormalizeKind(kind, route);
            int secs = specific >= 0
                ? specific
                : (kind2 == Approval || kind2 == Proposal
                    ? 0 : cfg.ToastSecs);
            return Math.Clamp(secs, 0, 3600);
        }

        public static bool IsPersistent(int secs) =>
            secs <= 0;
    }
}
