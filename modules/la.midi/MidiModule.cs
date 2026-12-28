// la.midi channel proof (dec 21 2026): comment-only change so selective ci publishes module-la.midi on its own channel, snapshot untouched.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaMidi
{
    // la.midi entry (oz dec 19 15:43 boundary
    // rule; dec 21 02:16-02:17 cst submodule
    // correction interpreted as: deck module
    // in the la.* namespace, own artifact/
    // channel/version, not a standalone app).
    // owns the typing-keyboard window:
    // trackist modes (regular piano extended,
    // flat chromatic, scale degree-rows zaq1
    // roots, kp2/kp8 octave, kp4/kp6
    // transpose, no armed badge) to system
    // midi out via winmm. shell lends
    // contracts v15: resolved midi config
    // ([midi] port/channel/velocity/mode/
    // root/octave + restore switch), window
    // registration ceremony/pin, commands/
    // ini/log.
    //
    // commands midi.open / midi.toggle
    // (window show/hide; arming stays
    // explicit in the window, esc disarms) /
    // midi.panic; owner midi. settings rows:
    // the [midi] options registry rows.
    //
    // virtual port verdict: windows cannot
    // create a virtual midi port without a
    // driver (loopMIDI/teVirtualMIDI);
    // auto-select takes a virtual-style port
    // only, absent one the window names the
    // guidance. never fake.
    //
    // swap: snapshot carries open/pinned/
    // geometry/mode/root/octave; armed NEVER
    // restores (capture is an explicit act).
    // drain: disarm + all notes off + cc123
    // + port close + handlers removed, so a
    // generation swap cannot stick a note.
    // restart restore: ini [midi]
    // restore.json, honouring [hub]
    // restore_state. fallback: bundled
    // artifact + host last-good; module
    // absent = named dispatch failure,
    // declared commands survive. own
    // channel/version 0.1 epoch.
    public sealed class MidiModule : ICasuModule
    {
        public string Id => "la.midi";
        public string Version =>
            typeof(MidiModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: midi speaks
        // v15; a shell contract bump must not
        // silently re-version it
        // v23: midi domain in-module, raw
        // mode/root validated here (step 5);
        // floor 23 refuses pre-move generations
        // by name (core midi types are gone)
        public int ContractVersion => 23;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = MidiCommands.All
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
            OptionsRegistry.All
                .Where(o => o.Section == "midi")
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
        private MidiWindow? _window;
        private IDisposable? _windowHandle;
        private bool _drained;
        private bool _snapshotRestored;
        private DispatcherTimer? _restoreTimer;
        private string _lastRestoreJson = "";

        private bool _restoreOpen;
        private bool? _restorePinned;
        private double? _restoreLeft;
        private double? _restoreTop;
        private double? _restoreWidth;
        private double? _restoreHeight;
        private string? _restoreMode;
        private int? _restoreRoot;
        private int? _restoreOctave;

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
            var cfg = _host.GetMidiConfig();
            var host = _host;
            // winmm enumeration off the ui thread (oz
            // dec 26 2026): midiOutGetDevCaps wedged
            // inside Activate during boot load, shell
            // heartbeat stale, watchdog kill loop.
            // native device enumeration never blocks
            // module load.
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                var ports = WinMmMidiOut.Enumerate();
                var selection = MidiPorts.Select(
                    ports, cfg.Port);
                host.Log("la.midi ports=" +
                    ports.Count + " selected=" +
                    (selection.Port != null
                        ? "\"" + selection.Port.Name +
                          "\""
                        : "none"));
            });
            host.Log("la.midi active: ports=enumerating mode=" +
                MidiConfigResolve.Mode(cfg,
                    host.Log).Id +
                " root=" + MidiRoot.Name(
                    MidiConfigResolve.Root(cfg,
                        host.Log)) +
                " octave=" + cfg.Octave);
            if (_restoreOpen)
            {
                _restoreOpen = false;
                Open(restore: true);
            }
        }

        public void OnConfigChanged()
        {
            if (_host == null || _drained) return;
            _window?.ApplyConfig();
        }

        public string? ExecuteCommand(
            string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.midi generation not active");
            switch (action)
            {
                case "midi-open":
                    Open(restore: false);
                    return null;
                case "midi-toggle":
                    Toggle();
                    return null;
                case "midi-panic":
                    _window?.Panic();
                    return null;
                default:
                    throw new
                        InvalidOperationException(
                            "unknown la.midi " +
                            "action " + action);
            }
        }

        private void Toggle()
        {
            if (_window != null &&
                _window.IsOpen)
            {
                _window.Disarm("toggle hide");
                _window.Hide();
                ScheduleRestorePersist();
                return;
            }
            Open(restore: false);
        }

        private MidiWindow EnsureWindow()
        {
            if (_window != null) return _window;
            bool pinned = _restorePinned ??
                PinnedIntent();
            var window = new MidiWindow(_host!,
                ScheduleRestorePersist);
            _window = window;
            _windowHandle = _host!
                .RegisterWindow(window,
                    new ModuleWindowDescriptor
                    {
                        Key = "midi",
                        Title = "midi keyboard",
                        DefaultPinned = pinned,
                        HideOnFullscreen = false,
                        ClickThrough = false,
                    });
            _host.AttachWindowPin(window, "midi",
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
            _restorePinned = null;
            return window;
        }

        private void Open(bool restore)
        {
            if (_host == null || _drained) return;
            var window = EnsureWindow();
            if (restore)
            {
                if (_restoreMode != null)
                    window.Engine.SetMode(
                        MidiScales.ByIdOrDefault(
                            _restoreMode));
                if (_restoreRoot.HasValue ||
                    _restoreOctave.HasValue)
                    window.Engine.SetRootOctave(
                        _restoreRoot ??
                            window.Engine.Root,
                        _restoreOctave ??
                            window.Engine.Octave);
                ApplyRestoreGeometry(window);
                window.Refresh();
            }
            _restoreMode = null;
            _restoreRoot = _restoreOctave = null;
            if (!window.IsVisible) window.Show();
            _host.BringWindowToFront(window,
                "midi");
            ScheduleRestorePersist();
        }

        private void ApplyRestoreGeometry(
            MidiWindow window)
        {
            if (_restoreWidth == null ||
                _restoreHeight == null ||
                _restoreLeft == null ||
                _restoreTop == null)
                return;
            var work = System.Windows
                .SystemParameters.WorkArea;
            double width = Math.Min(
                _restoreWidth.Value, work.Width);
            double height = Math.Min(
                _restoreHeight.Value, work.Height);
            width = Math.Max(width,
                window.MinWidth);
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

        private bool PinnedIntent()
        {
            var ini = _host?.GetIniValue(
                "windows", "topmost.midi");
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
                obj["left"] = _window!.Left;
                obj["top"] = _window.Top;
                obj["width"] = _window.Width;
                obj["height"] = _window.Height;
                obj["mode"] =
                    _window.Engine.Scale.Id;
                obj["root"] = _window.Engine.Root;
                obj["octave"] =
                    _window.Engine.Octave;
                // armed deliberately absent:
                // capture never restores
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
                    _host?.Log("la.midi snapshot " +
                        "incompatible; fresh " +
                        "start");
                    return;
                }
                ReadRestoreState(obj);
                _snapshotRestored = true;
                _host?.Log("la.midi snapshot " +
                    "restored (open=" +
                    _restoreOpen +
                    ", armed never restores)");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.midi snapshot restore",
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
            _restoreMode =
                obj["mode"]?.GetValue<string>();
            _restoreRoot =
                obj["root"]?.GetValue<int>();
            _restoreOctave =
                obj["octave"]?.GetValue<int>();
        }

        // ---- restart restore ----

        private void LoadRestartRestore()
        {
            if (_host == null ||
                !_host.GetMidiConfig()
                    .RestoreState)
                return;
            var json = _host.GetIniValue(
                "midi", "restore.json");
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
                    _host.Log("la.midi restart " +
                        "restore: reopening " +
                        "keyboard window " +
                        "(disarmed)");
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.midi restart restore",
                    ex);
            }
        }

        private void ScheduleRestorePersist()
        {
            if (_host == null || _drained ||
                !_host.GetMidiConfig()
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
                !_host.GetMidiConfig()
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
                obj["left"] = _window!.Left;
                obj["top"] = _window.Top;
                obj["width"] = _window.Width;
                obj["height"] = _window.Height;
                obj["mode"] =
                    _window.Engine.Scale.Id;
                obj["root"] = _window.Engine.Root;
                obj["octave"] =
                    _window.Engine.Octave;
            }
            var json = obj.ToJsonString();
            if (json == _lastRestoreJson) return;
            _lastRestoreJson = json;
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "midi",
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
            // disarm + panic + port close +
            // handler removal inside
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
