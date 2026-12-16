using System;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using LaplayaWpf;
using LaplayaWpf.Services;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // regression (oz dec 14 2026 install log, still live
    // dec 15): the volume slider carries xaml Value="0.8",
    // so ValueChanged fired during InitializeComponent --
    // before the constructor assigned _services (it ran
    // after InitializeComponent). QueueVolumeSend queued a
    // send task that NRE'd on _services, and the dec 14
    // catch guard NRE'd again on _services.Log before
    // resetting _volumeSendInFlight, leaving it stuck true
    // as an unobserved task exception. construction must
    // not queue a volume send at all: the xaml default is
    // not a user drag, and status owns the real level.
    public sealed class MainWindowTests
    {
        [Fact]
        public void ConstructionQueuesNoVolumeSend()
        {
            RunSta(() =>
            {
                if (Application.Current == null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" + Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var services = new AppServices();

                var window = new MainWindow(services);
                var slider = (Slider)window.FindName("VolumeSlider");
                Assert.NotNull(slider);
                Assert.Equal(0.8, slider.Value);

                // before the fix the xaml-load ValueChanged set
                // this true synchronously in the constructor
                // and the faulted catch never reset it
                var inFlight = typeof(MainWindow).GetField(
                    "_volumeSendInFlight",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(inFlight);
                Assert.Equal(false, inFlight.GetValue(window));

                window.Close();
            });
        }

        private static void RunSta(Action action)
        {
            ExceptionDispatchInfo? failure = null;
            var thread = new Thread(() =>
            {
                try { action(); }
                catch (Exception ex)
                {
                    failure = ExceptionDispatchInfo.Capture(ex);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(60)),
                "sta test thread did not finish");
            failure?.Throw();
        }
    }
}
