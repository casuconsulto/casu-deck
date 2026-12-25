using System;

namespace Laplaya.Core.Hub
{
    // fullscreen / do-not-disturb toast gate
    // (oz dec 25 2026: notifications queue while a
    // fullscreen game owns the screen, with windows
    // dnd awareness). before this, toasts were
    // deliberately never fullscreen-suppressed
    // (approval visibility won); the split now:
    // approval/proposal/error always show -- a veto
    // window expiring unseen behind a game is the
    // failure that rule existed for -- everything
    // else queues and flushes when the gate opens.
    //
    // notificationState is the shell32
    // SHQueryUserNotificationState value:
    //   1 not present (locked / away)
    //   2 busy (fullscreen app, focus assist)
    //   3 running d3d fullscreen
    //   4 presentation mode
    //   5 accepts notifications
    //   6 quiet time (dnd / focus assist)
    //   7 fullscreen store app
    // ci note (dec 25 2026): the ci session's
    // notification state queues info/irc, which
    // is the gate working as designed; wpf tests
    // opt in explicitly with probe overrides.
    // unknown / probe failure (<= 0) fails open:
    // a broken probe must never swallow toasts.
    // not-present (1, locked/away) also shows:
    // persistent toasts waiting on return is the
    // point of persistence, and a locked session
    // is not a game being interrupted.
    public static class ToastGate
    {
        public const int QunsNotPresent = 1;
        public const int QunsBusy = 2;
        public const int QunsRunningD3dFullScreen = 3;
        public const int QunsPresentationMode = 4;
        public const int QunsAcceptsNotifications = 5;
        public const int QunsQuietTime = 6;
        public const int QunsApp = 7;

        // kinds that never queue: sign-offs with
        // deadlines and errors oz may need to act on.
        public static bool AlwaysShows(
            string? kind, string? route)
        {
            var k = ToastDurations.NormalizeKind(
                kind, route);
            return k == ToastDurations.Approval ||
                k == ToastDurations.Proposal ||
                k == ToastDurations.Error;
        }

        public static bool GateClosed(
            bool fullscreenForeground,
            int notificationState)
        {
            if (fullscreenForeground) return true;
            switch (notificationState)
            {
                case QunsBusy:
                case QunsRunningD3dFullScreen:
                case QunsPresentationMode:
                case QunsQuietTime:
                case QunsApp:
                    return true;
                default:
                    // accepts (5) and unknown fail open
                    return false;
            }
        }

        // true = queue it, false = show now.
        // enabled is [hub] toast_queue_fullscreen.
        public static bool ShouldQueue(
            string? kind, string? route,
            bool fullscreenForeground,
            int notificationState,
            bool enabled = true)
        {
            if (!enabled) return false;
            if (AlwaysShows(kind, route)) return false;
            return GateClosed(fullscreenForeground,
                notificationState);
        }

        public static string Reason(
            bool fullscreenForeground,
            int notificationState)
        {
            if (fullscreenForeground)
                return "fullscreen foreground";
            switch (notificationState)
            {
                case QunsNotPresent:
                    return "user not present";
                case QunsBusy:
                    return "windows busy / focus assist";
                case QunsRunningD3dFullScreen:
                    return "d3d fullscreen";
                case QunsPresentationMode:
                    return "presentation mode";
                case QunsQuietTime:
                    return "quiet time / dnd";
                case QunsApp:
                    return "fullscreen app";
                default:
                    return "open";
            }
        }
    }

    // alt-tab / taskbar chrome bits (oz dec 25
    // 2026: pet/toy/bar out of alt-tab).
    // ShowInTaskbar=false alone was the only guard;
    // appbar registration and topmost reasserts can
    // leave WS_EX_APPWINDOW standing, and an
    // appwindow bit wins over toolwindow in the
    // alt-tab list. the fix is explicit on every
    // overlay surface: toolwindow set, appwindow
    // cleared, re-applied after source init.
    public static class WindowChromeStyle
    {
        public const int WsExToolWindow = 0x00000080;
        public const int WsExAppWindow = 0x00040000;
        public const int WsExTransparent = 0x00000020;
        public const int WsExNoActivate = 0x08000000;

        public static int ToolWindow(int exStyle) =>
            (exStyle | WsExToolWindow) &
            ~WsExAppWindow;

        public static bool IsToolWindow(int exStyle) =>
            (exStyle & WsExToolWindow) != 0 &&
            (exStyle & WsExAppWindow) == 0;
    }
}
