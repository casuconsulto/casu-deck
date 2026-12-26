using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CasuDeck.Contracts;
using CasuDeck.LaLay;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.lay entry (oz dec 25 2026 spec, contract
    // v17 host-contract slice): entry contract,
    // command ownership, settings rows, snapshot
    // subscription tracking, honest not-yet-window
    // dispatch, tenant validation, drain leaves
    // tenants untouched (subscription only).
    public sealed class LayModuleTests
    {
        private sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.lay";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir =>
                System.IO.Path.GetTempPath();
            public List<string> Logs { get; } =
                new List<string>();
            public List<OverlayElementSnapshot>
                Elements { get; } =
                new List<OverlayElementSnapshot>();
            public Action<IReadOnlyList<
                OverlayElementSnapshot>>? Subscriber
                { get; private set; }
            public bool Unsubscribed { get; private set; }

            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) =>
                Logs.Add(message);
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
                    onFullscreenChanged = null) =>
                throw new NotSupportedException();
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
            public IReadOnlyList<OverlayElementSnapshot>
                GetOverlayElements() => Elements;
            public IDisposable SubscribeOverlayElements(
                Action<IReadOnlyList<
                    OverlayElementSnapshot>>
                    onChanged)
            {
                Subscriber = onChanged;
                return new Unsub(this);
            }
            public void ShowInfo(string message) { }
            public void ShowError(string message) { }

            private sealed class Noop : IDisposable
            {
                public void Dispose() { }
            }
            private sealed class Unsub : IDisposable
            {
                private readonly FakeHost _host;
                public Unsub(FakeHost host) =>
                    _host = host;
                public void Dispose() =>
                    _host.Unsubscribed = true;
            }
        }

        private static OverlayElementSnapshot Entry(
            string tenant, string id) =>
            new OverlayElementSnapshot
            {
                TenantModuleId = tenant,
                Generation = 1,
                Element = new OverlayElementDescriptor
                {
                    Id = id,
                    Title = id,
                    CreateSurface = () => new object(),
                },
            };

        [Fact]
        public void EntryContract()
        {
            using var module = new LayModule();
            Assert.Equal("la.lay", module.Id);
            Assert.Equal(17, module.ContractVersion);
            Assert.Equal(
                ContractVersion.Current,
                module.ContractVersion);
            Assert.Equal(
                new[]
                {
                    "lay.toggle", "lay.next-tenant",
                    "lay.prev-tenant",
                },
                module.Commands.Select(c => c.Id)
                    .ToArray());
            Assert.All(module.Commands, c =>
                Assert.Equal("lay", c.Module));
            Assert.Contains(module.SettingsRows,
                r => r.Section == "lay" &&
                    r.Key == "default_opacity");
        }

        [Fact]
        public void TracksSnapshotAndDispatchesHonestly()
        {
            var host = new FakeHost();
            host.Elements.Add(Entry("la.irc",
                "irc.full"));
            using var module = new LayModule();
            module.Initialize(host);
            module.Activate();
            Assert.Single(module.Elements);
            Assert.NotNull(host.Subscriber);
            // tenant joins: subscription updates
            // membership with zero la.lay changes
            host.Subscriber!(new[]
            {
                Entry("la.irc", "irc.full"),
                Entry("la.fake", "fake.full"),
            });
            Assert.Equal(2, module.Elements.Count);
            // window not built yet: named, not silent
            var ex = Assert.Throws<
                InvalidOperationException>(() =>
                module.ExecuteCommand("lay-toggle"));
            Assert.Contains("not built yet",
                ex.Message);
            ex = Assert.Throws<
                InvalidOperationException>(() =>
                module.ExecuteCommand(
                    "lay-tenant:la.fake"));
            Assert.Contains("registered and tracked",
                ex.Message);
            Assert.Equal("la.fake",
                module.LastTenant);
            // unknown tenant named
            ex = Assert.Throws<
                InvalidOperationException>(() =>
                module.ExecuteCommand(
                    "lay-tenant:la.nope"));
            Assert.Contains("no registered overlay",
                ex.Message);
            // snapshot handoff carries last tenant
            var snapshot = module.CaptureSnapshot();
            using var next = new LayModule();
            next.RestoreSnapshot(snapshot);
            Assert.Equal("la.fake", next.LastTenant);
            // drain drops subscription only
            module.Drain();
            Assert.True(host.Unsubscribed);
            Assert.Throws<InvalidOperationException>(
                () => module.ExecuteCommand(
                    "lay-toggle"));
        }
    }
}
