using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Player;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaSearch
{
    // channel proof (dec 20 2026): comment-only
    // module change; ci must publish the
    // la.search channel snapshot-free.
    //
    // la.search entry (oz dec 19 15:43
    // boundary rule: own window/interface =
    // own hotswappable module; dec 20 17:55
    // cst continue extractions, sequence
    // after la.screenshots). naming: la.*
    // module namespace + the surface's own
    // vocabulary -- player.search, sem-search
    // chord, tray/bar "search tracks" all say
    // search.
    //
    // owns the find window: query box,
    // unified track+playlist results (core
    // UnifiedSearch ranking, cap 200),
    // enter/shift/ctrl+enter play/queue,
    // queue-all-results, refresh. shell lends
    // contracts v12: resolved search config
    // (catalog source url + restore switch),
    // the shared catalog cache (same
    // stale-while-revalidate LibraryService
    // la.library reads, so surfaces never
    // drift), playlists api fetch (system
    // lists derived module-side through
    // core), typed queue/player verbs with
    // the compiled-in arg shapes, queue
    // slideout request, window registration
    // ceremony/fullscreen + pin, commands/
    // ini/log, toast sink. no settings rows:
    // search has no ini knobs of its own
    // (restore.json is written state,
    // excluded in the options registry).
    //
    // swap: snapshot carries open, query +
    // caret/selection, selected hit, results
    // scroll, pinned/geometry. restoring
    // never plays or queues -- the query
    // re-filters, the next explicit enter
    // acts. restart restore: ini [search]
    // restore.json, same shape, honouring
    // [hub] restore_state; the shell ui
    // snapshot's legacy search geometry +
    // query seed once on first boot after
    // extraction. fallback: bundled artifact
    // + host last-good; module absent =
    // named dispatch failure on bar button/
    // tray/menu/palette player.search
    // (declared command survives). search
    // owner search, player.search id +
    // search action preserved. own
    // channel/version 0.1 epoch.
    public sealed class SearchModule : ICasuModule
    {
        public string Id => "la.search";
        public string Version =>
            typeof(SearchModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: search speaks
        // v12; a shell contract bump must not
        // silently re-version it
        // v21: commands declared in-module
        // (core-extraction step 3); floor 21
        // refuses pre-move generations by name
        public int ContractVersion => 21;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = SearchCommands.All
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

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } =
            Array.Empty<ModuleSettingsRowDescriptor>();

        private IModuleHostContext? _host;
        private SearchWindow? _window;
        private IDisposable? _windowHandle;
        private bool _drained;
        private bool _snapshotRestored;
        private DispatcherTimer? _restoreTimer;
        private string _lastRestoreJson = "";

        // snapshot/restart restore state
        private bool _restoreOpen;
        private SearchWindowState? _restoreState;
        private bool? _restorePinned;
        private double? _restoreLeft;
        private double? _restoreTop;
        private double? _restoreWidth;
        private double? _restoreHeight;

        public void Initialize(
            IModuleHostContext host)
        {
            _host = host;
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            if (!_snapshotRestored)
                LoadRestartRestore();
            if (_restoreOpen)
            {
                _restoreOpen = false;
                OpenSearch(restore: true);
            }
        }

        // no live knobs: config changes carry
        // nothing search renders (catalog
        // source/restore switch re-read at
        // window construct + persist time)
        public void OnConfigChanged() { }

        public string? ExecuteCommand(
            string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.search generation not active");
            switch (action)
            {
                case "search":
                    ToggleSearch();
                    return null;
                default:
                    // internal routing from the
                    // shell ui-snapshot legacy
                    // seed (first boot after
                    // extraction)
                    if (action.StartsWith(
                            "search-restore-legacy:",
                            StringComparison.Ordinal))
                    {
                        RestoreLegacy(action
                            .Substring(
                                "search-restore-legacy:"
                                    .Length));
                        return null;
                    }
                    throw new InvalidOperationException(
                        "unknown la.search action " +
                        action);
            }
        }

        // toggle: repeating the keybind/button
        // closes it (compiled-in parity)
        private void ToggleSearch()
        {
            if (_window != null && _window.IsOpen)
            {
                _window.Close();
                return;
            }
            OpenSearch(restore: false);
        }

        private bool PinnedIntent()
        {
            if (_restorePinned.HasValue)
                return _restorePinned.Value;
            var ini = _host?.GetIniValue(
                "windows", "topmost.search");
            // search is not a default-pinned
            // surface (core WindowTopmost);
            // only an explicit ini pin tops it
            return ini != null && ini.Trim() == "1";
        }

        private void OpenSearch(bool restore)
        {
            if (_host == null || _drained) return;
            if (_window != null && _window.IsOpen)
            {
                if (restore && _restoreState != null)
                    _window.RestoreState(
                        _restoreState);
                _host.BringWindowToFront(_window,
                    "search");
                return;
            }
            bool pinned = PinnedIntent();
            var window = new SearchWindow(_host,
                ScheduleRestorePersist);
            _window = window;
            _windowHandle = _host.RegisterWindow(
                window,
                new ModuleWindowDescriptor
                {
                    Key = "search",
                    Title = "la.playa find",
                    DefaultPinned = pinned,
                    // user-summoned surface:
                    // stays over fullscreen like
                    // la.library/la.irc; ceremony
                    // drop still clears it
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _host.AttachWindowPin(window, "search",
                pinned);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_window,
                        window))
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
            if (restore)
                ApplyRestoreGeometry(window);
            _host.BringWindowToFront(window,
                "search");
            ScheduleRestorePersist();
        }

        private void ApplyRestoreGeometry(
            SearchWindow window)
        {
            if (_restoreWidth == null ||
                _restoreHeight == null ||
                _restoreLeft == null ||
                _restoreTop == null)
                return;
            // clamped like the shell ui-snapshot
            // restore: another monitor layout
            // must not strand find off-screen
            var work = SystemParameters.WorkArea;
            double width = Math.Min(
                _restoreWidth.Value, work.Width);
            double height = Math.Min(
                _restoreHeight.Value, work.Height);
            if (window.MinWidth > 0)
                width = Math.Max(width,
                    window.MinWidth);
            if (window.MinHeight > 0)
                height = Math.Max(height,
                    window.MinHeight);
            window.Width = width;
            window.Height = height;
            window.Left = Math.Min(
                Math.Max(_restoreLeft.Value,
                    work.Left),
                Math.Max(work.Left,
                    work.Right - width));
            window.Top = Math.Min(
                Math.Max(_restoreTop.Value,
                    work.Top),
                Math.Max(work.Top,
                    work.Bottom - height));
            _restoreLeft = _restoreTop =
                _restoreWidth = _restoreHeight =
                    null;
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
                var obj = JsonNode.Parse(
                    snapshotJson) as JsonObject;
                if (obj == null ||
                    (obj["v"]?.GetValue<int>() ?? 0)
                        != 1)
                {
                    _host?.Log("la.search snapshot " +
                        "incompatible; fresh start");
                    return;
                }
                ReadRestoreState(obj);
                _snapshotRestored = true;
                _host?.Log("la.search snapshot " +
                    "restored (open=" +
                    _restoreOpen + ")");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.search snapshot restore",
                    ex);
            }
        }

        private void ReadRestoreState(
            JsonObject obj)
        {
            _restoreOpen =
                obj["open"]?.GetValue<bool>() ??
                false;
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
            _restoreState = obj["state"] is
                    JsonNode stateNode
                ? JsonSerializer.Deserialize<
                    SearchWindowState>(
                    stateNode.ToJsonString())
                : null;
        }

        // ---- legacy seed ----

        private void RestoreLegacy(string json)
        {
            var obj = JsonNode.Parse(json)
                    as JsonObject
                ?? throw new InvalidOperationException(
                    "legacy search snapshot is " +
                    "not an object");
            _restoreOpen =
                obj["open"]?.GetValue<bool>() ??
                false;
            _restoreLeft =
                obj["left"]?.GetValue<double>();
            _restoreTop =
                obj["top"]?.GetValue<double>();
            _restoreWidth =
                obj["width"]?.GetValue<double>();
            _restoreHeight =
                obj["height"]?.GetValue<double>();
            var query =
                obj["query"]?.GetValue<string>() ??
                "";
            _restoreState = new SearchWindowState
            {
                Query = query,
                QueryCaret = query.Length,
            };
            _snapshotRestored = true;
            if (_restoreOpen)
            {
                _restoreOpen = false;
                OpenSearch(restore: true);
            }
            PersistRestore();
        }

        // ---- restart restore ----

        private void LoadRestartRestore()
        {
            if (_host == null ||
                !_host.GetSearchConfig()
                    .RestoreState)
                return;
            var json = _host.GetIniValue(
                "search", "restore.json");
            if (string.IsNullOrWhiteSpace(json))
                return;
            try
            {
                var obj = JsonNode.Parse(json)
                    as JsonObject;
                if (obj == null) return;
                _lastRestoreJson = json;
                ReadRestoreState(obj);
                if (_restoreOpen)
                    _host.Log("la.search restart " +
                        "restore: reopening " +
                        "search window (no " +
                        "auto-play)");
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.search restart restore",
                    ex);
            }
        }

        private void ScheduleRestorePersist()
        {
            if (_host == null || _drained ||
                !_host.GetSearchConfig()
                    .RestoreState)
                return;
            _restoreTimer ??= new DispatcherTimer
            {
                Interval = TimeSpan
                    .FromMilliseconds(750),
            };
            _restoreTimer.Stop();
            _restoreTimer.Tick -=
                OnRestoreTimerTick;
            _restoreTimer.Tick +=
                OnRestoreTimerTick;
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
                !_host.GetSearchConfig()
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
            // closed = open:false only, compiled-
            // in parity: the ui snapshot carried
            // the query only while the window was
            // open, and reopening fresh-started it
            var json = obj.ToJsonString();
            if (json == _lastRestoreJson) return;
            _lastRestoreJson = json;
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "search",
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
            // the final shape
            PersistRestore();
            _drained = true;
            _restoreTimer?.Stop();
            _restoreTimer = null;
            _window?.DrainWindow();
            _window = null;
            _windowHandle?.Dispose();
            _windowHandle = null;
        }

        public void Dispose()
        {
            Drain();
            _host = null;
        }
    }
}
