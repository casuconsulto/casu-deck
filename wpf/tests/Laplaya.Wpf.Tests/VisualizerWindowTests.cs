using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using LaplayaWpf;
using LaplayaWpf.Services;
using LaplayaWpf.Windows;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // regression (oz dec 15 2026): every visualizer keybind
    // errored "object reference not set to an instance of
    // an object". the 343 options bar's sensitivity slider
    // carries a xaml Value, so ValueChanged fired during
    // InitializeComponent -- before SensitivityText /
    // AutoVjCheck / MouseBox (later in the xaml) existed --
    // and EmbedOptionsChanged dereferenced them. the core
    // suite cannot instantiate wpf windows, so it shipped
    // green; this project exists so construction itself is
    // under test on the windows ci runner.
    public sealed class VisualizerWindowTests
    {
        [Fact]
        public void EveryModeConstructsAndPanelShows()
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

                foreach (var mode in VisualizerWindow.Modes)
                {
                    var window = new VisualizerWindow(services, mode);
                    Assert.Equal(mode, window.Mode);
                    window.Close();
                }

                // the keybind path: construct, show, switch
                // modes in place, move the sensitivity slider
                // (the control whose change event used to kill
                // construction) once the tree exists
                var panel = new VisualizerWindow(services, "panel");
                panel.Show();
                foreach (var mode in VisualizerWindow.Modes)
                {
                    panel.SetMode(mode);
                    Assert.Equal(mode, panel.Mode);
                }
                var slider = (Slider)panel.FindName("SensitivitySlider");
                Assert.NotNull(slider);
                slider.Value = 1.25;
                panel.Close();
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
