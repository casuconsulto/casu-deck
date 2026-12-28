using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // oz dec 18 13:41 cst: command palette selected
    // row white text on light yellow (the runtime
    // accent) unreadable; teal/blue selection instead.
    // row children carry explicit Ink/Muted styles, so
    // the swap behavior must recolor them on select
    // and restore on deselect.
    public sealed class SelectionContrastTests
    {
        private static Color Res(string key) =>
            ((SolidColorBrush)Application.Current
                .FindResource(key)).Color;

        private static StackPanel Row(string title)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = title,
                Style = (Style)Application.Current
                    .FindResource("BaseText"),
            });
            panel.Children.Add(new TextBlock
            {
                Text = "description",
                Style = (Style)Application.Current
                    .FindResource("MutedText"),
            });
            return panel;
        }

        [Fact]
        public void SelectedRowTextIsReadableAndRestores()
        {
            WpfTestHost.Run(() =>
            {
                var list = new ListBox
                {
                    Style = (Style)Application.Current
                        .FindResource("DarkListBox"),
                };
                var first = Row("cast · tv remote");
                var second = Row("hub · options");
                list.Items.Add(first);
                list.Items.Add(second);
                var window = new Window
                {
                    Width = 400, Height = 300,
                    Content = list, ShowInTaskbar = false,
                };
                window.Show();
                list.SelectedIndex = 0;
                window.UpdateLayout();
                // behavior applies at Background priority
                Application.Current.Dispatcher.Invoke(
                    DispatcherPriority.Background,
                    new System.Action(() => { }));
                window.UpdateLayout();

                var title = (TextBlock)first.Children[0];
                var desc = (TextBlock)first.Children[1];
                Assert.Equal(Res("SelectionInk"),
                    ((SolidColorBrush)title.Foreground).Color);
                Assert.Equal(Res("SelectionMuted"),
                    ((SolidColorBrush)desc.Foreground).Color);

                list.SelectedIndex = 1;
                window.UpdateLayout();
                Assert.Equal(Res("Ink"),
                    ((SolidColorBrush)title.Foreground).Color);
                Assert.Equal(Res("Muted"),
                    ((SolidColorBrush)desc.Foreground).Color);
                window.Close();
            });
        }

        // oz dec 28 2026: palette selected row
        // (magenta selection, dark SelectionInk)
        // turned the keybind chip's label black on
        // its near-black chip background. button
        // labels sit on the button's own ground,
        // never the selection ground: no swap.
        [Fact]
        public void SelectedRowChipLabelKeepsInk()
        {
            WpfTestHost.Run(() =>
            {
                var list = new ListBox
                {
                    Style = (Style)Application.Current
                        .FindResource("DarkListBox"),
                };
                var row = Row("hub · show / hide bar");
                var chip = new Button
                {
                    Content = "keybind ▸",
                    Style = (Style)Application.Current
                        .FindResource("ChipButton"),
                };
                row.Children.Add(chip);
                list.Items.Add(row);
                list.Items.Add(Row("hub · options"));
                var window = new Window
                {
                    Width = 400, Height = 300,
                    Content = list, ShowInTaskbar = false,
                };
                window.Show();
                list.SelectedIndex = 0;
                window.UpdateLayout();
                Application.Current.Dispatcher.Invoke(
                    DispatcherPriority.Background,
                    new System.Action(() => { }));
                window.UpdateLayout();

                var title = (TextBlock)row.Children[0];
                Assert.Equal(Res("SelectionInk"),
                    ((SolidColorBrush)title.Foreground).Color);
                TextBlock? label = null;
                void Walk(DependencyObject node)
                {
                    if (node is TextBlock block &&
                        block.Text == "keybind ▸")
                        label = block;
                    var count = VisualTreeHelper
                        .GetChildrenCount(node);
                    for (var i = 0; i < count; i++)
                        Walk(VisualTreeHelper
                            .GetChild(node, i));
                }
                Walk(chip);
                Assert.NotNull(label);
                Assert.Equal(Res("Ink"),
                    ((SolidColorBrush)label!.Foreground)
                        .Color);
                window.Close();
            });
        }
    }
}
