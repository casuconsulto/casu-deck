// la.trackist channel proof (dec 21 2026): comment-only change so selective ci publishes module-la.trackist on its own channel, snapshot untouched.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaTrackist
{
    // la.trackist entry (oz dec 19 15:43
    // boundary rule: own window/interface =
    // own hotswappable module; dec 21 01:04
    // embed ask). owns the trackist slide-
    // out: webview2 embed of the configured
    // url (default trackist.casuconsulto
    // .click), embed don't rebuild. shell
    // lends contracts v15: resolved
    // trackist config ([trackist] url +
    // restore switch), CacheDir for the
    // webview2 user-data folder, window
    // registration ceremony/pin, commands/
    // ini/log.
    //
    // commands trackist.open (title exactly
    // "trackist" so palette search tops it),
    // trackist.reload, trackist.browser;
    // owner trackist. settings rows: the
    // [trackist] options registry rows.
    //
    // swap: snapshot carries open/pinned/
    // geometry; the page itself re-navigates
    // in the new generation (webview state
    // is not snapshot state). restoring
    // reopens + navigates, never plays
    // anything. restart restore: ini
    // [trackist] restore.json, same shape,
    // honouring [hub] restore_state.
    // fallback: bundled artifact + host
    // last-good; module absent = named
    // dispatch failure, declared commands
    // survive. own channel/version 0.1
    // epoch.
    //
    // slide-out logistics tabbed design
    // question (oz, captured in
    // docs/la-trackist.md, deliberately not
    // solved unilaterally here).
    public sealed class TrackistModule :
        ICasuModule
    {
        public string Id => "la.trackist";
        public string Version =>
            typeof(TrackistModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: trackist
        // speaks v15; a shell contract bump
        // must not silently re-version it
        // v21: commands declared in-module
        // (core-extraction step 3); floor 21
        // refuses pre-move generations by name
        public int ContractVersion => 21;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = TrackistCommands
            .All.Select(c =>
                new ModuleCommandDescriptor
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
            OptionsRegistry.All
                .Where(o => o.Section ==
                    "trackist")
                .Select(o =>
                    new ModuleSettingsRowDescriptor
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
        private TrackistWindow? _window;
        private IDisposable? _windowHandle;
        private bool _drained;
        private bool _snapshotRestored;
        private DispatcherTimer? _restoreTimer;
        private string _lastRestoreJson = "";

        private bool _restoreOpen;
        private bool? _restorePinned;
        private double? _restoreWidth;
        private double? _restoreHeight;
        private double? _restoreTop;

        // test seam passthrough
        internal bool SuppressWebViewInit;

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
            _host.Log("la.trackist active: url=" +
                _host.GetTrackistConfig().Url);
            if (_restoreOpen)
            {
                _restoreOpen = false;
                Open(restore: true);
            }
        }

        public void OnConfigChanged()
        {
            if (_host == null || _drained) return;
            _window?.ApplyConfigUrl(
                _host.GetTrackistConfig().Url);
        }

        public string? ExecuteCommand(
            string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.trackist generation not " +
                    "active");
            switch (action)
            {
                case "trackist-open":
                    Toggle();
                    return null;
                case "trackist-reload":
                    EnsureOpen();
                    _window?.Reload();
                    return null;
                case "trackist-browser":
                    EnsureWindow();
                    _window?.OpenInBrowser();
                    return null;
                default:
                    throw new
                        InvalidOperationException(
                            "unknown la.trackist " +
                            "action " + action);
            }
        }

        private void Toggle()
        {
            if (_window != null &&
                _window.IsOpen)
            {
                _window.HideSlideOut();
                ScheduleRestorePersist();
                return;
            }
            Open(restore: false);
        }

        private void EnsureOpen()
        {
            if (_window == null ||
                !_window.IsOpen)
                Open(restore: false);
        }

        private TrackistWindow EnsureWindow()
        {
            if (_window != null) return _window;
            bool pinned = _restorePinned ??
                PinnedIntent();
            var window = new TrackistWindow(
                _host!, ScheduleRestorePersist)
            {
                SuppressWebViewInit =
                    SuppressWebViewInit,
            };
            _window = window;
            _windowHandle = _host!
                .RegisterWindow(window,
                    new ModuleWindowDescriptor
                    {
                        Key = "trackist",
                        Title = "trackist",
                        DefaultPinned = pinned,
                        // user-summoned surface:
                        // stays over fullscreen
                        // like la.search;
                        // ceremony drop still
                        // clears it
                        HideOnFullscreen = false,
                        ClickThrough = false,
                    });
            _host.AttachWindowPin(window,
                "trackist", pinned);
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
            _restorePinned = null;
            return window;
        }

        private void Open(bool restore)
        {
            if (_host == null || _drained) return;
            var window = EnsureWindow();
            window.ShowSlideOut(
                restore ? _restoreWidth : null,
                restore ? _restoreHeight : null,
                restore ? _restoreTop : null);
            _restoreWidth = _restoreHeight =
                _restoreTop = null;
            _host.BringWindowToFront(window,
                "trackist");
            ScheduleRestorePersist();
        }

        private bool PinnedIntent()
        {
            var ini = _host?.GetIniValue(
                "windows", "topmost.trackist");
            return ini != null &&
                ini.Trim() == "1";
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
                    ? _host.IsWindowPinned(
                        _window!)
                    : PinnedIntent(),
            };
            if (open)
            {
                obj["width"] = _window!.Width;
                obj["height"] = _window.Height;
                obj["top"] = _window.Top;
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
                    (obj["v"]?.GetValue<int>() ??
                        0) != 1)
                {
                    _host?.Log("la.trackist " +
                        "snapshot incompatible; " +
                        "fresh start");
                    return;
                }
                ReadRestoreState(obj);
                _snapshotRestored = true;
                _host?.Log("la.trackist " +
                    "snapshot restored (open=" +
                    _restoreOpen + ")");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.trackist snapshot " +
                    "restore", ex);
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
            _restoreWidth =
                obj["width"]?.GetValue<double>();
            _restoreHeight =
                obj["height"]?.GetValue<double>();
            _restoreTop =
                obj["top"]?.GetValue<double>();
        }

        // ---- restart restore ----

        private void LoadRestartRestore()
        {
            if (_host == null ||
                !_host.GetTrackistConfig()
                    .RestoreState)
                return;
            var json = _host.GetIniValue(
                "trackist", "restore.json");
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
                    _host.Log("la.trackist " +
                        "restart restore: " +
                        "reopening slide-out " +
                        "(navigates, never " +
                        "plays)");
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.trackist restart " +
                    "restore", ex);
            }
        }

        private void ScheduleRestorePersist()
        {
            if (_host == null || _drained ||
                !_host.GetTrackistConfig()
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
                !_host.GetTrackistConfig()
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
                obj["width"] = _window!.Width;
                obj["height"] = _window.Height;
                obj["top"] = _window.Top;
            }
            var json = obj.ToJsonString();
            if (json == _lastRestoreJson) return;
            _lastRestoreJson = json;
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "trackist",
                    Key = "restore.json",
                    Value = json,
                },
            });
        }

        public void Drain()
        {
            if (_drained) return;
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
