using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CasuDeck.Contracts;
using CasuDeck.LaPalette;
using Laplaya.Core;
using Laplaya.Core.Hub;
using CasuDeck.LaPet;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.palette extraction (oz dec 20 17:55 cst
    // continue extractions): entry resolves from
    // the manifest name, contracts v6, palette
    // group owner palette with historical
    // hub.palette id, settings row is the group
    // toggle, assembly references contracts +
    // core only, loose xaml embedded never baml.
    // window tests pin search/theme/group/wrap,
    // rebind duplicate-block + overlap-warn, pet
    // preview dispatch, and drain-during-capture
    // resume (half-captured chord discarded).
    [Collection("declared-commands")]
    public sealed class PaletteModuleTests
    {
        [Fact]
        public void ManifestEntryTypeResolves()
        {
            var assembly = typeof(PaletteModule)
                .Assembly;
            Assert.Equal("CasuDeck.LaPalette",
                assembly.GetName().Name);
            var entry = assembly.GetType(
                "CasuDeck.LaPalette.PaletteModule",
                throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV19CommandsSettings()
        {
            var module = new PaletteModule();
            Assert.Equal("la.palette", module.Id);
            Assert.Equal(21, module.ContractVersion);
            Assert.Equal(24, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(1, out _));
            Assert.False(ContractVersion
                .IsCompatible(25, out var error));
            Assert.Contains("24", error);
            Assert.StartsWith("0.1.", module.Version);
            Assert.DoesNotContain("snapshot",
                module.Version);
            var command = Assert.Single(module.Commands);
            Assert.Equal("hub.palette", command.Id);
            Assert.Equal("palette", command.Module);
            Assert.Equal("palette", command.Action);
            var row = Assert.Single(module.SettingsRows);
            Assert.Equal("ui", row.Section);
            Assert.Equal("palette_group_by_owner",
                row.Key);
        }

        [Fact]
        public void SharedReferencesPinnedNoShell()
        {
            var refs = typeof(PaletteModule).Assembly
                .GetReferencedAssemblies().ToList();
            var shared = refs.Where(r =>
                    r.Name == "CasuDeck.Contracts" ||
                    r.Name == "Laplaya.Core").ToList();
            Assert.Equal(2, shared.Count);
            foreach (var r in shared)
                Assert.Equal(new Version(0, 1, 0, 0),
                    r.Version);
            Assert.DoesNotContain(refs,
                r => r.Name == "casu-deck" ||
                     r.Name == "LaplayaWpf");
        }

        [Fact]
        public void LooseXamlEmbeddedNotBaml()
        {
            var resources = typeof(PaletteModule)
                .Assembly.GetManifestResourceNames();
            Assert.Contains(
                "CasuDeck.LaPalette.PaletteWindow.xaml",
                resources);
            Assert.DoesNotContain(resources,
                r => r.EndsWith(".baml",
                    StringComparison.OrdinalIgnoreCase) ||
                     r.EndsWith(".g.resources",
                         StringComparison
                             .OrdinalIgnoreCase));
        }

        [Fact]
        public void DrainedModuleRefusesByName()
        {
            var module = new PaletteModule();
            module.Drain();
            var ex = Assert.Throws<
                InvalidOperationException>(
                () => module.ExecuteCommand(
                    "palette"));
            Assert.Contains("la.palette",
                ex.Message);
        }

        [Fact]
        public void SnapshotRoundTripsOpenStateNoCapture()
        {
            var module = new PaletteModule();
            module.RestoreSnapshot(
                "{\"v\":1,\"open\":true," +
                "\"query\":\"theme\"," +
                "\"saved_query\":\"\",\"pet_preview\":false," +
                "\"selected_id\":\"hub.theme\"," +
                "\"expanded_action\":\"theme-picker\"," +
                "\"group_by_owner\":false," +
                "\"pinned\":false," +
                "\"capture_slug\":\"sem-palette\"," +
                "\"capture_spec\":\"ctrl+alt+x\"}");
            var snapshot = module.CaptureSnapshot();
            Assert.NotNull(snapshot);
            // window never opened in this process:
            // capture is the closed shape, and no
            // capture state ever rides it
            Assert.DoesNotContain("capture", snapshot);
            Assert.DoesNotContain("ctrl+alt+x",
                snapshot);
            // incompatible snapshot: fresh start,
            // never a crash
            module.RestoreSnapshot("{\"v\":99}");
            module.RestoreSnapshot("not json");
        }

        [Fact]
        public void WindowSearchThemeGroupWrap()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var palette = new PaletteWindow(host);
                try
                {
                    palette.Show();
                    var query = (TextBox)palette
                        .FindName("QueryBox");
                    query.Text = "theme";
                    var texts = Texts(palette);
                    Assert.Contains(texts, t =>
                        t.Contains("theme picker"));
                    // grouped by owner, default on;
                    // theme commands' owner is themes
                    // since la.themes extraction
                    Assert.Contains("themes", texts);
                    // description wraps, never clipped
                    Assert.Contains(Blocks(palette), b =>
                        b.Text.Contains("all 24") &&
                        b.TextWrapping ==
                            TextWrapping.Wrap);
                    // toggle off: pure relevance, no
                    // owner headers
                    host.GroupByOwner = false;
                    query.Text = "";
                    query.Text = "theme";
                    Assert.DoesNotContain("themes",
                        Texts(palette));
                }
                finally { palette.Close(); }
            });
        }

        [Fact]
        public void WindowRebindDuplicateBlocksOverlapWarns()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                // sem-search on ctrl+f so a held
                // double-tap overlaps it
                host.Binds = host.Binds.Select(b =>
                    b.Slug == "sem-search"
                        ? Clone(b, "ctrl+f") : b)
                    .ToList();
                var palette = new PaletteWindow(host);
                try
                {
                    palette.Show();
                    palette.ExpandAction("palette");
                    // exact duplicate of search chord
                    palette.ApplyBindAsync(
                        "sem-palette",
                        "ctrl+alt+win+i")
                        .GetAwaiter().GetResult();
                    Assert.Contains("not saved",
                        palette.StatusText);
                    Assert.Contains("duplicates",
                        palette.StatusText);
                    Assert.Empty(host.AppliedBinds);
                    // overlap warns, still saves
                    palette.ApplyBindAsync(
                        "router-prompt",
                        "ctrl+double-f")
                        .GetAwaiter().GetResult();
                    Assert.Contains("both will fire",
                        palette.StatusText);
                    Assert.Single(host.AppliedBinds);
                    Assert.Equal("router-prompt",
                        host.AppliedBinds[0].Slug);
                }
                finally { palette.Close(); }
            });
        }

        [Fact]
        public void WindowPetPreviewDispatches()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var palette = new PaletteWindow(host);
                try
                {
                    palette.Show();
                    palette.EnterPetPreview();
                    var results = (ListBox)palette
                        .FindName("Results");
                    Assert.Equal(
                        PetBehaviors.All.Count +
                            PetRegistryAdapter.Chains.Count,
                        results.Items.Count);
                    var query = (TextBox)palette
                        .FindName("QueryBox");
                    query.Text = "cat-loaf";
                    Assert.True(
                        results.Items.Count >= 1);
                    results.SelectedIndex = 0;
                    var run = typeof(PaletteWindow)
                        .GetMethod("RunSelected",
                            System.Reflection
                                .BindingFlags.Instance |
                            System.Reflection
                                .BindingFlags.NonPublic);
                    Assert.NotNull(run);
                    run!.Invoke(palette,
                        new object[] { false });
                    Assert.Contains(
                        "pet-preview-act:cat-loaf",
                        host.Dispatched);
                    run.Invoke(palette,
                        new object[] { true });
                    Assert.Contains(
                        "pet-preview-stack:cat-loaf",
                        host.Dispatched);
                }
                finally { palette.Close(); }
            });
        }

        [Fact]
        public void DrainDuringCaptureResumesHotkeys()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var palette = new PaletteWindow(host);
                palette.Show();
                palette.ExpandAction("palette");
                palette.StartCapture("sem-palette");
                Assert.Equal(1, host.SuspendCount);
                Assert.Equal("sem-palette",
                    palette.CapturingSlug);
                palette.DrainWindow();
                Assert.Equal(1, host.ResumeCount);
                Assert.Null(palette.CapturingSlug);
                Assert.Empty(host.AppliedBinds);
            });
        }

        // oz dec 28 2026: trying to rebind in the
        // palette flashed. the 30ms capture tick
        // rebuilt every row on every Pending
        // result; unchanged preview/status must
        // not re-render.
        [Fact]
        public void CaptureTickDoesNotRebuildRows()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var palette = new PaletteWindow(host);
                try
                {
                    palette.Show();
                    palette.ExpandAction("palette");
                    palette.StartCapture("sem-palette");
                    var results = (ListBox)palette
                        .FindName("Results");
                    Assert.True(results.Items.Count > 0);
                    var first = results.Items[0];
                    // pump the dispatcher past several
                    // 30ms capture ticks
                    var frame = new System.Windows
                        .Threading.DispatcherFrame();
                    var timer = new System.Windows
                        .Threading.DispatcherTimer
                    {
                        Interval = TimeSpan
                            .FromMilliseconds(160),
                    };
                    timer.Tick += (_, _) =>
                    {
                        timer.Stop();
                        frame.Continue = false;
                    };
                    timer.Start();
                    System.Windows.Threading.Dispatcher
                        .PushFrame(frame);
                    Assert.Same(first,
                        results.Items[0]);
                    Assert.Equal("sem-palette",
                        palette.CapturingSlug);
                }
                finally { palette.Close(); }
            });
        }

        private static KeybindDef Clone(
            KeybindDef b, string display) =>
            new KeybindDef
            {
                Slug = b.Slug,
                Group = b.Group,
                Action = b.Action,
                Label = b.Label,
                Display = display,
                Modifiers = b.Modifiers,
                VirtualKey = b.VirtualKey,
                DoubleTap = b.DoubleTap,
            };

        private static List<TextBlock> Blocks(
            PaletteWindow palette)
        {
            var found = new List<TextBlock>();
            void Walk(DependencyObject node)
            {
                if (node is TextBlock block)
                    found.Add(block);
                foreach (var child in
                         LogicalTreeHelper
                             .GetChildren(node))
                    if (child is DependencyObject dep)
                        Walk(dep);
            }
            Walk(palette);
            // list rows are items, not always
            // logical children before layout
            var results = (ListBox)palette
                .FindName("Results");
            foreach (var item in results.Items)
                if (item is DependencyObject dep)
                    Walk(dep);
            return found;
        }

        private static List<string> Texts(
            PaletteWindow palette) =>
            Blocks(palette).Select(b => b.Text)
                .ToList();

        private sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.palette";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => "";
            public bool GroupByOwner { get; set; } = true;
            public List<string> Dispatched { get; } =
                new List<string>();
            public List<(string Slug, string? Value)>
                AppliedBinds { get; } =
                new List<(string, string?)>();
            public int SuspendCount { get; private set; }
            public int ResumeCount { get; private set; }
            public List<KeybindDef> Binds { get; set; }
            private readonly CommandRegistry _registry;
            private bool _pinned = true;
            private readonly BrokerEngine _broker =
                new BrokerEngine();
            public IBrokerSession Broker =>
                _broker.SessionFor(ModuleId,
                    Generation);

            public FakeHost()
            {
                // live registry: shell code + the
                // palette/themes generations' own
                // declared commands (step 3: core
                // holds no module list to borrow)
                _registry = CommandRegistry
                    .DefaultWithModules(
                        new PaletteModule().Commands
                            .Concat(new CasuDeck
                                .LaThemes
                                .ThemesModule()
                                .Commands)
                            .Select(d => new CommandDef
                            {
                                Id = d.Id,
                                Module = d.Module,
                                Title = d.Title,
                                Description =
                                    d.Description,
                                Action = d.Action,
                                Keywords = d.Keywords,
                                LegacyId = d.LegacyId,
                            }));
                Binds = _registry.ResolveBinds(null)
                    .Binds.ToList();
                // pet preview entries arrive through
                // the broker since core-extraction
                // step 2: real engine, real la.pet
                // provider, cat-loaf editor-disabled
                _broker.SetActiveGenerations(
                    new Dictionary<string, int>
                    {
                        ["la.palette"] = 1,
                        ["la.pet"] = 1,
                    });
                PetBrokerProvider.Register(
                    _broker.SessionFor("la.pet", 1),
                    () => new Dictionary<
                        string, string>
                    {
                        ["action_weights"] =
                            "cat-loaf=0",
                    });
                Broker.Consume(PetCapabilities
                    .WantPreview(null));
            }

            public void Log(string message) { }
            public void LogError(string message,
                Exception? error) { }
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
            public void ShowError(string message) { }

            public PaletteConfigSnapshot
                GetPaletteConfig() =>
                new PaletteConfigSnapshot
                {
                    GroupByOwner = GroupByOwner,
                    DoubleTapMs = 350,
                };

            public PaletteRegistrySnapshot
                GetPaletteRegistry() =>
                new PaletteRegistrySnapshot
                {
                    Registry = _registry,
                    Binds = Binds.Cast<object>()
                        .ToList(),
                };

            public void DispatchCommand(string action) =>
                Dispatched.Add(action);

            public Task<PaletteBindResult>
                ApplyPaletteBindAsync(string slug,
                    string? iniValue)
            {
                AppliedBinds.Add((slug, iniValue));
                return Task.FromResult(
                    new PaletteBindResult
                    {
                        Message = "38/38 hotkeys " +
                            "registered",
                        Binds = Binds.Cast<object>()
                            .ToList(),
                    });
            }

            public void SuspendHotkeysForCapture() =>
                SuspendCount++;

            public Task ResumeHotkeysAfterCaptureAsync()
            {
                ResumeCount++;
                return Task.CompletedTask;
            }

            public void FocusTransientWindow(
                object window, object? box,
                string label, bool log) { }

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
