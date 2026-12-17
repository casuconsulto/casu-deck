using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;
using LaplayaWpf.Services;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // build 112 (dec 16 2026): hub_update beforeRestart
    // runs on a pool thread; FlushUiSnapshot read live
    // wpf objects there and died with "calling thread
    // cannot access this object because a different
    // thread owns it" -- snapshot lost on exactly the
    // update path it exists for. UiThread marshals the
    // capture onto the dispatcher; pin that an off-thread
    // caller can read a ui-owned object through it, both
    // awaited and synchronous forms.
    public sealed class UiThreadTests
    {
        [Fact]
        public void OffThreadCallerReadsUiObjectViaMarshal()
        {
            WpfTestHost.Run(() =>
            {
                var box = new TextBox { Text = "draft text" };
                var dispatcher = box.Dispatcher;
                int uiThread = Thread.CurrentThread
                    .ManagedThreadId;

                string? readAsync = null;
                int ranOnAsync = -1;
                var asyncWork = Task.Run(async () =>
                    await UiThread.RunAsync(dispatcher, () =>
                    {
                        readAsync = box.Text;
                        ranOnAsync = Thread.CurrentThread
                            .ManagedThreadId;
                    }));
                PumpUntil(asyncWork);
                Assert.Equal("draft text", readAsync);
                Assert.Equal(uiThread, ranOnAsync);

                string? readSync = null;
                var syncWork = Task.Run(() =>
                    UiThread.Run(dispatcher,
                        () => readSync = box.Text,
                        TimeSpan.FromSeconds(10)));
                PumpUntil(syncWork);
                Assert.True(syncWork.Result);
                Assert.Equal("draft text", readSync);

                // on-thread callers run inline, no marshal
                bool inline = false;
                Assert.True(UiThread.Run(dispatcher,
                    () => inline = true,
                    TimeSpan.FromSeconds(1)));
                Assert.True(inline);
            });
        }

        // the test host thread runs a blocking queue, not
        // a dispatcher pump -- push a frame until the
        // off-thread work completes so InvokeAsync lands
        private static void PumpUntil(Task task)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(10),
            };
            timer.Tick += (_, _) =>
            {
                if (!task.IsCompleted) return;
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            task.GetAwaiter().GetResult();
        }
    }
}
