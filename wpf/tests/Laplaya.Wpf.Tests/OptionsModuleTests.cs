using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CasuDeck.Contracts;
using CasuDeck.LaOptions;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.options extraction (oz dec 20 17:55 cst
    // continue extractions): entry contract v8,
    // commands/settings ownership, loose xaml,
    // snapshot handoff with secret fields blank,
    // window rendering/search/slider/theme/auth/
    // modules over the v8 seam.
    public sealed class OptionsModuleTests
    {
        [Fact]
        public void ManifestEntryResolves()
        {
            var entry = typeof(OptionsModule).Assembly
                .GetType(
                    "CasuDeck.LaOptions.OptionsModule",
                    throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV19CommandsSettings()
        {
            var module = new OptionsModule();
            Assert.Equal("la.options", module.Id);
            Assert.Equal(21, module.ContractVersion);
            Assert.Equal(26, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(1, out _));
            Assert.True(ContractVersion
                .IsCompatible(7, out _));
            Assert.False(ContractVersion
                .IsCompatible(27, out var error));
            Assert.Contains("26", error);
            Assert.StartsWith("0.1.", module.Version);
            Assert.DoesNotContain("snapshot",
                module.Version);
            Assert.Equal(
                new[] { "hub.options", "hub.settings",
                    "hub.fonts",
                    "hub.debug" },
                module.Commands.Select(c => c.Id));
            Assert.All(module.Commands, c =>
                Assert.Equal("options", c.Module));
            Assert.Equal(
                new[] { "options", "options-settings",
                    "fonts", "debug" },
                module.Commands.Select(c => c.Action));
            // options renders the registry; row
            // meanings stay with declaring owners
            Assert.Empty(module.SettingsRows);
        }

        [Fact]
        public void ReferencesContractsCoreOnlyLooseXaml()
        {
            var asm = typeof(OptionsModule).Assembly;
            var refs = asm.GetReferencedAssemblies()
                .Select(a => a.Name).ToList();
            Assert.Contains("CasuDeck.Contracts", refs);
            Assert.Contains("Laplaya.Core", refs);
            Assert.DoesNotContain("LaplayaWpf", refs);
            var resources =
                asm.GetManifestResourceNames();
            Assert.Contains(
                "CasuDeck.LaOptions.OptionsWindow.xaml",
                resources);
            Assert.DoesNotContain(resources, r =>
                r.EndsWith(".baml",
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void DrainedRefusesByName()
        {
            var module = new OptionsModule();
            module.Initialize(new FakeHost());
            module.Drain();
            var ex = Assert.Throws<
                InvalidOperationException>(() =>
                module.ExecuteCommand("options"));
            Assert.Contains("la.options", ex.Message);
        }

        [Fact]
        public void IncompatibleSnapshotFreshStart()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new OptionsModule();
                module.Initialize(host);
                module.RestoreSnapshot(
                    "{\"v\":99,\"open\":true}");
                module.Activate();
                Assert.Null(host.RegisteredWindow);
                Assert.Contains(host.Logs, l =>
                    l.Contains("incompatible"));
                module.Dispose();
            });
        }

        private static void Flush(Window window)
        {
            window.Dispatcher.Invoke(() => { },
                DispatcherPriority.Background);
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { },
                DispatcherPriority.Background);
            window.UpdateLayout();
        }

        private static IEnumerable<SettingRow> Rows(
            DependencyObject root)
        {
            if (root is SettingRow row) yield return row;
            foreach (var child in LogicalTreeHelper
                         .GetChildren(root))
                if (child is DependencyObject dep)
                    foreach (var nested in Rows(dep))
                        yield return nested;
        }

        [Fact]
        public void WindowRendersSearchSliderThemeAuth()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var window = new OptionsWindow(host,
                    () => { });
                window.Show();
                Flush(window);
                try
                {
                    // rail + pages, no all-options
                    // section (oz dec 26 2026): search
                    // at the top of the rail spans every
                    // page, rows edit inline in results
                    var rail = (StackPanel)window
                        .FindName("PageRail");
                    Assert.True(rail.Children.Count > 3);
                    var search = (TextBox)window
                        .FindName("SettingsSearchBox");
                    search.Text = "strip width";
                    Flush(window);
                    var panel = (StackPanel)window
                        .FindName("SettingsPagePanel");
                    var rows = Rows(panel).ToList();
                    var scrollRow = rows.First(r =>
                        (r.Label.ToolTip?.ToString() ??
                            "").Contains(
                            "strip_width"));
                    Assert.Equal(Visibility.Visible,
                        scrollRow.Visibility);
                    // group heading jumps to its page
                    var heading = panel.Children
                        .OfType<Button>().First();
                    heading.RaiseEvent(
                        new RoutedEventArgs(
                            Button.ClickEvent));
                    Flush(window);
                    Assert.Equal("", search.Text);
                    Assert.Contains(Rows(panel), r =>
                        (r.Label.ToolTip?.ToString() ??
                            "").Contains(
                            "strip_width"));
                    // deep-link lands on the page;
                    // connection shows resolved, not
                    // blank (oz dec 26 2026)
                    window.FocusSettings(
                        "appearance", null);
                    Flush(window);
                    scrollRow = Rows(panel).First(r =>
                        (r.Label.ToolTip?.ToString() ??
                            "").Contains(
                            "strip_width"));
                    Assert.Equal(Visibility.Visible,
                        scrollRow.Visibility);
                    Assert.NotEqual("", ((TextBox)window
                        .FindName("ApiBaseBox")).Text);
                    Assert.NotEqual("", ((TextBox)window
                        .FindName("PlayerBaseBox")).Text);

                    // slider syncs value box; reset
                    // saves through the seam
                    Assert.NotNull(
                        scrollRow.ValueSlider);
                    scrollRow.ValueSlider!.Value = 150;
                    Assert.Equal("150",
                        scrollRow.InputBox!.Text);
                    scrollRow.ResetButton!.RaiseEvent(
                        new RoutedEventArgs(
                            Button.ClickEvent));
                    Flush(window);
                    Assert.Contains(host.SettingSaves, s =>
                        s.Section == "ui" &&
                        s.Key == "strip_width" &&
                        s.Value == "88");

                    // theme combo applies via seam
                    var theme = (ComboBox)window
                        .FindName("ThemeCombo");
                    theme.SelectedItem = "paper";
                    Flush(window);
                    Assert.Contains("paper",
                        host.ThemesApplied);

                    // auth: passcode crosses once,
                    // box blank after
                    var passcode = (PasswordBox)window
                        .FindName("PasscodeBox");
                    passcode.Password =
                        "hunter2-test-passcode";
                    ((Button)window.FindName("AuthBtn"))
                        .RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                    Flush(window);
                    Assert.Contains(host.AuthCalls, a =>
                        a.Passcode ==
                            "hunter2-test-passcode" &&
                        !a.UsePasskey);
                    Assert.Equal("", passcode.Password);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void ModulesReloadRollbackViaSeam()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var window = new OptionsWindow(host,
                    () => { });
                window.Show();
                Flush(window);
                try
                {
                    var panel = (StackPanel)window
                        .FindName("ModulesPanel");
                    var buttons = new List<Button>();
                    void Walk(DependencyObject node)
                    {
                        if (node is Button b)
                            buttons.Add(b);
                        foreach (var child in
                                 LogicalTreeHelper
                                     .GetChildren(node))
                            if (child is
                                DependencyObject dep)
                                Walk(dep);
                    }
                    Walk(panel);
                    buttons.First(b =>
                            (b.Content as string) ==
                            "reload la.pet")
                        .RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                    buttons.First(b =>
                            (b.Content as string) ==
                            "rollback la.pet")
                        .RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                    Assert.Contains("la.pet",
                        host.Reloaded);
                    Assert.Contains("la.pet",
                        host.RolledBack);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void SnapshotCarriesStateNoSecrets()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new OptionsModule();
                module.Initialize(host);
                module.ExecuteCommand("options");
                var window = host.RegisteredWindow;
                Assert.NotNull(window);
                Flush(window!);
                ((TextBox)window!.FindName(
                        "SettingsSearchBox")).Text =
                    "scroll";
                var passcode = (PasswordBox)window
                    .FindName("PasscodeBox");
                passcode.Password =
                    "hunter2-test-passcode";
                var snapshot = module.CaptureSnapshot();
                Assert.NotNull(snapshot);
                Assert.Contains("\"open\":true",
                    snapshot);
                Assert.Contains("scroll", snapshot);
                Assert.DoesNotContain(
                    "hunter2-test-passcode", snapshot);
                module.Drain();
                // drain clears secret fields (and
                // drops content/namescope, so hold the
                // box reference across it)
                Assert.Equal("", passcode.Password);
                module.Dispose();
            });
        }

        internal sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.options";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => "";
            public List<string> Logs { get; } =
                new List<string>();
            public List<(string Section, string Key,
                string? Value)> SettingSaves { get; } =
                new List<(string, string, string?)>();
            public List<string> ThemesApplied
                { get; } = new List<string>();
            public List<(string? Passcode,
                bool UsePasskey)> AuthCalls { get; } =
                new List<(string?, bool)>();
            public List<string> Reloaded { get; } =
                new List<string>();
            public List<string> RolledBack { get; } =
                new List<string>();
            public OptionsWindow? RegisteredWindow
                { get; private set; }
            private bool _pinned;

            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) => Logs.Add(message);
            public string? GetIniValue(string section,
                string key) => null;
            public IReadOnlyDictionary<string, string>
                GetIniSection(string section) =>
                new Dictionary<string, string>();
            public Task SetIniValuesAsync(
                IReadOnlyList<ModuleIniWrite> writes) =>
                Task.CompletedTask;
            public IModuleWindowHandle RegisterWindow(
                object window,
                ModuleWindowDescriptor descriptor,
                Action<bool>? onFullscreenChanged = null)
            {
                _pinned = descriptor.DefaultPinned;
                RegisteredWindow =
                    window as OptionsWindow;
                return new DeadHandle(descriptor.Key);
            }
            public void RequestOptions(string focusGroup)
                { }
            public void RequestPalette(string mode) { }
            public IDisposable SubscribeAudio(
                Action<AudioBandsFrame> cb) =>
                new NoopDisposable();
            public bool CeremonyActive => false;
            public IDisposable SubscribeKeycaps(
                Action<KeycapEvent> cb,
                Action<bool> ceremony) =>
                new NoopDisposable();
            public void ShowInfo(string message) { }
            public void ShowError(string message) =>
                Logs.Add("error: " + message);
            public void AttachWindowDrag(object window)
                { }
            public void AttachWindowPin(object window,
                string key) =>
                AttachWindowPin(window, key, true);
            public void AttachWindowPin(object window,
                string key, bool pinned)
            {
                _pinned = pinned;
                if (window is Window w)
                    w.Topmost = pinned;
            }
            public bool IsWindowPinned(object window) =>
                _pinned;

            public Task<OptionsSnapshot>
                GetOptionsSnapshotAsync() =>
                Task.FromResult(new OptionsSnapshot
                {
                    Anchor = "bottom",
                    StripWidth = 96,
                    ThemeIds = new[] { "glitch",
                        "paper" },
                    CurrentThemeId = "glitch",
                    ResolvedApi =
                        "https://api.example.test",
                    ResolvedWeb =
                        "https://example.test",
                    TokenStored = true,
                    DaemonPath = "daemon.exe",
                    ConfigPath = "config.ini",
                    UpdateStatusText = "current: test",
                    CurrentDescribe = "test",
                    DoubleTapMs = 350,
                    BarButtonIds =
                        Array.Empty<string>(),
                    Registry = new CommandRegistry(),
                    UiFont = "body chain",
                    UiFontEmphasis = "emphasis chain",
                    SystemMonospace =
                        Array.Empty<string>(),
                    RawValues =
                        new Dictionary<string, string>
                        {
                            ["pet\0scroll_intensity"] =
                                "100",
                        },
                    SecretPresent =
                        new[] { "auth\0token" },
                });

            public Task<OptionsResult>
                SaveOptionsSettingAsync(string section,
                    string key, string? value)
            {
                SettingSaves.Add((section, key, value));
                return Task.FromResult(
                    new OptionsResult
                    {
                        Status = "saved",
                    });
            }

            public Task<OptionsResult>
                AuthenticateOptionsAsync(
                    string apiRaw, string playerRaw,
                    string? passcode, bool usePasskey,
                    IntPtr hwnd)
            {
                AuthCalls.Add((passcode, usePasskey));
                return Task.FromResult(
                    new OptionsResult
                    {
                        Status = "authenticated",
                        TokenStored = true,
                        ResolvedApi =
                            "https://api.example.test",
                    });
            }

            public Task<OptionsResult>
                ApplyOptionsThemeAsync(string themeId)
            {
                ThemesApplied.Add(themeId);
                return Task.FromResult(
                    new OptionsResult
                    {
                        Status = "theme " + themeId,
                    });
            }

            public Task<OptionsDaemonResult>
                OptionsDaemonAsync(string action) =>
                Task.FromResult(
                    new OptionsDaemonResult
                    {
                        ConfigPath = "config: test.ini",
                        StatusText =
                            "daemon up\n" +
                            "{\"player\":" +
                            "{\"ok\":true}}",
                    });

            public OptionsModulesSnapshot
                GetOptionsModules() =>
                new OptionsModulesSnapshot
                {
                    Enabled = true,
                    Rows = new[]
                    {
                        new OptionsModuleRow
                        {
                            Id = "la.pet",
                            Describe =
                                "la.pet 0.4.0 gen 1 " +
                                "active (bundled)",
                            Detail = "commands: pet",
                        },
                    },
                };

            public void ReloadOptionsModule(string id) =>
                Reloaded.Add(id);
            public void RollbackOptionsModule(
                string id) => RolledBack.Add(id);

            private sealed class NoopDisposable :
                IDisposable
            {
                public void Dispose() { }
            }

            private sealed class DeadHandle :
                IModuleWindowHandle
            {
                public DeadHandle(string key) =>
                    Key = key;
                public string Key { get; }
                public bool IsFullscreenHidden => false;
                public void SetPinned(bool pinned) { }
                public void Dispose() { }
            }
        }
    }
}
