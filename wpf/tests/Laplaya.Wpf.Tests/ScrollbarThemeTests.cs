using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LaplayaWpf.Windows;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // oz dec 16 2026: stock scrollbars replaced deck-wide
    // by implicit themed styles in Theme.xaml; pin button
    // removed from the la.playa bar (pinned by nature).
    public sealed class ScrollbarThemeTests
    {
        [Fact]
        public void ImplicitScrollbarStyleAppliesBothOrientations()
        {
            WpfTestHost.Run(() =>
            {
                foreach (var orientation in new[]
                    { Orientation.Vertical, Orientation.Horizontal })
                {
                    var bar = new ScrollBar
                    {
                        Orientation = orientation,
                        Minimum = 0, Maximum = 100, Value = 10,
                        ViewportSize = 20,
                    };
                    var window = new Window
                    {
                        Width = 200, Height = 200, Content = bar,
                        ShowInTaskbar = false,
                    };
                    window.Show();
                    bar.ApplyTemplate();
                    var track = (Track)bar.Template.FindName(
                        "PART_Track", bar);
                    Assert.NotNull(track);
                    Assert.NotNull(track.Thumb);
                    // page-click areas keep stock commands
                    Assert.Equal(
                        orientation == Orientation.Vertical
                            ? ScrollBar.PageUpCommand
                            : ScrollBar.PageLeftCommand,
                        track.DecreaseRepeatButton.Command);
                    Assert.Equal(
                        orientation == Orientation.Vertical
                            ? ScrollBar.PageDownCommand
                            : ScrollBar.PageRightCommand,
                        track.IncreaseRepeatButton.Command);
                    Assert.Equal(orientation == Orientation.Vertical,
                        track.IsDirectionReversed);
                    // thin themed bar, not stock width
                    if (orientation == Orientation.Vertical)
                        Assert.Equal(10, bar.Width);
                    else
                        Assert.Equal(10, bar.Height);
                    window.Close();
                }
            });
        }

        [Fact]
        public void ScrollViewerTemplateHasThemedBarsAndCorner()
        {
            WpfTestHost.Run(() =>
            {
                var viewer = new ScrollViewer
                {
                    Content = new Border
                    { Width = 800, Height = 800 },
                    HorizontalScrollBarVisibility =
                        ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility =
                        ScrollBarVisibility.Auto,
                };
                var window = new Window
                {
                    Width = 200, Height = 200, Content = viewer,
                    ShowInTaskbar = false,
                };
                window.Show();
                viewer.ApplyTemplate();
                var vbar = (ScrollBar)viewer.Template.FindName(
                    "PART_VerticalScrollBar", viewer);
                var hbar = (ScrollBar)viewer.Template.FindName(
                    "PART_HorizontalScrollBar", viewer);
                Assert.NotNull(vbar);
                Assert.NotNull(hbar);
                Assert.Equal(Visibility.Visible, vbar.Visibility);
                Assert.Equal(Visibility.Visible, hbar.Visibility);
                Assert.True(viewer.ScrollableHeight > 0);
                viewer.ScrollToVerticalOffset(50);
                window.UpdateLayout();
                Assert.Equal(50, vbar.Value);
                window.Close();

                // disabled axis stays disabled under the
                // themed template (presenter Can*Scroll
                // attributes are true; ScrollViewer gates)
                var trimmed = new ScrollViewer
                {
                    Content = new Border
                    { Width = 800, Height = 800 },
                    HorizontalScrollBarVisibility =
                        ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility =
                        ScrollBarVisibility.Auto,
                };
                var window2 = new Window
                {
                    Width = 200, Height = 200, Content = trimmed,
                    ShowInTaskbar = false,
                };
                window2.Show();
                trimmed.ScrollToHorizontalOffset(50);
                window2.UpdateLayout();
                Assert.Equal(0, trimmed.HorizontalOffset);
                window2.Close();
            });
        }

        [Fact]
        public void BarPinAttachInjectsNoButtonAndToggleIsNoOp()
        {
            WpfTestHost.Run(() =>
            {
                var grid = new Grid();
                var window = new Window
                {
                    Width = 200, Height = 100,
                    Content = new Border { Child = grid },
                    ShowInTaskbar = false,
                };
                WindowPin.Attach(window, null, "bar-test",
                    defaultPinned: true, showButton: false);
                window.Show();
                window.UpdateLayout();
                Assert.True(window.Topmost);
                Assert.DoesNotContain(grid.Children
                    .Cast<UIElement>(), c => c is Button);
                WindowPin.Toggle(window);
                Assert.True(window.Topmost);
                // config authority still works via SetPinned
                WindowPin.SetPinned(window, false, persist: false);
                Assert.False(window.Topmost);
                window.Close();

                // transient windows keep their pin button
                var grid2 = new Grid();
                var window2 = new Window
                {
                    Width = 200, Height = 100,
                    Content = new Border { Child = grid2 },
                    ShowInTaskbar = false,
                };
                WindowPin.Attach(window2, null, "transient-test");
                window2.Show();
                window2.UpdateLayout();
                Assert.Contains(grid2.Children
                    .Cast<UIElement>(), c => c is Button);
                window2.Close();
            });
        }
        [Fact]
        public void ReserveSpacePinDoesNotOverlapContent()
        {
            // oz dec 16 22:50 cst: ansi viewer pinned label
            // overlapped close. reserveSpace must shrink
            // content left of the measured pin column.
            WpfTestHost.Run(() =>
            {
                var grid = new Grid();
                var window = new Window
                {
                    Width = 280, Height = 180,
                    Content = new Border { Child = grid },
                    ShowInTaskbar = false,
                };
                WindowPin.Attach(window, null, "ansi-test",
                    reserveSpace: true);
                window.Show();
                window.UpdateLayout();
                var pin = grid.Children.Cast<UIElement>()
                    .OfType<Button>().Single();
                Assert.True(grid.Margin.Right >=
                    pin.DesiredSize.Width);
                window.Close();
            });
        }

        [Fact]
        public void DefaultPinReservesSpaceNoHeaderOverlap()
        {
            // oz dec 16 23:10 cst: audit all windows --
            // pin floated over close in options too.
            // reserve is the default now; simulate each
            // header shape (wide "close (esc)" label,
            // narrow x) at narrow widths and assert the
            // pin and close bounds never intersect, in
            // both pinned and unpinned states.
            WpfTestHost.Run(() =>
            {
                foreach (var closeLabel in new[]
                    { "close (esc)", "×" })
                foreach (var width in new[] { 280.0, 420.0 })
                foreach (var pinned in new[] { true, false })
                {
                    var close = new Button
                    {
                        Content = closeLabel,
                        HorizontalAlignment =
                            HorizontalAlignment.Right,
                        VerticalAlignment =
                            VerticalAlignment.Top,
                    };
                    var grid = new Grid();
                    grid.Children.Add(close);
                    var window = new Window
                    {
                        Width = width, Height = 180,
                        Content = new Border
                            { Child = grid },
                        ShowInTaskbar = false,
                    };
                    WindowPin.Attach(window, null,
                        "audit-test",
                        defaultPinned: pinned);
                    window.Show();
                    window.UpdateLayout();
                    var pin = grid.Children
                        .Cast<UIElement>().OfType<Button>()
                        .Single(b => b != close);
                    var pinBounds = pin.TransformToAncestor(
                        grid).TransformBounds(new Rect(
                            pin.RenderSize));
                    var closeBounds = close
                        .TransformToAncestor(grid)
                        .TransformBounds(new Rect(
                            close.RenderSize));
                    Assert.False(
                        pinBounds.IntersectsWith(
                            closeBounds),
                        $"{closeLabel} w={width} " +
                        $"pinned={pinned}: pin " +
                        $"{pinBounds} overlaps close " +
                        $"{closeBounds}");
                    window.Close();
                }
            });
        }

    }
}