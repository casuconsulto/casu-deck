using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CasuDeck.Contracts;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Core.Tests
{
    // hot-swap tier 2 module host (oz go dec 19 2026):
    // collectible ALC per generation, hash + contract
    // refusal, shadow-registry health check, atomic
    // command cutover, snapshot handoff, drain/unload
    // weakref death, last-good rollback. the fixture
    // module (tests/fixtures/TestModule) is staged into
    // a temp artifact dir per test; knobs are files
    // beside the dll.
    public sealed class ModuleHostTests : IDisposable
    {
        private readonly string _root;
        private readonly string _modulesDir;
        private readonly string _bundledDir;
        private readonly List<string> _log =
            new List<string>();
        private readonly object _logGate = new object();
        private ModuleHost? _hostRef;

        public ModuleHostTests()
        {
            _root = Path.Combine(Path.GetTempPath(),
                "casu-module-tests-" +
                Guid.NewGuid().ToString("N"));
            _modulesDir = Path.Combine(_root, "modules");
            _bundledDir = Path.Combine(_root, "bundled");
            Directory.CreateDirectory(_modulesDir);
            Directory.CreateDirectory(_bundledDir);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch { }
        }

        private sealed class FakeContext :
            IModuleHostContext, IDisposable
        {
            private readonly ModuleHostTests _owner;
            public FakeContext(ModuleHostTests owner,
                ModuleHost.GenerationInfo info)
            {
                _owner = owner;
                ModuleId = info.ModuleId;
                Generation = info.Generation;
                Source = info.Source;
                ModuleDir = info.ModuleDir;
            }
            public string ModuleId { get; }
            public int Generation { get; }
            public string Source { get; }
            public string ModuleDir { get; }
            public string InstallDir => _owner._root;
            public string CacheDir => _owner._root;
            public void Log(string message) =>
                _owner.WriteLog(message);
            public void LogError(string message,
                Exception? error) =>
                _owner.WriteLog("error: " + message);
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
                => new DeadHandle(descriptor.Key);
            public void RequestOptions(string focusGroup)
                { }
            public void RequestPalette(string mode)
                { }
            public IDisposable SubscribeAudio(
                Action<CasuDeck.Contracts.AudioBandsFrame> cb) =>
                new NoopDisposable();
            public bool CeremonyActive => false;
            public IDisposable SubscribeKeycaps(
                Action<CasuDeck.Contracts.KeycapEvent> cb,
                Action<bool> ceremony) =>
                new NoopDisposable();
            private sealed class NoopDisposable :
                IDisposable
            {
                public void Dispose() { }
            }
            public ModuleDependencyState
                GetDependencyState(string dependencyId) =>
                _owner._hostRef?.DependencyState(
                    ModuleId, Generation,
                    dependencyId) ??
                new ModuleDependencyState
                {
                    Id = dependencyId,
                    State = "stopped",
                    LastError = "no host ref",
                };
            public IReadOnlyList<ModuleDependencyState>
                GetDependencyStates() =>
                (IReadOnlyList<ModuleDependencyState>?)
                    _owner._hostRef?.DependencyStates(
                        ModuleId, Generation) ??
                Array.Empty<ModuleDependencyState>();
            public IOverlayElementHandle
                RegisterOverlayElement(
                    OverlayElementDescriptor
                        descriptor) =>
                _owner._hostRef!.RegisterOverlayElement(
                    ModuleId, Generation, descriptor);
            public IReadOnlyList<OverlayElementSnapshot>
                GetOverlayElements() =>
                _owner._hostRef!.OverlayElements();
            public IDisposable SubscribeOverlayElements(
                Action<IReadOnlyList<
                    OverlayElementSnapshot>>
                    onChanged) =>
                _owner._hostRef!
                    .SubscribeOverlayElements(onChanged);
            public IBrokerSession Broker =>
                _owner._hostRef!.BrokerSession(
                    ModuleId, Generation);
            public void SetStatusChip(string id,
                string? label, string tooltip,
                string optionsGroup) =>
                _owner._hostRef?.SetStatusChip(
                    ModuleId, Generation, id, label,
                    tooltip);
            public void SetSurfaceBadge(
                string surfaceId, int count) =>
                _owner._hostRef?.SetSurfaceBadge(
                    ModuleId, Generation, surfaceId,
                    count);
            public void ShowInfo(string message) { }
            public void ShowError(string message) { }
            public void Dispose() { }
            private sealed class DeadHandle :
                IModuleWindowHandle
            {
                public DeadHandle(string key) => Key = key;
                public string Key { get; }
                public bool IsFullscreenHidden => false;
                public void SetPinned(bool pinned) { }
                public void Dispose() { }
            }
        }

        private void WriteLog(string message)
        {
            lock (_logGate) _log.Add(message);
        }

        private string LogText
        {
            get
            {
                lock (_logGate)
                    return string.Join("\n", _log);
            }
        }

        // structured entries captured when a test
        // asks for them: (kind, message, fields,
        // module, level, correlation_id)
        private readonly List<(string Kind,
            string Message,
            Dictionary<string, object?> Fields,
            string Module, string Level)> _structured =
            new List<(string, string,
                Dictionary<string, object?>, string,
                string)>();

        private ModuleHost NewHost(
            bool legacyIds = false,
            ISidecarLauncher? launcher = null,
            Func<TimeSpan, Task>? dependencyDelay =
                null,
            bool captureStructured = false)
        {
            var host = new ModuleHost(
            new ModuleHost.Options
            {
                ModulesDir = _modulesDir,
                BundledDir = _bundledDir,
                UnloadTimeout = TimeSpan.FromSeconds(5),
                Log = WriteLog,
                LogStructured = captureStructured
                    ? (kind, message, fields, module,
                        level, corr) =>
                    {
                        lock (_logGate)
                            _structured.Add((kind,
                                message, fields, module,
                                level));
                        WriteLog(message);
                    }
                    : null,
                ContextFactory = info =>
                    new FakeContext(this, info),
                ReservedCommandIds = () =>
                    CommandRegistry.ModuleReservedIds,
                ReservedActions = () =>
                    CommandRegistry.ModuleReservedActions,
                LegacyCommandIds = () => legacyIds
                    ? new[] { "hub.legacy" }
                    : Array.Empty<string>(),
                DependencyLauncher = launcher ??
                    new ProcessSidecarLauncher(),
                DependencyDelay = dependencyDelay ??
                    (t => Task.Delay(t)),
            });
            _hostRef = host;
            return host;
        }

        private static string FixtureDll()
        {
            // tests/fixtures/TestModule/bin/<cfg>/TestModule.dll
            // relative to the test assembly output dir
            var dir = AppContext.BaseDirectory;
            foreach (var cfg in new[] { "Release", "Debug" })
            {
                var candidate = Path.GetFullPath(
                    Path.Combine(dir, "..", "..", "..", "..",
                        "fixtures", "TestModule", "bin", cfg,
                        "TestModule.dll"));
                if (File.Exists(candidate))
                    return candidate;
            }
            throw new InvalidOperationException(
                "fixture TestModule.dll not built beside " +
                dir);
        }

        // stage an artifact generation into a root
        // (modules_dir or bundled) as test.mod
        private string Stage(string root, string version,
            Action<string>? knobs = null,
            int contractVersion = 1,
            string? shaOverride = null,
            string entryType =
                "TestModule.FixtureModule",
            List<ModuleDependencyDescriptor>? deps =
                null,
            List<SurfaceDescriptor>? surfaces =
                null)
        {
            var dir = Path.Combine(root, "test.mod");
            Directory.CreateDirectory(dir);
            foreach (var knob in new[]
                     {
                         "version.txt", "contract.txt",
                         "extra.txt", "fail-activate.txt",
                         "legacy.txt", "deps.txt",
                         "overlay.txt", "throw.txt",
                         "broker.txt",
                         "broker-refuse.txt",
                         "surfaces.txt",
                     })
            {
                var stale = Path.Combine(dir, knob);
                if (File.Exists(stale)) File.Delete(stale);
            }
            var dll = Path.Combine(dir, "TestModule.dll");
            File.Copy(FixtureDll(), dll, overwrite: true);
            File.WriteAllText(
                Path.Combine(dir, "version.txt"), version);
            knobs?.Invoke(dir);
            var manifest = new ModuleManifest
            {
                Id = "test.mod",
                Version = version,
                ContractVersion = contractVersion,
                Assembly = "TestModule.dll",
                EntryType = entryType,
                Sha256 = shaOverride ??
                    ModuleManifest.Sha256OfFile(dll),
                Dependencies = deps ??
                    new List<
                        ModuleDependencyDescriptor>(),
                Surfaces = surfaces ??
                    new List<SurfaceDescriptor>(),
            };
            File.WriteAllText(Path.Combine(dir,
                ModuleManifest.FileName), manifest.ToJson());
            return dir;
        }

        private static string Ping(ModuleHost host)
        {
            Assert.True(host.TryExecute("test-ping",
                out var message, out var error), error);
            Assert.Equal("", error);
            return message ?? "";
        }

        // la.irc extraction: hub.irc* ids predate the
        // module and must keep working (bar ini, slug
        // overrides) under palette owner irc. host
        // refuses undeclared off-prefix ids by name;
        // declared legacy ids load.
        // la.lay host contract (contract v17): a
        // tenant registers an overlay element in
        // Initialize, the host snapshot carries the
        // active generation, a swap flips membership
        // at cutover and drains the old element, and
        // generated lay.<tenant> commands track it.
        [Fact]
        public void OverlayElementTenantSwap()
        {
            Stage(_bundledDir, "1.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir, "overlay.txt"),
                    ""), contractVersion: 17);
            var host = NewHost();
            var published = new List<string>();
            using var sub =
                host.SubscribeOverlayElements(
                    snapshot => published.Add(
                        string.Join(",", snapshot
                            .Select(e =>
                                e.Element.Id + "@" +
                                e.Generation))));
            var results = host.LoadAll();
            Assert.True(results[0].Ok,
                results[0].Error);
            var snapshot = host.OverlayElements();
            var entry = Assert.Single(snapshot);
            Assert.Equal("mod.full",
                entry.Element.Id);
            Assert.Equal("test.mod",
                entry.TenantModuleId);
            Assert.Equal(1, entry.Generation);
            Assert.Equal(new[] { "mod.full@1" },
                published);
            Assert.Equal(new[] { "mod.full" },
                Assert.Single(host.States())
                    .OverlayElements);
            var generated = OverlayTenantCommands.Generated(
                snapshot);
            Assert.Equal("lay.mod",
                Assert.Single(generated).Id);

            // swap: gen 2 registers beside gen 1,
            // membership flips at cutover, gen 1
            // element drains before gen 2 activates
            Stage(_modulesDir, "2.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir, "overlay.txt"),
                    ""), contractVersion: 17);
            var reload = host.Reload("test.mod");
            Assert.True(reload.Ok, reload.Error);
            snapshot = host.OverlayElements();
            entry = Assert.Single(snapshot);
            Assert.Equal(2, entry.Generation);
            Assert.Equal(
                new[] { "mod.full@1", "mod.full@2" },
                published);
            Assert.Contains(
                "fixture overlay drained v1.0.0",
                LogText);
        }

        // declared surfaces (contract v20, surfaces
        // slice 1): chip + tray item declared in
        // code, mirrored in module.json, chip set
        // at Activate renders in the snapshot, an
        // undeclared chip id is refused by name,
        // mirror disagreement and code-only
        // declaration below v20 refuse the
        // generation with the running one kept,
        // drain withdraws everything.
        [Fact]
        public void SurfacesDeclareMirrorWithdraw()
        {
            var mirror = new List<SurfaceDescriptor>
            {
                new SurfaceDescriptor
                {
                    Id = "mod.chip",
                    Kind = "status-chip",
                    Title = "fixture chip",
                    Zone = "trailing",
                },
                new SurfaceDescriptor
                {
                    Id = "mod.tray",
                    Kind = "tray-item",
                    Title = "fixture tray",
                    Zone = "",
                },
            };
            void Knobs(string dir) =>
                File.WriteAllText(
                    Path.Combine(dir, "surfaces.txt"),
                    "mod.chip|status-chip|fixture " +
                    "chip|trailing|10|test-ping\n" +
                    "mod.tray|tray-item|fixture " +
                    "tray||120|test-ping\n");
            Stage(_bundledDir, "1.0.0", Knobs,
                contractVersion: 20, surfaces: mirror);
            var host = NewHost();
            var results = host.LoadAll();
            Assert.True(results[0].Ok,
                results[0].Error);
            var snap = host.SurfacesSnapshot();
            var chip = Assert.Single(snap.Chips);
            Assert.Equal("mod.chip",
                chip.Surface.Id);
            Assert.Equal("fixture chip",
                chip.ChipLabel);
            Assert.Equal("mod.tray",
                Assert.Single(snap.TrayItems)
                    .Surface.Id);
            Assert.Equal(
                new[] { "mod.chip", "mod.tray" },
                Assert.Single(host.States()).Surfaces);
            // undeclared chip id refused by name
            Assert.Contains("mod.undeclared",
                LogText);
            Assert.Contains("refused", LogText);

            // mirror disagreement: gen 2 renames the
            // tray title in code only; refused,
            // gen 1 keeps serving
            Stage(_modulesDir, "2.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir, "surfaces.txt"),
                    "mod.chip|status-chip|fixture " +
                    "chip|trailing|10|test-ping\n" +
                    "mod.tray|tray-item|renamed " +
                    "tray||120|test-ping\n"),
                contractVersion: 20, surfaces: mirror);
            var reload = host.Reload("test.mod");
            Assert.False(reload.Ok);
            Assert.Contains("disagrees",
                reload.Error);
            snap = host.SurfacesSnapshot();
            Assert.Equal(1,
                Assert.Single(snap.Chips)
                    .Generation);

            // code-only declaration on a pre-v20
            // contract refuses by name
            Stage(_modulesDir, "3.0.0", Knobs,
                contractVersion: 19);
            reload = host.Reload("test.mod");
            Assert.False(reload.Ok);
            Assert.Contains("contract",
                reload.Error);
            Assert.Equal(1, Assert.Single(
                host.SurfacesSnapshot().Chips)
                .Generation);

            // clean gen 4 swap flips surfaces;
            // drain-all withdraws chip + tray
            Stage(_modulesDir, "4.0.0", Knobs,
                contractVersion: 20, surfaces: mirror);
            reload = host.Reload("test.mod");
            Assert.True(reload.Ok, reload.Error);
            Assert.NotEqual(1, Assert.Single(
                host.SurfacesSnapshot().Chips)
                .Generation);
            host.DrainAll();
            snap = host.SurfacesSnapshot();
            Assert.Empty(snap.Chips);
            Assert.Empty(snap.TrayItems);
        }

        // la.broker host contract (contract v19): a
        // module provides/wants in Initialize, the
        // shell consumes through its own session,
        // matches flip at cutover, drain withdraws
        // and the consumer is told.
        [Fact]
        public void BrokerCapabilitySwapAndDrain()
        {
            Stage(_bundledDir, "1.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir, "broker.txt"),
                    ""), contractVersion: 19);
            var host = NewHost();
            var deliveries =
                new List<BrokerDelivery>();
            host.ShellBrokerSession().Consume(
                new BrokerConsumeDescriptor
                {
                    Capability = "test.echo",
                    Kind = BrokerNeedKind.Want,
                    ExpectedMethods = new[]
                    {
                        new BrokerMethodDescriptor
                        {
                            Name = "echo",
                            Kind = BrokerMethodKind
                                .Sync,
                            InputType =
                                typeof(string),
                            OutputType =
                                typeof(string),
                        },
                    },
                    Receivers = new[]
                    {
                        new BrokerReceiverMethod
                        {
                            Name = "on-delivery",
                            Kinds =
                                BrokerDeliveryKinds
                                    .All,
                            Handler = deliveries.Add,
                        },
                    },
                });
            // dark want before the provider loads
            Assert.Equal(BrokerMatchState.Absent,
                deliveries.Last().State);
            var results = host.LoadAll();
            Assert.True(results[0].Ok,
                results[0].Error);
            Assert.Equal(BrokerDeliveryKind.Matched,
                deliveries.Last().Kind);
            Assert.Equal("test.mod",
                deliveries.Last().ProviderModuleId);
            Assert.Equal("echo v1.0.0:cat",
                host.ShellBrokerSession().Invoke(
                    "test.echo", "echo", "cat")
                    .Value);
            var state = Assert.Single(host.States());
            Assert.Contains(state.Capabilities,
                line => line.Contains(
                    "provides test.echo"));
            Assert.Contains(state.Capabilities,
                line => line.Contains(
                    "wants test.absent"));
            Assert.Contains(
                "fixture broker delivery Withdrawn",
                LogText);

            // swap: match flips to gen 2 whole
            Stage(_modulesDir, "2.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir, "broker.txt"),
                    ""), contractVersion: 19);
            var reload = host.Reload("test.mod");
            Assert.True(reload.Ok, reload.Error);
            Assert.Equal(BrokerDeliveryKind.Changed,
                deliveries.Last().Kind);
            Assert.Equal("echo v2.0.0:cat",
                host.ShellBrokerSession().Invoke(
                    "test.echo", "echo", "cat")
                    .Value);

            // shutdown drain withdraws the provider;
            // the shell want goes dark, call absent
            host.DrainAll();
            Assert.Equal(
                BrokerDeliveryKind.Withdrawn,
                deliveries.Last().Kind);
            Assert.Equal(BrokerCallOutcome.Absent,
                host.ShellBrokerSession().Invoke(
                    "test.echo", "echo", "cat")
                    .Outcome);
        }

        // a need declared refuse-load refuses the
        // generation at cutover by name, running
        // generation kept; once a provider is
        // active the same generation loads.
        [Fact]
        public void BrokerRefuseLoadKeepsRunning()
        {
            Stage(_bundledDir, "1.0.0",
                contractVersion: 19);
            var host = NewHost();
            Assert.True(host.LoadAll()[0].Ok);
            Stage(_modulesDir, "2.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir,
                        "broker-refuse.txt"), ""),
                contractVersion: 19);
            var refused = host.Reload("test.mod");
            Assert.False(refused.Ok);
            Assert.Contains("unmet need",
                refused.Error);
            Assert.Contains("test.absent",
                refused.Error);
            Assert.Contains("refuse-load",
                refused.Error);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));

            host.ShellBrokerSession().Provide(
                new BrokerProvideDescriptor
                {
                    Capability = "test.absent",
                    Version = 1,
                    Methods = new[]
                    {
                        new BrokerProviderMethod
                        {
                            Descriptor =
                                new BrokerMethodDescriptor
                                {
                                    Name = "ping",
                                    Kind =
                                        BrokerMethodKind
                                            .Sync,
                                    OutputType =
                                        typeof(string),
                                },
                            Sync = _ => "pong",
                        },
                    },
                });
            var reload = host.Reload("test.mod");
            Assert.True(reload.Ok, reload.Error);
            Assert.Equal("pong v2.0.0 count 2",
                Ping(host));
        }

        [Fact]
        public void LegacyCommandIdNeedsDeclaration()
        {
            Stage(_bundledDir, "1.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir, "legacy.txt"), ""));
            var refused = NewHost().LoadAll();
            Assert.Single(refused);
            Assert.False(refused[0].Ok);
            Assert.Contains("hub.legacy",
                refused[0].Error);

            var host = NewHost(legacyIds: true);
            var results = host.LoadAll();
            Assert.Single(results);
            Assert.True(results[0].Ok, results[0].Error);
            Assert.Equal(2,
                Assert.Single(host.States())
                    .CommandCount);
            host.DrainAll();
            // explicit LegacyId declaration (v21)
            // needs no host legacy list
            Stage(_bundledDir, "1.0.0", dir =>
            {
                File.WriteAllText(
                    Path.Combine(dir, "legacy.txt"),
                    "");
                File.WriteAllText(
                    Path.Combine(dir,
                        "legacy-flag.txt"), "");
            });
            var flagged = NewHost().LoadAll();
            Assert.Single(flagged);
            Assert.True(flagged[0].Ok,
                flagged[0].Error);
        }

        [Fact]
        public void LoadActivateAndDispatch()
        {
            Stage(_bundledDir, "1.0.0");
            var host = NewHost();
            var results = host.LoadAll();
            Assert.Single(results);
            Assert.True(results[0].Ok, results[0].Error);
            Assert.Equal("bundled", results[0].Source);
            Assert.Equal("pong v1.0.0 count 1", Ping(host));
            var state = Assert.Single(host.States());
            Assert.Equal("active", state.State);
            Assert.Equal(1, state.Generation);
            Assert.Equal(1, state.CommandCount);
            // commands fold into the one registry
            var registry = CommandRegistry
                .DefaultWithModules(
                    CommandRegistry.FlattenModuleSets(
                        host.CommandSets));
            Assert.Contains(registry.Commands,
                c => c.Id == "test.ping");
            host.DrainAll();
        }

        // hold-bind edge variants route to press
        // command owner with full variant action
        // (la.logos logos-hold-release/-esc/-enter shape);
        // unknown action routes nowhere
        [Fact]
        public void TryExecuteHoldEdgeVariants()
        {
            Stage(_bundledDir, "1.0.0");
            var host = NewHost();
            Assert.True(host.LoadAll()[0].Ok);
            Assert.True(host.TryExecute(
                "test-ping-release",
                out var released, out var e1), e1);
            Assert.Equal("released v1.0.0", released);
            Assert.True(host.TryExecute(
                "test-ping-esc",
                out var escaped, out var e2), e2);
            Assert.Equal("escaped v1.0.0", escaped);
            Assert.True(host.TryExecute(
                "test-ping-enter",
                out var entered, out var e3), e3);
            Assert.Equal("entered v1.0.0", entered);
            Assert.False(host.TryExecute(
                "nope-hold-release",
                out _, out _));
            // la.logia dispatch entries: handled +
            // unresolved resolutions log kind=dispatch
            // lines the daemon sink ingests
            Assert.Contains(
                "dispatch action=test-ping-release " +
                "owner=test.mod handler=test.mod/gen1 " +
                "outcome=handled", LogText);
            Assert.Contains(
                "dispatch action=nope-hold-release " +
                "owner=none handler=none " +
                "outcome=unresolved", LogText);
            host.DrainAll();
        }

        [Fact]
        public void ReloadHandsSnapshotAcrossGenerations()
        {
            Stage(_modulesDir, "1.0.0");
            var host = NewHost();
            Assert.True(host.LoadInitial("test.mod").Ok);
            Assert.Equal("pong v1.0.0 count 1", Ping(host));
            Assert.Equal("pong v1.0.0 count 2", Ping(host));
            var reloaded = host.Reload("test.mod");
            Assert.True(reloaded.Ok, reloaded.Error);
            Assert.Equal(2, reloaded.Generation);
            // snapshot carried the counter across
            Assert.Equal("pong v1.0.0 count 3", Ping(host));
            Assert.Contains("fixture restored count 2",
                LogText);
            host.DrainAll();
        }

        [Fact]
        public void CutoverReplacesCommandsAtomically()
        {
            Stage(_modulesDir, "1.0.0");
            var host = NewHost();
            Assert.True(host.LoadInitial("test.mod").Ok);
            var before = host.CommandSets;
            Assert.Single(before["test.mod"]);

            Stage(_modulesDir, "2.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir, "extra.txt"), "1"));
            var reloaded = host.Reload("test.mod");
            Assert.True(reloaded.Ok, reloaded.Error);
            // old snapshot untouched (immutable swap)
            Assert.Single(before["test.mod"]);
            var after = host.CommandSets;
            Assert.Equal(2, after["test.mod"].Count);
            var registry = CommandRegistry
                .DefaultWithModules(
                    CommandRegistry.FlattenModuleSets(
                        after));
            Assert.Equal(1, registry.Commands.Count(
                c => c.Id == "test.ping"));
            Assert.Equal(1, registry.Commands.Count(
                c => c.Id == "test.extra"));
            // duplicate composition is a build-time throw,
            // never a half-swapped palette
            Assert.Throws<InvalidOperationException>(() =>
                CommandRegistry.DefaultWithModules(
                    CommandRegistry.FlattenModuleSets(after)
                        .Concat(CommandRegistry
                            .FlattenModuleSets(after))));
            host.DrainAll();
        }

        [Fact]
        public void HashMismatchRefusedOldKept()
        {
            Stage(_modulesDir, "1.0.0");
            var host = NewHost();
            Assert.True(host.LoadInitial("test.mod").Ok);
            Stage(_modulesDir, "2.0.0",
                shaOverride: new string('0', 64));
            var refused = host.Reload("test.mod");
            Assert.False(refused.Ok);
            Assert.Contains("sha256 mismatch",
                refused.Error);
            // running generation untouched
            Assert.Equal("pong v1.0.0 count 1", Ping(host));
            var state = Assert.Single(host.States());
            Assert.Equal("active", state.State);
            Assert.Contains("sha256 mismatch",
                state.LastError);
            host.DrainAll();
        }

        [Fact]
        public void ContractRefusalManifestAndModule()
        {
            Stage(_modulesDir, "1.0.0");
            var host = NewHost();
            Assert.True(host.LoadInitial("test.mod").Ok);
            // manifest declares an unsupported contract
            Stage(_modulesDir, "2.0.0",
                contractVersion: 99);
            var refused = host.Reload("test.mod");
            Assert.False(refused.Ok);
            Assert.Contains("contract version 99",
                refused.Error);
            Assert.Equal("pong v1.0.0 count 1", Ping(host));
            // manifest lies, module reports 99
            Stage(_modulesDir, "2.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir, "contract.txt"),
                    "99"));
            refused = host.Reload("test.mod");
            Assert.False(refused.Ok);
            Assert.Contains("contract version 99",
                refused.Error);
            Assert.Equal("pong v1.0.0 count 2", Ping(host));
            host.DrainAll();
        }

        [Fact]
        public void RollbackLoadsLastGood()
        {
            Stage(_modulesDir, "1.0.0");
            var host = NewHost();
            Assert.True(host.LoadInitial("test.mod").Ok);
            Assert.Equal("pong v1.0.0 count 1", Ping(host));
            Stage(_modulesDir, "2.0.0");
            Assert.True(host.Reload("test.mod").Ok);
            Assert.Equal("pong v2.0.0 count 2", Ping(host));
            var state = Assert.Single(host.States());
            Assert.Equal("1.0.0", state.LastGoodVersion);
            var back = host.Rollback("test.mod");
            Assert.True(back.Ok, back.Error);
            Assert.True(back.RolledBack);
            Assert.Equal("1.0.0", back.Version);
            Assert.Equal("last-good", back.Source);
            // snapshot still hands across rollback
            Assert.Equal("pong v1.0.0 count 3", Ping(host));
            host.DrainAll();
        }

        [Fact]
        public void ActivateFailureRollsBack()
        {
            Stage(_modulesDir, "1.0.0");
            var host = NewHost();
            Assert.True(host.LoadInitial("test.mod").Ok);
            Assert.Equal("pong v1.0.0 count 1", Ping(host));
            Stage(_modulesDir, "2.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir, "fail-activate.txt"),
                    "1"));
            var result = host.Reload("test.mod");
            // activate threw after drain: stashed v1
            // reloads as the rollback generation
            Assert.True(result.Ok, result.Error);
            Assert.True(result.RolledBack);
            Assert.Equal("1.0.0", result.Version);
            Assert.Contains("activate failed",
                result.Error);
            Assert.Equal("pong v1.0.0 count 2", Ping(host));
            host.DrainAll();
        }

        [Fact]
        public void UnloadVerifiedByWeakrefDeath()
        {
            Stage(_modulesDir, "1.0.0");
            var host = NewHost();
            Assert.True(host.LoadInitial("test.mod").Ok);
            Assert.True(host.Reload("test.mod").Ok);
            // background verify: gen 1 context must die,
            // no zombie named
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline &&
                   !LogText.Contains(
                       "gen 1 unloaded (weakref dead)"))
                Thread.Sleep(100);
            Assert.Contains("gen 1 unloaded (weakref dead)",
                LogText);
            var state = Assert.Single(host.States());
            Assert.Empty(state.ZombieGenerations);
            host.DrainAll();
        }

        [Fact]
        public void InitialLoadFallsBackToBundled()
        {
            // modules_dir artifact is corrupt (hash),
            // bundled is good: fallback loads, refusal
            // named in log
            Stage(_modulesDir, "2.0.0",
                shaOverride: new string('f', 64));
            Stage(_bundledDir, "1.0.0");
            var host = NewHost();
            var result = host.LoadInitial("test.mod");
            Assert.True(result.Ok, result.Error);
            Assert.Equal("bundled", result.Source);
            Assert.Contains("sha256 mismatch", LogText);
            Assert.Equal("pong v1.0.0 count 1", Ping(host));
            host.DrainAll();
        }

        [Fact]
        public void InitialLoadFallsThroughToPendingStaged()
        {
            // dec 28 2026 la.prompt: installed tree +
            // last-good both contract 7, below the v21
            // extraction floor; fresh build staged
            // beside them with a pending marker.
            // initial load must fall through to the
            // staged tree instead of declaring failed
            // (and toasting) before the pending swap
            // recovered it in the same boot.
            var staged = Stage(_modulesDir, "3.0.0");
            var stagedDir = Path.Combine(_modulesDir,
                "test.mod.staged-3");
            Directory.Move(staged, stagedDir);
            Stage(_modulesDir, "2.0.0",
                contractVersion: 99);
            var marker = new PendingModuleSwap
            {
                ModuleId = "test.mod",
                Build = 3,
                Snapshot = 535,
                Version = "3.0.0",
                StagedDir = "test.mod.staged-3",
            };
            File.WriteAllText(Path.Combine(_modulesDir,
                PendingModuleSwap.MarkerName("test.mod")),
                marker.ToJson());
            var host = NewHost();
            var result = host.LoadInitial("test.mod");
            Assert.True(result.Ok, result.Error);
            Assert.Equal("feed-staged", result.Source);
            Assert.Contains("contract version 99",
                LogText);
            Assert.Equal("pong v3.0.0 count 1",
                Ping(host));
            host.DrainAll();
        }

        [Fact]
        public void InitialLoadContractRefusalFallsToBundled()
        {
            // floor refusal in modules_dir is a
            // candidate refusal, not a module failure:
            // bundled generation loads.
            Stage(_modulesDir, "2.0.0",
                contractVersion: 99);
            Stage(_bundledDir, "1.0.0");
            var host = NewHost();
            var result = host.LoadInitial("test.mod");
            Assert.True(result.Ok, result.Error);
            Assert.Equal("bundled", result.Source);
            Assert.Contains("contract version 99",
                LogText);
            host.DrainAll();
        }

        [Fact]
        public void ReloadFromStagedDirSwapsAndSourceIsFree()
        {
            // component feed seam: staged tree beside the
            // install swaps in via ReloadFrom; the running
            // generation loads from its private copy, so
            // the staged source can be promoted/deleted
            // while it runs.
            Stage(_modulesDir, "1.0.0");
            var host = NewHost();
            Assert.True(host.LoadInitial("test.mod").Ok);
            Assert.Equal("pong v1.0.0 count 1", Ping(host));

            var stagedRoot = Path.Combine(_root, "staged");
            var staged = Stage(stagedRoot, "2.0.0");
            var result = host.ReloadFrom("test.mod",
                staged, "feed-staged");
            Assert.True(result.Ok, result.Error);
            Assert.Equal("feed-staged", result.Source);
            Assert.Equal("pong v2.0.0 count 2", Ping(host));

            // source tree free: delete it under the
            // running generation, dispatch still works
            Directory.Delete(staged, recursive: true);
            Assert.Equal("pong v2.0.0 count 3", Ping(host));

            // refused staged artifact keeps the runner
            var bad = Stage(stagedRoot, "3.0.0",
                shaOverride: new string('e', 64));
            var refused = host.ReloadFrom("test.mod",
                bad, "feed-staged");
            Assert.False(refused.Ok);
            Assert.Contains("sha256", refused.Error);
            Assert.Equal("pong v2.0.0 count 4", Ping(host));
            host.DrainAll();
        }

        [Fact]
        public void StagedFeedDirIsNotACandidate()
        {
            // oz bug dec 19 2026: modules/la.pet.staged-272
            // (feed staging tree, manifest id la.pet) was
            // scanned as a module candidate, refused by
            // directory name, and toasted failed-to-load
            // while the pending swap then loaded the pet
            // fine. staged trees are pending swaps, never
            // candidates; no failed state, no toast path.
            Stage(_modulesDir, "1.0.0");
            var staged = Path.Combine(_modulesDir,
                "test.mod.staged-272");
            Directory.CreateDirectory(staged);
            foreach (var f in Directory.EnumerateFiles(
                         Path.Combine(_modulesDir,
                             "test.mod")))
                File.Copy(f, Path.Combine(staged,
                    Path.GetFileName(f)));
            // foreign tree: manifest names another module
            var foreign = Path.Combine(_modulesDir,
                "other.mod");
            Directory.CreateDirectory(foreign);
            foreach (var f in Directory.EnumerateFiles(
                         Path.Combine(_modulesDir,
                             "test.mod")))
                File.Copy(f, Path.Combine(foreign,
                    Path.GetFileName(f)));

            var host = NewHost();
            Assert.Equal(new[] { "test.mod" },
                host.DiscoverIds());
            var results = host.LoadAll();
            var only = Assert.Single(results);
            Assert.True(only.Ok, only.Error);
            Assert.DoesNotContain(host.States(),
                st => st.State == "failed");
            Assert.Contains("skipping other.mod", LogText);
            Assert.Equal("pong v1.0.0 count 1", Ping(host));
            host.DrainAll();
        }


        [Fact]
        public void SharedAssemblyIdentityPinned()
        {
            // dec 19 2026 entry bug: per-artifact
            // -p:Version leaked into contracts/core, the
            // module recorded refs 0.3.9 against a shell
            // that loaded 0.1.208, and a present entry
            // type reported "not found". shared assembly
            // identity is pinned at/below installed
            // shells; stamps ride informational only.
            Assert.Equal(new Version(0, 1, 0, 0),
                typeof(ICasuModule).Assembly
                    .GetName().Version);
            Assert.Equal(new Version(0, 1, 0, 0),
                typeof(ModuleHost).Assembly
                    .GetName().Version);
        }

        [Fact]
        public void BadEntryTypeNamedAndFallbackRecovers()
        {
            // staged artifact with a bogus entry type,
            // nothing running: ReloadFrom recovers on
            // the bundled fallback, RolledBack set, the
            // staged refusal named in Error (caller
            // keeps staged tree + marker).
            Stage(_bundledDir, "1.0.0");
            var stagedRoot = Path.Combine(_root,
                "staged");
            var bad = Stage(stagedRoot, "2.0.0",
                entryType: "TestModule.NoSuchType");
            var host = NewHost();
            var result = host.ReloadFrom("test.mod",
                bad, "feed-staged");
            Assert.True(result.Ok, result.Error);
            Assert.True(result.RolledBack);
            Assert.Equal("bundled", result.Source);
            Assert.Contains("NoSuchType", result.Error);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));
            var state = Assert.Single(host.States());
            Assert.Equal("active", state.State);
            host.DrainAll();
        }

        [Fact]
        public void ReloadWhenDownWalksCandidates()
        {
            // module.reload recovery: broken modules_dir
            // drop, good bundled -- reload with nothing
            // running walks candidates instead of dying
            // on the first refusal.
            Stage(_modulesDir, "2.0.0",
                entryType: "TestModule.NoSuchType");
            Stage(_bundledDir, "1.0.0");
            var host = NewHost();
            var result = host.Reload("test.mod");
            Assert.True(result.Ok, result.Error);
            Assert.Equal("bundled", result.Source);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));
            host.DrainAll();
        }

        [Fact]
        public void StashCurrentRecoversInitialLoad()
        {
            // gen1 runs + stashes current; a broken drop
            // lands in modules_dir; next shell (new host)
            // initial load recovers the stash-current
            // artifact instead of staying failed.
            Stage(_modulesDir, "1.0.0");
            var host = NewHost();
            Assert.True(
                host.LoadInitial("test.mod").Ok);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));
            host.DrainAll();

            Stage(_modulesDir, "2.0.0",
                entryType: "TestModule.NoSuchType");
            var host2 = NewHost();
            var result = host2.LoadInitial("test.mod");
            Assert.True(result.Ok, result.Error);
            Assert.Equal("stash-current", result.Source);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host2));
            host2.DrainAll();
        }

        [Fact]
        public void OverlapHostsShareModulesDir()
        {
            // overlap handoff: two shells, same modules
            // dir, both generation 1 of the same
            // artifact. generation dirs are unique per
            // process+attempt, so the second load does
            // not copy over the first shell's mapped dll.
            Stage(_modulesDir, "1.0.0");
            var host1 = NewHost();
            var host2 = NewHost();
            Assert.True(
                host1.LoadInitial("test.mod").Ok);
            var second = host2.LoadInitial("test.mod");
            Assert.True(second.Ok, second.Error);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host1));
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host2));
            host1.DrainAll();
            host2.DrainAll();
        }


        // ---- declared dependencies (contract v16) ----

        private sealed class FakeSidecarProcess :
            ISidecarProcess
        {
            private static int _nextPid = 4100;
            public int Pid { get; } =
                Interlocked.Increment(ref _nextPid);
            public bool HasExited { get; private set; }
            public int? ExitCode { get; private set; }
            public bool StopRequested { get; private set; }
            public bool Killed { get; private set; }
            public bool HonourEof { get; set; } = true;
            public event Action? Exited;

            public void Exit(int code)
            {
                if (HasExited) return;
                HasExited = true;
                ExitCode = code;
                Exited?.Invoke();
            }

            public void RequestStop()
            {
                StopRequested = true;
                if (HonourEof) Exit(0);
            }

            public bool WaitForExit(TimeSpan timeout) =>
                HasExited;

            public void KillTree()
            {
                Killed = true;
                Exit(-9);
            }

            public void Dispose() { }
        }

        private sealed class FakeSidecarLauncher :
            ISidecarLauncher
        {
            public List<FakeSidecarProcess> Processes =
                new List<FakeSidecarProcess>();
            public List<string> StartedDirs =
                new List<string>();
            public List<string[]> StartedArgs =
                new List<string[]>();
            public int FailStarts;
            public bool HonourEof = true;
            public Action<string>? StderrLine;

            public ISidecarProcess Start(
                ModuleDependencyDescriptor dependency,
                string moduleId, int generation,
                string artifactDir,
                Action<string> stderrLine)
            {
                StderrLine = stderrLine;
                if (FailStarts > 0)
                {
                    FailStarts--;
                    throw new InvalidOperationException(
                        "fake launch failure");
                }
                var process = new FakeSidecarProcess
                {
                    HonourEof = HonourEof,
                };
                lock (Processes)
                {
                    Processes.Add(process);
                    StartedDirs.Add(artifactDir);
                    StartedArgs.Add(
                        dependency.Args);
                }
                return process;
            }
        }

        private static ModuleDependencyDescriptor Brain(
            string sha, bool required = true,
            string restart = "on-failure",
            int maxRestarts = 5) =>
            new ModuleDependencyDescriptor
            {
                Id = "brain",
                Executable = "brain.exe",
                Sha256 = sha,
                Args = new[] { "--port", "47841" },
                Required = required,
                Restart = restart,
                MaxRestarts = maxRestarts,
                RestartWindowSeconds = 60,
                BackoffMs = 0,
                StopTimeoutMs = 100,
            };

        // stage test.mod v<version> declaring brain;
        // sidecar bytes + deps.txt knob + manifest
        // all agree unless shaOverride lies.
        private void StageWithBrain(string root,
            string version,
            ModuleDependencyDescriptor brain,
            bool writeSidecar = true,
            bool writeKnob = true)
        {
            Stage(root, version, dir =>
            {
                if (writeSidecar)
                    File.WriteAllText(
                        Path.Combine(dir, "brain.exe"),
                        "fake brain bytes");
                if (writeKnob)
                    File.WriteAllText(
                        Path.Combine(dir, "deps.txt"),
                        string.Join("|", brain.Id,
                            brain.Executable, brain.Sha256,
                            brain.Required ? "1" : "0",
                            brain.Restart,
                            brain.MaxRestarts,
                            brain.RestartWindowSeconds,
                            brain.BackoffMs,
                            brain.StopTimeoutMs,
                            string.Join(",", brain.Args)));
            }, contractVersion: 16,
                deps: new List<
                    ModuleDependencyDescriptor>
                    { brain });
        }

        private static string BrainSha() =>
            ModuleManifest.Sha256OfFile(
                WriteTempBrain());

        private static string WriteTempBrain()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "casu-fake-brain-" +
                Guid.NewGuid().ToString("N") + ".exe");
            File.WriteAllText(path, "fake brain bytes");
            return path;
        }

        private static void WaitFor(
            Func<bool> condition, string what)
        {
            var deadline = DateTime.UtcNow +
                TimeSpan.FromSeconds(10);
            while (!condition())
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException(
                        "waiting for " + what);
                Thread.Sleep(10);
            }
        }

        [Fact]
        public void DependencyStartsBeforeActivateAndStopsOnDrain()
        {
            var launcher = new FakeSidecarLauncher();
            var host = NewHost(launcher: launcher,
                dependencyDelay: _ =>
                    Task.CompletedTask);
            StageWithBrain(_modulesDir, "1.0.0",
                Brain(BrainSha()));
            var result = host.LoadInitial("test.mod");
            Assert.True(result.Ok, result.Error);
            Assert.Contains(
                "fixture dep brain at activate: running",
                LogText);
            var state = Assert.Single(host.States());
            var dep = Assert.Single(state.Dependencies);
            Assert.Equal("running", dep.State);
            Assert.True(dep.Pid > 0);
            Assert.Contains("deps[brain running",
                state.Describe());
            var process = Assert.Single(
                launcher.Processes);
            host.DrainAll();
            Assert.True(process.StopRequested);
            Assert.False(process.Killed);
            Assert.True(process.HasExited);
        }

        [Fact]
        public void DependencyCrashRestartsUntilCap()
        {
            var launcher = new FakeSidecarLauncher();
            var host = NewHost(launcher: launcher,
                dependencyDelay: _ =>
                    Task.CompletedTask);
            StageWithBrain(_modulesDir, "1.0.0",
                Brain(BrainSha(), maxRestarts: 2));
            Assert.True(host.LoadInitial("test.mod").Ok);
            for (int crash = 0; crash < 3; crash++)
            {
                FakeSidecarProcess current;
                lock (launcher.Processes)
                    current = launcher.Processes[
                        launcher.Processes.Count - 1];
                current.Exit(1);
                if (crash < 2)
                    WaitFor(() =>
                    {
                        lock (launcher.Processes)
                            return launcher.Processes
                                .Count == crash + 2;
                    }, "restart " + (crash + 1));
            }
            WaitFor(() =>
                host.States()[0].Dependencies[0].State ==
                    "failed", "crash-loop cap");
            var dep = host.States()[0].Dependencies[0];
            Assert.Equal(2, dep.Restarts);
            Assert.Contains("crash-loop cap",
                dep.LastError);
            lock (launcher.Processes)
                Assert.Equal(3, launcher.Processes.Count);
            host.DrainAll();
        }

        [Fact]
        public void RequiredDependencyFailureRollsBackSwap()
        {
            var launcher = new FakeSidecarLauncher();
            var host = NewHost(launcher: launcher,
                dependencyDelay: _ =>
                    Task.CompletedTask);
            Stage(_modulesDir, "1.0.0");
            Assert.True(host.LoadInitial("test.mod").Ok);
            // v2 declares brain with a lying hash:
            // manifest + code agree, bytes do not
            StageWithBrain(_modulesDir, "2.0.0",
                Brain(new string('b', 64)));
            var result = host.Reload("test.mod");
            // required sidecar refused: swap rolls
            // back to stashed v1, error names why
            Assert.True(result.Ok, result.Error);
            Assert.True(result.RolledBack);
            Assert.Equal("1.0.0", result.Version);
            Assert.Contains("sha256", result.Error);
            Assert.Contains("required dependency",
                result.Error);
            // old generation back, pinging
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));
            lock (launcher.Processes)
                Assert.Empty(launcher.Processes);
            host.DrainAll();
        }

        [Fact]
        public void OptionalDependencyFailureDegrades()
        {
            var launcher = new FakeSidecarLauncher();
            var host = NewHost(launcher: launcher,
                dependencyDelay: _ =>
                    Task.CompletedTask);
            StageWithBrain(_modulesDir, "1.0.0",
                Brain(BrainSha(), required: false),
                writeSidecar: false);
            var result = host.LoadInitial("test.mod");
            Assert.True(result.Ok, result.Error);
            var dep = Assert.Single(
                host.States()[0].Dependencies);
            Assert.Equal("failed", dep.State);
            Assert.Contains("missing", dep.LastError);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));
            host.DrainAll();
        }

        [Fact]
        public void ReloadKillsOldSidecarStartsNew()
        {
            var launcher = new FakeSidecarLauncher();
            var host = NewHost(launcher: launcher,
                dependencyDelay: _ =>
                    Task.CompletedTask);
            StageWithBrain(_modulesDir, "1.0.0",
                Brain(BrainSha()));
            Assert.True(host.LoadInitial("test.mod").Ok);
            StageWithBrain(_modulesDir, "2.0.0",
                Brain(BrainSha()));
            Assert.True(host.Reload("test.mod").Ok);
            lock (launcher.Processes)
            {
                Assert.Equal(2, launcher.Processes.Count);
                Assert.True(launcher.Processes[0]
                    .StopRequested);
                Assert.True(launcher.Processes[0]
                    .HasExited);
                Assert.False(launcher.Processes[1]
                    .HasExited);
            }
            host.DrainAll();
            lock (launcher.Processes)
                Assert.True(launcher.Processes[1]
                    .StopRequested);
        }

        [Fact]
        public void DependencyDeclarationDisagreementRefused()
        {
            var launcher = new FakeSidecarLauncher();
            var host = NewHost(launcher: launcher);
            // manifest declares brain, code does not
            StageWithBrain(_modulesDir, "1.0.0",
                Brain(BrainSha()), writeKnob: false);
            var result = host.LoadInitial("test.mod");
            Assert.False(result.Ok);
            Assert.Contains("must agree", result.Error);
            lock (launcher.Processes)
                Assert.Empty(launcher.Processes);
        }

        [Fact]
        public void DependencyManifestValidation()
        {
            var manifest = new ModuleManifest
            {
                Id = "la.logos", Version = "1.0.0",
                ContractVersion = 16,
                Assembly = "CasuDeck.LaLogos.dll",
                Sha256 = new string('a', 64),
                Dependencies =
                    new List<ModuleDependencyDescriptor>
                    {
                        Brain(new string('c', 64)),
                    },
            };
            Assert.True(ModuleManifest.TryParse(
                manifest.ToJson(), _root,
                "module.json", out var parsed,
                out var error), error);
            var dep = Assert.Single(
                parsed!.Dependencies);
            Assert.Equal("brain", dep.Id);
            Assert.Equal(
                new[] { "--port", "47841" }, dep.Args);
            Assert.True(dep.Required);
            // below contract 16: refused by name
            manifest.ContractVersion = 15;
            Assert.False(ModuleManifest.TryParse(
                manifest.ToJson(), _root,
                "module.json", out _, out error));
            Assert.Contains("contract_version 15",
                error);
            // path escape in executable: refused
            manifest.ContractVersion = 16;
            manifest.Dependencies[0].Executable =
                "../evil.exe";
            Assert.False(ModuleManifest.TryParse(
                manifest.ToJson(), _root,
                "module.json", out _, out error));
            Assert.Contains("plain file name", error);
            // unhashed sidecar: refused
            manifest.Dependencies[0].Executable =
                "brain.exe";
            manifest.Dependencies[0].Sha256 = "";
            Assert.False(ModuleManifest.TryParse(
                manifest.ToJson(), _root,
                "module.json", out _, out error));
            Assert.Contains("sha256", error);
        }

        [Fact]
        public void DependencyStopKillsTreeWhenEofIgnored()
        {
            var launcher = new FakeSidecarLauncher
            {
                HonourEof = false,
            };
            var host = NewHost(launcher: launcher,
                dependencyDelay: _ =>
                    Task.CompletedTask);
            StageWithBrain(_modulesDir, "1.0.0",
                Brain(BrainSha()));
            Assert.True(host.LoadInitial("test.mod").Ok);
            host.DrainAll();
            var process = Assert.Single(
                launcher.Processes);
            Assert.True(process.StopRequested);
            Assert.True(process.Killed);
        }

        [Fact]
        public void CaptureSuspendBroadcastsToModules()
        {
            var host = NewHost();
            Stage(_modulesDir, "1.0.0");
            Assert.True(host.LoadInitial("test.mod").Ok);
            Assert.False(host.KeybindCaptureSuspended);
            host.NotifyKeybindCaptureSuspendChanged(
                true);
            Assert.True(host.KeybindCaptureSuspended);
            Assert.Contains(
                "fixture capture suspended=True",
                LogText);
            host.NotifyKeybindCaptureSuspendChanged(
                false);
            Assert.Contains(
                "fixture capture suspended=False",
                LogText);
            host.DrainAll();
        }

        [Fact]
        public void DependencyIniPlaceholderArgsResolve()
        {
            var launcher = new FakeSidecarLauncher();
            var host = new ModuleHost(
                new ModuleHost.Options
                {
                    ModulesDir = _modulesDir,
                    BundledDir = _bundledDir,
                    Log = WriteLog,
                    ContextFactory = info =>
                        new FakeContext(this, info),
                    DependencyLauncher = launcher,
                    DependencyDelay = _ =>
                        Task.CompletedTask,
                    DependencyIniValue =
                        (section, key) =>
                            section == "logos" &&
                            key == "model_dir"
                                ? "D:\\models"
                                : null,
                });
            _hostRef = host;
            var brain = Brain(BrainSha());
            brain.Args = new[]
            {
                "-model-dir",
                "{ini:logos.model_dir}",
                "-python",
                "{ini:logos.python=python}",
            };
            StageWithBrain(_modulesDir, "1.0.0",
                brain);
            var result = host.LoadInitial("test.mod");
            Assert.True(result.Ok, result.Error);
            var args = Assert.Single(
                launcher.StartedArgs);
            Assert.Equal(
                new[]
                {
                    "-model-dir", "D:\\models",
                    "-python", "python",
                }, args);
            host.DrainAll();
        }

        [Fact]
        public void ManifestValidation()
        {
            Assert.False(ModuleManifest.TryParse(
                "{\"schema\":\"nope\"}", _root,
                "module.json", out _, out var error));
            Assert.Contains("schema", error);
            Assert.False(ModuleManifest.TryParse(
                new ModuleManifest
                {
                    Id = "Bad Id", Version = "1",
                    ContractVersion = 1,
                    Assembly = "X.dll",
                    Sha256 = new string('a', 64),
                }.ToJson(), _root, "module.json",
                out _, out error));
            Assert.Contains("id", error);
            Assert.False(ModuleManifest.TryParse(
                new ModuleManifest
                {
                    Id = "ok.mod", Version = "1",
                    ContractVersion = 1,
                    Assembly = "../evil.dll",
                    Sha256 = new string('a', 64),
                }.ToJson(), _root, "module.json",
                out _, out error));
            Assert.Contains("assembly", error);
            Assert.False(ModuleManifest.TryParse(
                new ModuleManifest
                {
                    Id = "ok.mod", Version = "1",
                    ContractVersion = 1,
                    Assembly = "X.dll", Sha256 = "",
                }.ToJson(), _root, "module.json",
                out _, out error));
            Assert.Contains("sha256", error);
        }

        [Fact]
        public void ShellStateModulesRoundTrip()
        {
            var state = new ShellState
            {
                Version = "0.1.0+build.1.abc",
                Modules =
                {
                    new ShellState.ModuleStateEntry
                    {
                        Id = "la.pet", Version = "1.0.0",
                        Generation = 3, State = "active",
                        Source = "bundled",
                        ZombieGenerations = { 1 },
                        Dependencies =
                        {
                            new ShellState.DependencyEntry
                            {
                                Id = "brain",
                                State = "restarting",
                                Pid = 4242,
                                Restarts = 2,
                                LastExitCode = 1,
                                LastError = "exited 1",
                            },
                        },
                    },
                },
            };
            var parsed = ShellState.Parse(state.ToJson());
            Assert.NotNull(parsed);
            var module = Assert.Single(parsed!.Modules);
            Assert.Equal("la.pet", module.Id);
            Assert.Equal(3, module.Generation);
            Assert.Equal("active", module.State);
            Assert.Equal(new[] { 1 },
                module.ZombieGenerations);
            var dep = Assert.Single(
                module.Dependencies);
            Assert.Equal("brain", dep.Id);
            Assert.Equal("restarting", dep.State);
            Assert.Equal(4242, dep.Pid);
            Assert.Equal(2, dep.Restarts);
            Assert.Equal(1, dep.LastExitCode);
        }

        // ---- la.logia four-way kill test, shell legs ----

        // throw in a module command: trapped at the
        // host boundary, error named to the caller
        // (shell toasts it), structured
        // module.command-error + dispatch error
        // entries tagged with the module, generation
        // degraded by name but still active, and the
        // neighbouring command still answers (no
        // neighbour damage). a handled command
        // clears the degradation.
        [Fact]
        public void KillModuleCommandThrowDegrades()
        {
            Stage(_modulesDir, "1.0.0", dir =>
                File.WriteAllText(
                    Path.Combine(dir, "throw.txt"), ""));
            var host = NewHost(
                captureStructured: true);
            Assert.True(host.LoadInitial("test.mod").Ok);
            Assert.True(host.TryExecute("test-throw",
                out _, out var error));
            Assert.Contains("test.mod", error);
            Assert.Contains("fixture command boom",
                error);
            var state = Assert.Single(host.States());
            Assert.Equal("active", state.State);
            Assert.Contains("command test-throw failed",
                state.LastError);
            Assert.Contains("fixture command boom",
                state.Describe());
            lock (_logGate)
            {
                var entry = Assert.Single(_structured,
                    e => e.Kind ==
                        "module.command-error");
                Assert.Equal("error", entry.Level);
                Assert.Equal("test.mod", entry.Module);
                Assert.Equal("test-throw",
                    entry.Fields["action"]);
                Assert.Contains("fixture command boom",
                    (string)entry.Fields[
                        "exception_message"]!);
                Assert.Contains(_structured,
                    e => e.Kind == "dispatch" &&
                        e.Level == "error" &&
                        e.Module == "test.mod");
            }
            // neighbour command unharmed; success
            // clears the degradation
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));
            Assert.Equal("",
                Assert.Single(host.States()).LastError);
            host.DrainAll();
        }

        // kill -9 a sidecar (exit -9, no graceful
        // stop): error-level sidecar.exit entry
        // tagged module + dependency + exit_code,
        // last stderr attached, supervision restarts
        // it, module commands keep answering.
        [Fact]
        public void KillSidecarExitEntryAndRestart()
        {
            var launcher = new FakeSidecarLauncher();
            var host = NewHost(launcher: launcher,
                dependencyDelay: _ =>
                    Task.CompletedTask,
                captureStructured: true);
            StageWithBrain(_modulesDir, "1.0.0",
                Brain(BrainSha()));
            Assert.True(host.LoadInitial("test.mod").Ok);
            launcher.StderrLine?.Invoke(
                "brain last words before the kill");
            FakeSidecarProcess killed;
            lock (launcher.Processes)
                killed = launcher.Processes[0];
            killed.Exit(-9);
            WaitFor(() =>
            {
                lock (launcher.Processes)
                    return launcher.Processes.Count == 2;
            }, "sidecar restart after kill");
            lock (_logGate)
            {
                var entry = Assert.Single(_structured,
                    e => e.Kind == "sidecar.exit");
                Assert.Equal("error", entry.Level);
                Assert.Equal("test.mod", entry.Module);
                Assert.Equal("sidecar",
                    entry.Fields["component"]);
                Assert.Equal("brain",
                    entry.Fields["dependency"]);
                Assert.Equal(-9,
                    entry.Fields["exit_code"]);
                Assert.Equal(true,
                    entry.Fields["restarting"]);
                Assert.Contains(
                    "brain last words before the kill",
                    (string)entry.Fields[
                        "last_stderr"]!);
            }
            var dep = Assert.Single(
                host.States()[0].Dependencies);
            Assert.Equal(-9, dep.LastExitCode);
            Assert.Equal(1, dep.Restarts);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));
            host.DrainAll();
        }

        // sidecar death with restart policy never:
        // still an error entry, state failed by name,
        // no restart, module itself stays up.
        [Fact]
        public void KillSidecarNoRestartStillEntry()
        {
            var launcher = new FakeSidecarLauncher();
            var host = NewHost(launcher: launcher,
                dependencyDelay: _ =>
                    Task.CompletedTask,
                captureStructured: true);
            StageWithBrain(_modulesDir, "1.0.0",
                Brain(BrainSha(), restart: "never"));
            Assert.True(host.LoadInitial("test.mod").Ok);
            FakeSidecarProcess killed;
            lock (launcher.Processes)
                killed = launcher.Processes[0];
            killed.Exit(-9);
            var dep = Assert.Single(
                host.States()[0].Dependencies);
            Assert.Equal("failed", dep.State);
            Assert.Equal(-9, dep.LastExitCode);
            lock (_logGate)
            {
                var entry = Assert.Single(_structured,
                    e => e.Kind == "sidecar.exit");
                Assert.Equal("error", entry.Level);
                Assert.Equal(false,
                    entry.Fields["restarting"]);
            }
            lock (launcher.Processes)
                Assert.Single(launcher.Processes);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));
            host.DrainAll();
        }

        // clean exit 0 while the generation is active
        // is not a requested stop (drain sets stopping
        // first): the overlap-handoff orphan -- new
        // shell's brain bind-conflicts with the old
        // shell's brain, exits 0, on-failure read it
        // as silent "stopped", old shell then drained
        // and killed the old brain. on-failure now
        // restarts a clean exit like a crash, bounded
        // by the same cap; cap exhaustion is the named
        // failed state + fatal entry, never silent
        // stopped.
        [Fact]
        public void CleanExitWhileActiveRestartsUntilCap()
        {
            var launcher = new FakeSidecarLauncher();
            var host = NewHost(launcher: launcher,
                dependencyDelay: _ =>
                    Task.CompletedTask,
                captureStructured: true);
            StageWithBrain(_modulesDir, "1.0.0",
                Brain(BrainSha(), maxRestarts: 1));
            Assert.True(host.LoadInitial("test.mod").Ok);
            FakeSidecarProcess first;
            lock (launcher.Processes)
                first = launcher.Processes[0];
            first.Exit(0);
            WaitFor(() =>
            {
                lock (launcher.Processes)
                    return launcher.Processes.Count == 2;
            }, "clean-exit restart");
            var dep = Assert.Single(
                host.States()[0].Dependencies);
            Assert.Equal(0, dep.LastExitCode);
            Assert.Equal(1, dep.Restarts);
            Assert.NotEqual("stopped", dep.State);
            lock (_logGate)
            {
                var entry = Assert.Single(_structured,
                    e => e.Kind == "sidecar.exit");
                Assert.Equal(true,
                    entry.Fields["restarting"]);
                Assert.Equal(true,
                    entry.Fields["clean_exit"]);
                Assert.Contains("clean exit",
                    entry.Message);
            }
            // second clean exit inside the window hits
            // the cap: named failed + fatal, no loop
            FakeSidecarProcess second;
            lock (launcher.Processes)
                second = launcher.Processes[1];
            second.Exit(0);
            WaitFor(() =>
                host.States()[0].Dependencies[0].State ==
                    "failed", "clean-exit cap");
            dep = host.States()[0].Dependencies[0];
            Assert.Contains("clean exit", dep.LastError);
            Assert.Contains("crash-loop cap",
                dep.LastError);
            lock (_logGate)
            {
                var entry = Assert.Single(_structured,
                    e => e.Kind == "sidecar.crash-loop");
                Assert.Equal("fatal", entry.Level);
            }
            lock (launcher.Processes)
                Assert.Equal(2, launcher.Processes.Count);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));
            host.DrainAll();
        }

        // restart policy never + clean exit: still not
        // silent stopped -- named failed state and an
        // error entry, module itself stays up.
        [Fact]
        public void CleanExitNeverPolicyNamedFailed()
        {
            var launcher = new FakeSidecarLauncher();
            var host = NewHost(launcher: launcher,
                dependencyDelay: _ =>
                    Task.CompletedTask,
                captureStructured: true);
            StageWithBrain(_modulesDir, "1.0.0",
                Brain(BrainSha(), restart: "never"));
            Assert.True(host.LoadInitial("test.mod").Ok);
            FakeSidecarProcess first;
            lock (launcher.Processes)
                first = launcher.Processes[0];
            first.Exit(0);
            var dep = Assert.Single(
                host.States()[0].Dependencies);
            Assert.Equal("failed", dep.State);
            Assert.Equal(0, dep.LastExitCode);
            Assert.Contains("clean exit", dep.LastError);
            Assert.Contains("never", dep.LastError);
            lock (_logGate)
            {
                var entry = Assert.Single(_structured,
                    e => e.Kind == "sidecar.exit");
                Assert.Equal("error", entry.Level);
                Assert.Equal(false,
                    entry.Fields["restarting"]);
                Assert.Equal(true,
                    entry.Fields["clean_exit"]);
            }
            lock (launcher.Processes)
                Assert.Single(launcher.Processes);
            Assert.Equal("pong v1.0.0 count 1",
                Ping(host));
            host.DrainAll();
        }
    }
}
