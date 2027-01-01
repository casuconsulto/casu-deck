using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CasuDeck.Contracts;
using CasuDeck.LaToasts;
using Laplaya.Core.Hub;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.toasts extraction (oz dec 20 23:55 cst
    // process toasts, final in sequence): entry
    // contract v14, command/row ownership, no
    // baml, stack cap/eviction with approval/
    // proposal never evicted, per-kind durations
    // + persistent default, aggregate dwelling,
    // click dispatch by route, visible-target
    // report, snapshot handoff (pending toasts
    // survive a generation swap, drain never
    // settles), pre-activate queue, drag
    // threshold, host staged-artifact first
    // install (la.themes lesson).
    [Collection("declared-commands")]
    public sealed class ToastsModuleTests
    {
        private static ToastRaiseRequest Raise(
            string title, string route, string kind,
            string token = "", string aggregate = "") =>
            new ToastRaiseRequest
            {
                Title = title,
                Body = "body " + title,
                Route = route,
                Kind = kind,
                ClickToken = token,
                AggregateKey = aggregate,
            };

        [Fact]
        public void ManifestEntryResolves()
        {
            var entry = typeof(ToastsModule).Assembly
                .GetType("CasuDeck.LaToasts.ToastsModule",
                    throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV14CommandsRows()
        {
            var module = new ToastsModule();
            Assert.Equal("la.toasts", module.Id);
            Assert.Equal(21, module.ContractVersion);
            Assert.Equal(25, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(13, out _));
            Assert.False(ContractVersion
                .IsCompatible(26, out var error));
            Assert.Contains("25", error);
            Assert.StartsWith("0.1.", module.Version);
            Assert.DoesNotContain("snapshot",
                module.Version);
            var cmd = Assert.Single(module.Commands);
            Assert.Equal("hub.toasts.dismiss-all",
                cmd.Id);
            Assert.Equal("toasts", cmd.Module);
            Assert.Equal("toasts-dismiss-all",
                cmd.Action);
            Assert.Equal(
                new[]
                {
                    "balloon_clickable_secs",
                    "balloon_throttle_secs",
                    "toast_approval_secs",
                    "toast_error_secs",
                    "toast_info_secs",
                    "toast_max_secs",
                    "toast_queue_fullscreen",
                    "toast_irc_secs",
                    "toast_proposal_secs",
                    "toast_screenshot_secs",
                    "toast_secs",
                    "toast_stack_max",
                }.OrderBy(k => k),
                module.SettingsRows
                    .Select(r => r.Key)
                    .OrderBy(k => k));
            Assert.All(module.SettingsRows, r =>
                Assert.Equal("hub", r.Section));
        }

        [Fact]
        public void ReferencesContractsCoreOnlyNoBaml()
        {
            var asm = typeof(ToastsModule).Assembly;
            var refs = asm.GetReferencedAssemblies()
                .Select(a => a.Name).ToList();
            Assert.Contains("CasuDeck.Contracts",
                refs);
            Assert.Contains("Laplaya.Core", refs);
            Assert.DoesNotContain("LaplayaWpf", refs);
            Assert.DoesNotContain(
                asm.GetManifestResourceNames(), r =>
                    r.EndsWith(".baml",
                        StringComparison
                            .OrdinalIgnoreCase));
        }

        // fullscreen/dnd gate (oz dec 25 2026):
        // non-urgent queues + parks, urgent shows,
        // flush on gate open, dismiss clears gated.
        [Fact]
        public void FullscreenGateQueuesAndFlushes()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost
                {
                    QueueFullscreen = true,
                };
                var module = new ToastsModule();
                var fullscreen = false;
                module.FullscreenProbeOverride =
                    () => fullscreen;
                module.NotificationStateOverride =
                    () => ToastGate
                        .QunsAcceptsNotifications;
                module.Initialize(host);
                module.Activate();
                module.Raise(Raise("i1", "info",
                    "info"));
                Assert.Equal(1, module.StackCount);
                // game starts: visible info parks
                fullscreen = true;
                module.GateTick();
                Assert.Equal(0, module.StackCount);
                Assert.Equal(1, module.GatedCount);
                // new non-urgent queues, approval
                // still shows over the game
                module.Raise(Raise("m", "irc:#a",
                    "irc", aggregate: "irc"));
                module.Raise(Raise("a1",
                    "approval:x9:queue", "approval"));
                Assert.Equal(2, module.GatedCount);
                Assert.Equal(1, module.StackCount);
                Assert.Equal(new[] { "x9" },
                    module.VisibleApprovalIds());
                // game ends: queue flushes
                fullscreen = false;
                module.GateTick();
                Assert.Equal(0, module.GatedCount);
                Assert.Equal(3, module.StackCount);
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void DndGateDismissClearsGated()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost
                {
                    QueueFullscreen = true,
                };
                var module = new ToastsModule();
                module.FullscreenProbeOverride =
                    () => false;
                module.NotificationStateOverride =
                    () => ToastGate.QunsQuietTime;
                module.Initialize(host);
                module.Activate();
                module.Raise(Raise("m", "irc:#a",
                    "irc", aggregate: "irc"));
                Assert.Equal(1, module.GatedCount);
                Assert.Equal(0, module.StackCount);
                module.DismissAggregate("irc");
                Assert.Equal(0, module.GatedCount);
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void StackCapEvictsInfoNeverApproval()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                host.Config.ToastStackMax = 3;
                var module = new ToastsModule();
                module.Initialize(host);
                module.Activate();
                module.Raise(Raise("a1",
                    "approval:x1:queue", "approval"));
                module.Raise(Raise("i1", "info",
                    "info"));
                module.Raise(Raise("i2", "info",
                    "info"));
                module.Raise(Raise("i3", "info",
                    "info"));
                Assert.Equal(3, module.StackCount);
                // approval survived eviction and is
                // the visible y/n/u target
                Assert.Equal(new[] { "x1" },
                    module.VisibleApprovalIds());
                Assert.Equal(new[] { "x1" },
                    host.LastVisible);
                Assert.Equal(3, host.LastStackCount);
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void DurationsPersistentApprovalExpiringInfo()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                host.Config.ToastSecs = 5;
                var module = new ToastsModule();
                module.Initialize(host);
                module.Activate();
                module.Raise(Raise("a",
                    "approval:x2:card", "approval"));
                module.Raise(Raise("i", "info",
                    "info"));
                var snapshot = module.CaptureSnapshot();
                Assert.Contains("\"remaining\":0",
                    snapshot);
                Assert.Contains("\"remaining\":5",
                    snapshot);
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void AggregateDwellsAsOne()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ToastsModule();
                module.Initialize(host);
                module.Activate();
                module.Raise(Raise("la.irc #a",
                    "irc:#a", "irc", aggregate: "irc"));
                module.Raise(Raise("la.irc #b",
                    "irc:#b", "irc", aggregate: "irc"));
                Assert.Equal(1, module.StackCount);
                Assert.Contains("\"count\":2",
                    module.CaptureSnapshot());
                module.DismissAggregate("irc");
                Assert.Equal(0, module.StackCount);
                Assert.Contains(host.Settled,
                    s => s.How == "irc-opened");
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void ClickDispatchesRouteExactlyOnce()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ToastsModule();
                module.Initialize(host);
                module.Activate();
                module.Raise(Raise("a",
                    "approval:x3:queue", "approval"));
                var window = host.Windows.Single();
                window.ActivateClick();
                window.ActivateClick();
                Assert.Equal(
                    new[] { ("approval:x3:queue", "") },
                    host.Clicks);
                Assert.Equal(0, module.StackCount);
                Assert.Empty(host.Settled);
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void SnapshotHandoffSurvivesSwap()
        {
            WpfTestHost.Run(() =>
            {
                var host1 = new FakeHost();
                var first = new ToastsModule();
                first.Initialize(host1);
                first.Activate();
                first.Raise(Raise("a",
                    "approval:x4:card", "approval",
                    token: "cb-1"));
                first.Raise(Raise("la.irc #a",
                    "irc:#a", "irc", aggregate: "irc"));
                var snapshot = first.CaptureSnapshot();
                first.Drain();
                first.Dispose();
                // drain never settles: click tokens
                // survive the swap shell-side
                Assert.Empty(host1.Settled);

                var host2 = new FakeHost();
                var second = new ToastsModule();
                second.Initialize(host2);
                second.RestoreSnapshot(snapshot);
                second.Activate();
                Assert.Equal(2, second.StackCount);
                Assert.Equal(new[] { "x4" },
                    second.VisibleApprovalIds());
                var approval = host2.Windows.First(
                    w => w.Title ==
                        "casu-deck notification");
                approval.ActivateClick();
                Assert.Contains(host2.Clicks,
                    c => c.Route ==
                        "approval:x4:card" &&
                        c.Token == "cb-1");
                second.Drain();
                second.Dispose();
            });
        }

        [Fact]
        public void PreActivateRaisesQueueAndFlush()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ToastsModule();
                module.Initialize(host);
                module.Raise(Raise("a",
                    "approval:x5:queue", "approval"));
                module.Raise(Raise("gone",
                    "approval:x6:queue", "approval"));
                module.DismissRoutePrefix(
                    "approval:x6:");
                Assert.Equal(1, module.QueuedCount);
                Assert.Equal(0, module.StackCount);
                module.Activate();
                Assert.Equal(1, module.StackCount);
                Assert.Equal(new[] { "x5" },
                    module.VisibleApprovalIds());
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void DismissAllCommandAndDrainedRefusal()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ToastsModule();
                module.Initialize(host);
                module.Activate();
                module.Raise(Raise("i", "info",
                    "info"));
                var message = module.ExecuteCommand(
                    "toasts-dismiss-all");
                Assert.Contains("dismissed 1",
                    message);
                Assert.Equal(0, module.StackCount);
                module.Drain();
                var ex = Assert.Throws<
                    InvalidOperationException>(() =>
                    module.ExecuteCommand(
                        "toasts-dismiss-all"));
                Assert.Contains("la.toasts",
                    ex.Message);
                module.Dispose();
            });
        }

        [Fact]
        public void DragThresholdAndHoverPause()
        {
            // core gesture math the window rides
            Assert.False(ToastDrag.ShouldDismiss(
                10, 380));
            Assert.True(ToastDrag.ShouldDismiss(
                300, 380));
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                host.Config.ToastSecs = 30;
                var module = new ToastsModule();
                module.Initialize(host);
                module.Activate();
                module.Raise(Raise("i", "info",
                    "info"));
                var window = host.Windows.Single();
                window.PauseExpiry();
                Assert.True(window.HoverPaused);
                Assert.True(window.RemainingSecs > 0);
                window.ResumeExpiry();
                Assert.False(window.HoverPaused);
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void IncompatibleSnapshotFreshStart()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ToastsModule();
                module.Initialize(host);
                module.RestoreSnapshot(
                    "{\"v\":99,\"toasts\":[]}");
                module.Activate();
                Assert.Equal(0, module.StackCount);
                Assert.Contains(host.Logs, l =>
                    l.Contains("incompatible"));
                module.Drain();
                module.Dispose();
            });
        }

        // device first-install path (la.themes
        // lesson): real artifact through the real
        // host must come up active, contract 14
        // against the shell's reserved/legacy sets
        [Fact]
        public void HostReloadFromStagedArtifactActivates()
        {
            WpfTestHost.Run(() =>
            {
                var root = Path.Combine(
                    Path.GetTempPath(),
                    "casu-toasts-host-" +
                    Guid.NewGuid().ToString("N"));
                var modulesDir = Path.Combine(
                    root, "modules");
                var staged = Path.Combine(root,
                    "la.toasts.staged-1");
                Directory.CreateDirectory(modulesDir);
                Directory.CreateDirectory(staged);
                try
                {
                    var dll = Path.Combine(staged,
                        "CasuDeck.LaToasts.dll");
                    File.Copy(
                        typeof(ToastsModule).Assembly
                            .Location, dll);
                    var manifest = new ModuleManifest
                    {
                        Id = "la.toasts",
                        Version =
                            new ToastsModule().Version,
                        Build = 1,
                        ContractVersion = 21,
                        Assembly =
                            "CasuDeck.LaToasts.dll",
                        EntryType =
                            "CasuDeck.LaToasts." +
                            "ToastsModule",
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
                        "la.toasts", staged);
                    Assert.True(result.Ok,
                        "staged la.toasts refused: " +
                        result.Error + " | " +
                        string.Join(" | ", logs));
                    var state = host.States()
                        .Single(m =>
                            m.Id == "la.toasts");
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
            public string ModuleId => "la.toasts";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => "";
            public List<string> Logs { get; } =
                new List<string>();
            public ToastsConfigSnapshot Config
                { get; set; } =
                new ToastsConfigSnapshot();
            public List<ToastWindow> Windows
                { get; } = new List<ToastWindow>();
            public List<(string Route, string Token)>
                Clicks { get; } =
                new List<(string, string)>();
            public List<(string Route, string Token,
                string How)> Settled { get; } =
                new List<(string, string, string)>();
            public IReadOnlyList<string> LastVisible
                { get; private set; } =
                Array.Empty<string>();
            public int LastStackCount
                { get; private set; }
            private bool _pinned;

            // gate off by default in tests: the ci
            // session's real notification state is
            // busy/quiet, which would queue every
            // info/irc toast under existing tests.
            // gate tests opt in + override probes.
            public bool QueueFullscreen;
            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) =>
                Logs.Add(message + ": " +
                    error?.Message);
            public string? GetIniValue(
                string section, string key) =>
                key == "toast_queue_fullscreen"
                    ? (QueueFullscreen
                        ? "true" : "false")
                    : null;
            public IReadOnlyDictionary<string,
                    string>
                GetIniSection(string section) =>
                new Dictionary<string, string>();
            public Task SetIniValuesAsync(
                IReadOnlyList<ModuleIniWrite> writes) =>
                Task.CompletedTask;
            public IModuleWindowHandle
                RegisterWindow(object window,
                    ModuleWindowDescriptor descriptor,
                    Action<bool>?
                        onFullscreenChanged = null)
            {
                _pinned = descriptor.DefaultPinned;
                Assert.True(descriptor.DefaultPinned);
                Assert.False(
                    descriptor.HideOnFullscreen);
                if (window is ToastWindow toast)
                    Windows.Add(toast);
                return new DeadHandle(descriptor.Key);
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

            public ToastsConfigSnapshot
                GetToastsConfig() => Config;

            public IDisposable SubscribeToasts(
                IToastSink sink) =>
                new NoopDisposable();

            public void DispatchToastClick(
                string route, string clickToken) =>
                Clicks.Add((route, clickToken));

            public void ReportToastState(
                IReadOnlyList<string>
                    visibleApprovalIds,
                int stackCount)
            {
                LastVisible = visibleApprovalIds;
                LastStackCount = stackCount;
            }

            public void ToastSettled(string route,
                string clickToken, string how) =>
                Settled.Add((route, clickToken, how));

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
