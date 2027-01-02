using System;
using System.Collections.Generic;
using System.Reflection;
using CasuDeck.Contracts;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaKeys
{
    // la.keys entry (oz dec 19 15:43 boundary rule;
    // dec 20 02:20 "extract" as la.keybinds; renamed
    // la.keys oz dec 25 2026, press/release suppress
    // binds same night). naming: la.* is the module
    // namespace (la.pet, la.playa, la.irc).
    //
    // owns RegisterHotKey, the keyboard hook lane
    // (passive double-tap + suppressing hold binds),
    // and registration lifecycle. the shell owns bind
    // resolution (registry + ini overrides + palette
    // capture/rebind rows) and action dispatch. no
    // window, no settings rows of its own: [keys] ini
    // (legacy [keybinds] migrated) + double_tap_ms are
    // shell config the host resolves.
    //
    // swap: host drains this generation (Drain
    // unregisters every chord + hook) before activating
    // the next, so generations never 1409 each other.
    // fallback: bundled artifact + host last-good, same
    // as la.pet; a refused generation keeps the running
    // one holding the chords.
    public sealed class KeysModule : ICasuModule
    {
        public string Id => "la.keys";
        public string Version =>
            typeof(KeysModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // v26: modal chord descriptor Kind/Sequence
        // + armed-indicator callback; a pre-v26
        // shell refuses this generation by name
        // instead of downgrading sequences to chords.
        // (v16 was hold descriptor + esc-arm seam.)
        public int ContractVersion => 26;

        // palette-visible management commands; register/
        // suspend are shell-routed lifecycle actions, not
        // palette rows (they would be noise + a footgun).
        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = new[]
        {
            new ModuleCommandDescriptor
            {
                Id = "keys.status",
                Module = "keys",
                Title = "keys status",
                Description = "registered hotkeys + failures",
                Action = "keys-status",
                Keywords = "hotkeys keybinds registered failures",
            },
            new ModuleCommandDescriptor
            {
                Id = "keys.reregister",
                Module = "keys",
                Title = "re-register hotkeys",
                Description = "unregister all chords, register fresh",
                Action = "keys-register",
                Keywords = "hotkeys keybinds reregister refresh",
            },
        };

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } =
            Array.Empty<ModuleSettingsRowDescriptor>();

        private IModuleHostContext? _host;
        private HotkeyEngine? _engine;
        private bool _drained;
        private HotkeyRegistrationReport? _lastReport;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            _engine = new HotkeyEngine(
                new Win32HotkeyRegistrar(),
                action => host.DispatchHotkey(action),
                host.Log, host.LogError,
                indicator =>
                    host.NotifyModalChordArmed(indicator));
        }

        public void Activate()
        {
            // at first boot the bar handle + resolved
            // binds may not exist yet (modules init before
            // the window); Register() defers honestly and
            // the shell re-triggers keys-register once
            // both exist. on swap/reload both exist and
            // chords come back immediately.
            Register();
        }

        public void OnConfigChanged() => Register();

        // capture suspend broadcast: unregister chords
        // + hook (synthetic releases first, engine-side)
        // so capture sees raw keys; resume re-registers
        // through the shell keys-register path, this
        // handler only stands down.
        public void OnKeybindCaptureSuspendChanged(
            bool suspended)
        {
            if (suspended && _engine != null && !_drained)
            {
                _engine.UnregisterAll();
                _host?.Log("la.keys: capture suspend, " +
                    "chords + hook unregistered");
            }
        }

        public string? ExecuteCommand(string action)
        {
            if (_engine == null || _host == null || _drained)
                throw new InvalidOperationException(
                    "la.keys generation not active");
            switch (action)
            {
                case "keys-register":
                    var report = Register();
                    return report == null
                        ? "hotkeys deferred (no window/binds yet)"
                        : report.Registered + "/" + report.Total +
                          " hotkeys registered" +
                          (report.Failures.Length > 0
                              ? "\n" + string.Join("\n",
                                  report.Failures)
                              : "");
                case "keys-suspend":
                    _engine.UnregisterAll();
                    _host.Log("hotkeys suspended " +
                        "(keybind capture listening)");
                    return null;
                case "keys-status":
                    return _lastReport == null
                        ? "hotkeys not registered yet"
                        : _lastReport.Registered + "/" +
                          _lastReport.Total +
                          " hotkeys registered" +
                          (_lastReport.Failures.Length > 0
                              ? "\n" + string.Join("\n",
                                  _lastReport.Failures)
                              : "");
                default:
                    // keys-esc-arm:<slug>:<0|1> /
                    // keys-enter-arm:<slug>:<0|1>:
                    // conditional esc/enter arming from
                    // the host seam (contract v16/v18).
                    if (TryArm(action, "keys-esc-arm:",
                            _engine.SetEscArmed) ||
                        TryArm(action, "keys-enter-arm:",
                            _engine.SetEnterArmed))
                        return null;
                    throw new InvalidOperationException(
                        "unknown la.keys action " + action);
            }
        }

        // parse one conditional-arm action; false =
        // not this prefix (or malformed), caller tries
        // the next / refuses by name. unknown slug is
        // logged by name, never silent.
        private bool TryArm(string action, string prefix,
            Func<string, bool, bool> setArmed)
        {
            if (!action.StartsWith(prefix,
                    StringComparison.Ordinal))
                return false;
            var rest = action.Substring(prefix.Length);
            int cut = rest.LastIndexOf(':');
            if (cut <= 0) return false;
            var slug = rest.Substring(0, cut);
            bool armed = rest.Substring(cut + 1) == "1";
            if (!setArmed(slug, armed))
                _host!.Log("la.keys: " + prefix +
                    " for unknown hold bind " + slug);
            return true;
        }

        private HotkeyRegistrationReport? Register()
        {
            if (_engine == null || _host == null || _drained)
                return null;
            var hwnd = _host.HotkeyWindowHandle;
            var binds = _host.GetKeybinds(out int doubleTapMs);
            if (hwnd == IntPtr.Zero || binds.Count == 0)
            {
                _host.Log("la.keys: registration deferred " +
                    "(hwnd=" + (hwnd == IntPtr.Zero
                        ? "none" : "set") + ", binds=" +
                    binds.Count + ")");
                return null;
            }
            _engine.Attach(hwnd);
            _lastReport = _engine.RegisterAll(binds,
                doubleTapMs, _host.ModalTimeoutMs);
            _host.ReportHotkeys(_lastReport);
            return _lastReport;
        }

        public string? CaptureSnapshot() => null;
        public void RestoreSnapshot(string? snapshotJson) { }

        public void Drain()
        {
            _drained = true;
            // unregister BEFORE the next generation
            // activates: the swap-order guarantee.
            _engine?.Dispose();
            _engine = null;
        }

        public void Dispose() => Drain();
    }
}

// module channel publish proof (comment only, oz dec 20)
