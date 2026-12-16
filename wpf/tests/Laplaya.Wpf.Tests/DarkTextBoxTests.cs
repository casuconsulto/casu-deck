using System;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // caret/placeholder alignment (oz dec 16 2026, builds
    // 65-73): the DarkTextBox template put
    // Margin={TemplateBinding Padding} on PART_ContentHost,
    // but the text editor already insets text by Padding
    // inside the host -- padding was counted twice, so the
    // caret sat (7,5) right/below the placeholder origin
    // at border+padding (8,6). measure the real caret rect
    // headlessly: empty multiline box, caret must start
    // exactly at border+padding, and the first typed
    // character must land at the identical origin (no
    // jump when the placeholder hides).
    public sealed class DarkTextBoxTests
    {
        [Fact]
        public void MultilineCaretOriginIsBorderPlusPadding()
        {
            WpfTestHost.Run(() =>
            {
                var box = new TextBox
                {
                    Style = (Style)Application.Current
                        .FindResource("DarkTextBox"),
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalContentAlignment =
                        VerticalAlignment.Top,
                    Width = 400,
                    Height = 44,
                };
                var grid = new Grid { Width = 400, Height = 44 };
                grid.Children.Add(box);
                grid.Measure(new Size(400, 44));
                grid.Arrange(new Rect(0, 0, 400, 44));
                box.ApplyTemplate();
                box.UpdateLayout();

                // editor insets Padding + a fixed 2px
                // horizontally inside the host (measured
                // ci dec 16: caret x=10 = 1+7+2)
                double expectX = box.BorderThickness.Left +
                    box.Padding.Left + 2;
                double expectY = box.BorderThickness.Top +
                    box.Padding.Top;

                var empty = box.GetRectFromCharacterIndex(0);
                Assert.False(empty.IsEmpty,
                    "no caret rect for empty box");
                Assert.True(
                    Math.Abs(empty.X - expectX) <= 1.0,
                    $"caret x {empty.X} y {empty.Y} " +
                    $"h {empty.Height} != x {expectX}");
                Assert.True(
                    Math.Abs(empty.Y - expectY) <= 1.0,
                    $"caret y {empty.Y} x {empty.X} " +
                    $"h {empty.Height} != y {expectY}");

                box.Text = "t";
                box.UpdateLayout();
                var typed = box.GetRectFromCharacterIndex(0);
                Assert.True(
                    Math.Abs(typed.X - empty.X) <= 1.0 &&
                    Math.Abs(typed.Y - empty.Y) <= 1.0,
                    $"first char at ({typed.X},{typed.Y}) " +
                    $"jumped from caret ({empty.X},{empty.Y})");
            });
        }
    }
}
