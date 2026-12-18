using System;

namespace Laplaya.Core.Hub
{
    // toast/flash body guard (oz dec 18 13:04 cst: daemon
    // status dumped its whole json, audit_tail and all,
    // as a screen-height notification). notifications are
    // nudges, never documents: long json summarizes to
    // shape+counts, anything else truncates with a pointer
    // to where the full text lives. structured viewers
    // (options daemon tree, logs) carry the real payload.
    public static class ToastText
    {
        public const int MaxBodyChars = 480;
        public const int MaxFlashChars = 160;

        public static string ForToast(string? text) =>
            Cap(text, MaxBodyChars);

        public static string ForFlash(string? text) =>
            Cap(text, MaxFlashChars);

        private static string Cap(string? text, int max)
        {
            var t = (text ?? "").Trim();
            if (t.Length <= max) return t;
            // json wall: shape+counts, not the payload
            var summary = JsonView.Summarize(t);
            if (summary != t)
                return summary.Length <= max
                    ? summary
                    : summary.Substring(0, max - 1) + "…";
            var flat = t.Replace("\r\n", " ")
                .Replace("\n", " ").Replace("\r", " ");
            return flat.Substring(0, max - 24).TrimEnd() +
                " … (full text in logs)";
        }
    }
}
