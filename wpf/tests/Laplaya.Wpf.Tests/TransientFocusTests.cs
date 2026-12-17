using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        // reopen bug (oz dec 16 20:51 cst): IsActive and
        // box keyboard focus both true while actual
        // foreground was another app -- that is NOT
        // acquired, and must keep retrying/borrowing.
        [Fact]
        public void AcquiredRequiresRealForeground()
        {
            Assert.False(TransientFocus.IsAcquired(
                isActive: true, foregroundIsWindow: false,
                boxFocused: true));
            Assert.False(TransientFocus.IsAcquired(
                isActive: true, foregroundIsWindow: true,
                boxFocused: false));
            Assert.False(TransientFocus.IsAcquired(
                isActive: false, foregroundIsWindow: true,
                boxFocused: true));
            Assert.True(TransientFocus.IsAcquired(
                isActive: true, foregroundIsWindow: true,
                boxFocused: true));
        }

        // draft caret survives dismiss/reopen: preserve
        // mode must not slam caret to end
        [Fact]
        public void PreserveCaretKeepsSelection()
        {
            WpfTestHost.Run(() =>
            {
                var box = new TextBox { Text = "hello world" };
                var window = new Window
                {
                    Content = box, Width = 300, Height = 120,
                    ShowInTaskbar = false, Topmost = true,
                };
                try
                {
                    window.Show();
                    box.SelectionStart = 5;
                    box.SelectionLength = 2;
                    TransientFocus.Ensure(window, box,
                        what: "test", preserveCaret: true);
                    Assert.Equal(5, box.SelectionStart);
                    Assert.Equal(2, box.SelectionLength);
                }
                finally { window.Close(); }
            });
        }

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
                    // ci runs in a non-interactive session:
                    // windows may deny foreground outright
                    // there, so keyboard focus is only
                    // assertable when activation landed.
                    // logical focus + caret must always land.
                    Assert.Equal(box,
                        FocusManager.GetFocusedElement(window));
                    if (window.IsActive)
                        Assert.True(ok &&
                            box.IsKeyboardFocused,
                            "active window, box unfocused");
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
