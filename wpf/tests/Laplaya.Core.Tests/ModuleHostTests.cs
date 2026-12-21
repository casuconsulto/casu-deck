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

        private ModuleHost NewHost(
            bool legacyIds = false) => new ModuleHost(
            new ModuleHost.Options
            {
                ModulesDir = _modulesDir,
                BundledDir = _bundledDir,
                UnloadTimeout = TimeSpan.FromSeconds(5),
                Log = WriteLog,
                ContextFactory = info =>
                    new FakeContext(this, info),
                ReservedCommandIds = () =>
                    CommandRegistry.ModuleReservedIds,
                ReservedActions = () =>
                    CommandRegistry.ModuleReservedActions,
                LegacyCommandIds = () => legacyIds
                    ? new[] { "hub.legacy" }
                    : Array.Empty<string>(),
            });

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
                "TestModule.FixtureModule")
        {
            var dir = Path.Combine(root, "test.mod");
            Directory.CreateDirectory(dir);
            foreach (var knob in new[]
                     {
                         "version.txt", "contract.txt",
                         "extra.txt", "fail-activate.txt",
                         "legacy.txt",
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
        }
    }
}
