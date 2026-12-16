using System.Windows;
using System.Windows.Controls;
using LaplayaWpf.Services;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // prompt autofocus (oz dec 16 2026 build 77): caret
    // visible, typing nowhere -- foreground lock denied
    // Activate() from the passive double-alt hook and the
    // false return was ignored. TransientFocus must land
    // real keyboard focus (verified, not assumed) with the
    // caret at the end of existing text.
    public sealed class TransientFocusTests
    {
        [Fact]
        public void EnsureFocusesBoxWithCaretAtEnd()
        {
            WpfTestHost.Run(() =>
            {
                var box = new TextBox { Text = "hello" };
                var window = new Window
                {
                    Content = box,
                    Width = 300,
                    Height = 120,
                    ShowInTaskbar = false,
                    Topmost = true,
                    // app style icon pack-uri does not
                    // resolve in the test host assembly;
                    // empty style keeps it unevaluated
                    Style = new Style(typeof(Window)),
                };
                try
                {
                    bool ok = TransientFocus.Ensure(window,
                        box, what: "test");
                    // pump dispatcher so activation/focus
                    // settle, then verify the real state
                    window.Dispatcher.Invoke(() => { },
                        System.Windows.Threading
                            .DispatcherPriority.Background);
                    Assert.True(window.IsVisible);
                    Assert.True(ok || box.IsKeyboardFocused,
                        "box never got keyboard focus");
                    Assert.True(box.IsKeyboardFocused);
                    Assert.Equal(box.Text.Length,
                        box.CaretIndex);
                }
                finally
                {
                    window.Close();
                }
            });
        }
    }
}
