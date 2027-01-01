using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CasuDeck.Contracts;
using CasuDeck.LaVault;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.vault notification module (contract v24,
    // oz dec 31 2026): entry contract, feed toast +
    // clear, dialog open, snapshot no-re-toast.
    // metadata only -- no input surface exists.
    public sealed class VaultModuleTests
    {
        private sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.vault";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir =>
                System.IO.Path.GetTempPath();
            public List<string> Logs { get; } =
                new List<string>();
            public List<(string Title, string Body,
                string Route, string Kind)> Toasts
            { get; } = new List<(string, string,
                string, string)>();
            public List<string> DismissedRoutes
            { get; } = new List<string>();
            public ModuleWindowDescriptor?
                WindowDescriptor { get; private set; }
            public Action<IReadOnlyList<object>, string>?
                FeedSink { get; private set; }

            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) =>
                Logs.Add(message + " " +
                    error?.Message);
            public string? GetIniValue(
                string section, string key) => null;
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
                WindowDescriptor = descriptor;
                return new FakeWindowHandle(
                    descriptor.Key);
            }
            public void RequestOptions(
                string focusGroup) { }
            public void RequestPalette(string mode) { }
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
            public IDisposable SubscribeVaultPrompts(
                Action<IReadOnlyList<object>, string>
                    onPrompts)
            {
                FeedSink = onPrompts;
                return new Noop();
            }
            public void ShowApprovalToast(string title,
                string body, string route, string kind)
                => Toasts.Add((title, body, route, kind));
            public void DismissApprovalToasts(
                string routePrefix)
                => DismissedRoutes.Add(routePrefix);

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
                public bool IsFullscreenHidden => false;
                public void SetPinned(bool pinned) { }
                public void Dispose() { }
            }
        }

        private static VaultPromptNotice Notice(
            int seq = 1, bool dismissed = false) =>
            new VaultPromptNotice
            {
                Id = "p1",
                Title = "porkbun",
                Purpose = "dns writes",
                Source = "fanout",
                IssuedAt = DateTimeOffset.Now,
                SurfaceSeq = seq,
                Dismissed = dismissed,
            };

        [Fact]
        public void EntryContract()
        {
            using var module = new VaultModule();
            Assert.Equal("la.vault", module.Id);
            Assert.Equal(24, module.ContractVersion);
            Assert.Equal(24, ContractVersion.Current);
            Assert.False(ContractVersion
                .IsCompatibleFor("la.vault", 23,
                    out var error));
            Assert.Contains("24", error);
            Assert.Equal(new[] { "vault.open" },
                module.Commands.Select(c => c.Id)
                    .ToArray());
            var row = Assert.Single(module.SettingsRows);
            Assert.Equal("vault", row.Section);
            Assert.Equal("identity_pubkey_spki_b64",
                row.Key);
        }

        [Fact]
        public void FeedToastsOnceAndClearDismisses()
        {
            var host = new FakeHost();
            using var module = new VaultModule();
            module.Initialize(host);
            module.Activate();
            Assert.NotNull(host.FeedSink);
            var feed = new List<object> { Notice() };
            host.FeedSink!(feed, "");
            var toast = Assert.Single(host.Toasts);
            Assert.Equal("vault:p1", toast.Route);
            Assert.Contains("porkbun", toast.Title);
            // convergence replay: no re-toast
            host.FeedSink!(feed, "");
            Assert.Single(host.Toasts);
            // snapshot carries toasted seq across swap
            var snapshot = module.CaptureSnapshot();
            using var next = new VaultModule();
            var host2 = new FakeHost();
            next.Initialize(host2);
            next.RestoreSnapshot(snapshot);
            next.Activate();
            host2.FeedSink!(feed, "");
            Assert.Empty(host2.Toasts);
            // clear (filled elsewhere): toast dismissed
            host.FeedSink!(
                new List<object>(), "");
            Assert.Contains("vault:p1",
                host.DismissedRoutes);
            module.Drain();
            next.Drain();
        }

        [Fact]
        public void OpenCommandRegistersDialog()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                using var module = new VaultModule();
                module.Initialize(host);
                module.Activate();
                host.FeedSink!(
                    new List<object> { Notice() },
                    "vault identity not pinned");
                Assert.Null(module.ExecuteCommand(
                    "vault-open:p1"));
                Assert.NotNull(host.WindowDescriptor);
                Assert.Equal("vault",
                    host.WindowDescriptor!.Key);
                Assert.Throws<InvalidOperationException>(
                    () => module.ExecuteCommand(
                        "vault-nope"));
                module.Drain();
            });
        }
    }
}
