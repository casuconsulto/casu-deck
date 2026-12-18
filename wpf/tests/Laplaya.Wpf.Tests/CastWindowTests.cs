using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

        // oz dec 18 14:24 cst: type-on-tv keyboard
        // restored; arrows/enter drive the tv while
        // the remote is focused, but a focused text
        // field keeps its own arrows.
        [Fact]
        public void KeyboardAndArrowNav()
        {
            WpfTestHost.Run(() =>
            {
                var sent = new List<(string, JsonObject?)>();
                var win = new CastWindow((cmd, args) =>
                {
                    sent.Add((cmd, args));
                    return Task.FromResult("");
                });
                win.Show();
                try
                {
                    var boxes = Descendants<TextBox>(win)
                        .ToList();
                    var typeBox = boxes.Single(b =>
                        (b.ToolTip as string ?? "")
                            .StartsWith("type on the tv"));
                    typeBox.Text = "ozmos";
                    // focused, as when actually typing:
                    // unfocused enter is tv ok instead
                    typeBox.Focus();
                    typeBox.RaiseEvent(new KeyEventArgs(
                        Keyboard.PrimaryDevice,
                        PresentationSource
                            .FromVisual(typeBox),
                        0, Key.Enter)
                    {
                        RoutedEvent =
                            UIElement.PreviewKeyDownEvent,
                    });
                    Assert.Contains(sent, s =>
                        s.Item1 == "cast-text" &&
                        s.Item2!["text"]!
                            .GetValue<string>() ==
                            "ozmos");
                    Assert.Equal("", typeBox.Text);

                    // window focused, no text field:
                    // arrow + enter are d-pad/ok
                    // (win.Focus restores the type box
                    // via focus scope; focus a button,
                    // like clicking the remote)
                    Descendants<Button>(win).First()
                        .Focus();
                    foreach (var (key, want) in new[]
                    {
                        (Key.Up, "up"),
                        (Key.Enter, "ok"),
                    })
                        win.RaiseEvent(new KeyEventArgs(
                            Keyboard.PrimaryDevice,
                            PresentationSource
                                .FromVisual(win),
                            0, key)
                        {
                            RoutedEvent = UIElement
                                .PreviewKeyDownEvent,
                        });
                    Assert.Contains(sent, s =>
                        s.Item1 == "cast-remote" &&
                        s.Item2!["key"]!
                            .GetValue<string>() == "up");
                    Assert.Contains(sent, s =>
                        s.Item1 == "cast-remote" &&
                        s.Item2!["key"]!
                            .GetValue<string>() == "ok");

                    // text field focused: arrows stay
                    // local, nothing sent to the tv
                    sent.Clear();
                    typeBox.Focus();
                    win.RaiseEvent(new KeyEventArgs(
                        Keyboard.PrimaryDevice,
                        PresentationSource
                            .FromVisual(win),
                        0, Key.Down)
                    {
                        RoutedEvent = UIElement
                            .PreviewKeyDownEvent,
                    });
                    Assert.Empty(sent);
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
