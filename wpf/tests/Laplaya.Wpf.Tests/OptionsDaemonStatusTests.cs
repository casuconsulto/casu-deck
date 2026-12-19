using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;
using LaplayaWpf.Windows;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // oz dec 18 15:04 cst: daemon status entry point did
    // not scroll to the status, and the status belongs in
    // an expandable graphical json tree with a raw toggle.
    public sealed class OptionsDaemonStatusTests
    {
        private sealed class StubHost : IAppHost
        {
            public bool AppbarOn => false;
            public CommandRegistry Registry { get; } =
                new CommandRegistry();
            public void ToggleBar() { }
            public void ShowSearch() { }
            public void ShowQueue() { }
            public void ShowLibrary() { }
            public void ShowPlaylists() { }
            public void ShowPond() { }
            public void ShowEq() { }
            public void ShowLogs() { }
            public void ToggleCheatSheet() { }
            public void ShowPalette() { }
            public void ShowOptions(bool focusAuth = false,
                bool focusFonts = false,
                bool focusDebug = false,
                bool focusPet = false) { }
            public Task ApplyAnchorAsync(string anchor) =>
                Task.CompletedTask;
            public Task ApplyAppbarAsync(bool on) =>
                Task.CompletedTask;
            public Task<string> RebindHotkeysAsync() =>
                Task.FromResult("");
            public void SuspendHotkeys() { }
            public Task ResumeHotkeysAsync() =>
                Task.CompletedTask;
            public void ApplyAccent(string accentHex) { }
            public void ApplyFonts(string bodyChain,
                string emphasisChain) { }
            public void RefreshFromConfig() { }
            public void ShowError(string message) { }
            public void ShowInfo(string message) { }
            public void Quit() { }
        }

        [Fact]
        public void FocusDebugExpandsAndScrollsToDaemonStatus()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var window = new OptionsWindow(
                    new AppServices(), new StubHost());
                window.Show();
                window.UpdateLayout();

                var expander = (Expander)window.FindName(
                    "DaemonStatusExpander");
                Assert.False(expander.IsExpanded);

                window.FocusSection(false, false, true);
                // flush the Loaded-priority scroll callback
                window.Dispatcher.Invoke(
                    () => { }, DispatcherPriority.Background);
                window.UpdateLayout();

                Assert.True(expander.IsExpanded);
                var scroll = (ScrollViewer)window.FindName(
                    "OptionsScroll");
                Assert.True(scroll.VerticalOffset > 0,
                    "offset " + scroll.VerticalOffset);
                var top = expander
                    .TransformToAncestor(scroll)
                    .Transform(new Point(0, 0)).Y;
                // expander sits near the end of the options
                // content, so max scroll cannot always put
                // it at the very top; header + toolbar must
                // land well inside the viewport.
                Assert.True(top > -20 &&
                    top < scroll.ViewportHeight - 80,
                    "expander top in viewport: " + top +
                    " of " + scroll.ViewportHeight);

                // tree <-> raw toggle over a real status blob
                typeof(OptionsWindow).GetMethod(
                    "ShowDaemonStatus",
                    BindingFlags.Instance |
                    BindingFlags.NonPublic)!.Invoke(window,
                    new object[]
                    {
                        "daemon up\n{\"player\":{\"ok\":true}}",
                    });
                var tree = (TreeView)window.FindName(
                    "DaemonStatusTree");
                var raw = (TextBox)window.FindName(
                    "DaemonStatusRawBox");
                var toggle = (CheckBox)window.FindName(
                    "DaemonRawToggle");
                Assert.NotNull(tree.ItemsSource);
                Assert.Contains("\"player\"", raw.Text);
                toggle.IsChecked = true;
                Assert.Equal(Visibility.Collapsed,
                    tree.Visibility);
                Assert.Equal(Visibility.Visible, raw.Visibility);
                toggle.IsChecked = false;
                Assert.Equal(Visibility.Visible, tree.Visibility);
                Assert.Equal(Visibility.Collapsed,
                    raw.Visibility);
                window.Close();
            });
        }

        // oz dec 19 13:57 cst: palette pet.settings did
        // nothing useful -- plain ShowOptions, pet group
        // collapsed inside collapsed all-settings.
        [Fact]
        public void FocusPetExpandsAllSettingsAndPetGroup()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var window = new OptionsWindow(
                    new AppServices(), new StubHost());
                window.Show();
                window.UpdateLayout();
                // build all-settings synchronously (the
                // async load path does the same, then
                // consumes _focusPet)
                typeof(OptionsWindow).GetMethod(
                    "BuildAllSettings",
                    BindingFlags.Instance |
                    BindingFlags.NonPublic)!.Invoke(window,
                    Array.Empty<object>());
                window.UpdateLayout();

                var all = (Expander)window.FindName(
                    "AllSettingsExpander");
                Assert.False(all.IsExpanded);

                window.FocusSection(false, false, false,
                    focusPet: true);
                window.Dispatcher.Invoke(
                    () => { }, DispatcherPriority.Background);
                window.UpdateLayout();

                Assert.True(all.IsExpanded);
                var panel = (StackPanel)window.FindName(
                    "AllSettingsPanel");
                Expander? pet = null;
                foreach (var child in panel.Children)
                    if (child is Expander e &&
                        (e.Header as string) == "pet")
                        pet = e;
                Assert.NotNull(pet);
                Assert.True(pet!.IsExpanded);
                Assert.Equal(Visibility.Visible,
                    pet.Visibility);
                var inner = (ScrollViewer)window.FindName(
                    "AllSettingsScroll");
                Assert.True(inner.VerticalOffset > 0,
                    "inner offset " +
                    inner.VerticalOffset);
                window.Close();
            });
        }
    }

    // oz dec 19 2026: options mousewheel stops dead over
    // inner capped panes. wheel scrolls the inner pane
    // while it can move, then falls through to the outer
    // scroller at its boundary / when it fits entirely.
    // (folded into this file: new wpf test files fail ci
    // with WpfTestHost unresolved, unexplained, dec 19.)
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
