using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CasuDeck.Contracts;
using CasuDeck.LaCast;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.cast extraction (oz dec 20 17:55 cst
    // continue extractions): entry contract
    // v10, commands/settings ownership, no
    // baml, window toggle/verb dispatch over
    // the v10 seam, internal library/queue
    // routing, snapshot handoff with
    // association/mode, live layout.
    public sealed class CastModuleTests
    {
        [Fact]
        public void ManifestEntryResolves()
        {
            var entry = typeof(CastModule).Assembly
                .GetType("CasuDeck.LaCast.CastModule",
                    throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV10CommandsSettings()
        {
            var module = new CastModule();
            Assert.Equal("la.cast", module.Id);
            Assert.Equal(10, module.ContractVersion);
            Assert.Equal(16, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(1, out _));
            Assert.True(ContractVersion
                .IsCompatible(9, out _));
            Assert.False(ContractVersion
                .IsCompatible(16, out var error));
            Assert.Contains("16", error);
            Assert.StartsWith("0.1.", module.Version);
            Assert.DoesNotContain("snapshot",
                module.Version);
            Assert.Equal(
                new[]
                {
                    "cast.open", "cast.pair",
                    "cast.send", "cast.stream",
                    "cast.playlist", "cast.mode",
                    "cast.youtube", "cast.search",
                    "cast.launch", "cast.remote",
                    "cast.input", "cast.volume-up",
                    "cast.volume-down", "cast.mute",
                    "cast.power",
                },
                module.Commands.Select(c => c.Id));
            Assert.All(module.Commands, c =>
                Assert.Equal("cast", c.Module));
            Assert.Equal(
                new[]
                {
                    "cast-open", "cast-pair",
                    "cast-send", "cast-stream",
                    "cast-playlist", "cast-mode",
                    "cast-youtube", "cast-search",
                    "cast-launch", "cast-remote",
                    "cast-input", "cast-volume-up",
                    "cast-volume-down", "cast-mute",
                    "cast-power",
                },
                module.Commands.Select(c => c.Action));
            var row = Assert.Single(
                module.SettingsRows);
            Assert.Equal("cast", row.Section);
            Assert.Equal("layout", row.Key);
        }

        [Fact]
        public void ReferencesContractsCoreOnlyNoBaml()
        {
            var asm = typeof(CastModule).Assembly;
            var refs = asm.GetReferencedAssemblies()
                .Select(a => a.Name).ToList();
            Assert.Contains("CasuDeck.Contracts", refs);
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
            var module = new CastModule();
            module.Initialize(new FakeHost());
            module.Drain();
            var ex = Assert.Throws<
                InvalidOperationException>(() =>
                module.ExecuteCommand("cast-open"));
            Assert.Contains("la.cast", ex.Message);
        }

        [Fact]
        public void IncompatibleSnapshotFreshStart()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new CastModule();
                module.Initialize(host);
                module.RestoreSnapshot(
                    "{\"v\":99,\"open\":true}");
                module.Activate();
                Assert.Null(host.RegisteredWindow);
                Assert.Contains(host.Logs, l =>
                    l.Contains("incompatible"));
                // subscribing/restoring never casts
                Assert.Empty(host.Verbs);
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

        private static void WaitFor(Window window,
            Func<bool> condition, string what)
        {
            for (int i = 0; i < 100; i++)
            {
                Flush(window);
                if (condition()) return;
                Thread.Sleep(20);
            }
            Flush(window);
            Assert.True(condition(),
                "timed out waiting: " + what);
        }

        internal static IEnumerable<T> Descendants<T>(
            DependencyObject root)
            where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper
                     .GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper
                    .GetChild(root, i);
                if (child is T hit) yield return hit;
                foreach (var d in Descendants<T>(child))
                    yield return d;
            }
        }

        [Fact]
        public void ToggleVerbsAndInternalRouting()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new CastModule();
                module.Initialize(host);
                module.Activate();
                // feed replay alone casts nothing
                Assert.Empty(host.Verbs);

                module.ExecuteCommand("cast-open");
                var window = host.RegisteredWindow;
                Assert.NotNull(window);
                Assert.True(window!.IsVisible);
                // always-on-top manual-close
                // exception: pinned, fullscreen
                // does not hide
                Assert.NotNull(host.Descriptor);
                Assert.Equal("cast",
                    host.Descriptor!.Key);
                Assert.True(
                    host.Descriptor.DefaultPinned);
                Assert.False(
                    host.Descriptor.HideOnFullscreen);
                Assert.True(window.Topmost);

                // verb commands fire typed seam
                foreach (var action in new[]
                {
                    "cast-volume-up",
                    "cast-volume-down", "cast-mute",
                    "cast-power", "cast-send",
                    "cast-stream", "cast-playlist",
                    "cast-mode",
                })
                    module.ExecuteCommand(action);
                WaitFor(window, () =>
                    host.Verbs.Count == 8, "verbs");
                Assert.Contains(host.Verbs, v =>
                    v == ("cast-volume", "up"));
                Assert.Contains(host.Verbs, v =>
                    v == ("cast-volume", "mute"));
                Assert.Contains(host.Verbs, v =>
                    v == ("cast-mode", ""));

                // internal library/queue routing:
                // single direct, selection block,
                // playlist id, queue track
                module.ExecuteCommand(
                    "cast-library-tracks:" +
                    "[\"t-1\"]");
                module.ExecuteCommand(
                    "cast-library-tracks:" +
                    "[\"t-1\",\"t-2\"]");
                module.ExecuteCommand(
                    "cast-library-playlist:sys:all");
                module.ExecuteCommand(
                    "cast-send-track:t-9");
                WaitFor(window, () =>
                    host.Verbs.Count == 12,
                    "internal routes");
                Assert.Contains(host.Verbs, v =>
                    v == ("cast-send", "t-1"));
                Assert.Contains(host.Verbs, v =>
                    v == ("cast-tracks",
                        "t-1,t-2:selection"));
                Assert.Contains(host.Verbs, v =>
                    v == ("cast-playlist", "sys:all"));
                Assert.Contains(host.Verbs, v =>
                    v == ("cast-send", "t-9"));

                // toggle closes
                module.ExecuteCommand("cast-open");
                Flush(window);
                Assert.False(window.IsVisible);
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void SnapshotCarriesAssociationQueryMode()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost
                {
                    State = new CastStateSnapshot
                    {
                        Enabled = true,
                        Known = true,
                        Device = "living room tv",
                        Base = "http://192.0.2.10:8060",
                        Label = "youtube",
                        Mode = "cast",
                    },
                };
                var module = new CastModule();
                module.Initialize(host);
                module.Activate();
                module.ExecuteCommand("cast-pair");
                var window = host.RegisteredWindow!;
                Flush(window);
                var boxes = Descendants<TextBox>(window)
                    .ToList();
                boxes.Single(b =>
                    (b.ToolTip as string ?? "")
                        .StartsWith("youtube:"))
                    .Text = "lofi beats";
                boxes.Single(b =>
                    (b.ToolTip as string ?? "")
                        .StartsWith("type on the tv"))
                    .Text = "ozmos";
                Flush(window);
                var snapshot = module.CaptureSnapshot();
                Assert.NotNull(snapshot);
                Assert.Contains("\"open\":true",
                    snapshot);
                Assert.Contains("lofi beats", snapshot);
                Assert.Contains("ozmos", snapshot);
                Assert.Contains("living room tv",
                    snapshot);
                Assert.Contains("192.0.2.10", snapshot);
                Assert.Contains("\"Mode\":\"cast\"",
                    snapshot);
                module.Drain();
                module.Dispose();
                Assert.Contains(host.IniWrites, w =>
                    w.Section == "cast" &&
                    w.Key == "restore.json" &&
                    (w.Value ?? "")
                        .Contains("lofi beats"));

                // next generation: open + query +
                // association repaint, zero verbs
                // (no auto-cast on swap)
                var host2 = new FakeHost();
                var module2 = new CastModule();
                module2.Initialize(host2);
                module2.RestoreSnapshot(snapshot);
                module2.Activate();
                var window2 = host2.RegisteredWindow;
                Assert.NotNull(window2);
                Flush(window2!);
                Assert.Equal("lofi beats",
                    Descendants<TextBox>(window2!)
                        .Single(b =>
                            (b.ToolTip as string ?? "")
                                .StartsWith("youtube:"))
                        .Text);
                Assert.Contains(
                    Descendants<TextBlock>(window2!),
                    t => t.Text.Contains(
                        "living room tv"));
                Assert.Empty(host2.Verbs);
                module2.Drain();
                module2.Dispose();
            });
        }

        [Fact]
        public void LayoutRowIsLive()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new CastModule();
                module.Initialize(host);
                module.Activate();
                module.ExecuteCommand("cast-open");
                var window = host.RegisteredWindow!;
                Flush(window);
                Assert.Equal(2,
                    Descendants<ComboBox>(window)
                        .Count());
                host.Layout = "remote,volume";
                module.OnConfigChanged();
                Flush(window);
                // channel/inputs dropdowns gone,
                // pair header always first
                Assert.Empty(
                    Descendants<ComboBox>(window));
                Assert.Contains(
                    Descendants<TextBlock>(window),
                    t => t.Text.Contains(
                        "no tv associated"));
                module.Drain();
                module.Dispose();
            });
        }

        internal sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.cast";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => "";
            public List<string> Logs { get; } =
                new List<string>();
            public List<(string Verb, string Arg)>
                Verbs { get; } =
                new List<(string, string)>();
            public List<ModuleIniWrite> IniWrites
                { get; } = new List<ModuleIniWrite>();
            public Dictionary<string, string> Ini
                { get; } =
                new Dictionary<string, string>();
            public string Layout = "";
            public CastStateSnapshot State =
                new CastStateSnapshot();
            public CastWindow? RegisteredWindow
                { get; private set; }
            public ModuleWindowDescriptor? Descriptor
                { get; private set; }
            private bool _pinned;

            private Task<string> Verb(string verb,
                string arg = "")
            {
                Verbs.Add((verb, arg));
                return Task.FromResult("");
            }

            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) => Logs.Add(message);
            public string? GetIniValue(string section,
                string key) =>
                Ini.TryGetValue(section + "." + key,
                    out var v) ? v : null;
            public IReadOnlyDictionary<string, string>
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
            public IModuleWindowHandle RegisterWindow(
                object window,
                ModuleWindowDescriptor descriptor,
                Action<bool>? onFullscreenChanged = null)
            {
                _pinned = descriptor.DefaultPinned;
                Descriptor = descriptor;
                RegisteredWindow =
                    window as CastWindow;
                return new DeadHandle(descriptor.Key);
            }
            public void RequestOptions(
                string focusGroup) { }
            public void RequestPalette(string mode) { }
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
            public void AttachWindowDrag(
                object window) { }
            public void AttachWindowPin(object window,
                string key) =>
                AttachWindowPin(window, key, false);
            public void AttachWindowPin(object window,
                string key, bool pinned)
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
                if (window is Window w && w.IsVisible)
                    w.Activate();
            }

            public CastConfigSnapshot GetCastConfig() =>
                new CastConfigSnapshot
                {
                    Layout = Layout,
                    RestoreState = true,
                };

            public IDisposable SubscribeCastState(
                Action<CastStateSnapshot> onState)
            {
                onState(State);
                return new NoopDisposable();
            }

            public Task<string> CastPairAsync(
                string ip) => Verb("cast-pair", ip);
            public Task<string> CastStatusAsync() =>
                Verb("cast-status");
            public Task<string> CastYouTubeAsync(
                string url) =>
                Verb("cast-youtube", url);
            public Task<string> CastLaunchAsync(
                string name) =>
                Verb("cast-launch", name);
            public Task<string> CastRemoteAsync(
                string key) =>
                Verb("cast-remote", key);
            public Task<string> CastTextAsync(
                string text) =>
                Verb("cast-text", text);
            public Task<string> CastInputAsync(
                string input) =>
                Verb("cast-input", input);
            public Task<string> CastVolumeAsync(
                string direction) =>
                Verb("cast-volume", direction);
            public Task<string> CastPowerAsync() =>
                Verb("cast-power");
            public Task<string> CastSendAsync(
                string trackId) =>
                Verb("cast-send", trackId);
            public Task<string> CastStreamAsync() =>
                Verb("cast-stream");
            public Task<string> CastPlaylistAsync(
                string playlistId) =>
                Verb("cast-playlist", playlistId);
            public Task<string> CastTracksAsync(
                string[] trackIds, string name) =>
                Verb("cast-tracks",
                    string.Join(",", trackIds) +
                    ":" + name);
            public Task<string> CastModeAsync() =>
                Verb("cast-mode");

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
