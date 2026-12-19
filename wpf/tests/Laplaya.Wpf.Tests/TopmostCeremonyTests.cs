using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LaplayaWpf.Services;
using Xunit;

namespace LaplayaWpf.Tests
{
    // dec 19 2026: passkey login failed with "the calling
    // thread cannot access this object because a different
    // thread owns it" -- PasskeyAuth.LoginAsync resumes
    // off the ui thread (ConfigureAwait(false) options
    // fetch) and the ceremony wrapper enumerated
    // Application.Current.Windows + cleared Topmost on
    // that pool thread. pin that drop/restore work from
    // an off-thread caller: drop collects + clears on the
    // ui thread, restore re-pins exactly what dropped.
    public sealed class TopmostCeremonyTests
    {
        [Fact]
        public void OffThreadDropAndRestoreTopmost()
        {
            WpfTestHost.Run(() =>
            {
                var win = new Window
                {
                    Width = 120,
                    Height = 80,
                    Topmost = true,
                    ShowInTaskbar = false,
                };
                win.Show();
                try
                {
                    List<Window>? dropped = null;
                    var dropWork = Task.Run(async () =>
                        dropped = await UiThread
                            .DropTopmostAsync());
                    PumpUntil(dropWork);
                    Assert.NotNull(dropped);
                    Assert.Contains(win, dropped);
                    Assert.False(win.Topmost);

                    var restoreWork = Task.Run(() =>
                        UiThread.RestoreTopmost(dropped!));
                    PumpUntil(restoreWork);
                    // restore is BeginInvoke: pump until the
                    // re-pin lands (bounded)
                    PumpUntil(() => win.Topmost);
                    Assert.True(win.Topmost);
                }
                finally { win.Close(); }
            });
        }

        // same pump shape as UiThreadTests: the host thread
        // runs a blocking queue, not a dispatcher pump
        private static void PumpUntil(Task task)
        {
            PumpUntil(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        private static void PumpUntil(Func<bool> done)
        {
            var frame = new DispatcherFrame();
            var deadline = DateTime.UtcNow +
                TimeSpan.FromSeconds(10);
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(10),
            };
            timer.Tick += (_, _) =>
            {
                if (!done() &&
                    DateTime.UtcNow < deadline) return;
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }
}
