namespace Laplaya.Core.Hub
{
    // always-on-top defaults (oz dec 18 2026 13:00 cst):
    // NOT default. only the click-outside-close transient
    // surfaces -- irc, prompt, palette -- default pinned.
    // everything else (bar, approvals, dialogue, options,
    // search, library, pond, eq, visualizer, logs, audit,
    // cheatsheet, screenshots, ansi, view, cast) opens
    // unpinned; pin toggle + persisted [windows]
    // topmost.<key> still override per window. reason:
    // topmost deck windows bury the windows passkey
    // picker, ceremony looks like a freeze.
    public static class WindowTopmost
    {
        public static bool DefaultPinned(string key) =>
            key == "irc" || key == "prompt" ||
            key == "palette";
    }
}
