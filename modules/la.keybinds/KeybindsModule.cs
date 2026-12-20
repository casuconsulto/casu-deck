using System;
using System.Collections.Generic;
using System.Reflection;
using CasuDeck.Contracts;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaKeybinds
{
    // la.keybinds entry (oz dec 19 15:43 boundary rule:
    // headless services are modules; dec 20 02:20
    // "extract"). naming: la.* is the module namespace
    // (la.pet, la.playa, la.irc), so la.keybinds.
    //
    // owns RegisterHotKey, the passive double-tap hook,
    // and registration lifecycle. the shell owns bind
    // resolution (registry + ini overrides + palette
    // capture/rebind rows -- palette keybind data stays
    // shell-side, read from the same resolved table the
    // host lends here) and action dispatch. no window,
    // no settings rows of its own: [keybinds] ini +
    // double_tap_ms are shell config the host resolves.
    //
    // swap: host drains this generation (Drain
    // unregisters every chord + hook) before activating
    // the next, so generations never 1409 each other.
    // fallback: bundled artifact + host last-good, same
    // as la.pet; a refused generation keeps the running
    // one holding the chords.
    public sealed class KeybindsModule : ICasuModule
    {
        public string Id => "la.keybinds";
        public string Version =>
            typeof(KeybindsModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        public int ContractVersion => 3;

        // palette-visible management commands; register/
        // suspend are shell-routed lifecycle actions, not
        // palette rows (they would be noise + a footgun).
        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = new[]
        {
            new ModuleCommandDescriptor
            {
                Id = "keybinds.status",
                Module = "keybinds",
                Title = "keybinds status",
                Description = "registered hotkeys + failures",
                Action = "keybinds-status",
                Keywords = "hotkeys keybinds registered failures",
            },
            new ModuleCommandDescriptor
            {
                Id = "keybinds.reregister",
                Module = "keybinds",
                Title = "re-register hotkeys",
                Description = "unregister all chords, register fresh",
                Action = "keybinds-register",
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
                host.Log, host.LogError);
        }

        public void Activate()
        {
            // at first boot the bar handle + resolved
            // binds may not exist yet (modules init before
            // the window); Register() defers honestly and
            // the shell re-triggers keybinds-register once
            // both exist. on swap/reload both exist and
            // chords come back immediately.
            Register();
        }

        public void OnConfigChanged() => Register();

        public string? ExecuteCommand(string action)
        {
            if (_engine == null || _host == null || _drained)
                throw new InvalidOperationException(
                    "la.keybinds generation not active");
            switch (action)
            {
                case "keybinds-register":
                    var report = Register();
                    return report == null
                        ? "hotkeys deferred (no window/binds yet)"
                        : report.Registered + "/" + report.Total +
                          " hotkeys registered" +
                          (report.Failures.Length > 0
                              ? "\n" + string.Join("\n",
                                  report.Failures)
                              : "");
                case "keybinds-suspend":
                    _engine.UnregisterAll();
                    _host.Log("hotkeys suspended " +
                        "(keybind capture listening)");
                    return null;
                case "keybinds-status":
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
                    throw new InvalidOperationException(
                        "unknown la.keybinds action " + action);
            }
        }

        private HotkeyRegistrationReport? Register()
        {
            if (_engine == null || _host == null || _drained)
                return null;
            var hwnd = _host.HotkeyWindowHandle;
            var binds = _host.GetKeybinds(out int doubleTapMs);
            if (hwnd == IntPtr.Zero || binds.Count == 0)
            {
                _host.Log("la.keybinds: registration deferred " +
                    "(hwnd=" + (hwnd == IntPtr.Zero
                        ? "none" : "set") + ", binds=" +
                    binds.Count + ")");
                return null;
            }
            _engine.Attach(hwnd);
            _lastReport = _engine.RegisterAll(binds, doubleTapMs);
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
