using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using LaplayaWpf.Cast;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // oz dec 18 13:51 cst: popout cut off at the
    // side (chip rows overflowed remote width), app
    // launcher + hdmi input are bottom dropdowns.
    public sealed class CastWindowTests
    {
        [Fact]
        public void DropdownsReplaceChipRows()
        {
            WpfTestHost.Run(() =>
            {
                var win = new CastWindow(
                    (_, _) => Task.FromResult(""));
                win.Show();
                try
                {
                    var combos = Descendants<ComboBox>(
                        win).ToList();
                    Assert.Equal(2, combos.Count);
                    Assert.Contains(combos, c =>
                        (string)c.Items[0] ==
                            "launch app \u25be" &&
                        c.Items.Contains("youtube"));
                    Assert.Contains(combos, c =>
                        (string)c.Items[0] ==
                            "input \u25be" &&
                        c.Items.Contains("hdmi1"));
                    // nothing wider than the window
                    Assert.True(win.ActualWidth <= 320);
                }
                finally { win.Close(); }
            });
        }

        private static System.Collections.Generic
            .IEnumerable<T> Descendants<T>(
                System.Windows.DependencyObject root)
            where T : System.Windows.DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper
                     .GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper
                    .GetChild(root, i);
                if (child is T hit) yield return hit;
                foreach (var d in Descendants<T>(child))
                    yield return d;
            }
        }
    }
}
