using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CasuDeck.Contracts;
using CasuDeck.LaPrompt;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.prompt extraction (oz dec 20 17:55 cst
    // continue extractions): entry resolves from
    // the manifest name, contracts v7, prompt
    // group owner prompt with historical
    // hub.prompt id, settings rows are the
    // [prompt] group, assembly references
    // contracts + core only, loose xaml embedded
    // never baml. window tests pin manifest
    // render + autofocus seam, dispatch through
    // the host seam with provenance/title intact
    // (harness agent, never tacitus), draft kept
    // on failure / cleared on answer, history
    // handoff shape, and drain cancelling a
    // dispatch + dropping the manifest
    // subscription.
    public sealed class PromptModuleTests
    {
        [Fact]
        public void ManifestEntryTypeResolves()
        {
            var assembly = typeof(PromptModule)
                .Assembly;
            Assert.Equal("CasuDeck.LaPrompt",
                assembly.GetName().Name);
            var entry = assembly.GetType(
                "CasuDeck.LaPrompt.PromptModule",
                throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV7CommandsSettings()
        {
            var module = new PromptModule();
            Assert.Equal("la.prompt", module.Id);
            Assert.Equal(21, module.ContractVersion);
            Assert.Equal(26, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(1, out _));
            Assert.True(ContractVersion
                .IsCompatible(6, out _));
            Assert.False(ContractVersion
                .IsCompatible(26, out var error));
            Assert.Contains("25", error);
            Assert.StartsWith("0.1.", module.Version);
            Assert.DoesNotContain("snapshot",
                module.Version);
            var command = Assert.Single(module.Commands);
            Assert.Equal("hub.prompt", command.Id);
            Assert.Equal("prompt", command.Module);
            Assert.Equal("prompt", command.Action);
            Assert.Equal("prompt", command.Title);
            Assert.Equal(13, module.SettingsRows.Count);
            Assert.All(module.SettingsRows, row =>
            {
                Assert.Equal("prompt", row.Section);
                Assert.Equal("prompt", row.Group);
            });
            Assert.Contains(module.SettingsRows,
                r => r.Key == "endpoint");
            Assert.Contains(module.SettingsRows,
                r => r.Key == "carry_context_default");
        }

        [Fact]
        public void SharedReferencesPinnedNoShell()
        {
            var refs = typeof(PromptModule).Assembly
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
            var resources = typeof(PromptModule)
                .Assembly.GetManifestResourceNames();
            Assert.Contains(
                "CasuDeck.LaPrompt.PromptWindow.xaml",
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
            var module = new PromptModule();
            module.Drain();
            var ex = Assert.Throws<
                InvalidOperationException>(
                () => module.ExecuteCommand("prompt"));
            Assert.Contains("la.prompt", ex.Message);
        }

        [Fact]
        public void SnapshotIncompatibleFreshStart()
        {
            var module = new PromptModule();
            module.RestoreSnapshot("{\"v\":99}");
            module.RestoreSnapshot("not json");
            module.RestoreSnapshot(null);
            var snapshot = module.CaptureSnapshot();
            Assert.NotNull(snapshot);
            Assert.Contains("\"open\":false", snapshot);
        }

        [Fact]
        public void WindowRendersManifestAndDispatches()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var window = new PromptWindow(host,
                    () => { });
                try
                {
                    window.Show();
                    // manifest surface rendered:
                    // heading + prompt field + idle
                    // status naming the route
                    var texts = Texts(window);
                    Assert.Contains("prompt", texts);
                    Assert.Contains(texts, t =>
                        t.Contains("343-harness"));
                    Assert.Contains(texts, t =>
                        t.Contains(
                            "prompt text leaves"));
                    var box = FieldBox(window);
                    box.Text = "hello harness";
                    // dispatch via the seam (the
                    // ctrl+enter path is manifest
                    // onSubmit -> prompt-dispatch)
                    InvokeDispatch(window);
                    PumpUntil(() =>
                        host.Dispatches.Count == 1 &&
                        window.ReplyVisible);
                    Assert.Equal("hello harness",
                        host.Dispatches[0].Prompt);
                    Assert.Null(
                        host.Dispatches[0].CarriedPrompt);
                    // provenance + title intact,
                    // harness agent never tacitus
                    Assert.Equal(
                        "harness agent · test-model",
                        window.ReplyTitleText);
                    Assert.Contains("test-provider",
                        window.Provenance);
                    Assert.Equal("a reply",
                        window.ReplyBody);
                    Assert.Equal("hello harness",
                        window.LastPrompt);
                    // answered clears the draft
                    Assert.Equal("", FieldBox(window).Text);
                    // carry on: next dispatch carries
                    // the previous exchange
                    var carry = (CheckBox)window
                        .FindName("CarryToggle");
                    carry.IsChecked = true;
                    FieldBox(window).Text = "again";
                    InvokeDispatch(window);
                    PumpUntil(() =>
                        host.Dispatches.Count == 2 &&
                        !window.Sending);
                    Assert.Equal("hello harness",
                        host.Dispatches[1].CarriedPrompt);
                    Assert.Equal("a reply",
                        host.Dispatches[1].CarriedReply);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void WindowFailureKeepsDraftNamesKind()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost
                {
                    Result = new PromptDispatchResult
                    {
                        Status = "failed",
                        ErrorKind = "harness_unavailable",
                        ErrorDetail = "route down",
                        Title = "harness agent · " +
                            "model unknown",
                        Provenance =
                            "provider unknown",
                        LatencyMs = 1200,
                        OutboxAppended = true,
                    },
                };
                var window = new PromptWindow(host,
                    () => { });
                try
                {
                    window.Show();
                    FieldBox(window).Text = "keep me";
                    InvokeDispatch(window);
                    PumpUntil(() =>
                        window.ReplyVisible &&
                        !window.Sending);
                    Assert.Equal("dispatch failed",
                        window.ReplyTitleText);
                    Assert.Contains(
                        "harness_unavailable",
                        window.ReplyBody);
                    Assert.Contains("queued to outbox",
                        window.StatusLine);
                    // failed keeps the draft for retry
                    Assert.Equal("keep me",
                        FieldBox(window).Text);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void DrainCancelsDispatchDropsManifestSub()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost
                {
                    HangDispatch = true,
                };
                var window = new PromptWindow(host,
                    () => { });
                window.Show();
                FieldBox(window).Text = "slow";
                InvokeDispatch(window);
                PumpUntil(() =>
                    host.Dispatches.Count == 1);
                Assert.True(window.Sending);
                window.DrainWindow();
                PumpUntil(() => host.CancelObserved);
                Assert.True(host.ManifestSubDisposed);
            });
        }

        [Fact]
        public void ModuleSnapshotCarriesDraftHistoryPinned()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new PromptModule();
                module.Initialize(host);
                module.Activate();
                module.ExecuteCommand("prompt");
                var window = host.RegisteredWindow;
                Assert.NotNull(window);
                FieldBox(window!).Text = "draft text";
                window!.RestoreHistory(
                    "old prompt", "old reply",
                    "harness agent · m",
                    "provider · m", "old reply",
                    true, true, "answered in 1.0s");
                var snapshot = module.CaptureSnapshot();
                Assert.NotNull(snapshot);
                Assert.Contains("\"open\":true",
                    snapshot);
                Assert.Contains("draft text", snapshot);
                Assert.Contains("old reply", snapshot);
                Assert.Contains("\"pinned\":true",
                    snapshot);
                // logs never carry draft/history
                Assert.All(host.Logs, log =>
                {
                    Assert.DoesNotContain(
                        "draft text", log);
                    Assert.DoesNotContain(
                        "old reply", log);
                });
                module.Drain();
                // restore into a fresh generation:
                // reopening is Activate's job, the
                // snapshot parse must not throw and
                // must not log the draft
                var next = new PromptModule();
                var host2 = new FakeHost();
                next.Initialize(host2);
                next.RestoreSnapshot(snapshot);
                Assert.All(host2.Logs, log =>
                    Assert.DoesNotContain(
                        "draft text", log));
                next.Drain();
            });
        }

        private static TextBox FieldBox(
            PromptWindow window)
        {
            TextBox? found = null;
            void Walk(DependencyObject node)
            {
                if (found != null) return;
                if (node is TextBox box &&
                    box.Name != "ReplyText")
                {
                    found = box;
                    return;
                }
                foreach (var child in
                         LogicalTreeHelper
                             .GetChildren(node))
                    if (child is DependencyObject dep)
                        Walk(dep);
            }
            Walk(window);
            return found ?? throw new
                InvalidOperationException(
                    "prompt field not rendered");
        }

        private static List<string> Texts(
            PromptWindow window)
        {
            var found = new List<string>();
            void Walk(DependencyObject node)
            {
                if (node is TextBlock block)
                    found.Add(block.Text);
                foreach (var child in
                         LogicalTreeHelper
                             .GetChildren(node))
                    if (child is DependencyObject dep)
                        Walk(dep);
            }
            Walk(window);
            return found;
        }

        private static void InvokeDispatch(
            PromptWindow window)
        {
            var dispatch = typeof(PromptWindow)
                .GetMethod("Dispatch",
                    System.Reflection.BindingFlags
                        .Instance |
                    System.Reflection.BindingFlags
                        .NonPublic);
            Assert.NotNull(dispatch);
            dispatch!.Invoke(window, null);
        }

        private static void PumpUntil(
            Func<bool> condition)
        {
            var deadline = DateTime.UtcNow
                .AddSeconds(10);
            while (!condition())
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException(
                        "condition not met in 10s");
                var frame = new System.Windows
                    .Threading.DispatcherFrame();
                System.Windows.Threading.Dispatcher
                    .CurrentDispatcher.BeginInvoke(
                        System.Windows.Threading
                            .DispatcherPriority.Background,
                        new Action(() =>
                            frame.Continue = false));
                System.Windows.Threading.Dispatcher
                    .PushFrame(frame);
            }
        }

        private sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.prompt";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => "";
            public List<string> Logs { get; } =
                new List<string>();
            public List<(string Prompt,
                string? CarriedPrompt,
                string? CarriedReply)> Dispatches
                { get; } = new List<(string, string?,
                    string?)>();
            public PromptDispatchResult Result
            { get; set; } = new PromptDispatchResult
            {
                Status = "answered",
                Reply = "a reply",
                Title = "harness agent · test-model",
                Provenance =
                    "test-provider · test-model",
                LatencyMs = 500,
            };
            public bool HangDispatch { get; set; }
            public bool CancelObserved
            { get; private set; }
            public bool ManifestSubDisposed
            { get; private set; }
            public PromptWindow? RegisteredWindow
            { get; private set; }
            private bool _pinned = true;
            private readonly ManifestSlot _slot;

            public FakeHost()
            {
                var parsed = ManifestParser.Parse(
                    BundledManifests.PromptJson(),
                    "embedded",
                    CommandRegistry.ManifestActions,
                    CommandRegistry
                        .ReservedCommandIds);
                Assert.True(parsed.Ok);
                _slot = new ManifestSlot(
                    parsed.Manifest!);
            }

            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) =>
                Logs.Add(message);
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
                    window as PromptWindow;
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

            public PromptConfigSnapshot
                GetPromptConfig() =>
                new PromptConfigSnapshot
                {
                    DispatchEnabled = true,
                    EndpointHost =
                        "api.casuconsulto.click",
                    Pack = "medium",
                    Tier = "public",
                    RoutingClass = "decision",
                    LocalFirst = true,
                    EditorMode = "readline",
                };

            public PromptManifestSnapshot
                GetPromptManifest() =>
                new PromptManifestSnapshot
                {
                    Manifest = _slot.Current,
                    State = _slot.State,
                    SourceLabel =
                        "manifest: embedded",
                    LastError = _slot.LastError,
                    Ok = true,
                };

            public IDisposable
                SubscribePromptManifest(
                    Action<PromptManifestSnapshot>
                        onChanged) =>
                new FlagDisposable(() =>
                    ManifestSubDisposed = true);

            public async Task<PromptDispatchResult>
                DispatchPromptAsync(string prompt,
                    string? carriedPrompt,
                    string? carriedReply,
                    Action<string>? phase,
                    CancellationToken cancel)
            {
                Dispatches.Add((prompt,
                    carriedPrompt, carriedReply));
                phase?.Invoke("dispatching");
                if (HangDispatch)
                {
                    try
                    {
                        await Task.Delay(
                            Timeout.Infinite, cancel);
                    }
                    catch (OperationCanceledException)
                    {
                        CancelObserved = true;
                        return new
                            PromptDispatchResult
                        {
                            Status = "cancelled",
                            Prompt = prompt,
                            ErrorKind = "cancelled",
                        };
                    }
                }
                Result.Prompt = prompt;
                return Result;
            }

            public void DispatchCommand(string action)
                { }
            public void AttachWindowDrag(object window)
                { }
            public Task<string> RunVimShellAsync(
                string shell, string command) =>
                Task.FromResult("");
            public void FocusTransientWindow(
                object window, object? box,
                string label, bool log) { }
            public void FocusTransientWindow(
                object window, object? box,
                string label, bool log,
                bool preserveCaret) { }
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

            private sealed class FlagDisposable :
                IDisposable
            {
                private readonly Action _onDispose;
                public FlagDisposable(Action onDispose)
                    => _onDispose = onDispose;
                public void Dispose() => _onDispose();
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
