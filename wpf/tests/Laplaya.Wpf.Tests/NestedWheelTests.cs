using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LaplayaWpf.Windows;
using Xunit;

namespace LaplayaWpf.Tests
{
    // oz dec 19 2026: options mousewheel stops dead over
    // inner capped panes. wheel must scroll the inner pane
    // while it can move, then fall through to the outer
    // scroller at its boundary / when it fits entirely.
    public sealed class NestedWheelTests
    {
        [Fact]
        public void CanScrollDecision()
        {
            // fits entirely: never owns the wheel
            Assert.False(NestedWheel.CanScroll(0, 0, -120));
            Assert.False(NestedWheel.CanScroll(0, 0, 120));
            // mid-scroll: owns both directions
            Assert.True(NestedWheel.CanScroll(50, 300, -120));
            Assert.True(NestedWheel.CanScroll(50, 300, 120));
            // boundaries: only inward direction owns it
            Assert.False(NestedWheel.CanScroll(300, 300, -120));
            Assert.True(NestedWheel.CanScroll(300, 300, 120));
            Assert.False(NestedWheel.CanScroll(0, 300, 120));
            Assert.True(NestedWheel.CanScroll(0, 300, -120));
        }

        private static (Window Win, ScrollViewer Outer,
            ScrollViewer Inner, Border InnerBody) Build(
            double innerContentHeight)
        {
            var innerBody = new Border
            {
                Height = innerContentHeight,
                Width = 200,
            };
            var inner = new ScrollViewer
            {
                MaxHeight = 100,
                Content = innerBody,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
            };
            var stack = new StackPanel();
            stack.Children.Add(new Border { Height = 300 });
            stack.Children.Add(inner);
            stack.Children.Add(new Border { Height = 300 });
            var outer = new ScrollViewer
            {
                Content = stack,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
            };
            NestedWheel.Attach(outer);
            var win = new Window
            {
                Width = 300,
                Height = 220,
                Content = outer,
                ShowInTaskbar = false,
            };
            return (win, outer, inner, innerBody);
        }

        private static MouseWheelEventArgs Wheel(
            UIElement over, int delta)
        {
            var args = new MouseWheelEventArgs(
                Mouse.PrimaryDevice, 0, delta)
            {
                RoutedEvent =
                    UIElement.PreviewMouseWheelEvent,
            };
            over.RaiseEvent(args);
            return args;
        }

        [Fact]
        public void InnerFitsWheelScrollsOuter()
        {
            WpfTestHost.Run(() =>
            {
                var (win, outer, _, body) = Build(50);
                win.Show();
                try
                {
                    win.UpdateLayout();
                    Assert.Equal(0, outer.VerticalOffset);
                    var args = Wheel(body, -120);
                    win.UpdateLayout();
                    Assert.True(args.Handled);
                    Assert.True(outer.VerticalOffset > 0,
                        "wheel over a fits-entirely inner " +
                        "pane should scroll the outer pane");
                }
                finally { win.Hide(); }
            });
        }

        [Fact]
        public void InnerMidScrollKeepsWheel()
        {
            WpfTestHost.Run(() =>
            {
                var (win, outer, inner, body) = Build(400);
                win.Show();
                try
                {
                    win.UpdateLayout();
                    inner.ScrollToVerticalOffset(50);
                    win.UpdateLayout();
                    var args = Wheel(body, -120);
                    win.UpdateLayout();
                    Assert.False(args.Handled,
                        "inner pane can still move down; " +
                        "wheel stays with it");
                    Assert.Equal(0, outer.VerticalOffset);
                }
                finally { win.Hide(); }
            });
        }

        [Fact]
        public void InnerAtBoundaryWheelScrollsOuter()
        {
            WpfTestHost.Run(() =>
            {
                var (win, outer, inner, body) = Build(400);
                win.Show();
                try
                {
                    win.UpdateLayout();
                    inner.ScrollToBottom();
                    win.UpdateLayout();
                    var down = Wheel(body, -120);
                    win.UpdateLayout();
                    Assert.True(down.Handled);
                    Assert.True(outer.VerticalOffset > 0,
                        "wheel down at inner bottom should " +
                        "scroll the outer pane down");

                    inner.ScrollToTop();
                    win.UpdateLayout();
                    double before = outer.VerticalOffset;
                    var up = Wheel(body, 120);
                    win.UpdateLayout();
                    Assert.True(up.Handled);
                    Assert.True(outer.VerticalOffset < before,
                        "wheel up at inner top should " +
                        "scroll the outer pane up");
                }
                finally { win.Hide(); }
            });
        }
    }
}
