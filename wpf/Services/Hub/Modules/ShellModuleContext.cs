using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CasuDeck.Contracts;
using Laplaya.Core;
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
        // declared surfaces (contract v20):
        // (moduleId, generation, surfaceId, label,
        // tooltip) / (..., surfaceId, count),
        // identity stamped here, never module-read
        private readonly Action<string, int, string,
            string?, string>? _setStatusChip;
        private readonly Action<string, int, string,
            int>? _setSurfaceBadge;
        private readonly Action<string, int, string,
            bool>? _setSurfaceActive;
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
        private readonly Func<Action<IReadOnlyList<object>>,
            IDisposable>? _subscribeApprovalsFeed;
        private readonly Action<int>? _setApprovalsBadge;
        private readonly Action<string, string, string,
            string>? _showApprovalToast;
        private readonly Action<string>?
            _dismissApprovalToasts;
        private readonly Func<IReadOnlyList<string>>?
            _visibleApprovalToastIds;
        private readonly Func<bool>? _foregroundFullscreen;
        private readonly Func<string, string>?
            _bindDisplay;
        private readonly Func<
            PaletteRegistrySnapshot>?
            _paletteRegistry;
        private readonly Func<string, string?,
            Task<PaletteBindResult>>?
            _applyPaletteBind;
        private readonly Action?
            _suspendHotkeysForCapture;
        private readonly Func<Task>?
            _resumeHotkeysAfterCapture;
        private readonly Func<
            PromptManifestSnapshot>?
            _promptManifest;
        private readonly Func<
            Action<PromptManifestSnapshot>,
            IDisposable>? _subscribePromptManifest;
        private readonly Func<string, string?,
            string?, Action<string>?,
            CancellationToken,
            Task<PromptDispatchResult>>?
            _dispatchPrompt;
        private readonly IOptionsShellActions?
            _optionsActions;
        private readonly Action? _showQueue;
        private readonly Func<Action<CastStateSnapshot>,
            IDisposable>? _subscribeCastState;
        // library/queue/player cast routing into
        // the la.cast generation (contract v10):
        // (internal action, args json) -> error
        // text, or null when no cast generation
        // is loaded and the caller must fall
        // back to the direct daemon verb so
        // library cast survives module-down.
        private readonly Func<string, string,
            Task<string?>>? _castRoute;
        // la.screenshots presentation + share
        // routing (contract v11): toast/clipboard
        // shell-owned, share parks + routes into
        // the la.screenshots generation (null =
        // module down, named at the call site).
        private readonly Action<string, uint>?
            _showScreenshotUploaded;
        private readonly Func<string, bool>?
            _copyScreenshotUrl;
        private readonly Action<string>?
            _showScreenshotStatus;
        private readonly Func<byte[], string, string,
            Task<string?>>? _routeScreenshotShare;
        // la.themes lending (contract v13): the
        // options manual font pick is shell-held
        // state; an apply notifies pet/options
        // through the shell. brush dictionary
        // mutation + bundled fonts are lent
        // directly below (ThemeBrushes /
        // FontResources), no delegate needed.
        private readonly Func<string?>?
            _themesManualFontChain;
        private readonly Action?
            _themesClearManualFont;
        private readonly Action<string, string>?
            _themesApplied;
        // options theme combo/picker routing into
        // the la.themes generation (contract v8
        // seam, rerouted at v13 extraction):
        // action -> error text, or null when no
        // themes generation is loaded and the
        // caller names the failure (current theme
        // keeps rendering either way).
        private readonly Func<string,
            Task<string?>>? _themesRoute;
        // la.toasts bridge (contract v14): raise
        // entry for every surface, sink
        // subscription + click dispatch + stack
        // report for the la.toasts generation
        // only, origin cleanup at drain.
        private readonly Action<string, string,
            string, string, Action?, string, int>?
            _raiseToast;
        private readonly Func<IToastSink, int,
            IDisposable>? _subscribeToasts;
        private readonly Action<string, string>?
            _dispatchToastClick;
        private readonly Action<
            IReadOnlyList<string>, int>?
            _reportToastState;
        private readonly Action<string, string,
            string>? _toastSettled;
        private readonly Action<string, int>?
            _dropToastOrigin;
        // declared-dependency state (contract v16):
        // host-supervised sidecars, read-only here.
        private readonly Func<string,
            ModuleDependencyState>?
            _dependencyState;
        private readonly Func<IReadOnlyList<
            ModuleDependencyState>>?
            _dependencyStates;
        private readonly Func<bool>?
            _keybindCaptureSuspended;
        private readonly Action<string, bool>?
            _setHoldEscArmed;
        private readonly Action<string, bool>?
            _setHoldEnterArmed;
        // la.lay overlay seam (contract v17):
        // tenant registration + host snapshot /
        // subscription, routed to the module host's
        // aggregation registry with shell-stamped
        // identity.
        private readonly Func<
            OverlayElementDescriptor,
            IOverlayElementHandle>?
            _registerOverlayElement;
        private readonly Func<IReadOnlyList<
            OverlayElementSnapshot>>?
            _overlayElements;
        private readonly Func<Action<IReadOnlyList<
            OverlayElementSnapshot>>, IDisposable>?
            _subscribeOverlayElements;
        // la.broker capability seam (contract v19):
        // this generation's session from the module
        // host's engine, identity shell-stamped.
        // resolved once; the engine withdraws the
        // generation's registrations at drain and
        // the session refuses later registration.
        private readonly Func<IBrokerSession>?
            _brokerSession;
        private IBrokerSession? _broker;
        private IDisposable? _overlaySubscription;
        private IDisposable? _toastSubscription;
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
            Action<string, int, string, string?,
                string>? setStatusChip = null,
            Action<string, int, string, int>?
                setSurfaceBadge = null,
            Action<string, int, string, bool>?
                setSurfaceActive = null,
            Func<IntPtr>? hotkeyHwnd = null,
            Func<(IReadOnlyList<HotkeyBindDescriptor>,
                int)>? getKeybinds = null,
            Action<string>? dispatchHotkey = null,
            Action<HotkeyRegistrationReport>?
                reportHotkeys = null,
            Action<string, string, Action>?
                showIrcToast = null,
            Action? ircPanelOpened = null,
            Action? dismissIrcToasts = null,
            Func<Action<IReadOnlyList<object>>,
                IDisposable>? subscribeApprovalsFeed = null,
            Action<int>? setApprovalsBadge = null,
            Action<string, string, string, string>?
                showApprovalToast = null,
            Action<string>? dismissApprovalToasts = null,
            Func<IReadOnlyList<string>>?
                visibleApprovalToastIds = null,
            Func<bool>? foregroundFullscreen = null,
            Func<string, string>? bindDisplay = null,
            Func<PaletteRegistrySnapshot>?
                paletteRegistry = null,
            Func<string, string?,
                Task<PaletteBindResult>>?
                applyPaletteBind = null,
            Action? suspendHotkeysForCapture = null,
            Func<Task>?
                resumeHotkeysAfterCapture = null,
            Func<PromptManifestSnapshot>?
                promptManifest = null,
            Func<Action<PromptManifestSnapshot>,
                IDisposable>?
                subscribePromptManifest = null,
            Func<string, string?, string?,
                Action<string>?, CancellationToken,
                Task<PromptDispatchResult>>?
                dispatchPrompt = null,
            IOptionsShellActions? optionsActions =
                null,
            Action? showQueue = null,
            Func<Action<CastStateSnapshot>,
                IDisposable>? subscribeCastState =
                null,
            Func<string, string, Task<string?>>?
                castRoute = null,
            Action<string, uint>?
                showScreenshotUploaded = null,
            Func<string, bool>?
                copyScreenshotUrl = null,
            Action<string>?
                showScreenshotStatus = null,
            Func<byte[], string, string,
                Task<string?>>?
                routeScreenshotShare = null,
            Func<string?>?
                themesManualFontChain = null,
            Action? themesClearManualFont = null,
            Action<string, string>?
                themesApplied = null,
            Func<string, Task<string?>>?
                themesRoute = null,
            Action<string, string, string, string,
                Action?, string, int>?
                raiseToast = null,
            Func<IToastSink, int, IDisposable>?
                subscribeToasts = null,
            Action<string, string>?
                dispatchToastClick = null,
            Action<IReadOnlyList<string>, int>?
                reportToastState = null,
            Action<string, string, string>?
                toastSettled = null,
            Action<string, int>?
                dropToastOrigin = null,
            Func<string, ModuleDependencyState>?
                dependencyState = null,
            Func<IReadOnlyList<
                ModuleDependencyState>>?
                dependencyStates = null,
            Func<bool>? keybindCaptureSuspended =
                null,
            Action<string, bool>? setHoldEscArmed =
                null,
            Action<string, bool>? setHoldEnterArmed =
                null,
            Func<OverlayElementDescriptor,
                IOverlayElementHandle>?
                registerOverlayElement = null,
            Func<IReadOnlyList<
                OverlayElementSnapshot>>?
                overlayElements = null,
            Func<Action<IReadOnlyList<
                OverlayElementSnapshot>>, IDisposable>?
                subscribeOverlayElements = null,
            Func<IBrokerSession>? brokerSession = null)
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
            _setSurfaceBadge = setSurfaceBadge;
            _setSurfaceActive = setSurfaceActive;
            _hotkeyHwnd = hotkeyHwnd;
            _getKeybinds = getKeybinds;
            _dispatchHotkey = dispatchHotkey;
            _reportHotkeys = reportHotkeys;
            _showInfo = showInfo;
            _showError = showError;
            _showIrcToast = showIrcToast;
            _ircPanelOpened = ircPanelOpened;
            _dismissIrcToasts = dismissIrcToasts;
            _subscribeApprovalsFeed =
                subscribeApprovalsFeed;
            _setApprovalsBadge = setApprovalsBadge;
            _showApprovalToast = showApprovalToast;
            _dismissApprovalToasts =
                dismissApprovalToasts;
            _visibleApprovalToastIds =
                visibleApprovalToastIds;
            _foregroundFullscreen =
                foregroundFullscreen;
            _bindDisplay = bindDisplay;
            _paletteRegistry = paletteRegistry;
            _applyPaletteBind = applyPaletteBind;
            _suspendHotkeysForCapture =
                suspendHotkeysForCapture;
            _resumeHotkeysAfterCapture =
                resumeHotkeysAfterCapture;
            _promptManifest = promptManifest;
            _subscribePromptManifest =
                subscribePromptManifest;
            _dispatchPrompt = dispatchPrompt;
            _optionsActions = optionsActions;
            _showQueue = showQueue;
            _subscribeCastState =
                subscribeCastState;
            _castRoute = castRoute;
            _showScreenshotUploaded =
                showScreenshotUploaded;
            _copyScreenshotUrl = copyScreenshotUrl;
            _showScreenshotStatus =
                showScreenshotStatus;
            _routeScreenshotShare =
                routeScreenshotShare;
            _themesManualFontChain =
                themesManualFontChain;
            _themesClearManualFont =
                themesClearManualFont;
            _themesApplied = themesApplied;
            _themesRoute = themesRoute;
            _raiseToast = raiseToast;
            _subscribeToasts = subscribeToasts;
            _dispatchToastClick =
                dispatchToastClick;
            _reportToastState = reportToastState;
            _toastSettled = toastSettled;
            _dropToastOrigin = dropToastOrigin;
            _dependencyState = dependencyState;
            _dependencyStates = dependencyStates;
            _keybindCaptureSuspended =
                keybindCaptureSuspended;
            _setHoldEscArmed = setHoldEscArmed;
            _setHoldEnterArmed = setHoldEnterArmed;
            _registerOverlayElement =
                registerOverlayElement;
            _overlayElements = overlayElements;
            _subscribeOverlayElements =
                subscribeOverlayElements;
            _brokerSession = brokerSession;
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
            _services.Log.WriteStructured("legacy",
                message, null, ModuleId, Generation,
                LaplayaWpf.Services.Log
                    .InferLevel(message));

        private static readonly
            Laplaya.Core.Hub.LogiaErrorToastDedupe
            _logiaDedupe = new
            Laplaya.Core.Hub.LogiaErrorToastDedupe();

        public void LogError(string message,
            Exception? error)
        {
            _services.Log.WriteStructured("legacy",
                "error: logia error module=" + ModuleId +
                " kind=legacy " + message +
                (error == null ? "" : " -- " +
                    LaplayaWpf.Services.Log.Format(error)),
                null, ModuleId, Generation, "error");
            // slice 2 routing: error toasts once
            // per dedupe window, click route
            // logia:<module> (viewer slice 3).
            // slice 3 settings: [logia]
            // error_toast_floor (error|fatal|off)
            // + error_toast_suppress_modules gate
            // the toast only; the entry always logs.
            var logiaIni = _services.Ini
                .SectionValuesCached("logia");
            var floor = logiaIni.TryGetValue(
                    "error_toast_floor", out var fv)
                ? fv.Trim().ToLowerInvariant() : "error";
            var suppressed = logiaIni.TryGetValue(
                    "error_toast_suppress_modules",
                    out var sv) &&
                sv.Split(',').Select(s => s.Trim())
                    .Contains(ModuleId,
                        StringComparer
                            .OrdinalIgnoreCase);
            if (floor == "error" && !suppressed &&
                _logiaDedupe.ShouldToast(ModuleId,
                    message, DateTime.UtcNow))
                _raiseToast?.Invoke(ModuleId,
                    message + (error != null
                        ? ": " + error.Message : ""),
                    Laplaya.Core.Hub
                        .LogiaErrorToastDedupe
                        .RouteFor(ModuleId),
                    "error", null, ModuleId,
                    Generation);
        }

        // la.options reads ini through the same seam
        // as every module, with one guard: secret
        // registry rows + the bouncer session are
        // write-only for the options generation --
        // presence crosses in the snapshot, values
        // never do (contract v8). other modules
        // keep their existing reads (la.irc session).
        private bool OptionsSecretKey(string section,
            string key)
        {
            // la.screenshots (contract v11): the
            // indexer token + its provisioning file
            // are shell-seam secrets; the module
            // reads every other [screenshots] key
            // through the resolved snapshot, never
            // these two by ini.
            if (ModuleId == "la.screenshots" &&
                string.Equals(section, "screenshots",
                    StringComparison
                        .OrdinalIgnoreCase) &&
                (string.Equals(key, "token",
                     StringComparison
                         .OrdinalIgnoreCase) ||
                 string.Equals(key, "token_file",
                     StringComparison
                         .OrdinalIgnoreCase)))
                return true;
            if (ModuleId != "la.options") return false;
            if (string.Equals(section, "bouncer",
                    StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(key, "session",
                     StringComparison
                         .OrdinalIgnoreCase) ||
                 string.Equals(key, "session_exp",
                     StringComparison
                         .OrdinalIgnoreCase)))
                return true;
            var def = ModuleSettings.Find(section, key,
                _optionsActions?.ModuleSettingsRows());
            return def != null &&
                def.Kind == OptionKind.Secret &&
                !def.IsPattern;
        }

        public string? GetIniValue(string section,
            string key)
        {
            if (OptionsSecretKey(section, key))
                return null;
            var values = _services.Ini
                .SectionValuesCached(section);
            return values.TryGetValue(key, out var v)
                ? v : null;
        }

        public IReadOnlyDictionary<string, string>
            GetIniSection(string section)
        {
            var values = _services.Ini
                .SectionValuesCached(section);
            if (ModuleId != "la.options" &&
                ModuleId != "la.screenshots")
                return values;
            return values
                .Where(kv => !OptionsSecretKey(section,
                    kv.Key))
                .ToDictionary(kv => kv.Key,
                    kv => kv.Value);
        }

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

        // la.lay overlay seam (contract v17). tenant
        // registration throws by name on an invalid
        // or duplicate descriptor (Initialize fails,
        // running generation kept); a drained
        // generation gets a dead handle + log line,
        // like window registration. snapshot +
        // subscription are la.lay-only: the overlay
        // host reads tenant surfaces, tenants never
        // read each other's.
        public IOverlayElementHandle
            RegisterOverlayElement(
                OverlayElementDescriptor descriptor)
        {
            if (Refuse("overlay element " +
                    "registration") ||
                _registerOverlayElement == null)
            {
                if (_registerOverlayElement == null &&
                    !_drained)
                    _services.Log.Write("module " +
                        ModuleId + " gen " +
                        Generation + " overlay " +
                        "element registration " +
                        "refused: seam not wired");
                return new DeadOverlayHandle(
                    descriptor?.Id ?? "");
            }
            return _registerOverlayElement(descriptor);
        }

        public IReadOnlyList<OverlayElementSnapshot>
            GetOverlayElements()
        {
            if (ModuleId != "la.lay")
            {
                _services.Log.Write("module " +
                    ModuleId + " gen " + Generation +
                    " overlay snapshot refused: " +
                    "la.lay is the overlay host");
                return Array.Empty<
                    OverlayElementSnapshot>();
            }
            if (Refuse("overlay snapshot"))
                return Array.Empty<
                    OverlayElementSnapshot>();
            return _overlayElements?.Invoke() ??
                Array.Empty<OverlayElementSnapshot>();
        }

        public IDisposable SubscribeOverlayElements(
            Action<IReadOnlyList<
                OverlayElementSnapshot>> onChanged)
        {
            if (ModuleId != "la.lay")
            {
                _services.Log.Write("module " +
                    ModuleId + " gen " + Generation +
                    " overlay subscription refused: " +
                    "la.lay is the overlay host");
                return new DeadDisposable();
            }
            if (Refuse("overlay subscription") ||
                _subscribeOverlayElements == null)
                return new DeadDisposable();
            _overlaySubscription?.Dispose();
            _overlaySubscription =
                _subscribeOverlayElements(onChanged);
            return _overlaySubscription;
        }

        // la.broker session (contract v19). an
        // unwired seam logs by name and hands back
        // the dead session shape via a refused
        // registration, never a silent no-op match.
        public IBrokerSession Broker
        {
            get
            {
                if (_broker != null) return _broker;
                if (_brokerSession == null)
                {
                    _services.Log.Write("module " +
                        ModuleId + " gen " +
                        Generation + " broker " +
                        "session refused: seam " +
                        "not wired");
                    _broker = new DeadBrokerSession(
                        ModuleId, Generation);
                    return _broker;
                }
                _broker = _brokerSession();
                return _broker;
            }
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
            // optionsGroup is the pre-v20 shape;
            // click behavior is the declaration's
            _setStatusChip?.Invoke(ModuleId,
                Generation, id, label, tooltip);
        }

        public void SetSurfaceBadge(string surfaceId,
            int count)
        {
            if (Refuse("surface badge")) return;
            _setSurfaceBadge?.Invoke(ModuleId,
                Generation, surfaceId, count);
        }

        public void SetSurfaceActive(string surfaceId,
            bool active)
        {
            if (Refuse("surface active")) return;
            _setSurfaceActive?.Invoke(ModuleId,
                Generation, surfaceId, active);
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

        // la.keys seam (contract v3): only the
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
            // legacy callback form: the bridge
            // holds the callback shell-side keyed
            // by click token + origin generation
            // (contract v14), so the toast never
            // pins this generation
            if (!Refuse("irc toast"))
                _raiseToast?.Invoke(title, text,
                    "irc", "irc", onClick, ModuleId,
                    Generation);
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
            // contract v11: share/slice upload is
            // la.screenshots surface (same indexer
            // endpoint/form as folder shots);
            // routed through its generation, null
            // = module down (named in log at the
            // routing site, caller keeps
            // clipboard/save).
            if (_routeScreenshotShare == null ||
                ModuleId == "la.screenshots")
                return "";
            var routed = await
                _routeScreenshotShare(png,
                    fileName, altText)
                    .ConfigureAwait(false);
            // null = module down, named in log at
            // the routing site; no shell duplicate
            // upload path behind the module
            return routed ?? "";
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

        // la.palette explicit pin (contract v6):
        // snapshot/ini/default intent is
        // authoritative for this attach; the
        // async ini re-read must not override a
        // handoff pin whose ini write lagged.
        public void AttachWindowPin(object window,
            string key, bool pinned)
        {
            if (window is not Window w)
                throw new ArgumentException(
                    "module window must be a wpf Window");
            if (Refuse("window pin")) return;
            WindowPin.Attach(w, _services.Ini, key,
                defaultPinned: pinned,
                iniWins: false);
            _pinnedWindows.Add(
                new WeakReference<Window>(w));
        }

        public bool IsWindowPinned(object window) =>
            window is Window w &&
            (_windows.PinnedIntent(w) ??
             WindowPin.IsPinned(w));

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


        // la.approvals seam (contract v5): shell
        // lends daemon feed/verbs, badge/toast
        // chrome, field controls, and the proposal
        // passkey signer; the module owns queue /
        // card / history windows + presentation.
        public ApprovalsConfigSnapshot
            GetApprovalsConfig()
        {
            var cfg = _services.Config;
            return new ApprovalsConfigSnapshot
            {
                Escalation = cfg.ApprovalEscalation,
                EscalationFinalSecs =
                    cfg.ApprovalEscalationFinalSecs,
                CardRespectFullscreen =
                    cfg.ApprovalCardRespectFullscreen,
                RestoreState = cfg.RestoreState,
            };
        }

        private IDisposable? _approvalsFeedSub;

        public IDisposable SubscribeApprovalsFeed(
            Action<IReadOnlyList<object>> onPending)
        {
            if (Refuse("approvals feed") ||
                _subscribeApprovalsFeed == null)
                return new DeadHandle("approvals-feed");
            _approvalsFeedSub =
                _subscribeApprovalsFeed(pending =>
                {
                    if (!_drained) onPending(pending);
                });
            return _approvalsFeedSub;
        }

        private static JsonObject? ParseArgs(
            string argsJson) =>
            string.IsNullOrWhiteSpace(argsJson)
                ? null
                : JsonNode.Parse(argsJson) as JsonObject
                  ?? throw new ArgumentException(
                      "daemon verb args must be a " +
                      "json object");

        public async Task<string> SendDaemonVerbAsync(
            string verb, string argsJson)
        {
            if (Refuse("daemon verb " + verb))
                return "refused: generation drained";
            return await _services.SendAsync(verb,
                ParseArgs(argsJson),
                ensureDaemon: false)
                .ConfigureAwait(false);
        }

        public async Task<DaemonVerbResult>
            QueryDaemonVerbAsync(string verb,
                string argsJson)
        {
            if (Refuse("daemon query " + verb))
                return new DaemonVerbResult
                {
                    Error = "refused: generation drained",
                };
            var resp = await _services.Protocol
                .SendAsync(verb, ParseArgs(argsJson),
                    quiet: true)
                .ConfigureAwait(false);
            return new DaemonVerbResult
            {
                Ok = resp.Ok,
                RawJson = resp.Raw ?? "",
                Error = resp.Error ?? "",
            };
        }

        public void SetApprovalsBadge(int count)
        {
            if (!Refuse("approvals badge"))
                _setApprovalsBadge?.Invoke(count);
        }

        public void ShowApprovalToast(string title,
            string body, string route, string kind)
        {
            if (!Refuse("approval toast"))
                _showApprovalToast?.Invoke(title, body,
                    route, kind);
        }

        public void DismissApprovalToasts(
            string routePrefix)
        {
            if (!Refuse("approval toast dismiss"))
                _dismissApprovalToasts?.Invoke(
                    routePrefix);
        }

        public IReadOnlyList<string>
            VisibleApprovalToastIds() =>
            _drained
                ? Array.Empty<string>()
                : _visibleApprovalToastIds?.Invoke() ??
                  Array.Empty<string>();

        public bool ForegroundIsFullscreen() =>
            !_drained &&
            (_foregroundFullscreen?.Invoke() ?? false);

        public string GetBindDisplay(string action) =>
            _bindDisplay?.Invoke(action) ?? "unbound";

        public void AttachWindowDrag(object window)
        {
            if (window is not Window w)
                throw new ArgumentException(
                    "module window must be a wpf Window");
            if (!Refuse("window drag"))
                WindowDrag.Attach(w);
        }

        public void ApplyShortcutTooltip(object control,
            string label, string action)
        {
            if (control is FrameworkElement el &&
                !Refuse("shortcut tooltip"))
                ShortcutTooltip.Apply(el, label, action,
                    _services.Binds);
        }

        public void ApplyShortcutTooltipText(
            object control, string label, string text)
        {
            if (control is FrameworkElement el &&
                !Refuse("shortcut tooltip"))
                ShortcutTooltip.ApplyText(el, label,
                    text);
        }

        public object? MakeReadOnlyText(string text,
            bool muted = false, double fontSize = 12) =>
            FieldControls.MakeReadOnlyText(text, muted,
                fontSize);

        private readonly List<IDisposable>
            _fieldControls = new List<IDisposable>();

        public IApprovalFieldControls
            CreateFieldControls(object fields,
                Action onChanged, bool bigDecision,
                Action<string>? decisionPicked)
        {
            if (fields is not
                    IReadOnlyList<DialogueField> list)
                throw new ArgumentException(
                    "fields must be the core " +
                    "DialogueField list");
            var controls = new FieldControlsAdapter(
                new FieldControls(list, onChanged,
                    bigDecision: bigDecision,
                    binds: _services.Binds,
                    decisionPicked: decisionPicked));
            // generation-scoped: drain disposes, so
            // focus callbacks cannot pin the module
            _fieldControls.Add(controls);
            return controls;
        }

        private sealed class FieldControlsAdapter :
            IApprovalFieldControls
        {
            private readonly FieldControls _inner;
            private bool _disposed;

            public FieldControlsAdapter(
                FieldControls inner)
            {
                _inner = inner;
                _inner.OtherFocusChanged += focused =>
                    OtherFocusChanged?.Invoke(focused);
            }

            public object Root => _inner.Root;

            public event Action<bool>?
                OtherFocusChanged;

            public string CollectJson() =>
                JsonSerializer.Serialize(
                    _inner.Collect());

            public void RestoreJson(
                string? answersJson)
            {
                if (string.IsNullOrWhiteSpace(
                        answersJson))
                    return;
                var answers = JsonSerializer
                    .Deserialize<Dictionary<string,
                        FieldAnswer>>(answersJson);
                _inner.Restore(answers);
            }

            public bool SetDecision(string decision,
                bool focusOther) =>
                _inner.SetDecision(decision,
                    focusOther);

            public bool FocusOther() =>
                _inner.FocusOther();

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                OtherFocusChanged = null;
            }
        }

        // proposal passkey seam: fetch/verify and
        // sign both shell-side (ProposalSigner +
        // native webauthn ceremony with topmost
        // drop). sign re-fetches and refuses when
        // the canonical hash differs from what the
        // module rendered -- what oz read is what
        // gets signed, or nothing does. assertion
        // material never crosses or logs.
        public async Task<ProposalFetchResult>
            FetchProposalAsync(string requestId,
                string expectedKind)
        {
            if (Refuse("proposal fetch"))
                return new ProposalFetchResult
                {
                    Problems = new[]
                    {
                        "refused: generation drained",
                    },
                };
            var signer = new ProposalSigner(
                _services.Config.ApprovalRelayUrl);
            var payload = await signer.FetchAsync(
                requestId, expectedKind)
                .ConfigureAwait(false);
            return new ProposalFetchResult
            {
                Ok = payload.Ok,
                Problems = payload.Problems.ToArray(),
                CanonicalRender = payload.Ok
                    ? payload.RenderCanonical() : "",
                CanonicalHash = payload.CanonicalHash,
            };
        }

        public async Task<string> SignProposalAsync(
            string requestId, string expectedKind,
            bool approve, IntPtr hwnd,
            string expectedCanonicalHash)
        {
            if (Refuse("proposal sign"))
                throw new InvalidOperationException(
                    "refusing to sign: generation " +
                    "drained");
            var signer = new ProposalSigner(
                _services.Config.ApprovalRelayUrl);
            var payload = await signer.FetchAsync(
                requestId, expectedKind)
                .ConfigureAwait(false);
            if (!payload.Ok)
                throw new InvalidOperationException(
                    "refusing to sign: " +
                    string.Join("; ",
                        payload.Problems));
            if (!string.Equals(payload.CanonicalHash,
                    expectedCanonicalHash,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "refusing to sign: canonical bytes " +
                    "changed since render (hash " +
                    "mismatch); re-open the proposal " +
                    "and read the new bytes first");
            return await signer.AnswerAsync(payload,
                approve, hwnd).ConfigureAwait(false);
        }

        // la.palette seam (contract v6): shell
        // lends the composed registry snapshot,
        // dispatch, bind persistence + capture
        // suspend/resume (la.keys owns the
        // chords), pet preview entries, and
        // transient focus; the module owns the
        // palette window/search/rebind surface.
        public PaletteConfigSnapshot
            GetPaletteConfig()
        {
            var cfg = _services.Config;
            return new PaletteConfigSnapshot
            {
                GroupByOwner =
                    cfg.PaletteGroupByOwner,
                DoubleTapMs = cfg.DoubleTapMs,
            };
        }

        public PaletteRegistrySnapshot
            GetPaletteRegistry() =>
            _drained || _paletteRegistry == null
                ? new PaletteRegistrySnapshot()
                : _paletteRegistry();

        public void DispatchCommand(string action)
        {
            // same shell dispatcher a hotkey
            // takes (MainWindow.DispatchActionAsync
            // via the dispatchHotkey callback)
            if (!Refuse("command dispatch"))
                _dispatchHotkey?.Invoke(action);
        }

        public async Task<PaletteBindResult>
            ApplyPaletteBindAsync(string slug,
                string? iniValue)
        {
            if (Refuse("palette rebind") ||
                _applyPaletteBind == null)
                return new PaletteBindResult
                {
                    Message = "keybind editing " +
                        "unavailable (generation " +
                        "drained)",
                };
            return await _applyPaletteBind(slug,
                iniValue).ConfigureAwait(false);
        }

        public void SuspendHotkeysForCapture()
        {
            if (!Refuse("capture suspend"))
                _suspendHotkeysForCapture?.Invoke();
        }

        public async Task
            ResumeHotkeysAfterCaptureAsync()
        {
            // deliberately not Refuse-gated on
            // the resume itself: drain during
            // capture calls this from the module's
            // Drain, before context dispose, and
            // chords must come back even if the
            // generation is on its way out. the
            // shell callback is idempotent
            // (re-register from ini).
            if (_resumeHotkeysAfterCapture != null)
                await _resumeHotkeysAfterCapture()
                    .ConfigureAwait(false);
        }

        public void FocusTransientWindow(
            object window, object? box,
            string label, bool log)
        {
            if (window is not Window w) return;
            if (Refuse("transient focus")) return;
            TransientFocus.Ensure(w,
                box as TextBox,
                log ? m => _services.Log.Write(m)
                    : null,
                label);
        }

        public void FocusTransientWindow(
            object window, object? box,
            string label, bool log,
            bool preserveCaret)
        {
            if (window is not Window w) return;
            if (Refuse("transient focus")) return;
            TransientFocus.Ensure(w,
                box as TextBox,
                log ? m => _services.Log.Write(m)
                    : null,
                label,
                preserveCaret: preserveCaret);
        }

        // la.prompt seam (contract v7): shell
        // lends resolved config (no secrets),
        // the manifest slot snapshot + change
        // subscription, and harness dispatch
        // (bootstrap/auth/http/history shell-
        // side); the module owns the window,
        // renderer, composer, and history
        // presentation.
        public PromptConfigSnapshot
            GetPromptConfig()
        {
            var cfg = _services.Config;
            var prompt = cfg.Prompt;
            return new PromptConfigSnapshot
            {
                Error = prompt.Error,
                DispatchEnabled =
                    prompt.DispatchEnabled,
                EndpointHost =
                    Uri.TryCreate(prompt.Endpoint,
                        UriKind.Absolute, out var uri)
                        ? uri.Host : prompt.Endpoint,
                Pack = prompt.Pack,
                Tier = prompt.Tier,
                RoutingClass = prompt.RoutingClass,
                LocalFirst = prompt.LocalFirst,
                CarryContextDefault =
                    prompt.CarryContextDefault,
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

        public PromptManifestSnapshot
            GetPromptManifest() =>
            _drained || _promptManifest == null
                ? new PromptManifestSnapshot()
                : _promptManifest();

        private IDisposable? _promptManifestSub;

        public IDisposable SubscribePromptManifest(
            Action<PromptManifestSnapshot>
                onChanged)
        {
            if (Refuse("prompt manifest " +
                    "subscription") ||
                _subscribePromptManifest == null)
                return new DeadHandle(
                    "prompt-manifest");
            // generation-scoped: drain disposes,
            // so the shell watcher never calls a
            // dead generation or pins it
            _promptManifestSub =
                _subscribePromptManifest(snapshot =>
                {
                    if (!_drained)
                        onChanged(snapshot);
                });
            return _promptManifestSub;
        }

        public async Task<PromptDispatchResult>
            DispatchPromptAsync(string prompt,
                string? carriedPrompt,
                string? carriedReply,
                Action<string>? phase,
                CancellationToken cancel)
        {
            if (Refuse("prompt dispatch") ||
                _dispatchPrompt == null)
                return new PromptDispatchResult
                {
                    Status = "failed",
                    Prompt = prompt,
                    ErrorKind =
                        "dispatch_unavailable",
                    ErrorDetail =
                        "prompt dispatch refused: " +
                        "generation drained",
                };
            return await _dispatchPrompt(prompt,
                carriedPrompt, carriedReply, phase,
                cancel).ConfigureAwait(false);
        }

        // la.options seam (contract v8): shell lends
        // the registry snapshot (secrets present/
        // absent only), apply/persist with live side
        // effects, auth/passkey (passcode + token
        // shell-side), theme catalogue/apply +
        // picker, module list/reload/rollback, and
        // connection/audio/daemon/update actions;
        // the module owns the window + rendering.
        // pending update + progress are generation-
        // scoped here: drain drops them, the new
        // generation re-checks, and no module
        // callback is ever held for progress.
        private UpdateInfo? _pendingOptionsUpdate;
        // scoped update steps (oz dec 26 2026):
        // module first, shell its own explicit
        // step; never bundled.
        private Queue<UpdateScopeStep>
            _pendingOptionsSteps = new();
        private string _optionsUpdateProgress = "";

        private bool OptionsRefuse(string what) =>
            Refuse(what) || _optionsActions == null;

        public async Task<OptionsSnapshot>
            GetOptionsSnapshotAsync()
        {
            var cfg = await _services.Ini.LoadAsync()
                .ConfigureAwait(false);
            return BuildOptionsSnapshot(cfg);
        }

        public bool GetOptionsRestoreState() =>
            _services.Config.RestoreState;

        private OptionsSnapshot BuildOptionsSnapshot(
            AppConfig cfg)
        {
            var raw = new Dictionary<string, string>();
            var secretPresent = new List<string>();
            var sections = new Dictionary<string,
                IReadOnlyDictionary<string, string>>(
                StringComparer.OrdinalIgnoreCase);
            IReadOnlyDictionary<string, string>
                Section(string name)
            {
                if (!sections.TryGetValue(name,
                        out var values))
                {
                    values = _services.Ini
                        .SectionValuesCached(name);
                    sections[name] = values;
                }
                return values;
            }
            foreach (var def in OptionsRegistry.All)
            {
                var values = Section(def.Section);
                if (def.IsPattern)
                {
                    // existing pattern entries only;
                    // pattern defs are text rows, no
                    // secret pattern exists
                    var prefix = def.Key.Substring(0,
                        def.Key.Length - 1);
                    foreach (var kv in values)
                        if (kv.Key.StartsWith(prefix,
                                StringComparison
                                    .OrdinalIgnoreCase))
                            raw[def.Section + "\0" +
                                kv.Key] = kv.Value;
                    continue;
                }
                var present = values.TryGetValue(
                    def.Key, out var value) &&
                    value != "";
                if (def.Kind == OptionKind.Secret)
                {
                    // presence only, never the value
                    if (present)
                        secretPresent.Add(
                            def.Section + "\0" +
                            def.Key);
                }
                else if (values.TryGetValue(def.Key,
                             out var rawValue))
                {
                    raw[def.Section + "\0" + def.Key] =
                        rawValue;
                }
            }
            // module-declared rows (external modules
            // have no static defs): same raw/secret
            // treatment, merged over the registry
            var moduleRows = _optionsActions?
                .ModuleSettingsRows() ??
                Array.Empty<ModuleSettingsRowDescriptor>();
            foreach (var def in
                     ModuleSettings.ExtraDefs(moduleRows))
            {
                var values = Section(def.Section);
                var present = values.TryGetValue(
                    def.Key, out var value) &&
                    value != "";
                if (def.Kind == OptionKind.Secret)
                {
                    if (present)
                        secretPresent.Add(
                            def.Section + "\0" +
                            def.Key);
                }
                else if (values.TryGetValue(def.Key,
                             out var rawValue))
                {
                    raw[def.Section + "\0" + def.Key] =
                        rawValue;
                }
            }
            return new OptionsSnapshot
            {
                ApiBaseRaw = cfg.ApiBaseRaw,
                PlayerBaseRaw = cfg.PlayerBaseRaw,
                ResolvedApi = cfg.Api,
                ResolvedWeb = cfg.Web,
                TokenStored = cfg.Token != "",
                Anchor = cfg.Anchor,
                AppbarOn =
                    _optionsActions?.AppbarOn ?? false,
                StripWidth = cfg.StripWidth,
                Accent = cfg.Accent,
                ThemeIds = ThemeCatalogue.All
                    .Select(t => t.Id).ToArray(),
                // ini truth normalized through the
                // catalogue (unknown id renders hub
                // default in la.themes, and options
                // shows that, compiled-in parity)
                CurrentThemeId = (ThemeCatalogue
                    .Find(cfg.Theme)
                    ?? ThemeCatalogue.Default).Id,
                AlwaysOnTop = cfg.AlwaysOnTop,
                Fade = cfg.Fade,
                CrossfadeOn = cfg.CrossfadeOn,
                CrossfadeSecs = cfg.CrossfadeSecs,
                EqOn = _services.Eq.On,
                DaemonPath = _services.Daemon
                    .ResolveDaemonPath(),
                UpdateStatusText = "current: " +
                    _services.Update.CurrentDescribe +
                    (_services.Update.Enabled
                        ? ". updates come from [hub] " +
                          "update_url (" +
                          cfg.UpdateUrl + "); "
                        : ". " +
                          UpdateService.DisabledReason +
                          " -- set [hub] update_url " +
                          "to enable. ") +
                    "one click downloads, stops the " +
                    "daemon, swaps exe+daemon " +
                    "(config/token preserved), " +
                    "relaunches, rolls back on " +
                    "failure.",
                CurrentDescribe = _services.Update
                    .CurrentDescribe,
                ConfigPath = _services.Ini.IniPath,
                DoubleTapMs = cfg.DoubleTapMs,
                BarButtonIds =
                    cfg.BarButtonIds.ToArray(),
                Registry = _optionsActions?.Registry,
                UiFont = cfg.UiFont,
                UiFontEmphasis = cfg.UiFontEmphasis,
                FontLock = cfg.FontLock,
                SystemMonospace = FontResources
                    .SystemMonospace().ToArray(),
                ShowDebug = cfg.ShowDebug,
                RestoreState = cfg.RestoreState,
                ModulesEnabled = cfg.ModulesEnabled,
                RawValues = raw,
                SecretPresent = secretPresent.ToArray(),
                ModuleSettingsRows = moduleRows
                    .ToArray(),
            };
        }

        public async Task<OptionsResult>
            SaveOptionsSettingAsync(string section,
                string key, string? value)
        {
            if (OptionsRefuse("options setting save"))
                return new OptionsResult
                {
                    Error = "options unavailable " +
                        "(generation drained)",
                };
            var def = ModuleSettings.Find(section, key,
                _optionsActions!.ModuleSettingsRows());
            if (def == null)
                return new OptionsResult
                {
                    Error = "unknown setting [" +
                        section + "] " + key,
                };
            // pattern entries validate as their
            // pattern def (text); the label names
            // the concrete key, as the surface row
            // did
            string? normalized = value;
            if (value != null &&
                !OptionsRegistry.TryValidate(def, value,
                    out normalized, out var error))
            {
                return new OptionsResult
                {
                    Error = error,
                    Status = def.Label + " " + key +
                        ": " + error,
                };
            }
            await _services.Ini.SetAsync(section, key,
                normalized).ConfigureAwait(false);
            _optionsActions!.RefreshFromConfig();
            if (section == "hub" &&
                key == "start_on_login")
            {
                // live: write/remove the Run key now,
                // not at next start
                _services.Log.Write(StartOnLoginService
                    .Reconcile(
                        _services.Config.StartOnLogin,
                        Laplaya.Core.AppIdentity.LauncherPath(
                            _services.ExeDir,
                            Environment.ProcessPath ?? "",
                            System.IO.File.Exists)));
            }
            if (section == "ui" && key == "accent" &&
                normalized != null && normalized != "")
            {
                try
                {
                    _optionsActions.ApplyAccent(
                        normalized);
                }
                catch
                {
                    /* invalid accent: ini kept */
                }
            }
            var note = def.Apply == OptionApply.Live
                ? "applied live"
                : def.Apply == OptionApply.Restart
                    ? "saved; restart to apply"
                    : "saved";
            if (section == "hub" &&
                key == "supervisor_enabled" &&
                normalized == "true" &&
                !Laplaya.Core.SupervisorMode
                    .IsSupervised())
            {
                // cutover flip from options executes
                // now, like start_on_login: supervisor
                // starts, adopts this shell (tray
                // stays) and restarts the daemon
                // watchdog-off.
                note = SupervisorLauncher.Start(
                        _services.ExeDir, _services.Log)
                    ? "saved; casu-supervisor starting " +
                      "(lifecycle moves to it, shell " +
                      "tray stays)"
                    : "saved; casu-supervisor failed " +
                      "to start, see log";
            }
            if (section == "hub" &&
                key == "supervisor_enabled" &&
                normalized == "false" &&
                Laplaya.Core.SupervisorMode
                    .IsSupervised())
            {
                note = "saved; quit casu-supervisor " +
                    "and relaunch casu-deck.exe to " +
                    "leave supervised mode (shell tray " +
                    "stays either way)";
            }
            if (def.Apply == OptionApply.DaemonReload)
            {
                var err = await _services.SendAsync(
                    "reload-config",
                    ensureDaemon: false)
                    .ConfigureAwait(false);
                note = err == ""
                    ? "saved; daemon reloaded config"
                    : "saved to ini; daemon reload " +
                      "failed (" + err + ")";
            }
            // status names section/key/note only;
            // a secret value never rides it
            return new OptionsResult
            {
                Status = "[" + section + "] " + key +
                    " " + note,
            };
        }

        public async Task<OptionsResult>
            SaveOptionsConnectionAsync(string apiRaw,
                string playerRaw)
        {
            if (OptionsRefuse("options connection"))
                return new OptionsResult
                {
                    Error = "options unavailable " +
                        "(generation drained)",
                };
            var cfg = await _services.Ini.SetManyAsync(
                new (string, string, string?)[]
                {
                    ("config", "api_base_url",
                        apiRaw == "" ? null : apiRaw),
                    ("config", "player_base_url",
                        playerRaw == ""
                            ? null : playerRaw),
                }).ConfigureAwait(false);
            var error = await _services.SendAsync(
                "reload-config", ensureDaemon: false)
                .ConfigureAwait(false);
            return new OptionsResult
            {
                ResolvedApi = cfg.Api,
                TokenStored = cfg.Token != "",
                Status = error == ""
                    ? "connection saved; daemon " +
                      "reloaded config"
                    : "connection saved to ini; " +
                      "daemon reload failed (" +
                      error + ") -- restart the " +
                      "daemon to apply",
            };
        }

        public async Task<OptionsResult>
            AuthenticateOptionsAsync(string apiRaw,
                string playerRaw, string? passcode,
                bool usePasskey, IntPtr hwnd)
        {
            if (OptionsRefuse("options auth"))
                return new OptionsResult
                {
                    Error = "auth unavailable " +
                        "(generation drained)",
                };
            var (_, api) = ConfigResolver.DeriveBases(
                apiRaw, playerRaw);
            // passcode/token never log, snapshot, or
            // return; only stored/not crosses back
            var (token, error) = usePasskey
                ? await _services.Auth
                    .AuthenticatePasskeyAsync(api, hwnd)
                    .ConfigureAwait(false)
                : await _services.Auth
                    .AuthenticateAsync(api,
                        passcode ?? "")
                    .ConfigureAwait(false);
            if (token == null)
                return new OptionsResult
                {
                    Error = error,
                    Status = error,
                };
            var cfg = await _services.Ini.SetManyAsync(
                new (string, string, string?)[]
                {
                    ("config", "api_base_url",
                        apiRaw == "" ? null : apiRaw),
                    ("config", "player_base_url",
                        playerRaw == ""
                            ? null : playerRaw),
                    ("auth", "token", (string?)token),
                }).ConfigureAwait(false);
            var sendError = await _services.SendAsync(
                "set-token",
                Protocol.SetTokenArgs(token),
                ensureDaemon: false)
                .ConfigureAwait(false);
            _showInfo("authenticated");
            return new OptionsResult
            {
                ResolvedApi = cfg.Api,
                TokenStored = true,
                Status = sendError == ""
                    ? "authenticated" +
                      (usePasskey
                          ? " with passkey" : "") +
                      "; token stored + pushed to " +
                      "daemon" +
                      (usePasskey
                          ? "" : " (set-token)")
                    : "authenticated" +
                      (usePasskey
                          ? " with passkey" : "") +
                      "; token stored in ini" +
                      (usePasskey
                          ? ""
                          : ". daemon not reachable " +
                            "for set-token, it will " +
                            "pick the token up on " +
                            "start"),
            };
        }

        public async Task<OptionsResult>
            ResetOptionsTokenAsync()
        {
            if (OptionsRefuse("options token reset"))
                return new OptionsResult
                {
                    Error = "auth unavailable " +
                        "(generation drained)",
                };
            var cfg = await _services.Ini.SetAsync(
                "auth", "token", null)
                .ConfigureAwait(false);
            var sendError = await _services.SendAsync(
                "set-token",
                Protocol.SetTokenArgs(""),
                ensureDaemon: false)
                .ConfigureAwait(false);
            var (code, _, stderr) = await _services
                .Daemon.RunVerbAsync("reset-auth", 5)
                .ConfigureAwait(false);
            _services.Log.Write("reset-auth verb exit " +
                code +
                (stderr == "" ? "" : ": " + stderr));
            return new OptionsResult
            {
                ResolvedApi = cfg.Api,
                TokenStored = false,
                Status = sendError == ""
                    ? "token reset (ini cleared, " +
                      "daemon set-token empty)"
                    : "token cleared from ini; daemon " +
                      "unreachable for set-token",
            };
        }

        public async Task<OptionsResult>
            ApplyOptionsAnchorAsync(string anchor)
        {
            if (OptionsRefuse("options anchor"))
                return new OptionsResult
                {
                    Error = "options unavailable " +
                        "(generation drained)",
                };
            await _optionsActions!
                .ApplyAnchorAsync(anchor)
                .ConfigureAwait(false);
            var cfg = await _services.Ini.LoadAsync()
                .ConfigureAwait(false);
            return new OptionsResult
            {
                Snapshot = BuildOptionsSnapshot(cfg),
            };
        }

        public async Task<OptionsResult>
            ApplyOptionsAppbarAsync(bool on)
        {
            if (OptionsRefuse("options appbar"))
                return new OptionsResult
                {
                    Error = "options unavailable " +
                        "(generation drained)",
                };
            await _optionsActions!
                .ApplyAppbarAsync(on)
                .ConfigureAwait(false);
            var cfg = await _services.Ini.LoadAsync()
                .ConfigureAwait(false);
            return new OptionsResult
            {
                Snapshot = BuildOptionsSnapshot(cfg),
                Status = on
                    ? "appbar strip on (" + cfg.Anchor +
                      "): screen space reserved"
                    : "appbar strip off",
            };
        }

        public async Task<OptionsResult>
            ApplyOptionsThemeAsync(string themeId)
        {
            if (OptionsRefuse("options theme"))
                return new OptionsResult
                {
                    Error = "theme unavailable " +
                        "(generation drained)",
                };
            // rerouted through the la.themes
            // generation (dec 20 2026 extraction);
            // module down = named error, current
            // theme keeps rendering, ini untouched
            var error = _themesRoute == null
                ? null
                : await _themesRoute(
                    "theme-set:" + themeId)
                    .ConfigureAwait(false);
            if (error == null)
                return new OptionsResult
                {
                    Error = "theme unavailable " +
                        "(la.themes module not " +
                        "loaded; current theme " +
                        "keeps rendering)",
                };
            if (error != "")
                return new OptionsResult
                {
                    Error = error,
                };
            return new OptionsResult
            {
                Status = "theme " + themeId +
                    " applied + saved",
            };
        }

        public void RequestConfigRefresh()
        {
            if (Refuse("config refresh")) return;
            // RefreshFromConfig marshals to ui
            // and notifies every module
            _optionsActions?.RefreshFromConfig();
        }

        public void ShowOptionsThemePicker()
        {
            if (OptionsRefuse("options theme picker"))
                return;
            // rerouted through la.themes; down =
            // named error toast, never silent
            var route = _themesRoute;
            if (route == null)
            {
                _showError("theme picker " +
                    "unavailable (la.themes module " +
                    "not loaded; current theme " +
                    "keeps rendering)");
                return;
            }
            _ = route("theme-picker")
                .ContinueWith(t =>
                {
                    if (t.Result == null)
                        _showError("theme picker " +
                            "unavailable (la.themes " +
                            "module not loaded; " +
                            "current theme keeps " +
                            "rendering)");
                    else if (t.Result != "")
                        _showError(t.Result);
                },
                TaskScheduler.Default);
        }

        public async Task<OptionsResult>
            ApplyOptionsAccentAsync(string accent)
        {
            if (OptionsRefuse("options accent"))
                return new OptionsResult
                {
                    Error = "options unavailable " +
                        "(generation drained)",
                };
            try
            {
                // throws on bad hex; ini untouched
                _optionsActions!.ApplyAccent(accent);
            }
            catch (Exception ex)
            {
                return new OptionsResult
                {
                    Error = ex.Message,
                    Status = "error: " + ex.Message,
                };
            }
            await _services.Ini.SetAsync("ui",
                "accent", accent)
                .ConfigureAwait(false);
            return new OptionsResult
            {
                Status = "accent " + accent +
                    " applied + saved",
            };
        }

        public void ApplyOptionsFonts(string bodyChain,
            string emphasisChain)
        {
            if (!OptionsRefuse("options fonts"))
                _optionsActions!.ApplyFonts(bodyChain,
                    emphasisChain);
        }

        public void RefreshOptionsFromConfig()
        {
            if (!OptionsRefuse("options refresh"))
                _optionsActions!.RefreshFromConfig();
        }

        public async Task<OptionsResult>
            ApplyOptionsAudioAsync(bool crossfadeOn,
                double crossfadeSecs, bool eqOn)
        {
            if (OptionsRefuse("options audio"))
                return new OptionsResult
                {
                    Error = "options unavailable " +
                        "(generation drained)",
                };
            var error = await _services.SendAsync(
                "crossfade",
                Protocol.CrossfadeArgs(crossfadeOn,
                    crossfadeSecs))
                .ConfigureAwait(false);
            if (error != "")
            {
                await _services.Ini.SetManyAsync(
                    new (string, string, string?)[]
                    {
                        ("audio", "crossfade_on",
                            (string?)(crossfadeOn
                                ? "1" : "0")),
                        ("audio", "crossfade_secs",
                            (string?)crossfadeSecs
                                .ToString(
                                    System.Globalization
                                        .CultureInfo
                                        .InvariantCulture)),
                    }).ConfigureAwait(false);
            }
            _services.Eq.On = eqOn;
            var eqError = await _services.SendAsync(
                "eq", Protocol.EqArgs(_services.Eq))
                .ConfigureAwait(false);
            if (eqError != "")
            {
                await _services.Ini.SetAsync("audio",
                    "eq_json",
                    _services.Eq.ToJsonString())
                    .ConfigureAwait(false);
            }
            return new OptionsResult
            {
                Status = error == "" && eqError == ""
                    ? "audio applied to daemon"
                    : "daemon offline; audio " +
                      "settings saved to ini",
            };
        }

        public async Task<OptionsDaemonResult>
            OptionsDaemonAsync(string action)
        {
            if (OptionsRefuse("options daemon"))
                return new OptionsDaemonResult
                {
                    Status = "daemon unavailable " +
                        "(generation drained)",
                };
            switch (action)
            {
                case "debug-info":
                {
                    var result =
                        new OptionsDaemonResult();
                    var (code, stdout, _) =
                        await _services.Daemon
                            .RunVerbAsync("config-path",
                                4).ConfigureAwait(false);
                    if (code == 0 && stdout != "")
                    {
                        var cfgNode = JsonView
                            .Sections(stdout)
                            .Find(n =>
                                n.Key == "config");
                        result.ConfigPath = "config: " +
                            (cfgNode?.Value ?? stdout);
                    }
                    result.StatusText = await _services
                        .Daemon.StatusTextAsync()
                        .ConfigureAwait(false);
                    return result;
                }
                case "start":
                {
                    bool up = await _services.Daemon
                        .EnsureRunningAsync(force: true,
                            reason: "wpf-manual-start")
                        .ConfigureAwait(false);
                    return new OptionsDaemonResult
                    {
                        StatusText = await _services
                            .Daemon.StatusTextAsync()
                            .ConfigureAwait(false),
                        Status = up
                            ? "daemon up"
                            : "daemon did not come up; " +
                              "check " +
                              _services.Daemon
                                  .ResolveDaemonPath() +
                              " + daemon log",
                    };
                }
                case "stop":
                {
                    bool stopped = await _services
                        .Daemon.StopAsync()
                        .ConfigureAwait(false);
                    return new OptionsDaemonResult
                    {
                        StatusText = await _services
                            .Daemon.StatusTextAsync()
                            .ConfigureAwait(false),
                        Status = stopped
                            ? "daemon stopped"
                            : "daemon stop failed",
                    };
                }
                case "restart":
                {
                    bool up = await _services.Daemon
                        .RestartAsync()
                        .ConfigureAwait(false);
                    return new OptionsDaemonResult
                    {
                        StatusText = await _services
                            .Daemon.StatusTextAsync()
                            .ConfigureAwait(false),
                        Status = up
                            ? "daemon restarted"
                            : "daemon restart failed",
                    };
                }
                case "status":
                    return new OptionsDaemonResult
                    {
                        StatusText = await _services
                            .Daemon.StatusTextAsync()
                            .ConfigureAwait(false),
                    };
                case "health":
                {
                    var (code, stdout, stderr) =
                        await _services.Daemon
                            .RunVerbAsync("health", 12)
                            .ConfigureAwait(false);
                    return new OptionsDaemonResult
                    {
                        Status = "health exit " + code +
                            ": " +
                            (stdout != ""
                                ? stdout : stderr),
                    };
                }
                default:
                    return new OptionsDaemonResult
                    {
                        Status = "unknown daemon " +
                            "action " + action,
                    };
            }
        }

        public void ShowOptionsLogs()
        {
            if (!OptionsRefuse("options logs"))
                _optionsActions!.ShowLogs();
        }

        public string OpenOptionsPath(string kind)
        {
            if (OptionsRefuse("options open path"))
                return "open unavailable " +
                    "(generation drained)";
            var path = kind switch
            {
                "wpf-log" => _services.Log.FilePath,
                "daemon-log" => System.IO.Path.Combine(
                    _services.Config.CacheDir,
                    "laplaya-daemon.log"),
                "config-folder" =>
                    _services.Ini.BaseDir,
                _ => "",
            };
            if (path == "")
                return "unknown path kind " + kind;
            try
            {
                if (!System.IO.File.Exists(path) &&
                    !System.IO.Directory.Exists(path))
                    return "not found yet: " + path;
                System.Diagnostics.Process.Start(
                    new System.Diagnostics
                        .ProcessStartInfo
                    {
                        FileName = path,
                        UseShellExecute = true,
                    });
                return "";
            }
            catch (Exception ex)
            {
                _services.Log.Error(
                    "opening " + path, ex);
                return "could not open " + path +
                    ": " + ex.Message;
            }
        }

        public async Task<OptionsUpdateCheck>
            CheckOptionsUpdateAsync()
        {
            if (OptionsRefuse("options update check"))
                return new OptionsUpdateCheck
                {
                    Status = "updates unavailable " +
                        "(generation drained)",
                };
            if (!_services.Update.Enabled)
            {
                _pendingOptionsUpdate = null;
                _pendingOptionsSteps.Clear();
                return new OptionsUpdateCheck
                {
                    Status =
                        UpdateService.DisabledReason +
                        ". current: " +
                        _services.Update
                            .CurrentDescribe,
                };
            }
            var info = await _services.Update
                .CheckAsync().ConfigureAwait(false);
            if (info == null)
            {
                _pendingOptionsUpdate = null;
                _pendingOptionsSteps.Clear();
                return new OptionsUpdateCheck
                {
                    Status = "no release info " +
                        "(offline, or edge release " +
                        "not published yet). " +
                        "current: " +
                        _services.Update
                            .CurrentDescribe,
                };
            }
            var steps = UpdateScope.Steps(
                UpdateMath.IsNewer(
                    UpdateService.CurrentSnapshot,
                    info),
                info.ModuleChannelUpdateAvailable);
            if (steps.Count > 0)
            {
                _pendingOptionsUpdate = info;
                _pendingOptionsSteps =
                    new Queue<UpdateScopeStep>(steps);
                return new OptionsUpdateCheck
                {
                    CanApply = true,
                    ApplyLabel =
                        OptionsStepLabel(steps[0], info),
                    Status = "update available: " +
                        info.Describe() +
                        " (current: " +
                        _services.Update
                            .CurrentDescribe + ")" +
                        (steps.Count > 1
                            ? "; module update first, " +
                              "shell snapshot is a " +
                              "separate explicit step"
                            : ""),
                };
            }
            _pendingOptionsUpdate = null;
                _pendingOptionsSteps.Clear();
            return new OptionsUpdateCheck
            {
                Status = "up to date: " +
                    _services.Update.CurrentDescribe +
                    " (latest " + info.Describe() +
                    ")",
            };
        }

        private static string OptionsStepLabel(
            UpdateScopeStep step, UpdateInfo info) =>
            step == UpdateScopeStep.Module
                ? "apply module channel update " +
                  "(no restart, no shell download)"
                : "update shell to snapshot " +
                  info.Build + " + restart";

        public async Task<OptionsUpdateApply>
            ApplyOptionsUpdateAsync()
        {
            if (OptionsRefuse("options update apply") ||
                _pendingOptionsUpdate == null)
                return new OptionsUpdateApply
                {
                    Error = "no pending update " +
                        "(check first)",
                };
            _optionsUpdateProgress = "";
            var step = _pendingOptionsSteps.Count > 0
                ? _pendingOptionsSteps.Dequeue()
                : UpdateScopeStep.Shell;
            var result = await _services.Update
                .DownloadAndApplyAsync(
                    _pendingOptionsUpdate,
                    msg =>
                    {
                        // progress polled by the
                        // surface; toast + bar
                        // subtitle shell-side
                        _optionsUpdateProgress = msg;
                        _optionsActions!
                            .ShowUpdateProgress(msg);
                    },
                    moduleOnly:
                        UpdateScope.ModuleOnly(step),
                    componentIds:
                        UpdateScope.ModuleOnly(step)
                            ? _pendingOptionsUpdate
                                .ChannelNewerModules
                                .FindAll(id => id.StartsWith(
                                    "artifact:"))
                            : null)
                .ConfigureAwait(false);
            _optionsActions!.ClearUpdateProgress();
            if (result.Error != "")
            {
                // step stays pending for explicit
                // retry; nothing else runs
                _pendingOptionsSteps =
                    new Queue<UpdateScopeStep>(
                        new[] { step }.Concat(
                            _pendingOptionsSteps));
                return new OptionsUpdateApply
                {
                    Error = result.Error,
                    Status = result.Error,
                    NextApplyLabel = OptionsStepLabel(
                        step, _pendingOptionsUpdate),
                };
            }
            var next = _pendingOptionsSteps.Count > 0
                ? _pendingOptionsSteps.Peek()
                : (UpdateScopeStep?)null;
            if (next == null)
            {
                _pendingOptionsUpdate = null;
                _pendingOptionsSteps.Clear();
            }
            return new OptionsUpdateApply
            {
                QuitShell = result.QuitShell,
                Status = result.QuitShell
                    ? "restarting into the new build…"
                    : result.Detail + (next != null
                        ? "; shell snapshot still " +
                          "available as its own " +
                          "explicit step"
                        : ""),
                NextApplyLabel = next != null
                    ? OptionsStepLabel(next.Value,
                        _pendingOptionsUpdate!)
                    : "",
            };
        }

        public string OptionsUpdateProgress =>
            _drained ? "" : _optionsUpdateProgress;

        public void QuitOptionsShell()
        {
            if (!OptionsRefuse("options quit"))
                _optionsActions!.Quit();
        }

        public async Task<string>
            RebindOptionsHotkeysAsync()
        {
            if (OptionsRefuse("options rebind"))
                return "keybind editing unavailable " +
                    "(generation drained)";
            return await _optionsActions!
                .RebindHotkeysAsync()
                .ConfigureAwait(false);
        }

        public OptionsModulesSnapshot
            GetOptionsModules()
        {
            if (_drained || _optionsActions == null)
                return new OptionsModulesSnapshot
                {
                    Enabled = false,
                };
            var states = _optionsActions
                .ModuleStates();
            return new OptionsModulesSnapshot
            {
                Enabled = _optionsActions
                    .ModulesEnabled,
                Rows = states.Select(state =>
                    new OptionsModuleRow
                    {
                        Id = state.Id,
                        Describe = state.Describe(),
                        Detail = "commands " +
                            state.CommandCount +
                            (state.LastGoodVersion == ""
                                ? "; no last-good " +
                                  "stashed yet"
                                : "; last-good v" +
                                  ComponentVersion
                                      .DisplayOf(state
                                          .LastGoodVersion)) +
                            (state.HistoryUrl == ""
                                ? ""
                                : "; history " +
                                  state.HistoryUrl) +
                            (state.Sha256 == ""
                                ? ""
                                : "; sha256 " +
                                  state.Sha256
                                      .Substring(0, 12) +
                                  "…"),
                    }).ToArray(),
            };
        }

        public void ReloadOptionsModule(string id)
        {
            if (!OptionsRefuse("options module reload"))
                _optionsActions!.ReloadModule(id);
        }

        public void RollbackOptionsModule(string id)
        {
            if (!OptionsRefuse(
                    "options module rollback"))
                _optionsActions!.RollbackModule(id);
        }

        // la.library seam (contract v9): shell
        // lends the shared catalog cache +
        // playlists fetch + typed daemon verbs +
        // cast actions; the module owns the
        // window/surface. catalog state stays
        // shell-side so search/pond/bar and
        // library read one cache (stale 10m SWR,
        // daemon resync 15m daemon-side), never
        // a module copy that drifts or pins.
        public LibraryConfigSnapshot
            GetLibraryConfig()
        {
            var cfg = _services.Config;
            return new LibraryConfigSnapshot
            {
                SortDefault = cfg.SortDefault,
                CatalogSourceUrl =
                    _services.Library.SourceUrl,
                RestoreState = cfg.RestoreState,
            };
        }

        private LibraryCatalogSnapshot
            WrapCatalog(LibrarySnapshot snapshot,
                string daemonError = "") =>
            new LibraryCatalogSnapshot
            {
                Snapshot = snapshot,
                SourceUrl =
                    _services.Library.SourceUrl,
                CacheVersion =
                    snapshot.LoadedAt.Ticks + ":" +
                    snapshot.Tracks.Count + ":" +
                    snapshot.Source,
                DaemonError = daemonError,
            };

        public Task<LibraryCatalogSnapshot>
            LoadLibraryCatalogAsync(bool force,
                Action<LibraryCatalogSnapshot>?
                    onUpdated) =>
            LoadCatalogAsync(force, onUpdated,
                "library catalog load");

        // one catalog load for the v9 library
        // and v12 search seams: same shell
        // cache, same wrap; only the refusal
        // name differs per surface.
        private async Task<LibraryCatalogSnapshot>
            LoadCatalogAsync(bool force,
                Action<LibraryCatalogSnapshot>?
                    onUpdated, string what)
        {
            if (Refuse(what))
                return new LibraryCatalogSnapshot
                {
                    DaemonError = what +
                        " refused: generation drained",
                };
            var snapshot = await _services.Library
                .LoadAsync(force, fresh =>
                {
                    // dropped at drain: a late
                    // refresh must not call into (or
                    // pin) a dead generation
                    if (!_drained)
                        onUpdated?.Invoke(
                            WrapCatalog(fresh));
                }).ConfigureAwait(false);
            return WrapCatalog(snapshot);
        }

        public async Task<LibraryCatalogSnapshot>
            RecheckLibraryAsync()
        {
            if (Refuse("library recheck"))
                return new LibraryCatalogSnapshot
                {
                    DaemonError = "library recheck " +
                        "refused: generation drained",
                };
            // daemon resync + shell force-fetch,
            // exactly the compiled-in palette
            // recheck: newly ingested tracks are
            // playable without restarting
            // anything. daemon error is reported,
            // never swallowed, and the cache
            // refresh still runs.
            var daemonError = await _services
                .SendAsync("library-refresh")
                .ConfigureAwait(false);
            var snapshot = await _services.Library
                .RefreshAsync().ConfigureAwait(false);
            return WrapCatalog(snapshot, daemonError);
        }

        public Task<LibraryPlaylistsSnapshot>
            FetchLibraryPlaylistsAsync() =>
            FetchPlaylistsAsync(
                "library playlists fetch");

        // one playlists api fetch for the v9
        // library and v12 search seams; the
        // log/refusal label stays per-surface
        // (compiled-in parity).
        private async Task<
            LibraryPlaylistsSnapshot>
            FetchPlaylistsAsync(string what)
        {
            if (Refuse(what))
                return new LibraryPlaylistsSnapshot
                {
                    Error = "playlists refused: " +
                        "generation drained",
                };
            // identity gate (oz jan 1 2027): api
            // playlists are identity content --
            // unpaired / missing-scopes devices do
            // not fetch or show them at all; the
            // surface renders a pair affordance
            // from IdentityGated + Error instead.
            var auth = await new DeviceAuthService(
                    _services.ExeDir, _services.Log)
                .StatusAsync().ConfigureAwait(false);
            if (!IdentityGate.IsConfigured(auth))
                return new LibraryPlaylistsSnapshot
                {
                    IdentityGated = true,
                    Error = IdentityGate.Reason(auth),
                };
            try
            {
                using var http = new HttpClient
                {
                    Timeout =
                        TimeSpan.FromSeconds(8),
                };
                var json = await http
                    .GetStringAsync(
                        _services.Config.Api +
                        "/playlists")
                    .ConfigureAwait(false);
                return new LibraryPlaylistsSnapshot
                {
                    Playlists = Playlists
                        .ParseList(json)
                        .Cast<object>().ToList(),
                };
            }
            catch (Exception ex)
            {
                _services.Log.Error(what, ex);
                return new LibraryPlaylistsSnapshot
                {
                    Error = ex.Message,
                };
            }
        }

        private async Task<string> LibraryVerbAsync(
            string what, string verb,
            JsonObject? args = null)
        {
            if (Refuse(what))
                return what + " refused: " +
                    "generation drained";
            return await _services
                .SendAsync(verb, args)
                .ConfigureAwait(false);
        }

        public Task<string> PlayLibraryTracksAsync(
            string[] trackIds) =>
            LibraryVerbAsync("library play",
                "play-track",
                Protocol.PlayTracksArgs(trackIds));

        public Task<string> QueueLibraryTracksAsync(
            string[] trackIds, bool next) =>
            LibraryVerbAsync("library queue",
                "queue",
                Protocol.QueueTracksArgs(trackIds,
                    next));

        public Task<string>
            RemoveLibraryTracksFromQueueAsync(
                string[] trackIds) =>
            LibraryVerbAsync(
                "library queue remove",
                "queue-remove-tracks",
                Protocol.QueueRemoveTracksArgs(
                    trackIds));

        public Task<string> PlayLibraryArtistAsync(
            string artist, bool shuffle,
            string sort) =>
            LibraryVerbAsync("library artist play",
                "playlist-load",
                Protocol.PlaylistLoadArgs(
                    "sys:artist:" + artist, shuffle,
                    play: true,
                    sort: shuffle ? "" : sort));

        public Task<string> LoadLibraryPlaylistAsync(
            string playlistId, bool shuffle,
            bool append, bool next, string sort) =>
            LibraryVerbAsync(
                "library playlist load",
                "playlist-load",
                Protocol.PlaylistLoadArgs(
                    playlistId, shuffle,
                    play: !append, append: append,
                    next: next,
                    sort: shuffle ? "" : sort));

        public Task<string> BuildLibraryQueueAsync(
            string source, string query) =>
            LibraryVerbAsync("library queue build",
                "queue-build",
                Protocol.QueueBuildArgs(source,
                    query, shuffle: true,
                    limit: 200));

        public Task<string> SaveLibraryPlaylistAsync(
            string name) =>
            LibraryVerbAsync(
                "library playlist save",
                "playlist-save",
                Protocol.PlaylistSaveArgs(name));

        public Task<string> LoadLibraryM3uAsync(
            string path) =>
            LibraryVerbAsync("library m3u load",
                "m3u-load",
                Protocol.M3uLoadArgs(path));

        // cast action seam: one track direct, a
        // selection as a named selection
        // playlist (atomic id block, display
        // order). rerouted through the la.cast
        // generation (contract v10); module
        // down = direct daemon verb fallback,
        // library cast survives either way and
        // the library surface is unchanged.
        public async Task<string>
            CastLibraryTracksAsync(
                string[] trackIds)
        {
            if (_castRoute != null && !_drained)
            {
                var routed = await _castRoute(
                    "cast-library-tracks",
                    JsonSerializer.Serialize(
                        trackIds))
                    .ConfigureAwait(false);
                if (routed != null) return routed;
            }
            return trackIds.Length == 1
                ? await LibraryVerbAsync(
                    "library cast", "cast-send",
                    Protocol.CastSendArgs(
                        trackIds[0]))
                    .ConfigureAwait(false)
                : await LibraryVerbAsync(
                    "library cast", "cast-playlist",
                    Protocol.CastTracksArgs(
                        trackIds, "selection"))
                    .ConfigureAwait(false);
        }

        public async Task<string>
            CastLibraryPlaylistAsync(
                string playlistId)
        {
            // sys: ids cast directly; api
            // playlists load first, then cast
            // the queue (daemon names it)
            if (!playlistId.StartsWith("sys:",
                    StringComparison.Ordinal))
            {
                var loadError = await LibraryVerbAsync(
                    "library cast playlist load",
                    "playlist-load",
                    Protocol.PlaylistLoadArgs(
                        playlistId, false,
                        play: false))
                    .ConfigureAwait(false);
                if (loadError != "") return loadError;
                playlistId = "";
            }
            if (_castRoute != null && !_drained)
            {
                var routed = await _castRoute(
                    "cast-library-playlist",
                    playlistId).ConfigureAwait(false);
                if (routed != null) return routed;
            }
            return await LibraryVerbAsync(
                "library cast playlist",
                "cast-playlist",
                Protocol.CastPlaylistArgs(
                    playlistId)).ConfigureAwait(false);
        }

        public void ShowLibraryQueue()
        {
            if (!Refuse("library queue slideout"))
                _showQueue?.Invoke();
        }

        // la.cast seam (contract v10): shell
        // lends resolved config, the daemon
        // cast-state feed off the status poll,
        // and typed daemon cast verbs; the
        // module owns the window/client
        // surface. discovery/dlna/player stay
        // daemon-side, association persists
        // in [cast] daemon-side, subscribing
        // or swapping never casts.
        public CastConfigSnapshot GetCastConfig()
        {
            var cfg = _services.Config;
            return new CastConfigSnapshot
            {
                Layout = cfg.CastLayout,
                RestoreState = cfg.RestoreState,
            };
        }

        private IDisposable? _castStateSub;

        public IDisposable SubscribeCastState(
            Action<CastStateSnapshot> onState)
        {
            if (Refuse("cast state feed") ||
                _subscribeCastState == null)
                return new DeadHandle("cast-state");
            _castStateSub = _subscribeCastState(
                state =>
                {
                    if (!_drained) onState(state);
                });
            return _castStateSub;
        }

        private async Task<string> CastVerbAsync(
            string what, string verb,
            JsonObject? args = null)
        {
            if (Refuse(what))
                return what + " refused: " +
                    "generation drained";
            return await _services
                .SendAsync(verb, args)
                .ConfigureAwait(false);
        }

        public Task<string> CastPairAsync(
            string ip) =>
            CastVerbAsync("cast pair", "cast-pair",
                Protocol.CastPairArgs(ip));
        public Task<string> CastStatusAsync() =>
            CastVerbAsync("cast status",
                "cast-status");
        public Task<string> CastYouTubeAsync(
            string url) =>
            CastVerbAsync("cast youtube",
                "cast-youtube",
                Protocol.CastYouTubeArgs(url));
        public Task<string> CastLaunchAsync(
            string name) =>
            CastVerbAsync("cast launch",
                "cast-launch",
                Protocol.CastLaunchArgs(name));
        public Task<string> CastRemoteAsync(
            string key) =>
            CastVerbAsync("cast remote",
                "cast-remote",
                Protocol.CastRemoteArgs(key));
        public Task<string> CastTextAsync(
            string text) =>
            CastVerbAsync("cast text", "cast-text",
                Protocol.CastTextArgs(text));
        public Task<string> CastInputAsync(
            string input) =>
            CastVerbAsync("cast input",
                "cast-input",
                Protocol.CastInputArgs(input));
        public Task<string> CastVolumeAsync(
            string direction) =>
            CastVerbAsync("cast volume",
                direction == "up"
                    ? "cast-volume-up"
                    : direction == "down"
                        ? "cast-volume-down"
                        : "cast-mute");
        public Task<string> CastPowerAsync() =>
            CastVerbAsync("cast power",
                "cast-power");
        public Task<string> CastSendAsync(
            string trackId) =>
            CastVerbAsync("cast send", "cast-send",
                Protocol.CastSendArgs(trackId));
        public Task<string> CastStreamAsync() =>
            CastVerbAsync("cast stream",
                "cast-stream");
        public Task<string> CastPlaylistAsync(
            string playlistId) =>
            CastVerbAsync("cast playlist",
                "cast-playlist",
                Protocol.CastPlaylistArgs(
                    playlistId));
        public Task<string> CastTracksAsync(
            string[] trackIds, string name) =>
            CastVerbAsync("cast tracks",
                "cast-playlist",
                Protocol.CastTracksArgs(
                    trackIds, name));
        public Task<string> CastModeAsync() =>
            CastVerbAsync("cast mode",
                "station-mode",
                Protocol.StationModeArgs("cast"));


        // la.screenshots seam (contract v11):
        // shell lends resolved config (token
        // source/provisioned only, never the
        // value), authenticated indexer http,
        // toast/clipboard/status presentation,
        // and share pending pull/complete. the
        // module owns watcher/debounce/sha
        // dedupe/durable queue/upload form/
        // search+mirror/pause/denylist.
        public ScreenshotsConfigSnapshot
            GetScreenshotsConfig()
        {
            var cfg = _services.Config;
            var scfg = cfg.Screenshots;
            var pictures = Environment.GetFolderPath(
                Environment.SpecialFolder.MyPictures);
            var videos = Environment.GetFolderPath(
                Environment.SpecialFolder.MyVideos);
            return new ScreenshotsConfigSnapshot
            {
                Enabled = scfg.Enabled,
                BaseUrl = scfg.BaseUrl,
                WatchDirs = scfg.ResolveWatchDirs(
                    pictures, videos).ToArray(),
                StateDir = scfg.ResolveStateDir(
                    cfg.CacheDir),
                ClipboardSource = scfg.Clipboard,
                Paused = scfg.Paused,
                DenylistProcesses =
                    scfg.DenylistProcesses.ToArray(),
                DenylistTitles =
                    scfg.DenylistTitles.ToArray(),
                Privacy = scfg.Privacy,
                Ocr = scfg.Ocr,
                SearchLimit = scfg.SearchLimit,
                BackfillRecentDays =
                    scfg.BackfillRecentDays,
                CopyUrl = scfg.CopyUrl,
                MaxAttempts = scfg.MaxAttempts,
                RetryBaseSecs = scfg.RetryBaseSecs,
                RetryMaxSecs = scfg.RetryMaxSecs,
                DebounceMs = scfg.DebounceMs,
                TokenSource = _services
                    .ScreenshotIndexer.TokenSource,
                TokenProvisioned = _services
                    .ScreenshotIndexer.TokenProvisioned,
                RestoreState = cfg.RestoreState,
            };
        }

        public async Task<ScreenshotHttpResult>
            ScreenshotIndexerHttpAsync(
                ScreenshotHttpRequest request,
                CancellationToken ct)
        {
            if (Refuse("screenshots indexer http"))
                return new ScreenshotHttpResult
                {
                    Error = "screenshots indexer " +
                        "http refused: generation " +
                        "drained",
                };
            return await _services.ScreenshotIndexer
                .SendAsync(request, ct)
                .ConfigureAwait(false);
        }

        public void ShowScreenshotUploaded(
            string url, uint clipboardSeq)
        {
            if (!Refuse("screenshot uploaded toast"))
                _showScreenshotUploaded?.Invoke(url,
                    clipboardSeq);
        }

        public bool CopyScreenshotUrl(string url) =>
            !Refuse("screenshot copy url") &&
            (_copyScreenshotUrl?.Invoke(url) ??
                false);

        public void ShowScreenshotStatus(
            string text)
        {
            if (!Refuse("screenshot status"))
                _showScreenshotStatus?.Invoke(text);
        }

        public ScreenshotShareRequest?
            TakeScreenshotShare(string id) =>
            _drained
                ? null
                : _services.ScreenshotIndexer
                    .TakeShare(id);

        public void CompleteScreenshotShare(
            string id, string url) =>
            _services.ScreenshotIndexer
                .CompleteShare(id, url);

        // la.search seam (contract v12): shell
        // lends the shared catalog cache +
        // playlists fetch + typed daemon verbs
        // with the compiled-in search window's
        // exact arg shapes; the module owns
        // the window/surface. catalog state
        // stays shell-side so search/library/
        // pond/bar read one cache (stale 10m
        // SWR), never a module copy.
        public SearchConfigSnapshot
            GetSearchConfig()
        {
            var cfg = _services.Config;
            return new SearchConfigSnapshot
            {
                CatalogSourceUrl =
                    _services.Library.SourceUrl,
                RestoreState = cfg.RestoreState,
            };
        }

        public Task<LibraryCatalogSnapshot>
            LoadSearchCatalogAsync(bool force,
                Action<LibraryCatalogSnapshot>?
                    onUpdated) =>
            LoadCatalogAsync(force, onUpdated,
                "search catalog load");

        public Task<LibraryPlaylistsSnapshot>
            FetchSearchPlaylistsAsync() =>
            FetchPlaylistsAsync(
                "search playlists fetch");

        // verbs ride the same generation-
        // scoped send as the v9 library verbs
        // (LibraryVerbAsync is the shared
        // refuse+send; the what label is the
        // surface name).
        public Task<string> PlaySearchTrackAsync(
            string trackId) =>
            LibraryVerbAsync("search play",
                "play-track",
                Protocol.PlayTrackArgs(trackId));

        public Task<string> QueueSearchTrackAsync(
            string trackId, bool next) =>
            LibraryVerbAsync("search queue",
                "queue",
                Protocol.QueueArgs(trackId, next));

        public Task<string>
            LoadSearchPlaylistAsync(
                string playlistId, bool append,
                bool next) =>
            LibraryVerbAsync(
                "search playlist load",
                "playlist-load",
                Protocol.PlaylistLoadArgs(
                    playlistId, shuffle: false,
                    play: !append, append: append,
                    next: next));

        public Task<string> BuildSearchQueueAsync(
            string source, string query) =>
            LibraryVerbAsync("search queue build",
                "queue-build",
                Protocol.QueueBuildArgs(source,
                    query, shuffle: false,
                    limit: 200));

        public void ShowSearchQueue()
        {
            if (!Refuse("search queue slideout"))
                _showQueue?.Invoke();
        }

        // la.themes seam (contract v13): shell
        // lends the resource dictionary
        // mutation, texture brush slot, open-
        // window enumeration, bundled-font
        // application, manual font pick state,
        // and the pet/options apply
        // notification; the module owns
        // catalogue/picker/commands/material/
        // font-chain decisions. drained
        // generations are refused by name, so
        // a dead generation cannot re-skin
        // the deck behind the new one; a
        // module-down deck keeps the last
        // applied brushes rendering.
        public ThemesConfigSnapshot
            GetThemesConfig()
        {
            var cfg = _services.Config;
            return new ThemesConfigSnapshot
            {
                Theme = cfg.Theme,
                Palette = cfg.ThemePalette,
                Palettes = cfg.ThemePalettes,
                Accent = cfg.Accent,
                Motion = cfg.Motion,
                FontLock = cfg.FontLock,
                UiFont = cfg.UiFont,
                UiFontEmphasis =
                    cfg.UiFontEmphasis,
                RestoreState = cfg.RestoreState,
            };
        }

        public void ApplyThemeBrushes(
            IReadOnlyDictionary<string, string>
                brushes,
            string? accentHex,
            string halftoneTintHex)
        {
            if (!Refuse("theme brushes"))
                ThemeBrushes.Apply(brushes,
                    accentHex, halftoneTintHex);
        }

        public void ApplyThemeStructure(
            double radiusCardPx,
            double radiusControlPx,
            double radiusSheetPx,
            double borderWidthPx)
        {
            if (!Refuse("theme structure"))
                ThemeBrushes.ApplyStructure(
                    radiusCardPx, radiusControlPx,
                    radiusSheetPx, borderWidthPx);
        }

        public void SetThemeTextureBrush(
            object brush)
        {
            if (!Refuse("theme texture brush"))
                ThemeBrushes.SetTextureBrush(brush);
        }

        public IReadOnlyList<object>
            GetOpenWindows()
        {
            if (_drained)
                return Array.Empty<object>();
            var windows = new List<object>();
            foreach (Window window in
                     Application.Current.Windows)
                windows.Add(window);
            return windows;
        }

        public void ApplyThemeFonts(
            string bodyChain,
            string emphasisChain)
        {
            if (!Refuse("theme fonts"))
                FontResources.Apply(bodyChain,
                    emphasisChain);
        }

        public string? ManualFontChain =>
            _drained
                ? null
                : _themesManualFontChain?.Invoke();

        public void ClearManualFontChain()
        {
            if (!Refuse("theme manual font clear"))
                _themesClearManualFont?.Invoke();
        }

        public void NotifyThemeApplied(
            string themeId, string paletteId)
        {
            if (!Refuse("theme applied notify"))
                _themesApplied?.Invoke(themeId,
                    paletteId);
        }

        public void ShowInfo(string message)
        {
            if (!Refuse("info")) _showInfo(message);
        }


        // ---- la.toasts seam (contract v14) ----

        public ToastsConfigSnapshot
            GetToastsConfig()
        {
            var cfg = _services.Config;
            var bar = _optionsActions?.BarBounds ??
                new Laplaya.Core.RectD(0, 0, 0, 0);
            return new ToastsConfigSnapshot
            {
                ToastSecs = cfg.ToastSecs,
                ToastApprovalSecs =
                    cfg.ToastApprovalSecs,
                ToastProposalSecs =
                    cfg.ToastProposalSecs,
                ToastIrcSecs = cfg.ToastIrcSecs,
                ToastScreenshotSecs =
                    cfg.ToastScreenshotSecs,
                ToastInfoSecs = cfg.ToastInfoSecs,
                ToastErrorSecs =
                    cfg.ToastErrorSecs,
                ToastMaxSecs = cfg.ToastMaxSecs,
                ToastStackMax = cfg.ToastStackMax,
                BalloonThrottleSecs =
                    cfg.BalloonThrottleSecs,
                RestoreState = cfg.RestoreState,
                BarLeft = bar.Left,
                BarTop = bar.Top,
                BarWidth = bar.Width,
                BarHeight = bar.Height,
                BarVisible = bar.Width > 0 &&
                    bar.Height > 0,
            };
        }

        private bool RefuseToasts(string what)
        {
            if (Refuse(what)) return true;
            if (ModuleId == "la.toasts")
                return false;
            _services.Log.Write("module " +
                ModuleId + " gen " + Generation +
                " " + what + " refused: only the " +
                "la.toasts generation owns the " +
                "toast stack");
            return true;
        }

        public IDisposable SubscribeToasts(
            IToastSink sink)
        {
            if (RefuseToasts("toast subscribe") ||
                _subscribeToasts == null)
                return new DeadDisposable();
            _toastSubscription =
                _subscribeToasts(sink, Generation);
            return _toastSubscription;
        }

        public void DispatchToastClick(
            string route, string clickToken)
        {
            if (!RefuseToasts("toast click"))
                _dispatchToastClick?.Invoke(route,
                    clickToken);
        }

        public void ReportToastState(
            IReadOnlyList<string>
                visibleApprovalIds,
            int stackCount)
        {
            if (!RefuseToasts("toast state"))
                _reportToastState?.Invoke(
                    visibleApprovalIds, stackCount);
        }

        public void ToastSettled(string route,
            string clickToken, string how)
        {
            if (!RefuseToasts("toast settled"))
                _toastSettled?.Invoke(route,
                    clickToken, how);
        }

        public void ShowToast(string title,
            string body, string route, string kind)
        {
            if (!Refuse("toast"))
                _raiseToast?.Invoke(title, body,
                    route, kind, null, ModuleId,
                    Generation);
        }

        public void DismissToasts(
            string routePrefix)
        {
            // generic dismiss rides the same
            // bridge path as approval dismiss
            if (!Refuse("toast dismiss"))
                _dismissApprovalToasts?.Invoke(
                    routePrefix);
        }

        // ---- la.trackist + la.midi seams
        // (contract v15): resolved config only;
        // cache dir / window registration / pin /
        // ini restore ride the shared seams
        // above. webview2 assemblies resolve
        // from the shell bundle in the default
        // context (module artifact ships none).

        public TrackistConfigSnapshot
            GetTrackistConfig()
        {
            var cfg = _services.Config;
            return new TrackistConfigSnapshot
            {
                Url = cfg.TrackistUrl,
                RestoreState = cfg.RestoreState,
            };
        }

        public MidiConfigSnapshot GetMidiConfig()
        {
            var cfg = _services.Config;
            return new MidiConfigSnapshot
            {
                Port = cfg.MidiPort,
                Channel = cfg.MidiChannel,
                Velocity = cfg.MidiVelocity,
                Mode = cfg.MidiMode,
                Root = cfg.MidiRoot,
                Octave = cfg.MidiOctave,
                RestoreState = cfg.RestoreState,
            };
        }

        // declared-dependency state for this
        // generation (contract v16). a drained
        // generation's sidecars are stopped by
        // definition; the host names that too.
        public ModuleDependencyState
            GetDependencyState(string dependencyId) =>
            _dependencyState?.Invoke(dependencyId) ??
            new ModuleDependencyState
            {
                Id = dependencyId,
                State = "stopped",
                LastError = "dependency state seam " +
                    "not wired",
            };

        public IReadOnlyList<ModuleDependencyState>
            GetDependencyStates() =>
            _dependencyStates?.Invoke() ??
            Array.Empty<ModuleDependencyState>();

        public bool KeybindCaptureSuspended =>
            _keybindCaptureSuspended?.Invoke() ??
            false;

        public void SetHoldEscArmed(string slug,
            bool armed)
        {
            if (!Refuse("hold esc arm"))
                _setHoldEscArmed?.Invoke(slug, armed);
        }

        public void SetHoldEnterArmed(string slug,
            bool armed)
        {
            if (!Refuse("hold enter arm"))
                _setHoldEnterArmed?.Invoke(slug, armed);
        }

        public void ShowError(string message)
        {
            if (!Refuse("error")) _showError(message);
        }

        public void Dispose()
        {
            _drained = true;
            _pendingOptionsUpdate = null;
                _pendingOptionsSteps.Clear();
            _optionsUpdateProgress = "";
            _audioSub?.Dispose();
            _audioSub = null;
            _keycapSub?.Dispose();
            _keycapSub = null;
            _approvalsFeedSub?.Dispose();
            _approvalsFeedSub = null;
            _promptManifestSub?.Dispose();
            _promptManifestSub = null;
            _castStateSub?.Dispose();
            _castStateSub = null;
            // shares parked for the drained
            // la.screenshots generation complete
            // "" by name; the irc caller keeps
            // clipboard/save (contract v11)
            if (ModuleId == "la.screenshots")
                _services.ScreenshotIndexer
                    .FailPendingShares(
                        "la.screenshots generation " +
                        Generation + " drained");
            foreach (var controls in _fieldControls)
            {
                try { controls.Dispose(); }
                catch { /* drain continues */ }
            }
            _fieldControls.Clear();
            foreach (var selection in _textSelections)
            {
                try { selection.Dispose(); }
                catch { /* drain continues */ }
            }
            _textSelections.Clear();
            // toast origin cleanup (contract v14):
            // legacy callbacks this generation
            // raised drop + their toasts settle;
            // la.irc drain also clears the irc
            // aggregate. other generations' drain
            // must NOT clear toasts -- pending
            // toasts survive swaps by route/token.
            // the la.toasts subscription drops here
            // so a dead generation is never raised
            // into and cannot pin itself.
            try
            {
                _dropToastOrigin?.Invoke(ModuleId,
                    Generation);
            }
            catch { /* drain continues */ }
            try { _toastSubscription?.Dispose(); }
            catch { /* drain continues */ }
            _toastSubscription = null;
            // pin entries root the window until Closed;
            // a never-shown module window never raises
            // it (la.irc gen 3 zombie, dec 20 2026)
            foreach (var weak in _pinnedWindows)
                if (weak.TryGetTarget(out var pinned))
                    WindowPin.Detach(pinned);
            _pinnedWindows.Clear();
            _windows.UnregisterGeneration(ModuleId,
                Generation);
            // overlay subscription drops at drain so
            // a dead la.lay generation is never called
            // into and cannot pin itself; tenant
            // registrations drop host-side in
            // DrainGeneration (OnDrain + unregister),
            // so la.lay draining leaves tenants
            // untouched.
            try { _overlaySubscription?.Dispose(); }
            catch { /* drain continues */ }
            _overlaySubscription = null;
        }

        private sealed class DeadDisposable :
            IDisposable
        {
            public void Dispose() { }
        }

        private sealed class DeadBrokerSession :
            IBrokerSession
        {
            public DeadBrokerSession(string moduleId,
                int generation)
            {
                ModuleId = moduleId;
                Generation = generation;
            }
            public string ModuleId { get; }
            public int Generation { get; }
            private InvalidOperationException Dead(
                string what) =>
                new InvalidOperationException(
                    "la.broker " + what +
                    " refused: seam not wired " +
                    "for " + ModuleId + " gen " +
                    Generation);
            public IDisposable Provide(
                BrokerProvideDescriptor descriptor) =>
                throw Dead("provide");
            public IDisposable Consume(
                BrokerConsumeDescriptor descriptor) =>
                throw Dead("consume");
            public BrokerDelivery MatchOf(
                string capability) =>
                new BrokerDelivery
                {
                    Capability = capability ?? "",
                    Kind = BrokerDeliveryKind
                        .Withdrawn,
                    State = BrokerMatchState.Absent,
                    Reason = "broker seam not wired",
                };
            public BrokerCallResult Invoke(
                string capability, string method,
                object? argument) =>
                BrokerCallResult.AbsentResult(
                    "capability " + capability +
                    " absent: broker seam not " +
                    "wired");
            public Task<BrokerCallResult> InvokeAsync(
                string capability, string method,
                object? argument) =>
                Task.FromResult(Invoke(capability,
                    method, argument));
            public Task<BrokerCallResult>
                InvokeStreamAsync(string capability,
                    string method, object? argument,
                    Action<object?> sink) =>
                Task.FromResult(Invoke(capability,
                    method, argument));
            public IDisposable DeclareEvent(
                string topic, Type payloadType) =>
                throw Dead("declare-event");
            public IDisposable SubscribeEvent(
                string topic, Type payloadType,
                Action<object?> handler) =>
                throw Dead("subscribe-event");
            public BrokerPublishResult PublishEvent(
                string topic, object? payload) =>
                new BrokerPublishResult
                {
                    Accepted = false,
                    Error = "broker seam not wired",
                };
            public BrokerGraphSnapshot Graph() =>
                new BrokerGraphSnapshot();
            public IDisposable SubscribeGraph(
                Action<BrokerGraphSnapshot>
                    onChanged) =>
                new DeadDisposable();
            public void SetMatchOverride(
                string consumerModuleId,
                string capability,
                string? providerModuleId) =>
                throw Dead("match-override");
        }

        private sealed class DeadOverlayHandle :
            IOverlayElementHandle
        {
            public DeadOverlayHandle(string id) =>
                Id = id;
            public string Id { get; }
            public void Dispose() { }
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
