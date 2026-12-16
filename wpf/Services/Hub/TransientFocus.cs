using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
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

        // returns true when the window is active and the box
        // has real keyboard focus at return time; retries
        // continue async otherwise.
        public static bool Ensure(Window window, TextBox? box,
            Action<string>? log = null, string what = "transient")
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
            bool ok = Attempt(window, box);
            if (ok)
            {
                log?.Invoke(what + ": focus acquired " +
                    "(active=" + window.IsActive +
                    ", boxFocused=" +
                    (box?.IsKeyboardFocused.ToString()
                        ?? "n/a") + ")");
                return true;
            }
            int[] delaysMs = { 0, 50, 150, 400, 900, 1600 };
            foreach (var delay in delaysMs)
            {
                var timer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(delay),
                };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    if (!window.IsVisible) return;
                    if (Attempt(window, box))
                    {
                        log?.Invoke(what +
                            ": focus acquired on retry " +
                            delay + "ms (active=" +
                            window.IsActive +
                            ", boxFocused=" +
                            (box?.IsKeyboardFocused
                                .ToString() ?? "n/a") + ")");
                        return;
                    }
                    if (delay == delaysMs[delaysMs.Length - 1])
                        log?.Invoke(what + ": foreground focus " +
                            "still not acquired (active=" +
                            window.IsActive + ", boxFocused=" +
                            (box?.IsKeyboardFocused.ToString()
                                ?? "n/a") + ")");
                };
                timer.Start();
            }
            return false;
        }

        private static bool Attempt(Window window, TextBox? box)
        {
            try
            {
                if (window.WindowState == WindowState.Minimized)
                    window.WindowState = WindowState.Normal;
                bool activated = window.Activate();
                if (!activated || !window.IsActive)
                    ForceForeground(window);
                if (box != null)
                {
                    // box must be loaded+visible in the
                    // tree: focusing an unloaded box (second
                    // open, manifest re-render race -- oz
                    // dec 16 16:40 boxFocused=False with
                    // active=True) silently no-ops; the
                    // retry ladder waits it out instead.
                    if (!box.IsLoaded || !box.IsVisible ||
                        !box.IsEnabled)
                        return false;
                    // keyboard focus on the element itself,
                    // logical focus in its own focus scope;
                    // window-active alone is not focus.
                    Keyboard.Focus(box);
                    box.Focus();
                    FocusManager.SetFocusedElement(
                        FocusManager.GetFocusScope(box), box);
                    if (box.IsKeyboardFocused)
                        box.CaretIndex = box.Text.Length;
                }
                return window.IsActive &&
                    (box == null || box.IsKeyboardFocused);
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
