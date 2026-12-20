using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CasuDeck.Contracts
{
    // casu-deck hot-swap tier 2 contracts (docs/hot-swap.md,
    // oz go dec 19 2026). this assembly lives in the default
    // load context forever; a module generation lives in a
    // collectible context and may only touch the shell
    // through these types (+ Laplaya.Core pure logic).
    // anything module-typed that leaks into shell statics,
    // event handlers, or dispatcher queues pins the old
    // generation -- the host therefore only ever holds
    // these interfaces, drops them at drain, and verifies
    // unload by weak reference.
    //
    // compatibility is a plain integer contract version,
    // checked twice (manifest, then the constructed
    // module) with an honest refusal naming both numbers.
    // bump Current only for breaking shape changes; the
    // host accepts [MinSupported, Current].
    // v2 (oz dec 19 2026): host subscriptions --
    // SubscribeAudio (audio reactivity) +
    // SubscribeKeycaps/CeremonyActive (keyboard
    // transform). additive for the shell, but a v2
    // module calling them on a v1 shell would die with
    // a missing method mid-activation, so the manifest
    // gate refuses it by name instead and the last-good
    // generation keeps running until the shell updates.
    // v1 modules still load: MinSupported stays 1.
    // v3 (oz dec 20 2026 "extract"): la.keybinds
    // headless module -- host lends the bar window
    // handle, the resolved bind table, hotkey dispatch,
    // and a registration report sink. a v3 module on a
    // v2 shell is refused by name at the manifest gate;
    // last-good keeps the chords until the shell updates.
    // v1/v2 modules still load.
    public static class ContractVersion
    {
        public const int Current = 3;
        public const int MinSupported = 1;

        public static bool IsCompatible(int version,
            out string error)
        {
            if (version >= MinSupported &&
                version <= Current)
            {
                error = "";
                return true;
            }
            error = "contract version " + version +
                " not supported (host accepts " +
                MinSupported + ".." + Current + ")";
            return false;
        }
    }

    // one palette/keybind/cheatsheet command, as data.
    // mirrors Laplaya.Core CommandDef field for field so
    // the host can fold module commands into the one
    // registry atomically; dispatch routes by Action to
    // the owning module's ExecuteCommand.
    public sealed class ModuleCommandDescriptor
    {
        public string Id { get; set; } = "";      // pet.toggle
        public string Module { get; set; } = "";  // pet
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Action { get; set; } = "";  // pet-toggle
        public string Keywords { get; set; } = "";
    }

    // one settings row a module declares. kind mirrors
    // the options registry vocabulary
    // (bool|int|double|enum|text|secret); the shell owns
    // rendering + ini persistence, the module owns the
    // meaning. rows are declared up front so the host can
    // validate + list them before activation.
    public sealed class ModuleSettingsRowDescriptor
    {
        public string Section { get; set; } = "";
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public string Group { get; set; } = "";
        public string Kind { get; set; } = "text";
        public string Default { get; set; } = "";
        public string Help { get; set; } = "";
        public double? Min { get; set; }
        public double? Max { get; set; }
        // slider/stepper increment; null derives
        // in the row (int 1, double range/100)
        public double? Step { get; set; }
        public string[] Choices { get; set; } =
            Array.Empty<string>();
    }

    // a module window the shell tracks. the shell owns
    // topmost policy, the passkey-ceremony topmost drop,
    // and fullscreen tracking for every registered
    // window; the module owns the window itself.
    // defaultPinned is the module's ask (pet: the named
    // always-on-top exception, oz dec 19 2026); the
    // ceremony drop overrides it temporarily regardless.
    public sealed class ModuleWindowDescriptor
    {
        public string Key { get; set; } = "";   // pet
        public string Title { get; set; } = "";
        public bool DefaultPinned { get; set; }
        public bool HideOnFullscreen { get; set; }
        // click-through overlay (per-pixel alpha / ws_ex
        // transparent): shell never focuses it, ceremony
        // drop still clears its topmost.
        public bool ClickThrough { get; set; }
    }

    // shell-side registration for one module window.
    // dispose unregisters; the host force-unregisters a
    // whole generation at drain, so a module that forgets
    // cannot pin itself through the shell. fullscreen
    // changes arrive via the callback handed to
    // RegisterWindow (shell probe, module reaction) --
    // the handle only reports current state.
    public interface IModuleWindowHandle : IDisposable
    {
        string Key { get; }
        bool IsFullscreenHidden { get; }
        void SetPinned(bool pinned);
    }

    // one ini write. value null removes the key.
    public sealed class ModuleIniWrite
    {
        public string Section { get; set; } = "";
        public string Key { get; set; } = "";
        public string? Value { get; set; }
    }

    // one audio-analysis frame the host publishes to
    // subscribed modules (oz dec 19 16:16 cst: pet
    // audio reactivity, la.playa source now,
    // system-wide loopback later behind this same
    // seam -- source swaps, frame shape does not).
    // bands are 0..1 energies; spectrum/scope/wave
    // are downsampled render arrays (spectrum 0..1
    // ratios log-freq, scope -1..1, wave peak
    // envelope 0..1). local analysis only: nothing
    // here is stored or transmitted by the host.
    public sealed class AudioBandsFrame
    {
        public bool Playing { get; set; }
        public string Source { get; set; } = "";
        public double Bass { get; set; }
        public double Mids { get; set; }
        public double Highs { get; set; }
        public double Level { get; set; }
        public double[] Spectrum { get; set; } =
            Array.Empty<double>();
        public double[] Scope { get; set; } =
            Array.Empty<double>();
        public double[] Wave { get; set; } =
            Array.Empty<double>();
    }

    // one physical keycap press/release the host
    // observer forwards to subscribed modules (oz
    // dec 19 2026 keyboard transform). scan code
    // (set 1) + extended flag is the position
    // identity; virtual key rides along as fallback.
    // privacy contract, binding on host + consumer:
    // local render state only -- no buffer, history,
    // log, persistence, or transmission of key data
    // ever; identity lights that keycap that frame
    // and is dropped. the host observer exists only
    // while a module subscribes (the pet subscribes
    // only under its opt-in setting, default off),
    // stops forwarding during the passkey ceremony,
    // and best-effort excludes password fields
    // (imperfect, named in docs/la-pet.md).
    public sealed class KeycapEvent
    {
        public int ScanCode { get; set; }
        public bool Extended { get; set; }
        public int VirtualKey { get; set; }
        public bool Down { get; set; }
    }

    // one resolved keybind, as data (la.keybinds,
    // contract v3). the shell owns bind resolution
    // (registry defaults + ini [keybinds] overrides +
    // palette capture/rebind rows); the keybinds module
    // owns RegisterHotKey + the passive double-tap hook
    // and reports back. modifiers is the core
    // HotkeyModifiers flag value, carried as int so
    // contracts stays dependency-free.
    public sealed class HotkeyBindDescriptor
    {
        public string Slug { get; set; } = "";
        public string Action { get; set; } = "";
        public string Label { get; set; } = "";
        public string Display { get; set; } = "";
        public int Modifiers { get; set; }
        public int VirtualKey { get; set; }
        public bool DoubleTap { get; set; }
    }

    // registration outcome the keybinds module reports
    // after every (re)register: logical binds taken /
    // total + named failures (1409 another app owns it,
    // hook install refused). shell diagnostics +
    // palette rebind result read this, never a guess.
    public sealed class HotkeyRegistrationReport
    {
        public int Registered { get; set; }
        public int Total { get; set; }
        public string[] Failures { get; set; } =
            Array.Empty<string>();
    }

    // what the shell lends a module generation. every
    // member is shell-owned and generation-scoped: the
    // context is dropped with the generation, and calls
    // after drain are refused by the shell implementation
    // (logged, no-op) rather than reaching into a dead
    // generation's behalf.
    public interface IModuleHostContext
    {
        string ModuleId { get; }
        int Generation { get; }
        // where this generation was loaded from
        // (modules_dir override, bundled install artifact,
        // or last-good store) -- diagnostics honesty.
        string Source { get; }
        string ModuleDir { get; }
        string InstallDir { get; }
        string CacheDir { get; }

        void Log(string message);
        void LogError(string message, Exception? error);

        // ini is the shared config/state store; modules
        // read their section and write state keys through
        // here, never by opening the file themselves.
        string? GetIniValue(string section, string key);
        IReadOnlyDictionary<string, string>
            GetIniSection(string section);
        Task SetIniValuesAsync(
            IReadOnlyList<ModuleIniWrite> writes);

        // register a wpf Window (as object: contracts has
        // no wpf reference) for shell topmost / ceremony /
        // fullscreen tracking. onFullscreenChanged(true)
        // means a fullscreen app owns the screen and the
        // module should step aside; false = come back.
        IModuleWindowHandle RegisterWindow(object window,
            ModuleWindowDescriptor descriptor,
            Action<bool>? onFullscreenChanged = null);

        // ask the shell to open options focused on a
        // settings group (pet.settings). unknown groups
        // open plain options.
        void RequestOptions(string focusGroup);

        // ask the shell to open the command palette in
        // a named sub-mode (pet.preview registry
        // dispatch, oz dec 19). unknown modes open the
        // plain palette.
        void RequestPalette(string mode);

        // status chip on the app bar (oz dec 19
        // 20:23 cst: keyboard indicator lives on
        // la.playa/app bar, NOT attached to the
        // pet). label null hides. click opens
        // options at optionsGroup. default no-op
        // so older hosts/modules stay compatible.
        void SetStatusChip(string id, string? label,
            string tooltip, string optionsGroup) { }

        // subscribe to host audio bands (~20fps cap,
        // ui thread). dispose unsubscribes; the host
        // stops analysis polling when the last
        // subscriber leaves. frames keep arriving
        // while paused (Playing=false) so consumers
        // decay instead of snapping.
        IDisposable SubscribeAudio(
            Action<AudioBandsFrame> onFrame);

        // passkey ceremony (windows hello / picker)
        // is up right now. shell-owned: the same
        // drop/restore that clears topmost sets it.
        bool CeremonyActive { get; }

        // subscribe to physical keycap events (ui
        // thread) + ceremony changes. dispose
        // unsubscribes; the host raw-input observer
        // unregisters when the last subscriber
        // leaves, so no subscription = no key
        // observation anywhere in the shell.
        // onCeremonyChanged(true) means forwarding
        // has already stopped; consumers end any
        // key-driven form immediately.
        IDisposable SubscribeKeycaps(
            Action<KeycapEvent> onKeycap,
            Action<bool> onCeremonyChanged);

        // la.keybinds seam (contract v3, headless: no
        // window of its own). the bar window handle
        // RegisterHotKey posts WM_HOTKEY to; IntPtr.Zero
        // until the shell window exists, module defers
        // and the shell re-triggers registration.
        // default members keep older hosts/modules
        // compatible; a v3 module never runs on them
        // (manifest gate), so defaults are inert only.
        IntPtr HotkeyWindowHandle => IntPtr.Zero;

        // resolved binds + double-tap window, read at
        // every (re)register so rebinds/overrides the
        // shell resolved are what actually registers.
        IReadOnlyList<HotkeyBindDescriptor> GetKeybinds(
            out int doubleTapMs)
        {
            doubleTapMs = 350;
            return Array.Empty<HotkeyBindDescriptor>();
        }

        // a chord/double-tap fired: shell dispatches
        // the action through the one command registry.
        void DispatchHotkey(string action) { }

        // registration outcome sink (diagnostics +
        // rebind result). generation-scoped like the
        // rest: drained generations are refused.
        void ReportHotkeys(
            HotkeyRegistrationReport report) { }

        void ShowInfo(string message);
        void ShowError(string message);
    }

    // the module itself. lifecycle, driven by the host:
    //   construct (parameterless) -> read Id / Version /
    //   ContractVersion / Commands / SettingsRows
    //   (health check + shadow registry, nothing visible)
    //   -> Initialize(host) -> RestoreSnapshot(old json)
    //   -> Activate() -> [ExecuteCommand /
    //   OnConfigChanged]* -> Drain() -> Dispose()
    // snapshot is a json string the module owns the
    // schema of (version it inside the json); an
    // incompatible snapshot must mean fresh start +
    // log, never a crash loop.
    public interface ICasuModule : IDisposable
    {
        string Id { get; }              // la.pet
        string Version { get; }         // module's own
        int ContractVersion { get; }
        IReadOnlyList<ModuleCommandDescriptor> Commands
            { get; }
        IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; }

        void Initialize(IModuleHostContext host);
        string? CaptureSnapshot();
        void RestoreSnapshot(string? snapshotJson);
        void Activate();
        void OnConfigChanged();

        // run one of this module's command actions.
        // returns an info message for the shell to show,
        // or null for silence. throw = error toast with
        // the message; the module stays loaded.
        string? ExecuteCommand(string action);

        // stop accepting work, persist state, close
        // windows/timers/hooks. after Drain returns the
        // host disposes and unloads the generation; any
        // root the module leaves behind makes it a
        // zombie, named in log + diagnostics.
        void Drain();
    }
}
