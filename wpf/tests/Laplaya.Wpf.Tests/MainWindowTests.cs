using System;
using System.IO;
using System.Reflection;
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
            WpfTestHost.Run(() =>
            {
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

                var shuffle = (CheckBox)window.FindName("ShuffleToggle");
                Assert.Equal("🔀", shuffle.Content);
                var repeat = (CheckBox)window.FindName("RepeatToggle");
                repeat.Tag = "one";
                repeat.IsChecked = true;
                repeat.ApplyTemplate();
                var oneBrush = repeat.Foreground as
                    System.Windows.Media.SolidColorBrush;
                Assert.NotNull(oneBrush);
                Assert.Equal(
                    System.Windows.Media.Color.FromRgb(0x4C, 0xC9, 0xF0),
                    oneBrush!.Color);
                repeat.Tag = "all";
                var allBrush = repeat.Foreground as
                    System.Windows.Media.SolidColorBrush;
                Assert.NotNull(allBrush);
                Assert.NotEqual(oneBrush.Color, allBrush!.Color);

                window.Close();
            });
        }

        // oz dec 18 13:29 cst: shuffle/repeat underneath the
        // transport controls as bare icons (no chip/circle,
        // minimal padding), play smaller than prev/next
        [Fact]
        public void TransportModesUnderneathBareIconsPlaySmaller()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" + Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var window = new MainWindow(new AppServices());

                var panel = (StackPanel)window.FindName("TransportPanel");
                var row = (StackPanel)window.FindName("TransportRow");
                var modes = (StackPanel)window.FindName("ModeRow");
                Assert.Equal(
                    System.Windows.Controls.Orientation.Vertical,
                    panel.Orientation);
                Assert.Equal(2, panel.Children.Count);
                Assert.Same(row, panel.Children[0]);
                Assert.Same(modes, panel.Children[1]);

                var prev = (Button)window.FindName("PrevBtn");
                var play = (Button)window.FindName("PlayBtn");
                var next = (Button)window.FindName("NextBtn");
                Assert.True(play.Width < prev.Width);
                Assert.True(play.Height < prev.Height);
                Assert.Equal(prev.Width, next.Width);

                foreach (var name in new[] { "ShuffleToggle", "RepeatToggle" })
                {
                    var toggle = (CheckBox)window.FindName(name);
                    Assert.Same(modes, toggle.Parent);
                    Assert.Equal(0, toggle.BorderThickness.Left);
                    Assert.True(toggle.Padding.Left <= 2);
                    Assert.True(toggle.Padding.Top <= 1);
                }

                var shuffle = (CheckBox)window.FindName("ShuffleToggle");
                Assert.Equal("🔀", shuffle.Content);
                var repeat = (CheckBox)window.FindName("RepeatToggle");
                repeat.Tag = "one";
                repeat.IsChecked = true;
                repeat.ApplyTemplate();
                var oneBrush = repeat.Foreground as
                    System.Windows.Media.SolidColorBrush;
                Assert.NotNull(oneBrush);
                Assert.Equal(
                    System.Windows.Media.Color.FromRgb(0x4C, 0xC9, 0xF0),
                    oneBrush!.Color);
                repeat.Tag = "all";
                var allBrush = repeat.Foreground as
                    System.Windows.Media.SolidColorBrush;
                Assert.NotNull(allBrush);
                Assert.NotEqual(oneBrush.Color, allBrush!.Color);

                window.Close();
            });
        }
    }
}
