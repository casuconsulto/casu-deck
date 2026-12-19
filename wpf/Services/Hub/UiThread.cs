using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace LaplayaWpf.Services
{
    // marshal work that touches wpf objects onto the ui
    // thread. build 112 (dec 16 2026): hub_update's
    // beforeRestart callback runs on a thread-pool thread
    // (DownloadAndApplyAsync ConfigureAwait(false)), and
    // FlushUiSnapshot read live windows/textboxes there --
    // "calling thread cannot access this object because a
    // different thread owns it", snapshot lost exactly on
    // the update path it exists for. callers that can
    // await use RunAsync; synchronous callers (quit) are
    // already on the ui thread and Run is a no-op marshal.
    public static class UiThread
    {
        public static async Task RunAsync(
            Dispatcher dispatcher, Action action)
        {
            if (dispatcher.CheckAccess())
            {
                action();
                return;
            }
            await dispatcher.InvokeAsync(action);
        }

        // synchronous marshal with a bound: a wedged or
        // shutting-down dispatcher must not hang quit /
        // update forever. returns false on timeout (the
        // action may still run later if the dispatcher
        // recovers -- callers log and move on).
        public static bool Run(
            Dispatcher dispatcher, Action action,
            TimeSpan timeout)
        {
            if (dispatcher.CheckAccess())
            {
                action();
                return true;
            }
            var op = dispatcher.InvokeAsync(action);
            try
            {
                return op.Task.Wait(timeout);
            }
            catch (AggregateException)
            {
                // action threw on the ui thread; surface
                // the original, not the wrapper
                throw op.Task.Exception?.InnerException
                    ?? new InvalidOperationException(
                        "ui thread action failed");
            }
        }

        // ceremony state (oz dec 19 2026 keyboard
        // transform): the drop/restore pair below is
        // the shell's one passkey-ceremony signal.
        // depth-counted (login + signing can overlap
        // in principle), set before the picker opens
        // and cleared on restore, so keycap forwarding
        // stops before any credential surface is up.
        // handlers may fire off the ui thread (login
        // arrives ConfigureAwait(false)); consumers
        // marshal. the gate flag itself is volatile
        // and flips synchronously either way.
        private static int _ceremonyDepth;
        public static bool CeremonyActive =>
            System.Threading.Volatile.Read(
                ref _ceremonyDepth) > 0;
        public static event Action<bool>?
            CeremonyChanged;

        private static void CeremonyEnter()
        {
            if (System.Threading.Interlocked
                    .Increment(ref _ceremonyDepth) == 1)
                CeremonyChanged?.Invoke(true);
        }

        private static void CeremonyExit()
        {
            var depth = System.Threading.Interlocked
                .Decrement(ref _ceremonyDepth);
            if (depth < 0)
            {
                System.Threading.Interlocked.Exchange(
                    ref _ceremonyDepth, 0);
                depth = 0;
            }
            if (depth == 0)
                CeremonyChanged?.Invoke(false);
        }

        // passkey ceremony topmost drop/restore (oz dec 18
        // 2026 13:00 cst: topmost deck windows bury the
        // windows passkey picker). dec 19 2026: the drop
        // enumerated Application.Current.Windows on the
        // calling thread, but passkey login reaches the
        // ceremony off the ui thread (ConfigureAwait(false)
        // on the options fetch in PasskeyAuth.LoginAsync)
        // -- "passkey login failed: the calling thread
        // cannot access this object because a different
        // thread owns it". collect + clear marshals onto
        // the app dispatcher here so the ceremony is safe
        // from any caller thread; restore re-pins exactly
        // the dropped windows, still-loaded only.
        public static async Task<List<Window>>
            DropTopmostAsync()
        {
            // ceremony gate first, before any window
            // moves or the picker can appear
            CeremonyEnter();
            var dropped = new List<Window>();
            var app = Application.Current;
            if (app == null) return dropped;
            await RunAsync(app.Dispatcher, () =>
            {
                foreach (Window w in app.Windows)
                    if (w.Topmost)
                    {
                        w.Topmost = false;
                        dropped.Add(w);
                    }
                // tier 2 module windows (la.pet): dropped
                // explicitly via the shell registry, not
                // only by enumeration -- a registered
                // window the enumeration somehow misses
                // must still never cover the picker.
                var registry =
                    ModuleWindowRegistry.Shared;
                if (registry != null)
                    foreach (var w in
                             registry.RegisteredWindows())
                        if (w.Topmost &&
                            !dropped.Contains(w))
                        {
                            w.Topmost = false;
                            dropped.Add(w);
                        }
            }).ConfigureAwait(false);
            return dropped;
        }

        public static void RestoreTopmost(
            IEnumerable<Window> dropped)
        {
            CeremonyExit();
            foreach (var w in dropped)
                w.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (w.IsLoaded) w.Topmost = true;
                }));
        }
    }
}
