using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.CompilerServices;
using System.Windows.Threading;

namespace LaplayaWpf.Services
{
    // foreground focus for transient windows (prompt /
    // palette), oz dec 16 2026 build 77: prompt opened with
    // a visible caret but typing went nowhere. root cause:
    // double-alt is a passive observe-only hook, so this
    // process never received the last input event and
    // windows' foreground lock denies Activate() -- its
    // false return was ignored. logical focus + caret
    // rendered (topmost window), keystrokes went to the
    // actual foreground app. RegisterHotKey chords usually
    // carry foreground rights, which is why palette mostly
    // worked and prompt did not.
    //
    // fix: Show + Activate, verify IsActive; if denied,
    // AttachThreadInput to the foreground thread +
    // SetForegroundWindow (the documented way to borrow
    // foreground rights), then Activate again. focus the
    // box (FocusManager + Keyboard.Focus + caret at end)
    // and verify IsKeyboardFocused, retrying on a short
    // dispatcher ladder (activation/content-rendered race).
    // retries stop as soon as focus is real or the window
    // closes; a still-unfocused window after the ladder is
    // logged, never silently assumed focused.
    public static class TransientFocus
    {
        // one retry ladder per window: Loaded +
        // ContentRendered + Activated + toggle all call
        // Ensure for the same open; parallel ladders raced
        // each other and logged contradictory verdicts
        // (oz dec 16 20:49 cst).
        private sealed class Ladder { public bool Active; }
        private static readonly
            ConditionalWeakTable<Window, Ladder> Ladders =
            new ConditionalWeakTable<Window, Ladder>();

        // real focus = wpf-active AND actual win32
        // foreground window is ours AND box keyboard-
        // focused. IsActive alone lied on reopen: true
        // while GetForegroundWindow was another app, so
        // the foreground-borrow was skipped and typing
        // went elsewhere (oz dec 16 20:51 cst, build 93:
        // first open autofocused, later opens did not;
        // log active=True boxFocused=True yet not
        // acquired). pure so the verdict is testable.
        public static bool IsAcquired(bool isActive,
            bool foregroundIsWindow, bool boxFocused) =>
            isActive && foregroundIsWindow && boxFocused;

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(
            IntPtr hWnd, out uint processId);
        [DllImport("user32.dll")]
        private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(
            uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(
            IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(
            IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd,
            IntPtr hWndInsertAfter, int x, int y, int cx,
            int cy, uint flags);
        private static readonly IntPtr HwndTop = IntPtr.Zero;
        private static readonly IntPtr HwndTopmost =
            new IntPtr(-1);
        private const uint SwpNoMove = 0x0002;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoActivate = 0x0010;

        // layering (oz dec 16 21:24 cst): every deck window
        // defaults topmost, so z-order among them is just
        // last-raised -- opening a window with Show()/
        // Activate() alone could leave it hidden behind an
        // already-up slide-out (queue panel behind la.irc),
        // especially when the foreground lock denied
        // Activate(). opening any window raises it to the
        // front of its own band (topmost if pinned, normal
        // if not -- pin setting itself never changes) and
        // borrows foreground like the transient path.
        public static bool BringToFront(Window window,
            Action<string>? log = null, string what = "window")
            => Ensure(window, null, log, what);

        private static void RaiseZOrder(Window window)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd,
                window.Topmost ? HwndTopmost : HwndTop,
                0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate);
        }

        // returns true only when focus is real at return
        // time (IsAcquired); retries continue async
        // otherwise. preserveCaret keeps the box selection
        // exactly (prompt draft across dismiss/reopen, oz
        // dec 16 20:51 cst); default caret-at-end.
        public static bool Ensure(Window window, TextBox? box,
            Action<string>? log = null, string what = "transient",
            bool preserveCaret = false)
        {
            try
            {
                if (!window.IsVisible) window.Show();
            }
            catch (InvalidOperationException)
            {
                // closing/closed instance: never reshow it
                // (oz dec 16 2026 lifecycle race); toggle
                // recreates fresh
                return false;
            }
            if (Attempt(window, box, preserveCaret))
            {
                log?.Invoke(what + ": focus acquired (" +
                    State(window, box) + ")");
                return true;
            }
            var ladder = Ladders.GetOrCreateValue(window);
            if (ladder.Active) return false;
            ladder.Active = true;
            int[] delaysMs =
                { 0, 50, 150, 400, 900, 1600, 2500 };
            int step = 0;
            var timer = new DispatcherTimer();
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (!window.IsVisible)
                {
                    ladder.Active = false;
                    return;
                }
                if (Attempt(window, box, preserveCaret))
                {
                    ladder.Active = false;
                    log?.Invoke(what +
                        ": focus acquired on retry " +
                        delaysMs[step] + "ms (" +
                        State(window, box) + ")");
                    return;
                }
                step++;
                if (step >= delaysMs.Length)
                {
                    ladder.Active = false;
                    log?.Invoke(what + ": foreground focus " +
                        "still not acquired (" +
                        State(window, box) + ")");
                    return;
                }
                timer.Interval = TimeSpan.FromMilliseconds(
                    delaysMs[step] - delaysMs[step - 1]);
                timer.Start();
            };
            timer.Interval = TimeSpan.FromMilliseconds(1);
            timer.Start();
            return false;
        }

        private static string State(Window window, TextBox? box) =>
            "active=" + window.IsActive +
            ", foreground=" + IsForeground(window) +
            ", boxFocused=" +
            (box?.IsKeyboardFocused.ToString() ?? "n/a");

        private static bool IsForeground(Window window)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            return hwnd != IntPtr.Zero &&
                GetForegroundWindow() == hwnd;
        }

        private static bool Attempt(Window window, TextBox? box,
            bool preserveCaret)
        {
            try
            {
                if (window.WindowState == WindowState.Minimized)
                    window.WindowState = WindowState.Normal;
                RaiseZOrder(window);
                // borrow whenever actual foreground is not
                // us, even if Activate()/IsActive claim
                // success -- that claim was the reopen bug.
                bool activated = window.Activate();
                if (!activated || !window.IsActive ||
                    !IsForeground(window))
                    ForceForeground(window);
                if (box != null)
                {
                    if (!box.IsLoaded || !box.IsVisible ||
                        !box.IsEnabled)
                        return false;
                    int selStart = box.SelectionStart;
                    int selLength = box.SelectionLength;
                    Keyboard.Focus(box);
                    box.Focus();
                    FocusManager.SetFocusedElement(
                        FocusManager.GetFocusScope(box), box);
                    if (preserveCaret)
                    {
                        box.SelectionStart = Math.Min(
                            selStart, box.Text.Length);
                        box.SelectionLength = Math.Min(
                            selLength,
                            box.Text.Length -
                            box.SelectionStart);
                    }
                    else if (box.IsKeyboardFocused)
                        box.CaretIndex = box.Text.Length;
                }
                return IsAcquired(window.IsActive,
                    IsForeground(window),
                    box == null || box.IsKeyboardFocused);
            }
            catch
            {
                return false;
            }
        }

        private static void ForceForeground(Window window)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            var foreground = GetForegroundWindow();
            uint fgThread = foreground == IntPtr.Zero ? 0
                : GetWindowThreadProcessId(foreground, out _);
            uint thisThread = GetCurrentThreadId();
            bool attached = fgThread != 0 &&
                fgThread != thisThread &&
                AttachThreadInput(thisThread, fgThread, true);
            try
            {
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
                window.Activate();
            }
            finally
            {
                if (attached)
                    AttachThreadInput(thisThread, fgThread,
                        false);
            }
        }
    }
}
