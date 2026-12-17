using System;
using System.Threading.Tasks;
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
    }
}
