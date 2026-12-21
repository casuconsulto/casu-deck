using System;
using System.Collections.Generic;
using System.Linq;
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
        private readonly Func<IReadOnlyList<object>>?
            _petPreviewEntries;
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
            Func<IReadOnlyList<object>>?
                petPreviewEntries = null,
            Func<PromptManifestSnapshot>?
                promptManifest = null,
            Func<Action<PromptManifestSnapshot>,
                IDisposable>?
                subscribePromptManifest = null,
            Func<string, string?, string?,
                Action<string>?, CancellationToken,
                Task<PromptDispatchResult>>?
                dispatchPrompt = null)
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
            _petPreviewEntries = petPreviewEntries;
            _promptManifest = promptManifest;
            _subscribePromptManifest =
                subscribePromptManifest;
            _dispatchPrompt = dispatchPrompt;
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
        // suspend/resume (la.keybinds owns the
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

        public IReadOnlyList<object>
            GetPetPreviewEntries() =>
            _drained || _petPreviewEntries == null
                ? Array.Empty<object>()
                : _petPreviewEntries();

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
            _approvalsFeedSub?.Dispose();
            _approvalsFeedSub = null;
            _promptManifestSub?.Dispose();
            _promptManifestSub = null;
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
