using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
}
