using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CasuDeck.Contracts;
using Laplaya.Core.Hub.Modules;

namespace LaplayaWpf.Services
{
    // shell implementation of the tier 2 host context:
    // what one module generation may touch. generation-
    // scoped and disposable -- at drain the host disposes
    // it, window registrations drop, and later calls are
    // refused by name (logged no-op) instead of acting
    // for a dead generation. holds no reference to the
    // module itself, so it cannot pin the generation.
    public sealed class ShellModuleContext :
        IModuleHostContext, IDisposable
    {
        private readonly AppServices _services;
        private readonly ModuleWindowRegistry _windows;
        private readonly Action<string> _requestOptions;
        private readonly Action<string>? _requestPalette;
        private readonly Action<string, string?,
            string, string>? _setStatusChip;
        private readonly Func<IntPtr>? _hotkeyHwnd;
        private readonly Func<(IReadOnlyList<
            HotkeyBindDescriptor>, int)>? _getKeybinds;
        private readonly Action<string>? _dispatchHotkey;
        private readonly Action<
            HotkeyRegistrationReport>? _reportHotkeys;
        private readonly Action<string> _showInfo;
        private readonly Action<string> _showError;
        private bool _drained;

        public string ModuleId { get; }
        public int Generation { get; }
        public string Source { get; }
        public string ModuleDir { get; }
        public string InstallDir => _services.ExeDir;
        public string CacheDir =>
            _services.Config.CacheDir;

        public ShellModuleContext(AppServices services,
            ModuleWindowRegistry windows,
            ModuleHost.GenerationInfo info,
            Action<string> requestOptions,
            Action<string> showInfo,
            Action<string> showError,
            Action<string>? requestPalette = null,
            Action<string, string?, string,
                string>? setStatusChip = null,
            Func<IntPtr>? hotkeyHwnd = null,
            Func<(IReadOnlyList<HotkeyBindDescriptor>,
                int)>? getKeybinds = null,
            Action<string>? dispatchHotkey = null,
            Action<HotkeyRegistrationReport>?
                reportHotkeys = null)
        {
            _services = services;
            _windows = windows;
            ModuleId = info.ModuleId;
            Generation = info.Generation;
            Source = info.Source;
            ModuleDir = info.ModuleDir;
            _requestOptions = requestOptions;
            _requestPalette = requestPalette;
            _setStatusChip = setStatusChip;
            _hotkeyHwnd = hotkeyHwnd;
            _getKeybinds = getKeybinds;
            _dispatchHotkey = dispatchHotkey;
            _reportHotkeys = reportHotkeys;
            _showInfo = showInfo;
            _showError = showError;
        }

        private bool Refuse(string what)
        {
            if (!_drained) return false;
            _services.Log.Write("module " + ModuleId +
                " gen " + Generation + " " + what +
                " refused: generation drained");
            return true;
        }

        public void Log(string message) =>
            _services.Log.Write(message);

        public void LogError(string message,
            Exception? error) =>
            _services.Log.Error(message, error);

        public string? GetIniValue(string section,
            string key)
        {
            var values = _services.Ini
                .SectionValuesCached(section);
            return values.TryGetValue(key, out var v)
                ? v : null;
        }

        public IReadOnlyDictionary<string, string>
            GetIniSection(string section) =>
            _services.Ini.SectionValuesCached(section);

        public async Task SetIniValuesAsync(
            IReadOnlyList<ModuleIniWrite> writes)
        {
            if (Refuse("ini write")) return;
            await _services.Ini.SetManyAsync(writes
                .Select(w => (w.Section, w.Key, w.Value)))
                .ConfigureAwait(false);
        }

        public IModuleWindowHandle RegisterWindow(
            object window,
            ModuleWindowDescriptor descriptor,
            Action<bool>? onFullscreenChanged = null)
        {
            if (window is not Window w)
                throw new ArgumentException(
                    "module window must be a wpf Window, " +
                    "got " + (window?.GetType().FullName ??
                        "null"));
            if (Refuse("window registration"))
                return new DeadHandle(descriptor.Key);
            return _windows.Register(ModuleId, Generation,
                w, descriptor, onFullscreenChanged);
        }

        public void RequestOptions(string focusGroup)
        {
            if (Refuse("options request")) return;
            _requestOptions(focusGroup);
        }

        public void RequestPalette(string mode)
        {
            if (Refuse("palette request")) return;
            _requestPalette?.Invoke(mode);
        }

        public void SetStatusChip(string id,
            string? label, string tooltip,
            string optionsGroup)
        {
            if (Refuse("status chip")) return;
            _setStatusChip?.Invoke(id, label,
                tooltip, optionsGroup);
        }

        private IDisposable? _audioSub;

        public IDisposable SubscribeAudio(
            Action<AudioBandsFrame> onFrame)
        {
            if (Refuse("audio subscription"))
                return new DeadHandle("audio");
            // generation-scoped: drain disposes the
            // subscription so a dead generation is
            // never called and cannot pin itself
            _audioSub = _services.Audio.Subscribe(
                frame =>
                {
                    if (!_drained) onFrame(frame);
                });
            return _audioSub;
        }

        public bool CeremonyActive =>
            _services.Keycaps.CeremonyActive;

        private IDisposable? _keycapSub;

        public IDisposable SubscribeKeycaps(
            Action<KeycapEvent> onKeycap,
            Action<bool> onCeremonyChanged)
        {
            if (Refuse("keycap subscription"))
                return new DeadHandle("keycaps");
            // generation-scoped like audio: drain
            // disposes, dead generation never called,
            // observer unregisters with last subscriber
            _keycapSub = _services.Keycaps.Subscribe(
                ev =>
                {
                    if (!_drained) onKeycap(ev);
                },
                active =>
                {
                    if (!_drained)
                        onCeremonyChanged(active);
                });
            return _keycapSub;
        }

        // la.keybinds seam (contract v3): only the
        // keybinds generation is lent these; other
        // modules get inert defaults by construction
        // (factory passes callbacks to every context,
        // but binds/dispatch are deck-global state the
        // shell resolves -- a module abusing them would
        // be visible in log + diagnostics report).
        public IntPtr HotkeyWindowHandle =>
            _drained ? IntPtr.Zero
                : _hotkeyHwnd?.Invoke() ?? IntPtr.Zero;

        public IReadOnlyList<HotkeyBindDescriptor>
            GetKeybinds(out int doubleTapMs)
        {
            if (_drained || _getKeybinds == null)
            {
                doubleTapMs = 350;
                return Array.Empty<HotkeyBindDescriptor>();
            }
            var (binds, ms) = _getKeybinds();
            doubleTapMs = ms;
            return binds;
        }

        public void DispatchHotkey(string action)
        {
            if (!Refuse("hotkey dispatch"))
                _dispatchHotkey?.Invoke(action);
        }

        public void ReportHotkeys(
            HotkeyRegistrationReport report)
        {
            if (!Refuse("hotkey report"))
                _reportHotkeys?.Invoke(report);
        }

        public void ShowInfo(string message)
        {
            if (!Refuse("info")) _showInfo(message);
        }

        public void ShowError(string message)
        {
            if (!Refuse("error")) _showError(message);
        }

        public void Dispose()
        {
            _drained = true;
            _audioSub?.Dispose();
            _audioSub = null;
            _keycapSub?.Dispose();
            _keycapSub = null;
            _windows.UnregisterGeneration(ModuleId,
                Generation);
        }

        private sealed class DeadHandle :
            IModuleWindowHandle
        {
            public DeadHandle(string key) => Key = key;
            public string Key { get; }
            public bool IsFullscreenHidden => false;
            public void SetPinned(bool pinned) { }
            public void Dispose() { }
        }
    }
}
