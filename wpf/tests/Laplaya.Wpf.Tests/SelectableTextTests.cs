using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using LaplayaWpf.Services;
using LaplayaWpf.Windows;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // build 96 crash (oz dec 16 21:35 cst): opening
    // la.irc / a conversation threw "'Run' is not a Visual
    // or Visual3D" repeatedly. mouse OriginalSource over a
    // message row is a Run inline (FrameworkContentElement),
    // and the ancestor walk called
    // VisualTreeHelper.GetParent on it. these pin the walk
    // from a Run up to its TextBlock / list container.
    public sealed class SelectableTextTests
    {
        [Fact]
        public void AncestorWalkFromRunInline()
        {
            WpfTestHost.Run(() =>
            {
                var run = new Run("hello");
                var block = new TextBlock();
                block.Inlines.Add(run);
                var panel = new StackPanel();
                panel.Children.Add(block);
                var window = new Window { Content = panel };
                window.Show();
                try
                {
                    // the exact build-96 throw site shape
                    Assert.Same(block,
                        VisualAncestor.Ancestor<TextBlock>(
                            run));
                    Assert.Same(block,
                        VisualAncestor.LiftToVisual(run));
                    Assert.Same(panel,
                        VisualAncestor.ParentOf(block));
                    Assert.Null(
                        VisualAncestor.ParentOf(null));
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void ContainerFromElementFromRunInline()
        {
            WpfTestHost.Run(() =>
            {
                var list = new ListBox();
                list.Items.Add("one");
                list.Items.Add("two");
                var window = new Window { Content = list };
                window.Show();
                try
                {
                    list.UpdateLayout();
                    var item = (ListBoxItem)list
                        .ItemContainerGenerator
                        .ContainerFromIndex(0);
                    // find a Run inside the item template
                    // text, like a conversation row hit
                    var block = FindTextBlock(item);
                    Assert.NotNull(block);
                    var run = block!.Inlines.FirstInline
                        as Run;
                    Assert.NotNull(run);
                    var container = VisualAncestor
                        .ContainerFromElement(list, run);
                    Assert.Same(item, container);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void BlocksUnderSkipsGripAndButtons()
        {
            WpfTestHost.Run(() =>
            {
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock
                {
                    Text = "⠿", Tag = "drag-grip",
                });
                panel.Children.Add(new TextBlock
                {
                    Text = "row text",
                });
                var button = new Button
                {
                    Content = "label",
                };
                panel.Children.Add(button);
                var window = new Window { Content = panel };
                window.Show();
                try
                {
                    var blocks =
                        LaplayaWpf.Windows.TextSelection.BlocksUnder(panel);
                    Assert.Single(blocks);
                    Assert.Equal("row text", blocks[0].Text);
                }
                finally { window.Close(); }
            });
        }

        // oz jan 2 2027: dragging the inline-ansi
        // horizontal scrollbar stopped when the pointer
        // left the bar -- selection armed on the thumb
        // down (nearest-TextBlock fallback) and stole
        // mouse capture from the Thumb on first move.
        // chrome downs must never arm selection; text
        // downs still do.
        [Fact]
        public void ScrollbarDownIsChromeNotSelection()
        {
            WpfTestHost.Run(() =>
            {
                var block = new TextBlock
                {
                    Text = new string('x', 200),
                    TextWrapping = TextWrapping.NoWrap,
                };
                var scroll = new ScrollViewer
                {
                    Content = block,
                    HorizontalScrollBarVisibility =
                        ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility =
                        ScrollBarVisibility.Disabled,
                };
                var window = new Window
                {
                    Content = scroll,
                    Width = 200, Height = 100,
                };
                window.Show();
                try
                {
                    window.UpdateLayout();
                    var bar = FindDescendant<
                        System.Windows.Controls.Primitives
                            .ScrollBar>(scroll);
                    Assert.NotNull(bar);
                    var thumb = FindDescendant<
                        System.Windows.Controls.Primitives
                            .Thumb>(bar!);
                    Assert.NotNull(thumb);
                    Assert.True(LaplayaWpf.Windows.TextSelection.IsChromeDown(
                        thumb, scroll));
                    Assert.True(LaplayaWpf.Windows.TextSelection.IsChromeDown(
                        bar, scroll));
                    var run = block.Inlines.FirstInline
                        as Run;
                    Assert.NotNull(run);
                    Assert.False(LaplayaWpf.Windows.TextSelection.IsChromeDown(
                        run, scroll));
                }
                finally { window.Close(); }
            });
        }

        private static T? FindDescendant<T>(
            DependencyObject root)
            where T : DependencyObject
        {
            if (root is T hit) return hit;
            int n = System.Windows.Media.VisualTreeHelper
                .GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var found = FindDescendant<T>(
                    System.Windows.Media.VisualTreeHelper
                        .GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }

        [Fact]
        public void LogFormatIncludesInnerFrames()
        {
            Exception caught;
            try
            {
                try
                {
                    throw new InvalidOperationException(
                        "'Run' is not a Visual or Visual3D");
                }
                catch (Exception inner)
                {
                    throw new ApplicationException(
                        "ui exception", inner);
                }
            }
            catch (Exception ex) { caught = ex; }
            var text = Log.Format(caught);
            Assert.Contains("ApplicationException", text);
            Assert.Contains("inner:", text);
            Assert.Contains("InvalidOperationException",
                text);
            Assert.Contains("LogFormatIncludesInnerFrames",
                text);
        }

        private static TextBlock? FindTextBlock(
            DependencyObject root)
        {
            if (root is TextBlock tb) return tb;
            int n = System.Windows.Media.VisualTreeHelper
                .GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var hit = FindTextBlock(System.Windows.Media
                    .VisualTreeHelper.GetChild(root, i));
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
