using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaScreenshots
{
    // la.screenshots entry (oz dec 19 15:43
    // boundary rule: own window/interface = own
    // hotswappable module, headless services are
    // modules too; dec 20 17:55 cst continue
    // extractions, sequence after la.cast).
    // naming: la.* module namespace + the
    // surface's own vocabulary -- [screenshots],
    // hub.screenshots*, tray "pause screenshots"
    // all say screenshots.
    //
    // channel proof (dec 20 2026): comment-only
    // change; module-only publish, snapshot-free.
    //
    // headless + windowed, one module: the
    // watcher pipeline (Pictures\Screenshots +
    // Videos\Captures, debounce, sha dedupe,
    // durable queue, upload, pause/denylist,
    // backfill) is headless and starts at
    // Activate with no window; the search window
    // is its interface. they share the
    // queue/mirror single-writer state, so they
    // extract together or not at all.
    //
    // shell lends contracts v11: resolved
    // [screenshots] config snapshot (watch/state
    // dirs resolved shell-side; token/token_file/
    // provisioning never cross -- source +
    // provisioned only), authenticated indexer
    // http seam (shell attaches base_url + scoped
    // bearer to a relative path; module owns form
    // fields), toast + clipboard presentation
    // (no-clobber copy, clickable toast shell
    // callback), status balloon, share/slice
    // pending pull/complete, window registration
    // ceremony/fullscreen + pin, commands/
    // settings/ini/log. settings rows declared:
    // the pipeline rows; base_url/token/
    // token_file/state_dir stay shell seam rows.
    // token provisioning is unchanged (ini paste
    // -> dpapi + scrub, token_file, env runtime-
    // only; choice pending, not reinvented).
    //
    // swap: snapshot carries pause, pending
    // queue ids, debounce candidates, clipboard
    // sequences, skip counters, last url, search
    // window open/query+caret/selection/scroll,
    // pinned/geometry. durable queue rides
    // queue.json; drain stops watchers and waits
    // for loops so generations never double-write
    // or double-upload (in-flight row stays
    // captured, retries, server sha dedupes).
    // restart restore: ini [screenshots]
    // restore.json (window half only; pause
    // persists in its own ini key, queue on
    // disk), honouring [hub] restore_state;
    // shell ui snapshot never carried
    // screenshots, no legacy seed. restoring
    // never uploads/copies. fallback: bundled
    // artifact + host last-good; module absent =
    // named dispatch failure on bar/tray/palette
    // hub.screenshots* (declared commands
    // survive), watcher paused by absence --
    // shots accumulate in the folder, pause ini
    // state stands, backfill reports the pile
    // when the module returns; share upload
    // named-fails, irc caller keeps clipboard/
    // save. screenshots owner screenshots, hub.*
    // ids + screenshots* actions preserved. own
    // channel/version 0.1 epoch.
    public sealed class ScreenshotsModule :
        ICasuModule
    {
        public string Id => "la.screenshots";
        public string Version =>
            typeof(ScreenshotsModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: screenshots speaks
        // v20 (declared surfaces: tray items); a
        // shell contract bump must not silently
        // re-version it
        // v22: upload content-type via broker
        // want (step 4); floor 22 refuses
        // pre-move generations by name (they
        // reference core UploadRules)
        public int ContractVersion => 22;

        // declared surfaces (contract v20): the
        // tray search + pause items, pause checked
        // from the live pipeline state; absence
        // withdraws both (watcher paused by
        // absence, pause ini state stands)
        public IReadOnlyList<SurfaceDescriptor>
            Surfaces => new[]
        {
            new SurfaceDescriptor
            {
                Id = "screenshots.search",
                Kind = SurfaceKinds.TrayItem,
                Title = "screenshots search",
                Priority = 160,
                Action = "screenshots",
            },
            new SurfaceDescriptor
            {
                Id = "screenshots.pause",
                Kind = SurfaceKinds.TrayItem,
                Title = "pause screenshots",
                Priority = 170,
                Action = "screenshots-pause",
                IsChecked = () =>
                    _pipeline?.Paused ?? false,
            },
        };

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } =
            ScreenshotsCommands.All
            .Select(c => new ModuleCommandDescriptor
            {
                Id = c.Id,
                Module = c.Module,
                Title = c.Title,
                Description = c.Description,
                Action = c.Action,
                Keywords = c.Keywords,
                    // legacy hub./player. spelling,
                    // declared explicitly (v21)
                    LegacyId =
                        c.Id.StartsWith("hub.") ||
                        c.Id.StartsWith("player."),
            }).ToList();

        // pipeline rows the module declares;
        // base_url/token/token_file/state_dir are
        // shell seam rows (http + provisioning)
        private static readonly string[]
            DeclaredRowKeys =
            {
                "enabled", "watch_dirs",
                "watch_captures", "clipboard",
                "denylist_processes",
                "denylist_titles", "privacy", "ocr",
                "search_limit", "backfill_recent_days",
                "copy_url", "max_attempts",
                "retry_base_secs", "retry_max_secs",
                "debounce_ms",
            };

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } = OptionsRegistry.All
            .Where(o => o.Section == "screenshots" &&
                DeclaredRowKeys.Contains(o.Key))
            .Select(o => new ModuleSettingsRowDescriptor
            {
                Section = o.Section,
                Key = o.Key,
                Label = o.Label,
                Group = o.Group,
                Kind = o.Kind.ToString()
                    .ToLowerInvariant(),
                Default = o.Default,
                Help = o.Help,
                Min = o.Min,
                Max = o.Max,
                Step = o.Step,
                Choices = o.Choices,
            }).ToList();

        private IModuleHostContext? _host;
        private ScreenshotPipeline? _pipeline;
        private ScreenshotsWindow? _window;
        private IDisposable? _windowHandle;
        private IDisposable? _uploadWant;
        private bool _drained;
        private bool _snapshotRestored;
        private DispatcherTimer? _restoreTimer;
        private string _lastRestoreJson = "";

        // snapshot/restart restore state
        private ScreenshotPipelineState?
            _restorePipeline;
        private bool _restoreOpen;
        private ScreenshotsWindowState? _restoreState;
        private bool? _restorePinned;
        private double? _restoreLeft;
        private double? _restoreTop;
        private double? _restoreWidth;
        private double? _restoreHeight;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            // indexer upload content-type is
            // shared domain (step 4): want
            // upload.rules, absence falls back
            // to application/octet-stream
            _uploadWant = host.Broker.Consume(
                UploadCapabilities.Want(null));
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            // headless half first: watcher/queue
            // run whether or not the search window
            // ever opens
            _pipeline = new ScreenshotPipeline(_host);
            _pipeline.ApplyRestoreState(
                _restorePipeline);
            _restorePipeline = null;
            _pipeline.Start();
            if (!_snapshotRestored)
                LoadRestartRestore();
            if (_restoreOpen)
            {
                _restoreOpen = false;
                OpenSearch(restore: true);
            }
        }

        public void OnConfigChanged()
        {
            if (_host == null || _drained) return;
            _pipeline?.RefreshConfig();
        }

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained ||
                _pipeline == null)
                throw new InvalidOperationException(
                    "la.screenshots generation not " +
                    "active");
            switch (action)
            {
                case "screenshots":
                    OpenSearch(restore: false);
                    return null;
                case "screenshots-pause":
                    _ = TogglePauseAsync();
                    return null;
                case "screenshots-status":
                    _ = StatusAsync();
                    return null;
                case "screenshots-retry":
                    var n = _pipeline.RetryFailed();
                    return n > 0
                        ? "screenshots: retrying " + n +
                          " failed rows"
                        : "screenshots: no failed rows " +
                          "parked";
                default:
                    // internal share/slice routing
                    // (shell parks the png, module
                    // pulls + uploads + completes)
                    if (action.StartsWith(
                            "screenshots-share:",
                            StringComparison.Ordinal))
                    {
                        var id = action.Substring(
                            "screenshots-share:".Length);
                        _ = ShareAsync(id);
                        return null;
                    }
                    throw new InvalidOperationException(
                        "unknown la.screenshots action " +
                        action);
            }
        }

        private async Task TogglePauseAsync()
        {
            var host = _host;
            var pipeline = _pipeline;
            if (host == null || pipeline == null)
                return;
            try
            {
                var paused = await pipeline
                    .TogglePauseAsync()
                    .ConfigureAwait(false);
                if (!_drained)
                    host.ShowInfo(paused
                        ? "screenshots paused (nothing " +
                          "captured or uploaded)"
                        : "screenshots resumed");
            }
            catch (Exception ex)
            {
                if (_drained) return;
                host.LogError(
                    "screenshots pause toggle", ex);
                host.ShowError(ex.Message);
            }
        }

        private async Task StatusAsync()
        {
            var host = _host;
            var pipeline = _pipeline;
            if (host == null || pipeline == null)
                return;
            try
            {
                await pipeline.ScanBackfillAsync()
                    .ConfigureAwait(false);
                if (!_drained)
                    host.ShowScreenshotStatus(
                        pipeline.StatusText());
            }
            catch (Exception ex)
            {
                if (_drained) return;
                host.LogError(
                    "screenshots status", ex);
                host.ShowError(ex.Message);
            }
        }

        private async Task ShareAsync(string id)
        {
            var host = _host;
            var pipeline = _pipeline;
            if (host == null || pipeline == null)
                return;
            var request = host.TakeScreenshotShare(id);
            if (request == null)
            {
                host.Log("share upload: pending " +
                    "share " + id + " already taken/" +
                    "expired; clipboard/save stands");
                host.CompleteScreenshotShare(id, "");
                return;
            }
            var url = "";
            try
            {
                url = await pipeline.UploadShareAsync(
                    request.Png, request.FileName,
                    request.Title)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                host.LogError("share upload", ex);
            }
            host.CompleteScreenshotShare(id, url);
        }

        private bool PinnedIntent()
        {
            if (_restorePinned.HasValue)
                return _restorePinned.Value;
            var ini = _host?.GetIniValue(
                "windows", "topmost.screenshots");
            // screenshots is not a default-pinned
            // surface (core WindowTopmost); only an
            // explicit ini pin tops it
            return ini != null && ini.Trim() == "1";
        }

        private void OpenSearch(bool restore)
        {
            if (_host == null || _drained ||
                _pipeline == null)
                return;
            _ = _pipeline.ScanBackfillAsync();
            if (_window != null && _window.IsOpen)
            {
                if (restore && _restoreState != null)
                    _window.RestoreState(
                        _restoreState);
                _host.BringWindowToFront(_window,
                    "screenshots");
                _window.FocusQuery();
                return;
            }
            bool pinned = PinnedIntent();
            var window = new ScreenshotsWindow(
                _host, _pipeline);
            _window = window;
            _windowHandle = _host.RegisterWindow(
                window,
                new ModuleWindowDescriptor
                {
                    Key = "screenshots",
                    Title = "casu-deck screenshots",
                    DefaultPinned = pinned,
                    // user-summoned surface: stays
                    // over fullscreen like library/
                    // options; ceremony drop still
                    // clears it
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _host.AttachWindowPin(window,
                "screenshots", pinned);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_window, window))
                {
                    _window = null;
                    _windowHandle?.Dispose();
                    _windowHandle = null;
                }
                ScheduleRestorePersist();
            };
            if (restore && _restoreState != null)
                window.RestoreState(_restoreState);
            _restorePinned = null;
            window.Show();
            if (restore) ApplyRestoreGeometry(window);
            _host.BringWindowToFront(window,
                "screenshots");
            window.FocusQuery();
            ScheduleRestorePersist();
        }

        private void ApplyRestoreGeometry(
            ScreenshotsWindow window)
        {
            if (_restoreLeft == null ||
                _restoreTop == null)
                return;
            var work = SystemParameters.WorkArea;
            double width = Math.Min(
                _restoreWidth ?? window.Width,
                work.Width);
            double height = Math.Min(
                _restoreHeight ?? window.Height,
                work.Height);
            window.Width = width;
            window.Height = height;
            window.Left = Math.Min(
                Math.Max(_restoreLeft.Value,
                    work.Left),
                Math.Max(work.Left,
                    work.Right - width));
            window.Top = Math.Min(
                Math.Max(_restoreTop.Value, work.Top),
                Math.Max(work.Top,
                    work.Bottom - height));
            _restoreLeft = _restoreTop =
                _restoreWidth = _restoreHeight = null;
        }

        // ---- snapshot handoff ----

        public string? CaptureSnapshot()
        {
            bool open = _window != null &&
                _window.IsOpen;
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["open"] = open,
                ["pinned"] = open && _host != null
                    ? _host.IsWindowPinned(_window!)
                    : PinnedIntent(),
                ["pipeline"] = _pipeline == null
                    ? null
                    : JsonNode.Parse(
                        JsonSerializer.Serialize(
                            _pipeline.CaptureState())),
            };
            if (open)
            {
                obj["state"] = JsonNode.Parse(
                    JsonSerializer.Serialize(
                        _window!.CaptureState()));
                obj["left"] = _window.Left;
                obj["top"] = _window.Top;
                obj["width"] = _window.Width;
                obj["height"] = _window.Height;
            }
            return obj.ToJsonString();
        }

        public void RestoreSnapshot(
            string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(
                    snapshotJson))
                return;
            try
            {
                var obj = JsonNode.Parse(snapshotJson)
                    as JsonObject;
                if (obj == null ||
                    (obj["v"]?.GetValue<int>() ?? 0)
                        != 1)
                {
                    _host?.Log("la.screenshots " +
                        "snapshot incompatible; " +
                        "fresh start");
                    return;
                }
                ReadRestoreState(obj);
                _snapshotRestored = true;
                _host?.Log("la.screenshots snapshot " +
                    "restored (open=" + _restoreOpen +
                    ", paused=" +
                    (_restorePipeline?.Paused
                        ?.ToString() ?? "ini") +
                    ", pending=" +
                    (_restorePipeline?.PendingIds
                        .Length ?? 0) + ")");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.screenshots snapshot restore",
                    ex);
            }
        }

        private void ReadRestoreState(JsonObject obj)
        {
            _restoreOpen =
                obj["open"]?.GetValue<bool>() ?? false;
            _restorePinned =
                obj["pinned"]?.GetValue<bool>();
            _restoreLeft =
                obj["left"]?.GetValue<double>();
            _restoreTop =
                obj["top"]?.GetValue<double>();
            _restoreWidth =
                obj["width"]?.GetValue<double>();
            _restoreHeight =
                obj["height"]?.GetValue<double>();
            _restoreState = obj["state"] is JsonNode
                    stateNode
                ? JsonSerializer.Deserialize<
                    ScreenshotsWindowState>(
                    stateNode.ToJsonString())
                : null;
            _restorePipeline = obj["pipeline"]
                    is JsonNode pipelineNode
                ? JsonSerializer.Deserialize<
                    ScreenshotPipelineState>(
                    pipelineNode.ToJsonString())
                : null;
        }

        // ---- restart restore ----

        private void LoadRestartRestore()
        {
            if (_host == null ||
                !_host.GetScreenshotsConfig()
                    .RestoreState)
                return;
            var json = _host.GetIniValue(
                "screenshots", "restore.json");
            if (string.IsNullOrWhiteSpace(json))
                return;
            try
            {
                var obj = JsonNode.Parse(json)
                    as JsonObject;
                if (obj == null) return;
                _lastRestoreJson = json;
                // window half only: pause persists
                // in its own ini key, the queue on
                // disk; a restart restore must not
                // resurrect a stale pause/candidate
                obj.Remove("pipeline");
                ReadRestoreState(obj);
                if (_restoreOpen)
                    _host.Log("la.screenshots restart " +
                        "restore: reopening search " +
                        "window (no upload/copy)");
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.screenshots restart restore",
                    ex);
            }
        }

        private void ScheduleRestorePersist()
        {
            if (_host == null || _drained ||
                !_host.GetScreenshotsConfig()
                    .RestoreState)
                return;
            _restoreTimer ??= new DispatcherTimer
            {
                Interval =
                    TimeSpan.FromMilliseconds(750),
            };
            _restoreTimer.Stop();
            _restoreTimer.Tick -= OnRestoreTimerTick;
            _restoreTimer.Tick += OnRestoreTimerTick;
            _restoreTimer.Start();
        }

        private void OnRestoreTimerTick(
            object? sender, EventArgs e)
        {
            _restoreTimer?.Stop();
            PersistRestore();
        }

        private void PersistRestore()
        {
            if (_host == null || _drained ||
                !_host.GetScreenshotsConfig()
                    .RestoreState)
                return;
            bool open = _window != null &&
                _window.IsOpen;
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["open"] = open,
            };
            if (open)
            {
                obj["state"] = JsonNode.Parse(
                    JsonSerializer.Serialize(
                        _window!.CaptureState()));
                obj["left"] = _window.Left;
                obj["top"] = _window.Top;
                obj["width"] = _window.Width;
                obj["height"] = _window.Height;
            }
            var json = obj.ToJsonString();
            if (json == _lastRestoreJson) return;
            _lastRestoreJson = json;
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "screenshots",
                    Key = "restore.json",
                    Value = json,
                },
            });
        }

        public void Drain()
        {
            if (_drained) return;
            // persist restart state before the
            // flag: swap snapshot was already
            // captured by the host, restart gets
            // the final window shape
            PersistRestore();
            _drained = true;
            _uploadWant?.Dispose();
            _uploadWant = null;
            _restoreTimer?.Stop();
            _restoreTimer = null;
            _window?.DrainWindow();
            _window = null;
            _windowHandle?.Dispose();
            _windowHandle = null;
            // pipeline last: watchers stop, loops
            // cancel + wait, queue persists; the
            // next generation activates after this
            // returns (host drain-before-activate)
            _pipeline?.Drain();
            _pipeline = null;
        }

        public void Dispose()
        {
            Drain();
            _host = null;
        }
    }
}
