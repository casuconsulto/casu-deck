using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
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

        // la.logos take recovery: a logos:<take> toast
        // click routes to la.logos logos-take-open:<take>;
        // with no modules initialized the action is
        // unavailable and that is logged by name, never
        // the generic no-target fallthrough.
        [Fact]
        public void LogosToastClickLogsUnavailable()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var services = new AppServices();
                var window = new MainWindow(services);
                var take = "take-" +
                    Guid.NewGuid().ToString("N");
                try
                {
                    window.DispatchToastClick(
                        "logos:" + take, "");
                    var want =
                        "toast click: la.logos " +
                        "unavailable for " + take;
                    var deadline = DateTime.UtcNow +
                        TimeSpan.FromSeconds(10);
                    var found = false;
                    while (!found &&
                           DateTime.UtcNow < deadline)
                    {
                        try
                        {
                            found = File.Exists(
                                    services.Log.FilePath) &&
                                File.ReadAllText(
                                    services.Log.FilePath)
                                    .Contains(want);
                        }
                        catch (IOException)
                        {
                            // writer mid-append; retry
                        }
                        if (!found) Thread.Sleep(25);
                    }
                    Assert.True(found,
                        "log lacks: " + want);
                }
                finally { window.Close(); }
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
        // surfaces slice 2: the bar is an allocator
        // host. shell segments render in declared
        // zone/priority order in both orientations,
        // downloads/status are absent idle, and a
        // narrow bar collapses cells into overflow
        // instead of clipping (grip never out,
        // every cell placed or named).
        [Fact]
        public void BarAllocatorRendersShellSegments()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" + Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var window = new MainWindow(new AppServices());
                window.RebuildBarButtons();

                List<string> CellIds(string field)
                {
                    var list = (IEnumerable)typeof(MainWindow)
                        .GetField(field, BindingFlags.Instance |
                            BindingFlags.NonPublic)!
                        .GetValue(window)!;
                    return list.Cast<object>().Select(cell =>
                        (string)cell.GetType()
                            .GetField("Id")!
                            .GetValue(cell)!).ToList();
                }
                void ApplyLayout(bool vertical,
                    string anchor)
                {
                    typeof(MainWindow).GetMethod(
                        "ApplyLayout",
                        BindingFlags.Instance |
                            BindingFlags.NonPublic)!
                        .Invoke(window, new object[]
                        {
                            vertical, anchor, vertical,
                        });
                }

                // horizontal default order: leading
                // grip/station/transport, primary
                // now-playing, trailing volume, actions
                var placed = CellIds("_barPlaced");
                Assert.Equal(
                    new[]
                    {
                        "shell.grip", "shell.station",
                        "shell.transport",
                        "shell.now-playing",
                        "shell.volume",
                    },
                    placed.Take(5));
                // actions zone present (hub.approvals
                // and player.search are module-declared,
                // absent in the test dir; player.queue
                // is a shell command)
                Assert.Contains("player.queue",
                    placed.Concat(
                        CellIds("_barOverflow")));
                Assert.DoesNotContain(
                    "shell.downloads", placed);
                Assert.DoesNotContain(
                    "shell.status", placed);
                Assert.Null(window.FindName("ChipPanel"));
                Assert.Null(window.FindName("ActionPanel"));

                // vertical: same order rotated
                window.Height = 900;
                ApplyLayout(true, "right-center");
                placed = CellIds("_barPlaced");
                Assert.Equal(
                    new[]
                    {
                        "shell.grip", "shell.station",
                        "shell.transport",
                        "shell.now-playing",
                        "shell.volume",
                    },
                    placed.Take(5));

                // narrow horizontal: overflow names
                // the collapsed cells, grip stays,
                // nothing is lost
                window.Width = 320;
                ApplyLayout(false, "bottom-right");
                placed = CellIds("_barPlaced");
                var overflow = CellIds("_barOverflow");
                Assert.Contains("shell.grip", placed);
                Assert.NotEmpty(overflow);
                Assert.Equal(
                    CellIds("_barCells").Count,
                    placed.Count + overflow.Count);

                window.Close();
            });
        }
    }
}
