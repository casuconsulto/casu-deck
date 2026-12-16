using System;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using LaplayaWpf;

namespace Laplaya.Wpf.Tests
{
    // one shared STA thread for every wpf construction test.
    // System.Windows.Application allows exactly one instance
    // per AppDomain, and Application.Current is only visible
    // on the thread that created it -- so per-test STA
    // threads each see Current == null and the second test
    // dies creating another App (ci dec 15 2026, mainwindow
    // volume test beside the visualizer test). marshal all
    // window work onto this thread instead; the App (and
    // its resource dictionary) is created once, here.
    internal static class WpfTestHost
    {
        private static readonly BlockingCollection<
            (Action Action, TaskCompletionSource Done)> Queue =
            new BlockingCollection<(Action, TaskCompletionSource)>();

        static WpfTestHost()
        {
            var thread = new Thread(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }
                foreach (var (action, done) in Queue.GetConsumingEnumerable())
                {
                    try
                    {
                        action();
                        done.TrySetResult();
                    }
                    catch (Exception ex)
                    {
                        done.TrySetException(ex);
                    }
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Name = "wpf-test-host";
            thread.Start();
        }

        public static void Run(Action action)
        {
            var done = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Queue.Add((action, done));
            if (!done.Task.Wait(TimeSpan.FromSeconds(60)))
                throw new TimeoutException(
                    "wpf test host did not finish in 60s");
            // Wait() wraps in AggregateException; surface the
            // original failure with its stack intact
            if (done.Task.IsFaulted && done.Task.Exception != null)
                ExceptionDispatchInfo.Capture(
                    done.Task.Exception.InnerException ??
                    done.Task.Exception).Throw();
        }
    }
}
