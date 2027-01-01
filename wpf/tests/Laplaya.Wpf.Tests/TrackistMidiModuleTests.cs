using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CasuDeck.Contracts;
using CasuDeck.LaMidi;
using CasuDeck.LaTrackist;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.trackist + la.midi (oz dec 21 2026,
    // contracts v15): entry contracts, command
    // ownership, settings rows, no baml,
    // toggle/arm/disarm dispatch, snapshot
    // handoff (armed never restores), drained
    // refusal. webview2 init suppressed: ci
    // must not navigate the real site or
    // depend on a runtime on the runner.
    public sealed class TrackistMidiModuleTests
    {
        internal sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.test";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir =>
                System.IO.Path.GetTempPath();
            public List<string> Logs { get; } =
                new List<string>();
            public Dictionary<string, string> Ini
                { get; } =
                new Dictionary<string, string>();
            public Window? RegisteredWindow
                { get; private set; }
            public ModuleWindowDescriptor?
                Descriptor { get; private set; }
            private bool _pinned;
            public TrackistConfigSnapshot
                TrackistConfig { get; } =
                new TrackistConfigSnapshot();
            public MidiConfigSnapshot MidiConfig
                { get; } = new MidiConfigSnapshot();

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
                IReadOnlyList<ModuleIniWrite>
                    writes)
            {
                foreach (var w in writes)
                    Ini[w.Section + "." + w.Key] =
                        w.Value ?? "";
                return Task.CompletedTask;
            }
            public IModuleWindowHandle
                RegisterWindow(object window,
                    ModuleWindowDescriptor
                        descriptor,
                    Action<bool>?
                        onFullscreenChanged = null)
            {
                _pinned = descriptor.DefaultPinned;
                Descriptor = descriptor;
                RegisteredWindow =
                    window as Window;
                return new DeadHandle(
                    descriptor.Key);
            }
            public void RequestOptions(
                string focusGroup) { }
            public void RequestPalette(
                string mode) { }
            public IDisposable SubscribeAudio(
                Action<AudioBandsFrame> cb) =>
                new Noop();
            public bool CeremonyActive => false;
            public IDisposable SubscribeKeycaps(
                Action<KeycapEvent> cb,
                Action<bool>? onCeremony = null) =>
                new Noop();
            public TrackistConfigSnapshot
                GetTrackistConfig() =>
                TrackistConfig;
            public MidiConfigSnapshot
                GetMidiConfig() => MidiConfig;
            public void ShowInfo(string message) { }
            public void ShowError(
                string message) { }

            private sealed class Noop :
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
                public void SetPinned(
                    bool pinned) { }
                public void Dispose() { }
            }
        }

        private static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher
                .BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() =>
                        frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        // ---- la.trackist ----

        [Fact]
        public void TrackistEntryContractV15()
        {
            var entry = typeof(TrackistModule)
                .Assembly.GetType(
                    "CasuDeck.LaTrackist." +
                    "TrackistModule",
                    throwOnError: true);
            Assert.NotNull(entry);
            var module = new TrackistModule();
            Assert.Equal("la.trackist", module.Id);
            Assert.Equal(21,
                module.ContractVersion);
            Assert.Equal(23,
                ContractVersion.Current);
            Assert.False(ContractVersion
                .IsCompatible(25, out var error));
            Assert.Contains("24", error);
            Assert.StartsWith("0.1.",
                module.Version);
            Assert.Equal(
                new[]
                {
                    "trackist.open",
                    "trackist.reload",
                    "trackist.browser",
                },
                module.Commands.Select(c => c.Id)
                    .ToArray());
            Assert.All(module.Commands, c =>
                Assert.Equal("trackist",
                    c.Module));
            // title exactly trackist: palette
            // search tops it (core test pins
            // the ranking)
            Assert.Equal("trackist",
                module.Commands[0].Title);
            Assert.Contains(module.SettingsRows,
                r => r.Section == "trackist" &&
                     r.Key == "url");
        }

        [Fact]
        public void TrackistRefsNoBaml()
        {
            var asm = typeof(TrackistModule)
                .Assembly;
            var refs = asm
                .GetReferencedAssemblies()
                .Select(a => a.Name).ToList();
            Assert.Contains("CasuDeck.Contracts",
                refs);
            Assert.Contains("Laplaya.Core", refs);
            Assert.DoesNotContain("LaplayaWpf",
                refs);
            // webview2 compile reference is
            // expected; the ARTIFACT must not
            // ship copies (ci packaging gate)
            Assert.Contains(
                "Microsoft.Web.WebView2.Wpf",
                refs);
            Assert.DoesNotContain(
                asm.GetManifestResourceNames(),
                r => r.EndsWith(".baml",
                    StringComparison
                        .OrdinalIgnoreCase));
        }

        [Fact]
        public void TrackistToggleReloadDrain()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new TrackistModule
                {
                    SuppressWebViewInit = true,
                };
                module.Initialize(host);
                module.Activate();
                Assert.Contains(host.Logs, l =>
                    l.Contains("la.trackist " +
                        "active"));
                module.ExecuteCommand(
                    "trackist-open");
                Pump();
                var win = Assert.IsType<
                    TrackistWindow>(
                    host.RegisteredWindow);
                Assert.True(win.IsVisible);
                Assert.Equal("trackist",
                    host.Descriptor!.Key);
                // navigation allowlist: own host
                // only, externals to browser
                Assert.True(win.IsAllowed(
                    "https://trackist." +
                    "casuconsulto.click/song"));
                Assert.False(win.IsAllowed(
                    "https://example.com/"));
                Assert.True(win.IsAllowed(
                    "about:blank"));
                // toggle hides, page state kept
                module.ExecuteCommand(
                    "trackist-open");
                Pump();
                // slide-out animates; after pump
                // cycles it lands hidden
                for (var i = 0; i < 40 &&
                     win.IsVisible; i++)
                {
                    System.Threading.Thread
                        .Sleep(25);
                    Pump();
                }
                Assert.False(win.IsVisible);
                // reload reopens first
                module.ExecuteCommand(
                    "trackist-reload");
                Pump();
                Assert.True(win.IsVisible);
                var snapshot =
                    module.CaptureSnapshot();
                Assert.Contains("\"open\":true",
                    snapshot);
                module.Drain();
                var ex = Assert.Throws<
                    InvalidOperationException>(() =>
                    module.ExecuteCommand(
                        "trackist-open"));
                Assert.Contains("la.trackist",
                    ex.Message);
                module.Dispose();
            });
        }

        [Fact]
        public void TrackistSnapshotIncompatible()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new TrackistModule
                {
                    SuppressWebViewInit = true,
                };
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

        // ---- la.midi ----

        [Fact]
        public void MidiEntryContractV23()
        {
            var entry = typeof(MidiModule)
                .Assembly.GetType(
                    "CasuDeck.LaMidi.MidiModule",
                    throwOnError: true);
            Assert.NotNull(entry);
            var module = new MidiModule();
            Assert.Equal("la.midi", module.Id);
            Assert.Equal(23,
                module.ContractVersion);
            Assert.StartsWith("0.1.",
                module.Version);
            Assert.Equal(
                new[]
                {
                    "midi.open", "midi.toggle",
                    "midi.panic",
                },
                module.Commands.Select(c => c.Id)
                    .ToArray());
            Assert.All(module.Commands, c =>
                Assert.Equal("midi", c.Module));
            foreach (var key in new[]
                     {
                         "port", "channel",
                         "velocity", "mode",
                         "root", "octave",
                     })
                Assert.Contains(
                    module.SettingsRows, r =>
                        r.Section == "midi" &&
                        r.Key == key);
            var asm = typeof(MidiModule).Assembly;
            var refs = asm
                .GetReferencedAssemblies()
                .Select(a => a.Name).ToList();
            Assert.Contains("CasuDeck.Contracts",
                refs);
            Assert.Contains("Laplaya.Core", refs);
            Assert.DoesNotContain("LaplayaWpf",
                refs);
            Assert.DoesNotContain(
                asm.GetManifestResourceNames(),
                r => r.EndsWith(".baml",
                    StringComparison
                        .OrdinalIgnoreCase));
        }

        [Fact]
        public void MidiArmCaptureDisarm()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new MidiModule();
                module.Initialize(host);
                module.Activate();
                Assert.Contains(host.Logs, l =>
                    l.Contains("la.midi active: " +
                        "ports="));
                module.ExecuteCommand("midi-open");
                Pump();
                var win = Assert.IsType<
                    MidiWindow>(
                    host.RegisteredWindow);
                Assert.True(win.IsVisible);
                // disarmed: keys do nothing
                Assert.Equal("disarmed",
                    win.SimulateKeyDown("KeyZ"));
                Assert.Empty(win.Engine.HeldNotes);
                win.Arm();
                Assert.True(win.Armed);
                Assert.Equal("note",
                    win.SimulateKeyDown("KeyZ"));
                Assert.Single(
                    win.Engine.HeldNotes);
                // octave shift releases held
                Assert.Equal("octave",
                    win.SimulateKeyDown(
                        "Numpad8"));
                Assert.Empty(win.Engine.HeldNotes);
                Assert.Equal(5,
                    win.Engine.Octave);
                // hold again, disarm releases
                win.SimulateKeyDown("KeyZ");
                Assert.Single(
                    win.Engine.HeldNotes);
                win.Disarm("test");
                Assert.False(win.Armed);
                Assert.Empty(win.Engine.HeldNotes);
                // panic command safe disarmed
                module.ExecuteCommand(
                    "midi-panic");
                // toggle hides + disarms
                win.Arm();
                module.ExecuteCommand(
                    "midi-toggle");
                Pump();
                Assert.False(win.Armed);
                Assert.False(win.IsVisible);
                module.Drain();
                var ex = Assert.Throws<
                    InvalidOperationException>(() =>
                    module.ExecuteCommand(
                        "midi-open"));
                Assert.Contains("la.midi",
                    ex.Message);
                module.Dispose();
            });
        }

        [Fact]
        public void MidiSnapshotArmedNeverRestores()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new MidiModule();
                module.Initialize(host);
                module.RestoreSnapshot(
                    "{\"v\":1,\"open\":true," +
                    "\"mode\":\"phrygian\"," +
                    "\"root\":6,\"octave\":3}");
                module.Activate();
                Pump();
                var win = Assert.IsType<
                    MidiWindow>(
                    host.RegisteredWindow);
                Assert.True(win.IsVisible);
                Assert.False(win.Armed);
                Assert.Equal("phrygian",
                    win.Engine.Scale.Id);
                Assert.Equal(6, win.Engine.Root);
                Assert.Equal(3,
                    win.Engine.Octave);
                var snapshot =
                    module.CaptureSnapshot();
                Assert.DoesNotContain("armed",
                    snapshot);
                module.Drain();
                module.Dispose();
            });
        }

        // step 5 seam: options-registry midi
        // choices are row data, guard-pinned
        // against la.midi's scale/root lists;
        // raw mode/root resolve in-module with
        // named fallback logging.
        [Fact]
        public void MidiChoicesAndResolveGuard()
        {
            var mode = OptionsRegistry.Find(
                "midi", "mode");
            Assert.Equal(MidiScales.Ids,
                mode!.Choices);
            var root = OptionsRegistry.Find(
                "midi", "root");
            Assert.Equal(MidiRoot.Names,
                root!.Choices);
            var logs = new List<string>();
            var cfg = new MidiConfigSnapshot
            {
                Mode = "phrygian", Root = "F#",
            };
            Assert.Equal("phrygian",
                MidiConfigResolve.Mode(cfg,
                    logs.Add).Id);
            Assert.Equal(6,
                MidiConfigResolve.Root(cfg,
                    logs.Add));
            Assert.Empty(logs);
            cfg.Mode = "nope";
            cfg.Root = "H";
            Assert.Equal("chromatic",
                MidiConfigResolve.Mode(cfg,
                    logs.Add).Id);
            Assert.Equal(0,
                MidiConfigResolve.Root(cfg,
                    logs.Add));
            Assert.Contains(logs, l =>
                l.Contains("[midi] mode"));
            Assert.Contains(logs, l =>
                l.Contains("[midi] root"));
        }

        [Fact]
        public void MidiScanCodeTranslation()
        {
            Assert.Equal("KeyZ",
                MidiKeyCodes.FromScanCode(0x2C));
            Assert.Equal("Digit1",
                MidiKeyCodes.FromScanCode(0x02));
            Assert.Equal("Numpad8",
                MidiKeyCodes.FromScanCode(0x48));
            Assert.Equal("Numpad2",
                MidiKeyCodes.FromScanCode(0x50));
            Assert.Equal("Backslash",
                MidiKeyCodes.FromScanCode(0x2B));
            Assert.Null(
                MidiKeyCodes.FromScanCode(0x3B));
        }
    }
}
