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
using Laplaya.Core;
using Laplaya.Core.Hub;
using Laplaya.Core.Player;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaLibrary
{
    // channel proof (dec 20 2026): comment-only
    // module change; ci must publish the
    // la.library channel snapshot-free.
    //
    // la.library entry (oz dec 19 15:43 boundary
    // rule: own window/interface = own
    // hotswappable module; dec 20 17:55 cst
    // continue extractions, sequence after
    // la.options). naming: la.* module namespace
    // + the surface's own vocabulary -- the
    // library browser, sem-library chord, and
    // player.library bar button all say library.
    //
    // owns the library window/surface: artists
    // tab (term-based whole-catalog filter,
    // counts, multi-select sort/filter actions,
    // atomic play/queue-next/queue-last/
    // queue-only delete, right-click cast),
    // playlists tab (system + api playlists,
    // load/shuffle/queue-next, save queue,
    // build shuffled artist/search/all queue,
    // open .m3u, right-click cast), recheck
    // presentation. shell lends contracts v9:
    // catalog seam (stale-while-revalidate
    // memory/disk cache stale 10m shared with
    // search/pond/bar, daemon resync 15m
    // daemon-side), playlists fetch, typed
    // queue/player verbs (daemon resolves ids,
    // names unknown tracks + resyncs), cast
    // action seam (la.cast extraction reroutes
    // it later), queue-slideout request, window
    // registration ceremony/fullscreen + pin,
    // commands/settings/ini/log, toast sink.
    // settings row declared: [player]
    // sort_default (the library surface's
    // default sort; queue/playlist share the
    // vocabulary, row meaning stays one row).
    // library_refresh_mins/cache_hours stay
    // daemon rows, not module rows.
    //
    // swap: snapshot carries open/tab/query+
    // caret/selection (artist, track ids in
    // display order, playlist id)/sort/scrolls
    // (artist/track/playlist)/save+build text/
    // status/count/cache version/pinned/
    // geometry; catalog tracks never ride it --
    // the shell cache re-serves them and
    // selection re-applies by id, cache version
    // names whether the catalog changed across
    // the handoff. restart restore: ini
    // [library] restore.json, same shape,
    // honouring [hub] restore_state; the shell
    // ui snapshot seeds open/tab/geometry once
    // on first boot after extraction, then
    // stops carrying library. fallback: bundled
    // artifact + host last-good; module absent =
    // named dispatch failure on library chord/
    // bar/palette/tray/menu, bar button +
    // palette rows survive module-down (declared
    // commands), search/pond/bar catalog cache
    // unaffected. library owner library,
    // player.library/player.library-refresh ids
    // + sem-library slug preserved. own
    // channel/version 0.1 epoch.
    public sealed class LibraryModule : ICasuModule
    {
        public string Id => "la.library";
        public string Version =>
            typeof(LibraryModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: library speaks v9;
        // a shell contract bump must not silently
        // re-version it
        // v21: commands declared in-module
        // (core-extraction step 3); floor 21
        // refuses pre-move generations by name
        public int ContractVersion => 21;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = LibraryCommands.All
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
            SettingsRows { get; } = OptionsRegistry.All
            .Where(o => o.Section == "player" &&
                o.Key == "sort_default")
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
        private LibraryWindow? _window;
        private IDisposable? _windowHandle;
        private bool _drained;
        private bool _snapshotRestored;
        private DispatcherTimer? _restoreTimer;
        private string _lastRestoreJson = "";

        // snapshot/restart restore state
        private bool _restoreOpen;
        private LibraryWindowState? _restoreState;
        private bool? _restorePinned;
        private double? _restoreLeft;
        private double? _restoreTop;
        private double? _restoreWidth;
        private double? _restoreHeight;

        public void Initialize(IModuleHostContext host)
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
                OpenLibrary(
                    _restoreState?.PlaylistsTab ??
                        false,
                    restore: true);
            }
        }

        // sort_default is read at window construct
        // (compiled-in parity); an open window
        // keeps the sort oz picked in it
        public void OnConfigChanged() { }

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.library generation not active");
            switch (action)
            {
                case "library":
                    ToggleLibrary(playlists: false);
                    return null;
                case "library-playlists":
                    ToggleLibrary(playlists: true);
                    return null;
                case "library-refresh":
                    _ = RecheckAsync();
                    return null;
                default:
                    if (action.StartsWith(
                            "library-restore-legacy:",
                            StringComparison.Ordinal))
                    {
                        RestoreLegacy(action.Substring(
                            "library-restore-legacy:"
                                .Length));
                        return null;
                    }
                    throw new InvalidOperationException(
                        "unknown la.library action " +
                        action);
            }
        }

        // palette/button recheck (oz dec 18):
        // daemon resync + shell force-fetch behind
        // the seam, outcome toasted; an open
        // window repaints from the same recheck,
        // never a second fetch.
        private async Task RecheckAsync()
        {
            var host = _host;
            if (host == null || _drained) return;
            host.ShowInfo("rechecking library…");
            try
            {
                LibraryCatalogSnapshot? result;
                if (_window != null && _window.IsOpen)
                {
                    result = await _window
                        .RecheckAsync();
                }
                else
                {
                    result = await host
                        .RecheckLibraryAsync();
                    if (result.DaemonError != "")
                        host.ShowError(
                            result.DaemonError);
                }
                if (_drained || result == null)
                    return;
                if (result.Snapshot is LibrarySnapshot
                        snapshot)
                    host.ShowInfo(snapshot.Error != ""
                        ? snapshot.Error
                        : snapshot.RefreshError != ""
                            ? "library refresh " +
                              "failed, " +
                              snapshot.Tracks.Count +
                              " cached tracks: " +
                              snapshot.RefreshError
                            : "library: " +
                              snapshot.Tracks.Count +
                              " tracks");
                else if (result.DaemonError != "")
                    host.ShowInfo(result.DaemonError);
            }
            catch (Exception ex)
            {
                if (_drained) return;
                host.LogError("library recheck", ex);
                host.ShowError(ex.Message);
            }
        }

        // true toggle per tab (compiled-in
        // parity): same tab again closes, other
        // tab switches in place -- never
        // kill+recreate a visible window
        private void ToggleLibrary(bool playlists)
        {
            if (_window != null && _window.IsOpen)
            {
                if (_window.PlaylistsTabActive ==
                    playlists)
                {
                    _window.Close();
                    return;
                }
                _window.SetTab(playlists);
                _host!.BringWindowToFront(_window,
                    "library");
                return;
            }
            OpenLibrary(playlists, restore: false);
        }

        private bool PinnedIntent()
        {
            if (_restorePinned.HasValue)
                return _restorePinned.Value;
            var ini = _host?.GetIniValue(
                "windows", "topmost.library");
            // library is not a default-pinned
            // surface (core WindowTopmost); only
            // an explicit ini pin tops it
            return ini != null && ini.Trim() == "1";
        }

        private void OpenLibrary(bool playlists,
            bool restore)
        {
            if (_host == null || _drained) return;
            if (_window != null && _window.IsOpen)
            {
                if (restore && _restoreState != null)
                    _window.RestoreState(_restoreState);
                else
                    _window.SetTab(playlists);
                _host.BringWindowToFront(_window,
                    "library");
                return;
            }
            bool pinned = PinnedIntent();
            var window = new LibraryWindow(_host,
                ScheduleRestorePersist);
            _window = window;
            _windowHandle = _host.RegisterWindow(
                window,
                new ModuleWindowDescriptor
                {
                    Key = "library",
                    Title = "la.playa library",
                    DefaultPinned = pinned,
                    // user-summoned surface: stays
                    // over fullscreen like la.irc/
                    // la.palette/la.options;
                    // ceremony drop still clears it
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _host.AttachWindowPin(window, "library",
                pinned);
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
            else
                window.SetTab(playlists);
            _restorePinned = null;
            window.Show();
            if (restore) ApplyRestoreGeometry(window);
            _host.BringWindowToFront(window,
                "library");
            ScheduleRestorePersist();
        }

        private void ApplyRestoreGeometry(
            LibraryWindow window)
        {
            if (_restoreWidth == null ||
                _restoreHeight == null ||
                _restoreLeft == null ||
                _restoreTop == null)
                return;
            // clamped like the shell ui-snapshot
            // restore: another monitor layout must
            // not strand the window off-screen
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
                Math.Max(_restoreLeft.Value, work.Left),
                Math.Max(work.Left,
                    work.Right - width));
            window.Top = Math.Min(
                Math.Max(_restoreTop.Value, work.Top),
                Math.Max(work.Top,
                    work.Bottom - height));
            _restoreLeft = _restoreTop =
                _restoreWidth = _restoreHeight = null;
        }

        // ---- legacy seed ----

        private void RestoreLegacy(string json)
        {
            var obj = JsonNode.Parse(json) as JsonObject
                ?? throw new InvalidOperationException(
                    "legacy library snapshot is not " +
                    "an object");
            _restoreOpen =
                obj["open"]?.GetValue<bool>() ?? false;
            bool playlists =
                obj["playlists"]?.GetValue<bool>() ??
                false;
            _restoreLeft =
                obj["left"]?.GetValue<double>();
            _restoreTop =
                obj["top"]?.GetValue<double>();
            _restoreWidth =
                obj["width"]?.GetValue<double>();
            _restoreHeight =
                obj["height"]?.GetValue<double>();
            _restoreState = new LibraryWindowState
            {
                PlaylistsTab = playlists,
            };
            _host!.Log("la.library legacy ui " +
                "snapshot seeded (open=" +
                _restoreOpen + ", playlists=" +
                playlists + ")");
            if (_window != null && _window.IsOpen)
            {
                ApplyRestoreGeometry(_window);
            }
            else if (_restoreOpen && !_drained)
            {
                _restoreOpen = false;
                OpenLibrary(playlists, restore: true);
            }
            ScheduleRestorePersist();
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
                ["cache_version"] = open
                    ? _window!.CacheVersion : "",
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

        public void RestoreSnapshot(string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(snapshotJson))
                return;
            try
            {
                var obj = JsonNode.Parse(snapshotJson)
                    as JsonObject;
                if (obj == null ||
                    (obj["v"]?.GetValue<int>() ?? 0) != 1)
                {
                    _host?.Log("la.library snapshot " +
                        "incompatible; fresh start");
                    return;
                }
                ReadRestoreState(obj);
                _snapshotRestored = true;
                _host?.Log("la.library snapshot " +
                    "restored (open=" + _restoreOpen +
                    ", playlists=" +
                    (_restoreState?.PlaylistsTab ??
                        false) +
                    ", cache=" +
                    (_restoreState?.CacheVersion ??
                        "") + ")");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.library snapshot restore", ex);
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
                    LibraryWindowState>(
                    stateNode.ToJsonString())
                : null;
        }

        // ---- restart restore ----

        private void LoadRestartRestore()
        {
            if (_host == null ||
                !_host.GetLibraryConfig()
                    .RestoreState)
                return;
            var json = _host.GetIniValue("library",
                "restore.json");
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
                    _host.Log("la.library restart " +
                        "restore: reopening library");
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.library restart restore", ex);
            }
        }

        private void ScheduleRestorePersist()
        {
            if (_host == null || _drained ||
                !_host.GetLibraryConfig()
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

        private void OnRestoreTimerTick(object? sender,
            EventArgs e)
        {
            _restoreTimer?.Stop();
            // timer tick is ui-thread input
            // adjacency (750ms after typing):
            // a capture fault logs named, never
            // an unhandled ui exception toast
            try { PersistRestore(); }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.library restore persist",
                    ex);
            }
        }

        private void PersistRestore()
        {
            if (_host == null || _drained ||
                !_host.GetLibraryConfig()
                    .RestoreState)
                return;
            bool open = _window != null &&
                _window.IsOpen;
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["open"] = open,
                ["cache_version"] = open
                    ? _window!.CacheVersion : "",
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
                    Section = "library",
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
