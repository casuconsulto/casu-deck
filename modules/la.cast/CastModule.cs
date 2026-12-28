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
using Laplaya.Core.Cast;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaCast
{
    // channel proof (dec 20 2026): comment-only
    // module change; ci must publish the
    // la.cast channel snapshot-free.
    //
    // la.cast entry (oz dec 19 15:43 boundary
    // rule: own window/interface = own
    // hotswappable module; dec 20 17:55 cst
    // continue extractions, sequence after
    // la.library). naming: la.* module
    // namespace + the surface's own vocabulary
    // -- cast.open, [cast], bar tv chip all
    // say cast.
    //
    // owns the cast window/client surface:
    // association header (find tv ladder +
    // manual ip reveal), youtube omnibox
    // (search/channel browse, lazy thumbnails
    // + continuation, click casts), remote
    // d-pad/transport + arrows/enter keyboard
    // nav, type-on-tv keyboard, volume/mute,
    // channel + hdmi input dropdowns, layout
    // sections. shell lends contracts v10:
    // resolved [cast] layout + restore switch,
    // daemon cast-state feed (association/
    // label/mode off the status poll), typed
    // daemon cast verbs (pair/status
    // discovery, ecp control, send/stream/
    // playlist/tracks player path, cast
    // mode), window registration ceremony/
    // fullscreen + pin, commands/settings/
    // ini/log, toast sink. discovery (ssdp/
    // ecp ladder, manual ip, association
    // persist), dlna MediaServer fallback,
    // pls/playlist chaining and cast-mode
    // transport stay daemon-side; agent cast
    // cards daemon-side under policy.cast,
    // oz-initiated is direct. no channel
    // installs ever: the tv is shared, not
    // exactly oz's tv, dlna pull is the
    // no-install fallback. settings row
    // declared: [cast] layout (the surface
    // row; enabled/device/ip/
    // media_assistant_id stay daemon rows).
    //
    // swap: snapshot carries open/focus
    // section/query+caret/ip text+reveal/
    // type text/channel/results/scroll/
    // status, association + mode (device/
    // base/label/last/error/mode from the
    // feed), pinned/geometry. restoring
    // never searches, pairs, or casts -- no
    // auto-cast on swap/boot; mode/transport
    // persist daemon-side. restart restore:
    // ini [cast] restore.json, same shape,
    // honouring [hub] restore_state; the
    // shell ui snapshot never carried cast,
    // so no legacy seed. fallback: bundled
    // artifact + host last-good; module
    // absent = named dispatch failure on
    // bar chip/button + palette cast.* rows
    // (declared commands survive), while
    // library/queue/player-icon cast fall
    // back to the direct daemon verb and
    // survive. cast owner cast, cast.* ids
    // + cast-* actions preserved. own
    // channel/version 0.1 epoch.
    public sealed class CastModule : ICasuModule
    {
        public string Id => "la.cast";
        public string Version =>
            typeof(CastModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: cast speaks v20
        // (declared surfaces: the bar tv chip); a
        // shell contract bump must not silently
        // re-version it
        // v21: commands declared in-module
        // (core-extraction step 3); floor 21
        // refuses pre-move generations by name
        public int ContractVersion => 21;

        // declared surfaces (contract v20): the
        // bar tv chip, always visible while the
        // generation is active so the interface is
        // discoverable before the first cast (oz
        // dec 18: "does it have an interface?");
        // label is the state, set from the cast
        // state feed. absence collapses it.
        public IReadOnlyList<SurfaceDescriptor>
            Surfaces { get; } = new[]
        {
            new SurfaceDescriptor
            {
                Id = "cast.tv",
                Kind = SurfaceKinds.StatusChip,
                Title = "cast",
                Zone = "trailing",
                Priority = 20,
                Action = "cast-open",
            },
        };

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = CastCommands.All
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
            .Where(o => o.Section == "cast" &&
                o.Key == "layout")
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
        private CastWindow? _window;
        private IDisposable? _windowHandle;
        private IDisposable? _stateSub;
        private CastStateSnapshot _lastState =
            new CastStateSnapshot();
        private bool _drained;
        private bool _snapshotRestored;
        private DispatcherTimer? _restoreTimer;
        private string _lastRestoreJson = "";

        // snapshot/restart restore state
        private bool _restoreOpen;
        private CastWindowState? _restoreState;
        private CastStateSnapshot? _restoreCastState;
        private bool? _restorePinned;
        private double? _restoreLeft;
        private double? _restoreTop;
        private double? _restoreWidth;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            // association/mode feed first: the
            // window paints the last known tv
            // state at once, snapshot handoff
            // covers the gap before the next poll
            _stateSub = _host.SubscribeCastState(
                state =>
                {
                    _lastState = state;
                    _window?.UpdateState(state);
                    SyncChip(state);
                });
            if (_restoreCastState != null &&
                !_lastState.Known)
                _lastState = _restoreCastState;
            if (!_snapshotRestored)
                LoadRestartRestore();
            if (_restoreOpen)
            {
                _restoreOpen = false;
                OpenCast(
                    _restoreState?.FocusSection ??
                        "remote",
                    restore: true);
            }
        }

        // bar tv chip label/tooltip from the
        // state feed -- the exact strings the
        // shell poll used to write into its
        // hardcoded chip, now the module's
        // declared surface (contract v20)
        private void SyncChip(CastStateSnapshot s)
        {
            if (_host == null || _drained) return;
            if (!s.Known)
                _host.SetStatusChip("cast.tv",
                    "tv: cast",
                    "la.cast -- click for the tv " +
                    "remote / youtube / channels", "");
            else
                _host.SetStatusChip("cast.tv",
                    "tv: " + (s.Label == ""
                        ? "idle" : s.Label),
                    (s.Device == "" ? "tv" : s.Device) +
                    " -- " + (s.Error != ""
                        ? s.Error : s.Last) +
                    " (click for the remote)", "");
        }

        // [cast] layout is a live row: an open
        // window reorders its sections in place
        public void OnConfigChanged()
        {
            if (_host == null || _drained) return;
            _window?.ApplyLayout(
                _host.GetCastConfig().Layout);
        }

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.cast generation not active");
            switch (action)
            {
                case "cast-open":
                    ToggleCast();
                    return null;
                case "cast-youtube":
                    OpenCast("youtube", restore: false);
                    return null;
                case "cast-search":
                    OpenCast("search", restore: false);
                    return null;
                case "cast-pair":
                    OpenCast("pair", restore: false);
                    return null;
                case "cast-launch":
                    OpenCast("launch", restore: false);
                    return null;
                case "cast-remote":
                    OpenCast("remote", restore: false);
                    return null;
                case "cast-input":
                    OpenCast("input", restore: false);
                    return null;
                case "cast-send":
                    FireVerb(() =>
                        _host.CastSendAsync(""));
                    return null;
                case "cast-stream":
                    FireVerb(() =>
                        _host.CastStreamAsync());
                    return null;
                case "cast-playlist":
                    FireVerb(() =>
                        _host.CastPlaylistAsync(""));
                    return null;
                case "cast-mode":
                    FireVerb(() =>
                        _host.CastModeAsync());
                    return null;
                case "cast-volume-up":
                    FireVerb(() =>
                        _host.CastVolumeAsync("up"));
                    return null;
                case "cast-volume-down":
                    FireVerb(() =>
                        _host.CastVolumeAsync("down"));
                    return null;
                case "cast-mute":
                    FireVerb(() =>
                        _host.CastVolumeAsync("mute"));
                    return null;
                case "cast-power":
                    FireVerb(() =>
                        _host.CastPowerAsync());
                    return null;
                default:
                    // internal routing from library/
                    // queue/player surfaces (shell
                    // falls back to the direct verb
                    // when no generation is loaded)
                    if (action.StartsWith(
                            "cast-library-tracks:",
                            StringComparison.Ordinal))
                    {
                        var ids = JsonSerializer
                            .Deserialize<string[]>(
                                action.Substring(
                                    "cast-library-tracks:"
                                        .Length))
                            ?? Array.Empty<string>();
                        FireVerb(() => ids.Length == 1
                            ? _host.CastSendAsync(ids[0])
                            : _host.CastTracksAsync(
                                ids, "selection"));
                        return null;
                    }
                    if (action.StartsWith(
                            "cast-library-playlist:",
                            StringComparison.Ordinal))
                    {
                        var playlistId = action
                            .Substring(
                                "cast-library-playlist:"
                                    .Length);
                        FireVerb(() => _host
                            .CastPlaylistAsync(
                                playlistId));
                        return null;
                    }
                    if (action.StartsWith(
                            "cast-send-track:",
                            StringComparison.Ordinal))
                    {
                        var trackId = action.Substring(
                            "cast-send-track:".Length);
                        FireVerb(() => _host
                            .CastSendAsync(trackId));
                        return null;
                    }
                    throw new InvalidOperationException(
                        "unknown la.cast action " +
                        action);
            }
        }

        // daemon verb, outcome as toast + tv
        // chip via status; transport error
        // toasts by name, success is silent
        // here (compiled-in parity)
        private async void FireVerb(
            Func<Task<string>> verb)
        {
            var host = _host;
            if (host == null || _drained) return;
            try
            {
                var error = await verb();
                if (!_drained && error != "")
                    host.ShowError(error);
            }
            catch (Exception ex)
            {
                if (_drained) return;
                host.LogError("cast verb", ex);
                host.ShowError(ex.Message);
            }
        }

        // general popout toggle, like chat/queue
        // panels: bar button / palette cast.open
        // / tv chip open it, repeating closes it
        private void ToggleCast()
        {
            if (_window != null && _window.IsOpen)
            {
                _window.Close();
                return;
            }
            OpenCast("remote", restore: false);
        }

        private bool PinnedIntent()
        {
            if (_restorePinned.HasValue)
                return _restorePinned.Value;
            var ini = _host?.GetIniValue(
                "windows", "topmost.cast");
            // cast defaults pinned (core
            // WindowTopmost: always-on-top,
            // manual close only, oz dec 18
            // 13:35 cst); only an explicit ini
            // unpin drops it
            return ini == null || ini.Trim() != "0";
        }

        private void OpenCast(string focus,
            bool restore)
        {
            if (_host == null || _drained) return;
            if (_window != null && _window.IsOpen)
            {
                if (restore && _restoreState != null)
                    _window.RestoreState(
                        _restoreState);
                _window.UpdateState(_lastState);
                _host.BringWindowToFront(_window,
                    "cast");
                _window.FocusSection(focus);
                return;
            }
            bool pinned = PinnedIntent();
            var window = new CastWindow(_host,
                ScheduleRestorePersist);
            _window = window;
            _windowHandle = _host.RegisterWindow(
                window,
                new ModuleWindowDescriptor
                {
                    Key = "cast",
                    Title = "casu-deck la.cast",
                    DefaultPinned = pinned,
                    // always-on-top manual-close
                    // exception: fullscreen does
                    // not hide it; ceremony drop
                    // still clears topmost
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _host.AttachWindowPin(window, "cast",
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
            window.UpdateState(_lastState);
            _restorePinned = null;
            window.Show();
            if (restore) ApplyRestoreGeometry(window);
            _host.BringWindowToFront(window, "cast");
            window.FocusSection(focus);
            ScheduleRestorePersist();
        }

        private void ApplyRestoreGeometry(
            CastWindow window)
        {
            if (_restoreLeft == null ||
                _restoreTop == null)
                return;
            // clamped like the shell ui-snapshot
            // restore: another monitor layout
            // must not strand the remote
            // off-screen; height is size-to-
            // content, width rides the handoff
            var work = SystemParameters.WorkArea;
            double width = Math.Min(
                _restoreWidth ?? window.Width,
                work.Width);
            window.Width = width;
            window.Left = Math.Min(
                Math.Max(_restoreLeft.Value,
                    work.Left),
                Math.Max(work.Left,
                    work.Right - width));
            window.Top = Math.Min(
                Math.Max(_restoreTop.Value, work.Top),
                Math.Max(work.Top,
                    work.Bottom - window.ActualHeight));
            _restoreLeft = _restoreTop =
                _restoreWidth = null;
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
                ["cast_state"] = JsonNode.Parse(
                    JsonSerializer.Serialize(
                        _lastState)),
            };
            if (open)
            {
                obj["state"] = JsonNode.Parse(
                    JsonSerializer.Serialize(
                        _window!.CaptureState()));
                obj["left"] = _window.Left;
                obj["top"] = _window.Top;
                obj["width"] = _window.Width;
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
                    _host?.Log("la.cast snapshot " +
                        "incompatible; fresh start");
                    return;
                }
                ReadRestoreState(obj);
                _snapshotRestored = true;
                _host?.Log("la.cast snapshot " +
                    "restored (open=" + _restoreOpen +
                    ", device=" +
                    (_restoreCastState?.Device ??
                        "") +
                    ", mode=" +
                    (_restoreCastState?.Mode ??
                        "") + ")");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.cast snapshot restore", ex);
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
            _restoreState = obj["state"] is JsonNode
                    stateNode
                ? JsonSerializer.Deserialize<
                    CastWindowState>(
                    stateNode.ToJsonString())
                : null;
            _restoreCastState =
                obj["cast_state"] is JsonNode castNode
                    ? JsonSerializer.Deserialize<
                        CastStateSnapshot>(
                        castNode.ToJsonString())
                    : null;
        }

        // ---- restart restore ----

        private void LoadRestartRestore()
        {
            if (_host == null ||
                !_host.GetCastConfig().RestoreState)
                return;
            var json = _host.GetIniValue("cast",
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
                    _host.Log("la.cast restart " +
                        "restore: reopening cast " +
                        "window (no auto-cast)");
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.cast restart restore", ex);
            }
        }

        private void ScheduleRestorePersist()
        {
            if (_host == null || _drained ||
                !_host.GetCastConfig().RestoreState)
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
                !_host.GetCastConfig().RestoreState)
                return;
            bool open = _window != null &&
                _window.IsOpen;
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["open"] = open,
                ["cast_state"] = JsonNode.Parse(
                    JsonSerializer.Serialize(
                        _lastState)),
            };
            if (open)
            {
                obj["state"] = JsonNode.Parse(
                    JsonSerializer.Serialize(
                        _window!.CaptureState()));
                obj["left"] = _window.Left;
                obj["top"] = _window.Top;
                obj["width"] = _window.Width;
            }
            var json = obj.ToJsonString();
            if (json == _lastRestoreJson) return;
            _lastRestoreJson = json;
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "cast",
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
            _stateSub?.Dispose();
            _stateSub = null;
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
