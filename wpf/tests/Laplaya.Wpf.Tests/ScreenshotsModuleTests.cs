using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CasuDeck.Contracts;
using CasuDeck.LaBroker;
using CasuDeck.LaScreenshots;
using Laplaya.Core.Hub.Modules;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.screenshots extraction (oz dec 20 17:55
    // cst continue extractions; step 8 jan 1
    // 2027 domain + [screenshots] section claim):
    // entry contract v24, commands/settings
    // ownership, no baml,
    // headless watcher upload + toast over the
    // seam, pause gate, queue handoff across a
    // generation swap with sha dedupe, search
    // window query snapshot, share routing.
    public sealed class ScreenshotsModuleTests
    {
        [Fact]
        public void ManifestEntryResolves()
        {
            var entry = typeof(ScreenshotsModule)
                .Assembly.GetType(
                    "CasuDeck.LaScreenshots." +
                    "ScreenshotsModule",
                    throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void EntryContractV24CommandsSettings()
        {
            var module = new ScreenshotsModule();
            Assert.Equal("la.screenshots", module.Id);
            Assert.Equal(24, module.ContractVersion);
            Assert.Equal(26, ContractVersion.Current);
            Assert.True(ContractVersion
                .IsCompatible(1, out _));
            Assert.True(ContractVersion
                .IsCompatible(10, out _));
            Assert.False(ContractVersion
                .IsCompatible(26, out var error));
            Assert.Contains("25", error);
            Assert.StartsWith("0.1.", module.Version);
            Assert.Equal(
                new[]
                {
                    "hub.screenshots",
                    "hub.screenshots-pause",
                    "hub.screenshots-status",
                    "hub.screenshots-retry",
                },
                module.Commands.Select(c => c.Id));
            Assert.All(module.Commands, c =>
                Assert.Equal("screenshots", c.Module));
            Assert.Equal(
                new[]
                {
                    "screenshots", "screenshots-pause",
                    "screenshots-status",
                    "screenshots-retry",
                },
                module.Commands.Select(c => c.Action));
            var keys = module.SettingsRows
                .Select(r => r.Key).ToList();
            Assert.All(module.SettingsRows, r =>
                Assert.Equal("screenshots", r.Section));
            // step 8: the section is claimed whole,
            // all nineteen rows the static registry
            // carried, seam rows included (shell
            // consumes base/token/state raw, the
            // registry shape is the module's)
            Assert.Equal(
                new[]
                {
                    "enabled", "base_url", "token",
                    "token_file", "watch_dirs",
                    "watch_captures", "clipboard",
                    "denylist_processes",
                    "denylist_titles", "privacy",
                    "ocr", "search_limit",
                    "backfill_recent_days", "copy_url",
                    "state_dir", "max_attempts",
                    "retry_base_secs",
                    "retry_max_secs", "debounce_ms",
                }, keys);
            var section = Assert.Single(
                module.ConfigSections);
            Assert.Equal("screenshots",
                section.Section);
            Assert.Equal(
                new[] { "paused", "restore.json" },
                section.ExcludedKeys.Select(
                    x => x.Key));
            Assert.All(section.ExcludedKeys, x =>
                Assert.False(string.IsNullOrWhiteSpace(
                    x.Reason)));
            // apply tiers frozen from the static
            // registry: daemon-reload rows, restart
            // seam rows, secret token row
            var byKey = module.SettingsRows
                .ToDictionary(r => r.Key);
            Assert.Equal("daemon-reload",
                byKey["enabled"].Apply);
            Assert.Equal("restart",
                byKey["token"].Apply);
            Assert.Equal("secret",
                byKey["token"].Kind);
            Assert.Equal("restart",
                byKey["state_dir"].Apply);
            Assert.Equal("50",
                byKey["search_limit"].Default);
            Assert.Equal(10000,
                byKey["search_limit"].Max);
            // secret env never enters the module
            // resolver, even when set
            var cfg = ScreenshotsSettings.Resolve(
                new Dictionary<string, string>(),
                name => name ==
                        "LAPLAYA_SCREENSHOTS_TOKEN"
                    ? "sekrit"
                    : null);
            Assert.Equal("", cfg.Token);
        }

        [Fact]
        public void ReferencesContractsCoreOnlyNoBaml()
        {
            var asm = typeof(ScreenshotsModule)
                .Assembly;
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
            var module = new ScreenshotsModule();
            module.Initialize(new FakeHost());
            module.Drain();
            var ex = Assert.Throws<
                InvalidOperationException>(() =>
                module.ExecuteCommand("screenshots"));
            Assert.Contains("la.screenshots",
                ex.Message);
        }

        private static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new Action(() =>
                    frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        private static void WaitFor(
            Func<bool> condition, string what,
            FakeHost? host = null)
        {
            for (int i = 0; i < 400; i++)
            {
                if (condition()) return;
                Pump();
                Thread.Sleep(25);
            }
            var logs = host == null ? "" :
                " http: [" + string.Join(", ",
                    host.HttpRequests.Select(
                        r => r.Method + " " +
                            r.Path)) + "] logs: " +
                string.Join(" | ",
                    host.Logs.TakeLast(12));
            Assert.True(condition(),
                "timed out waiting: " + what + logs);
        }

        private static string ReadQueue(FakeHost host)
        {
            var path = Path.Combine(host.StateDir,
                "queue.json");
            for (int i = 0; i < 20; i++)
            {
                try
                {
                    return File.Exists(path)
                        ? File.ReadAllText(path) : "";
                }
                catch (IOException)
                {
                    Thread.Sleep(25);
                }
            }
            return "";
        }

        private static ScreenshotHttpResult UploadOk(
            bool deduped = false) =>
            new ScreenshotHttpResult
            {
                StatusCode = 200,
                Body = "{\"ok\":true,\"deduped\":" +
                    (deduped ? "true" : "false") +
                    ",\"id\":\"abc123\",\"url\":" +
                    "\"https://up.example/img/abc123" +
                    "/shot.webp\",\"status\":" +
                    "\"uploaded\"}",
            };

        [Fact]
        public void HeadlessWatcherUploadsAndToasts()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                host.HttpHandler = _ => UploadOk();
                var module = new ScreenshotsModule();
                module.Initialize(host);
                module.Activate();
                // headless: no window at activate
                Assert.Null(host.RegisteredWindow);
                File.WriteAllBytes(Path.Combine(
                    host.WatchDir, "shot.png"),
                    new byte[] { 1, 2, 3, 4 });
                WaitFor(() => host.HttpRequests
                    .Any(r => r.Path == "/img"),
                    "upload post", host);
                var req = host.HttpRequests
                    .First(r => r.Path == "/img");
                Assert.Equal("POST", req.Method);
                Assert.Equal("folder",
                    req.Fields["source"]);
                Assert.Equal("url",
                    req.Fields["privacy"]);
                Assert.Equal(64,
                    req.Fields["sha256"].Length);
                WaitFor(() => host.Toasts.Count == 1,
                    "uploaded toast");
                Assert.Equal(
                    "https://up.example/img/abc123" +
                    "/shot.webp",
                    host.Toasts[0].Url);
                WaitFor(() => ReadQueue(host)
                    .Contains("\"state\": \"done\""),
                    "queue done");
                // token never crosses: no field or
                // log line carries a bearer value
                Assert.DoesNotContain(host.Logs, l =>
                    l.Contains("Bearer"));
                module.Drain();
                module.Dispose();
            });
        }

        [Fact]
        public void PauseGateSurvivesSwap()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost
                {
                    Paused = true,
                };
                host.HttpHandler = _ => UploadOk();
                var module = new ScreenshotsModule();
                module.Initialize(host);
                module.Activate();
                File.WriteAllBytes(Path.Combine(
                    host.WatchDir, "paused.png"),
                    new byte[] { 5, 6, 7 });
                Thread.Sleep(1200);
                Assert.Empty(host.HttpRequests);
                var snapshot = module.CaptureSnapshot();
                Assert.Contains("\"Paused\":true",
                    snapshot);
                module.Drain();
                module.Dispose();

                // next generation: pause handed
                // across, still nothing uploads
                var host2 = new FakeHost
                {
                    WatchDir = host.WatchDir,
                    StateDir = host.StateDir,
                    Paused = false,
                };
                host2.HttpHandler = _ => UploadOk();
                var module2 = new ScreenshotsModule();
                module2.Initialize(host2);
                module2.RestoreSnapshot(snapshot);
                module2.Activate();
                Thread.Sleep(800);
                Assert.Empty(host2.HttpRequests);

                // resume: ini write + new shots flow
                // (the paused shot is not retro-
                // uploaded, by ruling)
                module2.ExecuteCommand(
                    "screenshots-pause");
                WaitFor(() => host2.IniWrites.Any(w =>
                    w.Section == "screenshots" &&
                    w.Key == "paused" &&
                    w.Value == "false"),
                    "pause ini write");
                File.WriteAllBytes(Path.Combine(
                    host.WatchDir, "resumed.png"),
                    new byte[] { 8, 9, 10, 11 });
                WaitFor(() => host2.HttpRequests
                    .Any(r => r.Path == "/img"),
                    "resumed upload", host2);
                Assert.Single(host2.HttpRequests,
                    r => r.Path == "/img");
                module2.Drain();
                module2.Dispose();
            });
        }

        [Fact]
        public void QueueSurvivesSwapNoDuplicate()
        {
            WpfTestHost.Run(() =>
            {
                // token missing: row parks captured
                // in the durable queue, no attempts
                // burned
                var host = new FakeHost
                {
                    TokenProvisioned = false,
                    TokenSource = "missing",
                };
                var module = new ScreenshotsModule();
                module.Initialize(host);
                module.Activate();
                File.WriteAllBytes(Path.Combine(
                    host.WatchDir, "pending.png"),
                    new byte[] { 12, 13, 14 });
                WaitFor(() => ReadQueue(host)
                    .Contains("\"state\": \"captured\""),
                    "captured row", host);
                Assert.Empty(host.HttpRequests);
                var snapshot = module.CaptureSnapshot();
                Assert.Contains("PendingIds", snapshot);
                module.Drain();
                module.Dispose();

                // next generation, token provisioned:
                // pending row uploads exactly once
                var host2 = new FakeHost
                {
                    WatchDir = host.WatchDir,
                    StateDir = host.StateDir,
                };
                host2.HttpHandler = _ =>
                    UploadOk(deduped: true);
                var module2 = new ScreenshotsModule();
                module2.Initialize(host2);
                module2.RestoreSnapshot(snapshot);
                module2.Activate();
                WaitFor(() => host2.Toasts.Count == 1,
                    "one toast after swap");
                Thread.Sleep(800);
                Assert.Single(host2.HttpRequests,
                    r => r.Path == "/img");
                Assert.Single(host2.Toasts);
                Assert.Contains("\"state\": \"done\"",
                    ReadQueue(host2));
                module2.Drain();
                module2.Dispose();
            });
        }

        [Fact]
        public void ShareRoutesThroughGeneration()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                host.HttpHandler = _ => UploadOk();
                host.Shares["share1"] =
                    new ScreenshotShareRequest
                    {
                        Id = "share1",
                        Png = new byte[] { 1, 2 },
                        FileName = "slice.png",
                        Title = "irc slice",
                    };
                var module = new ScreenshotsModule();
                module.Initialize(host);
                module.Activate();
                module.ExecuteCommand(
                    "screenshots-share:share1");
                WaitFor(() => host.CompletedShares
                    .ContainsKey("share1"),
                    "share completion");
                Assert.Equal(
                    "https://up.example/img/abc123" +
                    "/shot.webp",
                    host.CompletedShares["share1"]);
                var req = host.HttpRequests
                    .First(r => r.Path == "/img");
                Assert.Equal("irc-share",
                    req.Fields["source"]);
                Assert.Equal("irc slice",
                    req.Fields["title"]);
                module.Drain();
                module.Dispose();
            });
        }

        private static void Flush(Window window)
        {
            Pump();
            window.UpdateLayout();
            Pump();
        }

        internal static IEnumerable<T> Descendants<T>(
            DependencyObject root)
            where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper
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
        public void SearchWindowSnapshotHandoff()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                host.HttpHandler = req =>
                    new ScreenshotHttpResult
                    {
                        StatusCode = 200,
                        Body = "{\"ok\":true," +
                            "\"results\":[{\"id\":" +
                            "\"abc123\",\"url\":" +
                            "\"http://127.0.0.1:9/" +
                            "img/abc123/shot.webp\"," +
                            "\"slug\":\"shot\"," +
                            "\"status\":\"described\"}]}",
                    };
                var module = new ScreenshotsModule();
                module.Initialize(host);
                module.Activate();
                module.ExecuteCommand("screenshots");
                var window = host.RegisteredWindow;
                Assert.NotNull(window);
                Assert.True(window!.IsVisible);
                Assert.Equal("screenshots",
                    host.Descriptor!.Key);
                Assert.False(
                    host.Descriptor.DefaultPinned);
                Assert.False(
                    host.Descriptor.HideOnFullscreen);
                Flush(window);
                var query = Descendants<TextBox>(
                    window).First();
                query.Text = "lofi";
                // status line is a direct child;
                // list rows may stay unrealized
                // under virtualization in ci
                WaitFor(() =>
                {
                    Flush(window);
                    return Descendants<TextBlock>(
                        window).Any(t =>
                        t.Text.Contains(
                            "results: 1"));
                }, "search rows", host);
                Assert.Contains(host.HttpRequests, r =>
                    r.Path.StartsWith(
                        "/screenshots/search?q=lofi"));
                var snapshot = module.CaptureSnapshot();
                Assert.Contains("lofi", snapshot);
                module.Drain();
                module.Dispose();
                Assert.Contains(host.IniWrites, w =>
                    w.Section == "screenshots" &&
                    w.Key == "restore.json");

                // next generation reopens with the
                // query; restoring uploads/copies
                // nothing
                var host2 = new FakeHost
                {
                    WatchDir = host.WatchDir,
                    StateDir = host.StateDir,
                };
                host2.HttpHandler = host.HttpHandler;
                var module2 = new ScreenshotsModule();
                module2.Initialize(host2);
                module2.RestoreSnapshot(snapshot);
                module2.Activate();
                var window2 = host2.RegisteredWindow;
                Assert.NotNull(window2);
                Flush(window2!);
                Assert.Equal("lofi",
                    Descendants<TextBox>(window2!)
                        .First().Text);
                Assert.Empty(host2.Copies);
                Assert.DoesNotContain(
                    host2.HttpRequests,
                    r => r.Path == "/img");
                module2.Drain();
                module2.Dispose();
            });
        }

        [Fact]
        public void IncompatibleSnapshotFreshStart()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var module = new ScreenshotsModule();
                module.Initialize(host);
                module.RestoreSnapshot(
                    "{\"v\":99,\"open\":true}");
                module.Activate();
                Assert.Null(host.RegisteredWindow);
                Assert.Contains(host.Logs, l =>
                    l.Contains("incompatible"));
                module.Dispose();
            });
        }

        internal sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.screenshots";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => StateDir;
            public string WatchDir { get; set; } =
                Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "la-shots-watch-" +
                    Guid.NewGuid().ToString("N")))
                    .FullName;
            public string StateDir { get; set; } =
                Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "la-shots-state-" +
                    Guid.NewGuid().ToString("N")))
                    .FullName;
            public bool Paused;
            public bool TokenProvisioned = true;
            public string TokenSource = "dpapi";
            public Func<ScreenshotHttpRequest,
                ScreenshotHttpResult>? HttpHandler;
            public List<ScreenshotHttpRequest>
                HttpRequests { get; } =
                new List<ScreenshotHttpRequest>();
            public List<(string Url, uint Seq)>
                Toasts { get; } =
                new List<(string, uint)>();
            public List<string> Copies { get; } =
                new List<string>();
            public List<string> Logs { get; } =
                new List<string>();
            public List<ModuleIniWrite> IniWrites
                { get; } = new List<ModuleIniWrite>();
            public Dictionary<string, string> Ini
                { get; } =
                new Dictionary<string, string>();
            public Dictionary<string,
                ScreenshotShareRequest> Shares
                { get; } = new Dictionary<string,
                    ScreenshotShareRequest>();
            public Dictionary<string, string>
                CompletedShares { get; } =
                new Dictionary<string, string>();
            public ScreenshotsWindow? RegisteredWindow
                { get; private set; }
            public ModuleWindowDescriptor? Descriptor
                { get; private set; }
            private bool _pinned;
            private readonly object _gate =
                new object();
            // real broker + upload.rules provider
            // (step 4): Initialize declares the
            // want, pipeline content-type calls it
            private readonly BrokerEngine _engine =
                MakeEngine();
            public IBrokerSession Broker =>
                _engine.SessionFor(ModuleId, 1);
            private static BrokerEngine MakeEngine()
            {
                var engine = new BrokerEngine();
                engine.SetActiveGenerations(
                    new Dictionary<string, int>
                    {
                        ["la.broker"] = 1,
                        ["la.screenshots"] = 1,
                    });
                UploadBrokerProvider.Register(
                    engine.SessionFor("la.broker", 1));
                return engine;
            }

            public void Log(string message)
            {
                lock (_gate) Logs.Add(message);
            }
            public void LogError(string message,
                Exception? error) => Log(message +
                    (error == null ? "" :
                        ": " + error.Message));
            public string? GetIniValue(string section,
                string key) =>
                Ini.TryGetValue(section + "." + key,
                    out var v) ? v : null;
            public IReadOnlyDictionary<string, string>
                GetIniSection(string section)
            {
                // module resolves its claimed
                // section from these values (step 8);
                // ini writes land over the defaults
                var values = new Dictionary<string,
                    string>();
                if (section == "screenshots")
                {
                    values["base_url"] =
                        "https://up.example";
                    values["watch_dirs"] = WatchDir;
                    values["state_dir"] = StateDir;
                    values["paused"] = Paused
                        ? "true" : "false";
                    values["privacy"] = "url";
                    values["search_limit"] = "50";
                    values["debounce_ms"] = "1";
                    lock (_gate)
                        foreach (var kv in Ini)
                            if (kv.Key.StartsWith(
                                    "screenshots."))
                                values[kv.Key.Substring(
                                    "screenshots."
                                        .Length)] =
                                    kv.Value;
                }
                return values;
            }
            public Task SetIniValuesAsync(
                IReadOnlyList<ModuleIniWrite> writes)
            {
                lock (_gate)
                {
                    IniWrites.AddRange(writes);
                    foreach (var w in writes)
                        Ini[w.Section + "." + w.Key] =
                            w.Value ?? "";
                }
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
                    window as ScreenshotsWindow;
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
                Log("info: " + message);
            public void ShowError(string message) =>
                Log("error: " + message);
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

            // seam facts only (step 8): config
            // resolves module-side above
            public ScreenshotsConfigSnapshot
                GetScreenshotsConfig() =>
                new ScreenshotsConfigSnapshot
                {
                    TokenSource = TokenSource,
                    TokenProvisioned =
                        TokenProvisioned,
                    RestoreState = true,
                };

            public Task<ScreenshotHttpResult>
                ScreenshotIndexerHttpAsync(
                    ScreenshotHttpRequest request,
                    CancellationToken ct)
            {
                lock (_gate)
                    HttpRequests.Add(request);
                return Task.FromResult(
                    HttpHandler?.Invoke(request) ??
                    new ScreenshotHttpResult
                    {
                        Error = "no fake handler",
                    });
            }

            public void ShowScreenshotUploaded(
                string url, uint clipboardSeq)
            {
                lock (_gate)
                    Toasts.Add((url, clipboardSeq));
            }

            public bool CopyScreenshotUrl(string url)
            {
                lock (_gate) Copies.Add(url);
                return true;
            }

            public void ShowScreenshotStatus(
                string text) =>
                Log("status: " + text);

            public ScreenshotShareRequest?
                TakeScreenshotShare(string id)
            {
                lock (_gate)
                {
                    if (!Shares.TryGetValue(id,
                            out var request))
                        return null;
                    Shares.Remove(id);
                    return request;
                }
            }

            public void CompleteScreenshotShare(
                string id, string url)
            {
                lock (_gate)
                    CompletedShares[id] = url;
            }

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
