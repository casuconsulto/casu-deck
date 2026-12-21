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
        // empty-toast guard (oz dec 21 03:45 cst:
        // black/green bar, lone colon, no body -- a
        // TypeLoadException with an empty Message
        // reached ShowError("") and raised a
        // persistent error toast titled la.playa
        // with no body). meaningful = carries a
        // letter or digit; punctuation-only (":",
        // "·", "-") and whitespace are empty. a
        // toast fires only when its body is
        // meaningful, or its title is meaningful
        // and not just the app name (balloon
        // raises title the app and put the real
        // text in the body).
        public static bool IsMeaningful(string? text)
        {
            foreach (var c in text ?? "")
                if (char.IsLetterOrDigit(c))
                    return true;
            return false;
        }

        public static bool IsEmptyToast(
            string? title, string? body)
        {
            if (IsMeaningful(body)) return false;
            if (!IsMeaningful(title)) return true;
            var t = (title ?? "").Trim()
                .ToLowerInvariant();
            return t == "la.playa" ||
                t == "casu-deck" ||
                t == "casu deck";
        }

        public const int MaxBodyChars = 480;
        public const int MaxFlashChars = 160;

        public static string ForToast(string? text) =>
            Cap(text, MaxBodyChars);

        public static string ForFlash(string? text) =>
            Cap(text, MaxFlashChars);

        // app-bar subtitle (oz dec 20 14:49 cst:
        // already-current plan wall in yellow
        // under now-playing confused update
        // state): concise human line only; full
        // plan/detail belongs in toast/log/report,
        // never the subtitle. flash auto-clears
        // in seconds in the shell.
        public static string ForSubtitle(
            string? text)
        {
            var t = (text ?? "").Trim();
            var lower = t.ToLowerInvariant();
            if (lower.Contains("already current") ||
                lower.Contains("up to date") ||
                lower.Contains("nothing-to-do"))
                return "already up to date";
            if (lower.Contains("checking"))
                return "checking for updates…";
            if (lower.StartsWith("downloading"))
                return Cap(t, 80);
            if (lower.Contains("applying") ||
                lower.Contains("staged and verified"))
                return "applying update…";
            if (lower.Contains("verifying"))
                return "verifying update…";
            if (lower.Contains("update") &&
                (lower.Contains("failed") ||
                 lower.Contains("error") ||
                 lower.Contains("offline") ||
                 lower.Contains("no release")))
                return "update check failed";
            return Cap(t, 80);
        }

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
