using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;
using Laplaya.Core.Hub.Modules;
using LaplayaWpf.Windows;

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
        private readonly Action<string, string,
            Action>? _showIrcToast;
        private readonly Action? _ircPanelOpened;
        private readonly Action? _dismissIrcToasts;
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
                reportHotkeys = null,
            Action<string, string, Action>?
                showIrcToast = null,
            Action? ircPanelOpened = null,
            Action? dismissIrcToasts = null)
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
            _showIrcToast = showIrcToast;
            _ircPanelOpened = ircPanelOpened;
            _dismissIrcToasts = dismissIrcToasts;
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

        // la.irc seam (contract v4): shell lends
        // resolved config + deck-owned services; the
        // module owns window + bouncer client.
        public IrcConfigSnapshot GetIrcConfig()
        {
            var cfg = _services.Config;
            return new IrcConfigSnapshot
            {
                BouncerBaseUrl = cfg.BouncerBaseUrl,
                BouncerUploadTokenUrl =
                    cfg.BouncerUploadTokenUrl,
                BouncerUser = cfg.BouncerUser,
                BouncerNotifyTacitus =
                    cfg.BouncerNotifyTacitus,
                BouncerNotifyCoalesceSecs =
                    cfg.BouncerNotifyCoalesceSecs,
                BouncerMaxMessages =
                    cfg.BouncerMaxMessages,
                BouncerReconnectMaxSecs =
                    cfg.BouncerReconnectMaxSecs,
                UploadImageCapMb = cfg.UploadImageCapMb,
                UploadMediaCapMb = cfg.UploadMediaCapMb,
                UploadTextCapMb = cfg.UploadTextCapMb,
                AnsiFontCap = cfg.AnsiFontCap,
                AnsiFontFloor = cfg.AnsiFontFloor,
                ComposerPrompt = cfg.ComposerPrompt,
                ComposerFont = cfg.ComposerFont,
                ComposerHistoryMax =
                    cfg.ComposerHistoryMax,
                ComposerShowSendButton =
                    cfg.ComposerShowSendButton,
                CaretStyle = cfg.CaretStyle,
                CaretBlinkMs = cfg.CaretBlinkMs,
                CaretGapPx = cfg.CaretGapPx,
                EditorMode =
                    EditorModes.Name(cfg.EditorMode),
                VimShell = cfg.VimShell,
                VimNormalEnterSends =
                    cfg.VimNormalEnterSends,
                SelectAllDoubleCtrlA =
                    cfg.SelectAllDoubleCtrlA,
                RestoreState = cfg.RestoreState,
            };
        }

        public void ShowIrcToast(string title,
            string text, Action onClick)
        {
            if (!Refuse("irc toast"))
                _showIrcToast?.Invoke(title, text,
                    onClick);
        }

        public void NotifyIrcPanelOpened()
        {
            if (!Refuse("irc panel opened"))
                _ircPanelOpened?.Invoke();
        }

        public async Task<string> ShareUploadAsync(
            byte[] png, string fileName, string altText)
        {
            if (Refuse("share upload")) return "";
            var upload = _services.ShareUpload;
            if (upload == null) return "";
            return await upload(png, fileName, altText)
                .ConfigureAwait(false);
        }

        public async Task<PasskeyLoginResult>
            PasskeyLoginAsync(string baseUrl, IntPtr hwnd)
        {
            if (Refuse("passkey login"))
                return new PasskeyLoginResult
                {
                    Error = "passkey login refused: " +
                        "generation drained",
                };
            var (body, error) = await PasskeyAuth
                .LoginAsync(baseUrl, hwnd)
                .ConfigureAwait(false);
            return new PasskeyLoginResult
            {
                Body = body, Error = error,
            };
        }

        public Task<string> RunVimShellAsync(
            string shell, string command)
        {
            if (Refuse("vim shell"))
                return Task.FromResult(
                    "shell unavailable (drained)");
            return VimShell.RunAsync(shell, command);
        }

        public void AttachWindowPin(object window,
            string key)
        {
            if (window is not Window w)
                throw new ArgumentException(
                    "module window must be a wpf Window");
            if (Refuse("window pin")) return;
            WindowPin.Attach(w, _services.Ini, key);
            _pinnedWindows.Add(
                new WeakReference<Window>(w));
        }

        public void BringWindowToFront(object window,
            string label)
        {
            if (window is not Window w) return;
            if (Refuse("bring to front")) return;
            TransientFocus.BringToFront(w,
                m => _services.Log.Write(m), label);
        }

        private readonly List<IDisposable>
            _textSelections = new List<IDisposable>();
        private readonly List<WeakReference<Window>>
            _pinnedWindows =
                new List<WeakReference<Window>>();

        public IDisposable AttachTextSelection(
            object scope,
            Func<IReadOnlyList<object>> blocks,
            Func<object, object?>? interceptDown = null,
            Action<object?>? clickFallback = null,
            Func<object, bool>? ignoreDown = null)
        {
            if (scope is not FrameworkElement el)
                throw new ArgumentException(
                    "text selection scope must be a " +
                    "framework element");
            if (Refuse("text selection"))
                return new DeadHandle("text-selection");
            var selection = new TextSelection(el,
                () => blocks().OfType<TextBlock>()
                    .ToList(),
                interceptDown == null ? null
                    : e => interceptDown(e),
                clickFallback == null ? null
                    : token => clickFallback(token),
                ignoreDown == null ? null
                    : e => ignoreDown(e));
            // generation-scoped: drain disposes, so a
            // dead generation's scopes unhook and its
            // live selection cannot pin it
            _textSelections.Add(selection);
            return selection;
        }

        public IReadOnlyList<object> TextBlocksUnder(
            object root) =>
            root is DependencyObject dep
                ? TextSelection.BlocksUnder(dep)
                    .Cast<object>().ToList()
                : Array.Empty<object>();

        public string CurrentTextSelection =>
            TextSelection.CurrentText;

        public void ClearTextSelection() =>
            TextSelection.ClearCurrent();

        public object? VisualParentOf(object? node) =>
            VisualAncestor.ParentOf(
                node as DependencyObject);

        public object? ContainerFromElement(
            object control, object? source) =>
            control is ItemsControl items
                ? VisualAncestor.ContainerFromElement(
                    items, source as DependencyObject)
                : null;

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
            foreach (var selection in _textSelections)
            {
                try { selection.Dispose(); }
                catch { /* drain continues */ }
            }
            _textSelections.Clear();
            // toast click callbacks reference the old
            // generation's window; dismissing them at
            // drain is what keeps the generation
            // collectible (la.irc extraction)
            try { _dismissIrcToasts?.Invoke(); }
            catch { /* drain continues */ }
            // pin entries root the window until Closed;
            // a never-shown module window never raises
            // it (la.irc gen 3 zombie, dec 20 2026)
            foreach (var weak in _pinnedWindows)
                if (weak.TryGetTarget(out var pinned))
                    WindowPin.Detach(pinned);
            _pinnedWindows.Clear();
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
