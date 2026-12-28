using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CasuDeck.Contracts;
using CasuDeck.LaBroker;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.broker registry view (contract v19, oz
    // dec 27 2026 core-extraction spec): entry
    // contract, the proof provides registration
    // (broker.registry-view) through a real engine,
    // window open/toggle, and drain withdrawing the
    // registration.
    public sealed class BrokerModuleTests
    {
        private sealed class FakeHost :
            IModuleHostContext
        {
            private readonly BrokerEngine _engine =
                new BrokerEngine();
            public string ModuleId => "la.broker";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir =>
                System.IO.Path.GetTempPath();
            public List<string> Logs { get; } =
                new List<string>();
            public ModuleWindowDescriptor?
                WindowDescriptor { get; private set; }
            public IBrokerSession Broker =>
                _engine.SessionFor(ModuleId,
                    Generation);
            public BrokerEngine Engine => _engine;

            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) =>
                Logs.Add(message + " " +
                    error?.Message);
            public string? GetIniValue(
                string section, string key) => null;
            public IReadOnlyDictionary<string,
                    string>
                GetIniSection(string section) =>
                new Dictionary<string, string>();
            public Task SetIniValuesAsync(
                IReadOnlyList<ModuleIniWrite>
                    writes) => Task.CompletedTask;
            public IModuleWindowHandle RegisterWindow(
                object window,
                ModuleWindowDescriptor descriptor,
                Action<bool>?
                    onFullscreenChanged = null)
            {
                WindowDescriptor = descriptor;
                return new FakeWindowHandle(
                    descriptor.Key);
            }
            public void RequestOptions(
                string focusGroup) { }
            public void RequestPalette(string mode)
                { }
            public IDisposable SubscribeAudio(
                Action<AudioBandsFrame> onFrame) =>
                new Noop();
            public bool CeremonyActive => false;
            public IDisposable SubscribeKeycaps(
                Action<KeycapEvent> onKeycap,
                Action<bool> onCeremonyChanged) =>
                new Noop();
            public void ShowInfo(string message) { }
            public void ShowError(string message) { }

            private sealed class Noop : IDisposable
            {
                public void Dispose() { }
            }
            private sealed class FakeWindowHandle :
                IModuleWindowHandle
            {
                public FakeWindowHandle(string key) =>
                    Key = key;
                public string Key { get; }
                public bool IsFullscreenHidden =>
                    false;
                public void SetPinned(bool pinned) { }
                public void Dispose() { }
            }
        }

        [Fact]
        public void EntryContract()
        {
            using var module = new BrokerModule();
            Assert.Equal("la.broker", module.Id);
            Assert.Equal(22, module.ContractVersion);
            Assert.Equal(23, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(1, out _));
            Assert.False(ContractVersion
                .IsCompatible(24, out var error));
            Assert.Contains("23", error);
            Assert.Equal(new[] { "broker.open" },
                module.Commands.Select(c => c.Id)
                    .ToArray());
            Assert.All(module.Commands, c =>
                Assert.Equal("broker", c.Module));
            Assert.Empty(module.SettingsRows);
        }

        [Fact]
        public void ProvidesRegistryViewAndDrains()
        {
            var host = new FakeHost();
            using var module = new BrokerModule();
            module.Initialize(host);
            module.Activate();
            var graph = host.Engine.Graph();
            // registry view + upload.rules (step 4)
            Assert.Equal(2, graph.Capabilities.Count);
            var capability = graph.Capabilities
                .Single(c =>
                    c.Name == "broker.registry-view");
            Assert.Contains(graph.Capabilities,
                c => c.Name == "upload.rules");
            var provider = Assert.Single(
                capability.Providers);
            Assert.Equal("la.broker",
                provider.ModuleId);
            Assert.Contains(provider.Methods,
                m => m.Contains("open"));
            module.Drain();
            Assert.Empty(host.Engine.Graph()
                .Capabilities);
        }

        [Fact]
        public void OpenCommandRegistersWindow()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                using var module = new BrokerModule();
                module.Initialize(host);
                module.Activate();
                Assert.Null(module.ExecuteCommand(
                    "broker-open"));
                Assert.NotNull(host.WindowDescriptor);
                Assert.Equal("broker",
                    host.WindowDescriptor!.Key);
                // toggle hides; snapshot records it
                Assert.Null(module.ExecuteCommand(
                    "broker-open"));
                Assert.Contains("\"open\":false",
                    module.CaptureSnapshot());
                Assert.Throws<
                    InvalidOperationException>(() =>
                    module.ExecuteCommand(
                        "broker-nope"));
                module.Drain();
            });
        }
    }
}
