using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // oz dec 17 14:00 cst: drag handle + black text in
    // settings invisible, all-settings looked like just a
    // text box (stock expander header/chevron black on
    // near-black, grip TextBlock unstyled default black).
    public sealed class SettingsThemeTests
    {
        private static double Contrast(Color a, Color b)
        {
            double Lum(Color c)
            {
                double F(byte v)
                {
                    var x = v / 255.0;
                    return x <= 0.03928
                        ? x / 12.92
                        : System.Math.Pow(
                            (x + 0.055) / 1.055, 2.4);
                }
                return 0.2126 * F(c.R) + 0.7152 * F(c.G) +
                       0.0722 * F(c.B);
            }
            var (hi, lo) = (System.Math.Max(Lum(a), Lum(b)),
                            System.Math.Min(Lum(a), Lum(b)));
            return (hi + 0.05) / (lo + 0.05);
        }

        [Fact]
        public void DarkExpanderHeaderAndGripAreVisible()
        {
            WpfTestHost.Run(() =>
            {
                var ink = (SolidColorBrush)
                    Application.Current.FindResource("Ink");
                var bg = (SolidColorBrush)
                    Application.Current.FindResource("Bg");
                var muted = (SolidColorBrush)
                    Application.Current.FindResource("Muted");
                Assert.True(Contrast(ink.Color, bg.Color) > 7);
                Assert.True(
                    Contrast(muted.Color, bg.Color) > 4.5);

                var row = new TextBlock { Text = "editor_mode" };
                var expander = new Expander
                {
                    Header = "editor",
                    IsExpanded = true,
                    Style = (Style)Application.Current
                        .FindResource("DarkExpander"),
                    Content = row,
                };
                var grip = new TextBlock { Text = "⠿" };
                var panel = new StackPanel();
                panel.Children.Add(grip);
                panel.Children.Add(expander);
                var window = new Window
                {
                    Width = 400, Height = 300,
                    Content = panel, ShowInTaskbar = false,
                };
                window.Show();
                window.UpdateLayout();
                // unstyled grip inherits window Ink, not black
                Assert.Equal(ink.Color,
                    ((SolidColorBrush)grip.Foreground).Color);
                Assert.Equal(ink.Color,
                    ((SolidColorBrush)expander.Foreground)
                        .Color);
                Assert.True(expander.ActualHeight > 30);
                Assert.True(row.ActualHeight > 0);
                window.Close();
            });
        }
    }
}
