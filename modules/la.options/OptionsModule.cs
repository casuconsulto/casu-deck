using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaOptions
{
    // la.options entry (oz dec 19 15:43 boundary
    // rule: own window/interface = own hotswappable
    // module; dec 20 17:55 cst continue
    // extractions, sequence after la.prompt).
    // naming: la.* module namespace + the surface's
    // own vocabulary -- hub.options, the options
    // window, and the options chord all say
    // options.
    //
    // owns the options window/surface: connection/
    // auth presentation, bar anchor/theme combo +
    // picker button/accent/appbar/strip, bar
    // buttons enabled/disabled expanders, fonts,
    // settings-page registry rendering (bool/int/
    // double/enum/text/secret parity with
    // ini.example, left rail + search, one page
    // per group, SettingRow slider/value/reset
    // badges, pet pointer page), audio,
    // daemon/debug (hidden unless requested),
    // modules debug expandable reload/rollback,
    // updates, keybinds double-tap, nested wheel.
    // shell lends contracts v8: settings-registry
    // snapshot + apply/persist ini (secrets
    // write-only, never snapshot/log/status),
    // module list/reload/rollback actions, theme
    // catalogue/apply seam (themes extraction
    // later; picker stays shell), auth/passkey
    // seam (passcode/token shell-side), window
    // registration ceremony/fullscreen + pin,
    // commands/settings/log. settings rows
    // declared: none -- options renders the
    // registry, row meanings stay owned by the
    // declaring modules/shell, so declaring them
    // here would duplicate ownership.
    //
    // swap: snapshot carries open/focus target/
    // selected page/section expanded (disabled
    // bar, daemon status, modules, keybinds)/
    // search (settings, bar filter, daemon)/
    // scroll/
    // show-debug/main non-secret text fields/
    // status/pinned/geometry; secret fields
    // (passcode, secret rows) are blank on swap
    // by construction -- they never enter the
    // snapshot. restart restore: ini [options]
    // restore.json, same shape, honouring [hub]
    // restore_state; the shell ui snapshot seeds
    // open/geometry once on first boot after
    // extraction, then stops carrying options.
    // fallback: bundled artifact + host last-good;
    // module absent = named dispatch failure on
    // options chord/bar/palette/tray, bar button
    // survives module-down. channel proof dec 20
    // 2026: comment-only change, module-only
    // publish, snapshot-free. options owner
    // options,
    // hub.options/hub.fonts/hub.debug ids +
    // bar/keybind slugs preserved. own channel/
    // version 0.1 epoch.
    public sealed class OptionsModule : ICasuModule
    {
        public string Id => "la.options";
        public string Version =>
            typeof(OptionsModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current. v19 since the la.pet
        // extraction (dec 27 2026): the pre-move
        // options generation referenced core pet
        // types, so its contract stamp must differ
        // from the post-move one for the host floor
        // (ContractVersion.ModuleFloors) to refuse
        // it by name instead of TypeLoadException.
        // v21: commands declared in-module
        // (core-extraction step 3); floor 21
        // refuses pre-move generations by name
        public int ContractVersion => 21;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = OptionsCommands.All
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
        private OptionsWindow? _window;
        private IDisposable? _windowHandle;
        private bool _drained;
        private bool _snapshotRestored;
        private DispatcherTimer? _restoreTimer;
        private string _lastRestoreJson = "";

        // snapshot/restart restore state
        private bool _restoreOpen;
        private OptionsWindowState? _restoreState;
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
                OpenOptions(OptionsFocus.None,
                    restore: true);
            }
        }

        public void OnConfigChanged() =>
            _window?.RefreshModules();

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.options generation not active");
            switch (action)
            {
                case "options":
                    ToggleOptions(OptionsFocus.None);
                    return null;
                case "fonts":
                    ToggleOptions(OptionsFocus.Fonts);
                    return null;
                case "debug":
                    ToggleOptions(OptionsFocus.Debug);
                    return null;
                case "options-auth":
                    ToggleOptions(OptionsFocus.Auth);
                    return null;
                case "options-pet":
                    // pet settings moved to the theme
                    // window (oz dec 21 2026); legacy
                    // action reroutes, never opens a
                    // pet-less options
                    _host.DispatchCommand(
                        "theme-picker-pet");
                    return null;
                case "options-refresh-modules":
                    _window?.RefreshModules();
                    return null;
                default:
                    if (action == "options-settings" ||
                        action.StartsWith(
                            "options-settings:",
                            StringComparison.Ordinal) ||
                        action.StartsWith(
                            "options-search:",
                            StringComparison.Ordinal))
                    {
                        OpenOptions(OptionsFocus.None,
                            restore: false);
                        var group = action.StartsWith(
                            "options-settings:",
                            StringComparison.Ordinal)
                            ? action.Substring(17)
                            : null;
                        var search = action.StartsWith(
                            "options-search:",
                            StringComparison.Ordinal)
                            ? action.Substring(15)
                            : null;
                        _window?.FocusSettings(
                            group == "" ? null : group,
                            search);
                        return null;
                    }
                    if (action.StartsWith(
                            "options-restore-legacy:",
                            StringComparison.Ordinal))
                    {
                        RestoreLegacy(action.Substring(
                            "options-restore-legacy:"
                                .Length));
                        return null;
                    }
                    throw new InvalidOperationException(
                        "unknown la.options action " +
                        action);
            }
        }

        // true toggle per entry point (core
        // OptionsToggle): same focus again closes,
        // different focus refocuses in place --
        // never kill+recreate a visible window
        private void ToggleOptions(OptionsFocus requested)
        {
            var visible = _window != null &&
                _window.IsOpen;
            var action = OptionsToggle.Decide(visible,
                visible
                    ? _window!.CurrentFocus
                    : OptionsFocus.None,
                requested);
            switch (action)
            {
                case OptionsToggleAction.Close:
                    _window?.Close();
                    return;
                case OptionsToggleAction.Refocus:
                    _window!.FocusSection(
                        requested == OptionsFocus.Auth,
                        requested == OptionsFocus.Fonts,
                        requested == OptionsFocus.Debug,
                        requested == OptionsFocus.Pet);
                    _host!.BringWindowToFront(_window,
                        "options");
                    return;
                default:
                    OpenOptions(requested,
                        restore: false);
                    return;
            }
        }

        private bool PinnedIntent()
        {
            if (_restorePinned.HasValue)
                return _restorePinned.Value;
            var ini = _host?.GetIniValue(
                "windows", "topmost.options");
            // options is not a default-pinned surface
            // (core WindowTopmost); only an explicit
            // ini pin tops it
            return ini != null && ini.Trim() == "1";
        }

        private void OpenOptions(OptionsFocus focus,
            bool restore)
        {
            if (_host == null || _drained) return;
            if (_window != null && _window.IsOpen)
            {
                if (restore && _restoreState != null)
                    _window.RestoreState(_restoreState);
                _host.BringWindowToFront(_window,
                    "options");
                return;
            }
            bool pinned = PinnedIntent();
            var window = new OptionsWindow(_host,
                ScheduleRestorePersist,
                focusAuth: focus == OptionsFocus.Auth,
                focusFonts:
                    focus == OptionsFocus.Fonts,
                focusDebug:
                    focus == OptionsFocus.Debug,
                focusPet: focus == OptionsFocus.Pet);
            _window = window;
            _windowHandle = _host.RegisterWindow(
                window,
                new ModuleWindowDescriptor
                {
                    Key = "options",
                    Title = "la.playa options",
                    DefaultPinned = pinned,
                    // user-summoned surface: stays over
                    // fullscreen like la.irc/la.palette;
                    // ceremony drop still clears it
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _host.AttachWindowPin(window, "options",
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
            _restorePinned = null;
            window.Show();
            if (restore) ApplyRestoreGeometry(window);
            _host.BringWindowToFront(window, "options");
            ScheduleRestorePersist();
        }

        private void ApplyRestoreGeometry(
            OptionsWindow window)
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
                    "legacy options snapshot is not " +
                    "an object");
            _restoreOpen =
                obj["open"]?.GetValue<bool>() ?? false;
            _restoreLeft =
                obj["left"]?.GetValue<double>();
            _restoreTop =
                obj["top"]?.GetValue<double>();
            _restoreWidth =
                obj["width"]?.GetValue<double>();
            _restoreHeight =
                obj["height"]?.GetValue<double>();
            _host!.Log("la.options legacy ui snapshot " +
                "seeded (open=" + _restoreOpen + ")");
            if (_window != null && _window.IsOpen)
            {
                ApplyRestoreGeometry(_window);
            }
            else if (_restoreOpen && !_drained)
            {
                _restoreOpen = false;
                OpenOptions(OptionsFocus.None,
                    restore: true);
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
                    _host?.Log("la.options snapshot " +
                        "incompatible; fresh start");
                    return;
                }
                ReadRestoreState(obj);
                _snapshotRestored = true;
                _host?.Log("la.options snapshot " +
                    "restored (open=" + _restoreOpen +
                    ", focus=" +
                    (_restoreState?.Focus ?? "none") +
                    ")");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.options snapshot restore", ex);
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
                    OptionsWindowState>(
                    stateNode.ToJsonString())
                : null;
        }

        // ---- restart restore ----

        private void LoadRestartRestore()
        {
            if (_host == null ||
                !_host.GetOptionsRestoreState())
                return;
            var json = _host.GetIniValue("options",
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
                    _host.Log("la.options restart " +
                        "restore: reopening options");
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.options restart restore", ex);
            }
        }

        private void ScheduleRestorePersist()
        {
            if (_host == null || _drained ||
                !_host.GetOptionsRestoreState())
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
            PersistRestore();
        }

        private void PersistRestore()
        {
            if (_host == null || _drained ||
                !_host.GetOptionsRestoreState())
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
                    Section = "options",
                    Key = "restore.json",
                    Value = json,
                },
            });
        }

        public void Drain()
        {
            if (_drained) return;
            // persist restart state before the flag:
            // swap snapshot was already captured by
            // the host, restart gets the final shape.
            // secret fields are cleared by
            // DrainWindow and never persisted.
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
