namespace Laplaya.Core.Hub
{
    // what the shell should do with a registered module
    // window's z-order on a given tick / registration /
    // pin change. Reassert = SetWindowPos(HWND_TOPMOST,
    // ReassertFlags); None = leave the window exactly
    // where it is.
    public enum WindowTopmostAction
    {
        None,
        Reassert,
    }

    // why a reassert fired (logged verbatim;
    // oz dec 21 2026 dnd/tray churn: the 1s
    // poll reasserted every pinned window
    // unconditionally, SetWindowPos churn
    // with no evidence z-order was lost)
    public enum WindowReassertReason
    {
        None,
        // register / pin / fullscreen-end /
        // ceremony-end: raise now
        Immediate,
        // WS_EX_TOPMOST bit gone: actually
        // fell out of the topmost band
        BitLost,
        // foreground app changed: the moment
        // a pinned window can end up buried
        ForegroundChanged,
        // slow backstop for a topmost window
        // raised above us with no foreground
        // change
        Heartbeat,
    }

    // always-on-top defaults (oz dec 18 2026 13:00 cst):
    // NOT default. only the click-outside-close transient
    // surfaces -- irc, prompt, palette -- plus cast
    // (oz dec 18 13:35 cst: always on top, manual close
    // only) plus pet (oz dec 19 2026: desktop pet,
    // always-on-top overlay by request; ceremony
    // topmost-drop enumerates all deck windows so it
    // never covers the passkey picker) default pinned.
    // everything else (bar, approvals, dialogue, options,
    // search, library, pond, eq, visualizer, logs, audit,
    // cheatsheet, screenshots, ansi, view) opens
    // unpinned; pin toggle + persisted [windows]
    // topmost.<key> still override per window. reason:
    // topmost deck windows bury the windows passkey
    // picker, ceremony looks like a freeze.
    //
    // topmost is not set-once (oz dec 20 2026 18:11 cst:
    // pet hidden behind maximized Dia). two holes: the
    // fullscreen probe was rect-only, so a maximized
    // window covering its monitor read as fullscreen and
    // the pet hid; and nothing ever reasserted z-order,
    // so any window that fell out of the topmost band
    // (ceremony restore set missed it, registered
    // mid-ceremony, swap/handoff) stayed buried. the
    // decision + fullscreen verdict live here pure so
    // the transitions are unit-testable; the shell
    // registry owns the win32 calls.
    public static class WindowTopmost
    {
        public static bool DefaultPinned(string key) =>
            key == "irc" || key == "prompt" ||
            key == "palette" || key == "cast" ||
            key == "pet";

        // SetWindowPos flags for a reassert: move/size
        // untouched, and SWP_NOACTIVATE above all -- the
        // pet is ShowActivated=false/Focusable=false and
        // a reassert must never steal focus from the
        // foreground app (Dia keeps typing).
        public const uint SwpNoSize = 0x0001;
        public const uint SwpNoMove = 0x0002;
        public const uint SwpNoActivate = 0x0010;
        public const uint ReassertFlags =
            SwpNoMove | SwpNoSize | SwpNoActivate;

        // the reassert state machine. pinned = the
        // window's pin intent (descriptor default, moved
        // only by an explicit SetPinned -- never by the
        // ceremony drop or a lost z-order fight, which is
        // the whole point: intent survives both).
        // reassert only a pinned, visible window, and
        // never during the passkey ceremony (the picker
        // owns the screen; reassert resumes on the first
        // poll after it ends, which also rescues windows
        // registered mid-ceremony or missed by the
        // restore set) and never while fullscreen-hidden
        // (true fullscreen video/F11 keeps the screen;
        // the show on fullscreen end reasserts).
        public static WindowTopmostAction Decide(
            bool pinned, bool visible,
            bool ceremonyActive, bool fullscreenHidden) =>
            pinned && visible && !ceremonyActive &&
            !fullscreenHidden
                ? WindowTopmostAction.Reassert
                : WindowTopmostAction.None;

        // heartbeat backstop cadence: front-of-
        // band fights resolve at most this
        // often in steady state, never per
        // second (dec 21 2026 churn fix)
        public const double HeartbeatSecs = 60;

        // poll reassert decision with churn
        // guards. Decide() above is the gate
        // (pinned/visible/ceremony/fullscreen);
        // this adds: only spend a SetWindowPos
        // when z-order plausibly changed --
        // topmost bit lost, foreground changed,
        // or the heartbeat elapsed. steady
        // state (music playing, one foreground
        // app, pet pinned) spends zero.
        // immediate=true for register/pin/
        // transition callers, bypassing the
        // churn guards but never the gate.
        public static (WindowTopmostAction,
            WindowReassertReason) DecideReassert(
            bool pinned, bool visible,
            bool ceremonyActive,
            bool fullscreenHidden,
            bool topmostBitSet,
            bool foregroundChanged,
            double secsSinceLastReassert,
            bool immediate = false)
        {
            if (Decide(pinned, visible,
                    ceremonyActive,
                    fullscreenHidden) !=
                WindowTopmostAction.Reassert)
                return (WindowTopmostAction.None,
                    WindowReassertReason.None);
            if (immediate)
                return (WindowTopmostAction.Reassert,
                    WindowReassertReason.Immediate);
            if (!topmostBitSet)
                return (WindowTopmostAction.Reassert,
                    WindowReassertReason.BitLost);
            if (foregroundChanged)
                return (WindowTopmostAction.Reassert,
                    WindowReassertReason
                        .ForegroundChanged);
            if (secsSinceLastReassert >=
                    HeartbeatSecs)
                return (WindowTopmostAction.Reassert,
                    WindowReassertReason.Heartbeat);
            return (WindowTopmostAction.None,
                WindowReassertReason.None);
        }

        // fullscreen verdict for a foreground window.
        // covering the whole monitor is necessary but not
        // sufficient: a maximized window covers its
        // monitor too (Dia maximized was the dec 20 bug --
        // pet hid behind a plain browser window), so
        // maximized (win32 IsZoomed) is excluded. true
        // fullscreen (video, F11, games) is not maximized
        // in the win32 sense and still counts. our own
        // windows never count.
        public static bool IsFullscreenForeground(
            bool coversMonitor, bool maximized,
            bool isOwnWindow) =>
            coversMonitor && !maximized && !isOwnWindow;

        // rect half of the probe: window rect covers the
        // monitor rect on every edge (fullscreen windows
        // often overshoot by a pixel or two).
        public static bool CoversMonitor(
            int left, int top, int right, int bottom,
            int monitorLeft, int monitorTop,
            int monitorRight, int monitorBottom) =>
            left <= monitorLeft && top <= monitorTop &&
            right >= monitorRight &&
            bottom >= monitorBottom;
    }
}
