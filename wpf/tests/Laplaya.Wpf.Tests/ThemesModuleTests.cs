using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CasuDeck.Contracts;
using CasuDeck.LaPet;
using CasuDeck.LaThemes;
using Laplaya.Core.Hub;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.themes extraction (oz dec 20 23:55 cst
    // process themes): entry contract v13,
    // command/row ownership, catalogue drift
    // (commands + picker rows generated from the
    // 24-theme catalogue, never hand-listed), no
    // baml, activate apply tokens over the v13
    // brush-lending seam, pick persist/toast/
    // manual-font clear, picker + palette apply,
    // snapshot handoff picker state, config-
    // changed fonts-only parity.
    [Collection("declared-commands")]
    public sealed class ThemesModuleTests
    {
        [Fact]
        public void ManifestEntryResolves()
        {
            var entry = typeof(ThemesModule).Assembly
                .GetType("CasuDeck.LaThemes.ThemesModule",
                    throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV13CommandsRows()
        {
            var module = new ThemesModule();
            Assert.Equal("la.themes", module.Id);
            Assert.Equal(21, module.ContractVersion);
            Assert.Equal(24, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(1, out _));
            Assert.True(ContractVersion
                .IsCompatible(12, out _));
            Assert.False(ContractVersion
                .IsCompatible(25, out var error));
            Assert.Contains("24", error);
            Assert.StartsWith("0.1.", module.Version);
            Assert.DoesNotContain("snapshot",
                module.Version);
            // hub.theme + one set command per
            // catalogue theme, themes owner
            Assert.Equal(
                ThemeCatalogue.All.Count + 1,
                module.Commands.Count);
            var picker = module.Commands[0];
            Assert.Equal("hub.theme", picker.Id);
            Assert.Equal("themes", picker.Module);
            Assert.Equal("theme picker",
                picker.Title);
            Assert.Equal("theme-picker",
                picker.Action);
            foreach (var t in ThemeCatalogue.All)
                Assert.Contains(module.Commands, c =>
                    c.Id == "hub.theme.set." + t.Id &&
                    c.Action == "theme-set:" + t.Id &&
                    c.Module == "themes");
            // [ui] theme rows declared, registry
            // renders them
            Assert.Equal(
                new[]
                {
                    "theme", "palette", "palettes",
                    "font_lock", "motion", "accent",
                }.OrderBy(k => k),
                module.SettingsRows
                    .Select(r => r.Key)
                    .OrderBy(k => k));
            Assert.All(module.SettingsRows, r =>
                Assert.Equal("ui", r.Section));
        }

        [Fact]
        public void ReferencesContractsCoreOnlyNoBaml()
        {
            var asm = typeof(ThemesModule).Assembly;
            var refs = asm.GetReferencedAssemblies()
                .Select(a => a.Name).ToList();
            Assert.Contains("CasuDeck.Contracts",
                refs);
            Assert.Contains("Laplaya.Core", refs);
            Assert.DoesNotContain("LaplayaWpf", refs);
            var resources =
                asm.GetManifestResourceNames();
            Assert.DoesNotContain(resources, r =>
                r.EndsWith(".baml",
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void DrainedRefusesByName()
        {
            var module = new ThemesModule();
            module.Initialize(new FakeHost());
            module.Drain();
            var ex = Assert.Throws<
                InvalidOperationException>(() =>
                module.ExecuteCommand("theme-picker"));
            Assert.Contains("la.themes", ex.Message);
        }

        [Fact]
        public void IncompatibleSnapshotFreshStart()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ThemesModule();
                module.Initialize(host);
                module.RestoreSnapshot(
                    "{\"v\":99,\"open\":true}");
                module.Activate();
                Assert.Null(host.RegisteredWindow);
                Assert.Contains(host.Logs, l =>
                    l.Contains("incompatible"));
                module.Drain();
                module.Dispose();
            });
        }


        // oz dec 21 2026: grey dot-grid panel
        // travelled with the pet, toy window
        // same -- transparent overlay windows
        // exempt by property, grounded chrome
        // (appbar/toast root Border) included,
        // older-build overlay detached
        [Fact]
        public void TransparentOverlaysExemptGroundedChromeIncluded()
        {
            WpfTestHost.Run(() =>
            {
                var petLike = new Window
                {
                    AllowsTransparency = true,
                    Background = Brushes.Transparent,
                    Content = new Canvas(),
                };
                Assert.True(ThemeMaterialRenderer
                    .IsOverlayExempt(petLike));
                ThemeMaterialRenderer
                    .AttachTexture(petLike);
                Assert.IsType<Canvas>(
                    petLike.Content);
                Assert.Null(petLike.Tag);

                var appbarLike = new Window
                {
                    AllowsTransparency = true,
                    Background = Brushes.Transparent,
                    Content = new Border
                    {
                        Background =
                            new SolidColorBrush(
                                Colors.Black),
                        Child = new TextBlock
                        {
                            Text = "bar",
                        },
                    },
                };
                Assert.False(ThemeMaterialRenderer
                    .IsOverlayExempt(appbarLike));
                ThemeMaterialRenderer
                    .AttachTexture(appbarLike);
                Assert.Equal("theme-texture",
                    appbarLike.Tag);
                var root = Assert.IsType<Border>(
                    appbarLike.Content);
                Assert.IsType<Grid>(root.Child);

                // older build attached to an overlay:
                // next apply detaches it
                var stale = new Window
                {
                    AllowsTransparency = true,
                    Background = Brushes.Transparent,
                    Tag = "theme-texture",
                };
                var canvas = new Canvas();
                var wrap = new Grid();
                wrap.Children.Add(new Border
                {
                    IsHitTestVisible = false,
                });
                wrap.Children.Add(canvas);
                stale.Content = wrap;
                ThemeMaterialRenderer
                    .AttachTexture(stale);
                Assert.Same(canvas, stale.Content);
                Assert.Null(stale.Tag);
            });
        }

        // oz dec 21 2026 toast: frozen
        // TranslateTransform Y animation threw
        // on apply after the brush slotted into
        // the resource dictionary
        [Fact]
        public void FrozenTextureShiftNeverAnimated()
        {
            WpfTestHost.Run(() =>
            {
                var renderer =
                    new ThemeMaterialRenderer();
                var theme = ThemeCatalogue.All
                    .First(t => t.Animation
                        .ContainsKey("ambient"));
                // slotter freezes like the shell
                // resource dictionary can
                renderer.ApplyTexture(theme, "on",
                    brush =>
                    {
                        if (brush is
                                System.Windows.Freezable f &&
                            f.CanFreeze)
                            f.Freeze();
                    });
                renderer.StopDrift();
            });
        }

        // structure tokens (oz dec 21 2026):
        // every definition carries radius/
        // borderWidth, parsed not hand-copied;
        // background tokens all opaque (chrome
        // transparency is not a theme move)
        [Fact]
        public void CatalogueStructureTokensParsedOpaqueChrome()
        {
            Assert.Equal(24, ThemeCatalogue.All.Count);
            foreach (var t in ThemeCatalogue.All)
            {
                Assert.True(t.BorderWidthPx >= 1,
                    t.Id + " borderWidth");
                var colors = t.EffectiveColors(null);
                var map = ThemeCatalogue
                    .BrushMap(colors);
                foreach (var key in
                         new[] { "Bg", "Panel",
                                 "Panel2" })
                {
                    var hex = map[key].TrimStart('#');
                    Assert.True(hex.Length == 6,
                        t.Id + " " + key + " " +
                        map[key]);
                }
            }
            var bbs = ThemeCatalogue.All
                .First(t => t.Id == "bbs");
            Assert.Equal(0, bbs.RadiusCardPx);
            Assert.Equal(3, bbs.BorderWidthPx);
            var classic = ThemeCatalogue.All
                .First(t => t.Id == "classic");
            Assert.Equal(16, classic.RadiusCardPx);
            Assert.Equal(10,
                classic.RadiusControlPx);
        }

        private static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new Action(() =>
                    frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        private static void WaitFor(
            Func<bool> condition, string what,
            FakeHost? host = null)
        {
            for (int i = 0; i < 400; i++)
            {
                if (condition()) return;
                Pump();
                Thread.Sleep(25);
            }
            var logs = host == null ? ""
                : " logs: " + string.Join(" | ",
                    host.Logs.TakeLast(12));
            Assert.True(condition(),
                "timed out waiting for " + what +
                logs);
        }

        [Fact]
        public void ActivateAppliesConfiguredTokens()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost
                {
                    Config = new ThemesConfigSnapshot
                    {
                        Theme = "vhs",
                        Palette = "",
                        Accent = "#112233",
                        Motion = "off",
                        UiFont = "Consolas",
                        UiFontEmphasis = "Consolas",
                    },
                };
                var module = new ThemesModule();
                module.Initialize(host);
                module.Activate();

                // brush map is core BrushMap over
                // effective colors; accent override
                // normalized + wins
                var vhs = ThemeCatalogue.Find("vhs")!;
                var expected = ThemeCatalogue
                    .BrushMap(vhs.EffectiveColors(""));
                Assert.NotNull(host.Brushes);
                foreach (var kv in expected)
                    Assert.Equal(kv.Value,
                        host.Brushes![kv.Key]);
                Assert.Equal("#112233", host.Accent);
                Assert.Equal(
                    vhs.Colors.TryGetValue("tint",
                        out var tint) ? tint
                        : "#2e4a38",
                    host.HalftoneTint);
                // texture material slotted as a
                // framework DrawingBrush
                Assert.IsType<DrawingBrush>(
                    host.TextureBrush);
                // fonts decided module-side
                Assert.NotNull(host.Fonts);
                // pet/options notified; silent
                // activate: no persist, no toast
                Assert.Contains(host.Notified,
                    n => n == ("vhs", ""));
                Assert.Empty(host.IniWrites);
                Assert.DoesNotContain(host.Logs, l =>
                    l.StartsWith("info: theme:"));
                Assert.Equal("vhs", module.CurrentId);
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void PickPersistsToastsClearsManual()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost
                {
                    ManualChain = "Manual Face",
                };
                var module = new ThemesModule();
                module.Initialize(host);
                module.Activate();
                // manual pick wins at activate
                Assert.Equal("Manual Face",
                    host.Fonts!.Value.Body);

                module.ExecuteCommand(
                    "theme-set:terminal");
                WaitFor(() => host.IniWrites.Any(w =>
                    w.Key == "theme" &&
                    w.Value == "terminal"),
                    "pick persist", host);
                Assert.True(host.ManualCleared);
                Assert.Contains(host.Logs, l =>
                    l.StartsWith("info: theme: " +
                        "terminal"));
                Assert.Equal("terminal",
                    module.CurrentId);
                // palette memory recorded (cookie
                // shape) in the same write batch
                Assert.Contains(host.IniWrites, w =>
                    w.Section == "ui" &&
                    w.Key == "palettes");
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void PickerRowsAndPaletteApply()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ThemesModule();
                module.Initialize(host);
                module.Activate();
                module.ExecuteCommand("theme-picker");
                var picker = host.RegisteredWindow;
                Assert.NotNull(picker);
                Assert.True(picker!.IsVisible);
                Assert.Equal("themes",
                    host.Descriptor!.Key);
                Assert.False(
                    host.Descriptor.HideOnFullscreen);
                // catalogue drift: one row per
                // theme, generated
                Assert.Equal(ThemeCatalogue.All.Count,
                    picker.RowCount);

                // click the terminal row
                var row = picker.RowList.Children
                    .OfType<Button>().Single(b =>
                        SearchModuleTests
                            .Descendants<TextBlock>(b)
                            .Any(t => t.Text.Contains(
                                "terminal")));
                row.RaiseEvent(new RoutedEventArgs(
                    Button.ClickEvent));
                WaitFor(() =>
                    module.CurrentId == "terminal",
                    "picker apply", host);

                // palette combo lists terminal's
                // palettes; picking one applies +
                // persists it
                var paletteId = ThemeCatalogue
                    .Find("terminal")!.Palettes[0].Id;
                Assert.Contains(paletteId,
                    picker.PaletteBox.Items
                        .Cast<string>());
                picker.PaletteBox.SelectedItem =
                    paletteId;
                WaitFor(() =>
                    module.CurrentPalette ==
                        paletteId &&
                    host.IniWrites.Any(w =>
                        w.Key == "palette" &&
                        w.Value == paletteId),
                    "palette apply", host);
                module.Drain();
                module.Dispose();
            });
        }

        // oz dec 21 2026: pet settings in the theme
        // window, context/palette entry lands on the
        // pet tab; every [pet] registry row renders
        // and saves through ini.
        [Fact]
        public void PickerPetSettingsTab()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ThemesModule();
                module.Initialize(host);
                module.Activate();
                module.ExecuteCommand(
                    "theme-picker-pet");
                var picker = host.RegisteredWindow!;
                Assert.True(picker.HasPetSection);
                Assert.Equal(1, picker.SelectedTab);
                var petDefs = OptionsRegistry.All
                    .Count(o => o.Section == "pet");
                Assert.Equal(petDefs,
                    picker.PetRowCount);
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void SnapshotHandoffPickerState()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ThemesModule();
                module.Initialize(host);
                module.Activate();
                module.ExecuteCommand(
                    "theme-set:paper");
                WaitFor(() =>
                    module.CurrentId == "paper",
                    "paper pick", host);
                module.ExecuteCommand("theme-picker");
                var picker = host.RegisteredWindow!;
                picker.Width = 500;
                picker.Height = 600;
                Pump();

                var snapshot =
                    module.CaptureSnapshot();
                Assert.NotNull(snapshot);
                Assert.Contains("\"open\":true",
                    snapshot);
                Assert.Contains("\"theme\":\"paper\"",
                    snapshot);
                module.Drain();
                module.Dispose();
                Assert.False(picker.IsVisible);

                // next generation: ini says hub,
                // snapshot theme wins; picker
                // reopens; no persist/toast on swap
                var host2 = new FakeHost();
                var module2 = new ThemesModule();
                module2.Initialize(host2);
                module2.RestoreSnapshot(snapshot);
                module2.Activate();
                Assert.Equal("paper",
                    module2.CurrentId);
                var picker2 = host2.RegisteredWindow;
                Assert.NotNull(picker2);
                Assert.True(picker2!.IsVisible);
                Assert.Equal("paper",
                    picker2.SelectedThemeId);
                Assert.Empty(host2.IniWrites);
                Assert.DoesNotContain(host2.Logs, l =>
                    l.StartsWith("info: theme:"));
                module2.Drain();
                module2.Dispose();
            });
        }

        [Fact]
        public void ConfigChangedFontsOnly()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ThemesModule();
                module.Initialize(host);
                module.Activate();
                int brushApplies = host.BrushApplies;
                host.Config.UiFontEmphasis =
                    "Emphasis Face";
                module.OnConfigChanged();
                Assert.Equal(brushApplies,
                    host.BrushApplies);
                Assert.Equal("Emphasis Face",
                    host.Fonts!.Value.Emphasis);
                module.Drain();
                module.Dispose();
            });
        }

        // device first-install path (dec 21 2026
        // snapshot 407/408: la.themes failed
        // feed-staged, diagnostics hid the refusal
        // behind the empty fallback list): the real
        // artifact through the real host -- hash,
        // contract, shadow-registry validation
        // against the shell's actual reserved/
        // legacy sets, initialize, activate over
        // the seam -- must come up active with
        // nothing running and no fallback tree.
        [Fact]
        public void HostReloadFromStagedArtifactActivates()
        {
            WpfTestHost.Run(() =>
            {
                var root = Path.Combine(
                    Path.GetTempPath(),
                    "casu-themes-host-" +
                    Guid.NewGuid().ToString("N"));
                var modulesDir = Path.Combine(
                    root, "modules");
                var staged = Path.Combine(root,
                    "la.themes.staged-1");
                Directory.CreateDirectory(modulesDir);
                Directory.CreateDirectory(staged);
                try
                {
                    var dll = Path.Combine(staged,
                        "CasuDeck.LaThemes.dll");
                    File.Copy(
                        typeof(ThemesModule).Assembly
                            .Location, dll);
                    var manifest = new ModuleManifest
                    {
                        Id = "la.themes",
                        Version =
                            new ThemesModule().Version,
                        Build = 1,
                        ContractVersion = 21,
                        Assembly =
                            "CasuDeck.LaThemes.dll",
                        EntryType =
                            "CasuDeck.LaThemes." +
                            "ThemesModule",
                        Sha256 = ModuleManifest
                            .Sha256OfFile(dll),
                    };
                    File.WriteAllText(
                        Path.Combine(staged,
                            ModuleManifest.FileName),
                        manifest.ToJson());
                    var logs = new List<string>();
                    var host = new ModuleHost(
                        new ModuleHost.Options
                        {
                            ModulesDir = modulesDir,
                            BundledDir = Path.Combine(
                                root, "bundled"),
                            Log = logs.Add,
                            ContextFactory = _ =>
                                new FakeHost(),
                            ReservedCommandIds = () =>
                                CommandRegistry
                                    .ModuleReservedIds,
                            ReservedActions = () =>
                                CommandRegistry
                                    .ModuleReservedActions,
                            LegacyCommandIds = () =>
                                CommandRegistry
                                    .DeclaredModuleCommands
                                    .Select(c => c.Id)
                                    .ToList(),
                        });
                    var result = host.ReloadFrom(
                        "la.themes", staged);
                    Assert.True(result.Ok,
                        "staged la.themes refused: " +
                        result.Error + " | " +
                        string.Join(" | ", logs));
                    var state = host.States()
                        .Single(m =>
                            m.Id == "la.themes");
                    Assert.Equal("active", state.State);
                    Assert.Equal("", state.LastError);
                    host.DrainAll();
                }
                finally
                {
                    try
                    {
                        Directory.Delete(root,
                            recursive: true);
                    }
                    catch { }
                }
            });
        }

        internal sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.themes";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => "";
            public List<string> Logs { get; } =
                new List<string>();
            public List<ModuleIniWrite> IniWrites
                { get; } = new List<ModuleIniWrite>();
            public Dictionary<string, string> Ini
                { get; } =
                new Dictionary<string, string>();
            public ThemesConfigSnapshot Config
                { get; set; } =
                new ThemesConfigSnapshot
                {
                    Theme = "hub",
                    Motion = "off",
                    UiFont = "Consolas",
                    UiFontEmphasis = "Consolas",
                };
            public IReadOnlyDictionary<string,
                string>? Brushes { get; private set; }
            public string? Accent { get; private set; }
            public string? HalftoneTint
                { get; private set; }
            public int BrushApplies;
            public object? TextureBrush
                { get; private set; }
            public (string Body, string Emphasis)?
                Fonts { get; private set; }
            public string? ManualChain;
            public bool ManualCleared;
            public List<(string, string)> Notified
                { get; } =
                new List<(string, string)>();
            public ThemePickerWindow?
                RegisteredWindow { get; private set; }
            public ModuleWindowDescriptor?
                Descriptor { get; private set; }
            private bool _pinned;
            private readonly BrokerEngine _broker =
                new BrokerEngine();
            public IBrokerSession Broker =>
                _broker.SessionFor(ModuleId,
                    Generation);

            public FakeHost()
            {
                // pet editor data arrives through the
                // broker since core-extraction step 2:
                // real engine + real la.pet provider
                _broker.SetActiveGenerations(
                    new Dictionary<string, int>
                    {
                        ["la.themes"] = 1,
                        ["la.pet"] = 1,
                    });
                PetBrokerProvider.Register(
                    _broker.SessionFor("la.pet", 1),
                    () => new Dictionary<
                        string, string>());
            }

            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) =>
                Logs.Add(message + ": " +
                    error?.Message);
            public string? GetIniValue(
                string section, string key) =>
                Ini.TryGetValue(
                    section + "." + key, out var v)
                    ? v : null;
            public IReadOnlyDictionary<string,
                    string>
                GetIniSection(string section) =>
                new Dictionary<string, string>();
            public Task SetIniValuesAsync(
                IReadOnlyList<ModuleIniWrite> writes)
            {
                IniWrites.AddRange(writes);
                foreach (var w in writes)
                    Ini[w.Section + "." + w.Key] =
                        w.Value ?? "";
                return Task.CompletedTask;
            }
            public IModuleWindowHandle
                RegisterWindow(object window,
                    ModuleWindowDescriptor descriptor,
                    Action<bool>?
                        onFullscreenChanged = null)
            {
                _pinned = descriptor.DefaultPinned;
                Descriptor = descriptor;
                RegisteredWindow =
                    window as ThemePickerWindow;
                return new DeadHandle(
                    descriptor.Key);
            }
            public void RequestOptions(
                string focusGroup) { }
            public void RequestPalette(
                string mode) { }
            public IDisposable SubscribeAudio(
                Action<AudioBandsFrame> cb) =>
                new NoopDisposable();
            public bool CeremonyActive => false;
            public IDisposable SubscribeKeycaps(
                Action<KeycapEvent> cb,
                Action<bool> ceremony) =>
                new NoopDisposable();
            public void ShowInfo(string message) =>
                Logs.Add("info: " + message);
            public void ShowError(string message) =>
                Logs.Add("error: " + message);
            public void AttachWindowPin(
                object window, string key) =>
                AttachWindowPin(window, key, false);
            public void AttachWindowPin(
                object window, string key,
                bool pinned)
            {
                _pinned = pinned;
                if (window is Window w)
                    w.Topmost = pinned;
            }
            public bool IsWindowPinned(
                object window) => _pinned;
            public void BringWindowToFront(
                object window, string label)
            {
                if (window is Window w &&
                        w.IsVisible)
                    w.Activate();
            }

            public ThemesConfigSnapshot
                GetThemesConfig() => Config;

            public void ApplyThemeBrushes(
                IReadOnlyDictionary<string, string>
                    brushes,
                string? accentHex,
                string halftoneTintHex)
            {
                BrushApplies++;
                Brushes = brushes;
                Accent = accentHex;
                HalftoneTint = halftoneTintHex;
            }

            public void SetThemeTextureBrush(
                object brush) =>
                TextureBrush = brush;

            public IReadOnlyList<object>
                GetOpenWindows() =>
                RegisteredWindow == null
                    ? Array.Empty<object>()
                    : new object[]
                        { RegisteredWindow };

            public void ApplyThemeFonts(
                string bodyChain,
                string emphasisChain) =>
                Fonts = (bodyChain, emphasisChain);

            public string? ManualFontChain =>
                ManualChain;

            public void ClearManualFontChain()
            {
                ManualCleared = true;
                ManualChain = null;
            }

            public void NotifyThemeApplied(
                string themeId, string paletteId) =>
                Notified.Add((themeId, paletteId));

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
                public bool IsFullscreenHidden =>
                    false;
                public void SetPinned(bool pinned)
                { }
                public void Dispose() { }
            }
        }
    }
}
