using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Laplaya.Core.Hub.Modules;
using LaplayaWpf.Services;

namespace LaplayaWpf
{
    // hot-swap tier 2 module wiring (docs/hot-swap.md,
    // oz go dec 19 2026): the shell hosts loadable
    // module generations (la.pet first) in collectible
    // contexts. this partial owns host construction,
    // registry composition, dispatch routing, and the
    // options/diagnostics state surface. pet behaviour
    // itself lives in the module assembly; the shell
    // only lends ini/log/window tracking through
    // ShellModuleContext.
    public partial class MainWindow
    {
        private ModuleHost? _moduleHost;
        // shell broker wants (step 6): held for
        // the process lifetime, disposed never
        // (shell generation 0 is permanent)
        private IDisposable? _shellLogiaWant;
        private IDisposable? _shellThemesWant;
        private ModuleWindowRegistry? _moduleWindows;
        private string _modulesDir = "";

        // live registry, composed whole on every read:
        // shell code + manifest-generated + loaded module
        // commands. composition is pure; a cutover swaps
        // the host's command sets atomically and the next
        // read sees one consistent registry -- never a
        // half-replaced module, never duplicates.
        public CommandRegistry ComposeRegistry()
        {
            var moduleCommands = _moduleHost == null
                ? null
                : CommandRegistry.FlattenModuleSets(
                    _moduleHost.CommandSets);
            // generated lay.<tenant> commands track
            // the overlay element snapshot (contract
            // v17): a tenant registering gains its
            // summon command with zero la.lay code, a
            // drained tenant loses it. ids a loaded
            // module already owns win (no duplicates).
            if (_moduleHost != null &&
                moduleCommands != null)
            {
                var owned = new HashSet<string>(
                    moduleCommands.Select(c => c.Id),
                    StringComparer.OrdinalIgnoreCase);
                moduleCommands.AddRange(
                    OverlayTenantCommands.Generated(
                        _moduleHost.OverlayElements())
                        .Where(c =>
                            !owned.Contains(c.Id)));
            }
            try
            {
                if (_manifests != null)
                    return CommandRegistry.Compose(
                        _manifests.Slot.Current,
                        moduleCommands);
                return CommandRegistry
                    .DefaultWithModules(moduleCommands);
            }
            catch (Exception ex)
            {
                // composition failure (duplicate id from a
                // manifest/module race) must not blank the
                // palette: fall back to no-module registry
                // and name it.
                _services.Log.Error(
                    "command registry compose", ex);
                return CommandRegistry.Default();
            }
        }

        // called from InitializeAsync on the ui thread
        // (modules create windows in Activate).
        public void InitModules()
        {
            var cfg = _services.Config;
            _moduleWindows = new ModuleWindowRegistry(
                _services.Log);
            ModuleWindowRegistry.Shared = _moduleWindows;
            // one module tree, shared with the component
            // feed: [hub] modules_dir relative to the exe
            // dir (default modules/, the bundled tree).
            var modulesDir = cfg.ModulesDir.Trim();
            if (modulesDir == "") modulesDir = "modules";
            if (!Path.IsPathRooted(modulesDir))
                modulesDir = Path.Combine(
                    _services.ExeDir, modulesDir);
            _modulesDir = modulesDir;
            var bundledDir = Path.Combine(
                _services.ExeDir, "modules");
            _moduleHost = new ModuleHost(
                new ModuleHost.Options
                {
                    ModulesDir = modulesDir,
                    BundledDir = bundledDir,
                    DeclaredCommandsPath =
                        DeclaredCommands.PathFor(
                            cfg.BaseDir),
                    DeclaredSettingsPath =
                        DeclaredSettings.PathFor(
                            cfg.BaseDir),
                    UnloadTimeout = TimeSpan.FromSeconds(
                        cfg.ModuleUnloadTimeoutSecs),
                    Log = m => _services.Log.Write(m),
                    LogStructured = (kind, message, fields,
                        module, level, corr) =>
                    {
                        _services.Log.WriteStructured(kind,
                            message, fields, module, 0,
                            level, corr);
                        // la.logia toast rule for trap
                        // entries the shell supervises:
                        // a sidecar death is error/fatal
                        // and toasts (deduped, via
                        // logia.routing + shell seam
                        // fallback); module command
                        // errors already toast at the
                        // dispatch caller
                        if (kind.StartsWith("sidecar.",
                                StringComparison.Ordinal) &&
                            (level == "error" ||
                             level == "fatal") &&
                            LogiaRoutingSeam.Decide(
                                _moduleHost?
                                    .ShellBrokerSession(),
                                new CasuDeck.Contracts
                                    .LogiaErrorToastRequest
                                {
                                    Scope = "sidecar",
                                    Module = module +
                                        "|" + kind,
                                    Message = message,
                                }).Toast)
                            ShowError(message);
                    },
                    DependencyIniValue =
                        (section, key) =>
                        {
                            // secrets never resolve
                            // into sidecar args
                            if (key.Contains("token",
                                    StringComparison
                                        .OrdinalIgnoreCase) ||
                                key.Contains("pass",
                                    StringComparison
                                        .OrdinalIgnoreCase) ||
                                key.Contains("secret",
                                    StringComparison
                                        .OrdinalIgnoreCase))
                                return null;
                            var values = _services.Ini
                                .SectionValuesCached(
                                    section);
                            return values.TryGetValue(
                                key, out var v)
                                ? v : null;
                        },
                    ContextFactory = info =>
                        new ShellModuleContext(
                            _services, _moduleWindows!,
                            info,
                            group => ShowOptions(
                                focusPet:
                                    group == "pet"),
                            ShowInfo, ShowError,
                            mode =>
                            {
                                if (mode == "pet-preview")
                                    ShowPetPreviewPalette();
                                else ShowPalette();
                            },
                            // declared status chips
                            // (contract v20): any
                            // declared chip id routes
                            // through the host registry;
                            // undeclared ids refused by
                            // name there. rendering is
                            // the surfaces subscription.
                            setStatusChip: (moduleId,
                                generation, id, label,
                                tooltip) =>
                                _moduleHost?
                                    .SetStatusChip(
                                        moduleId,
                                        generation, id,
                                        label, tooltip),
                            setSurfaceBadge: (moduleId,
                                generation, id, count) =>
                                _moduleHost?
                                    .SetSurfaceBadge(
                                        moduleId,
                                        generation, id,
                                        count),
                            setSurfaceActive: (moduleId,
                                generation, id,
                                active) =>
                                _moduleHost?
                                    .SetSurfaceActive(
                                        moduleId,
                                        generation, id,
                                        active),
                            hotkeyHwnd: () => _hwnd,
                            getKeybinds:
                                HotkeyBindDescriptors,
                            // hook-thread caller (la.keys
                            // dedicated hook thread): queue
                            // onto the ui thread and return
                            // at once, so the ll hook proc
                            // never blocks the system-wide
                            // key chain on shell work.
                            // BeginInvoke is fifo at one
                            // priority: press/release order
                            // is preserved.
                            dispatchHotkey: action =>
                                Dispatcher.BeginInvoke(
                                    new Action(() =>
                                        _ = Guard(() =>
                                            DispatchActionAsync(
                                                action)))),
                            reportHotkeys: OnHotkeyReport,
                            notifyModalArmed:
                                NotifyModalChordArmed,
                            modalTimeoutMs: () =>
                                _services.Config
                                    .ModalTimeoutMs,
                            ircPanelOpened:
                                DismissIrcNotifications,
                            subscribeApprovalsFeed:
                                SubscribeApprovalsFeed,
                            setApprovalsBadge:
                                UpdateBadgeChrome,
                            showApprovalToast:
                                ShowApprovalToast,
                            dismissApprovalToasts:
                                DismissToastsByRoutePrefix,
                            visibleApprovalToastIds:
                                VisibleApprovalToastIds,
                            foregroundFullscreen:
                                ForegroundIsFullscreen,
                            bindDisplay: BindDisplay,
                            paletteRegistry:
                                PaletteRegistrySnapshot,
                            applyPaletteBind:
                                ApplyPaletteBindAsync,
                            suspendHotkeysForCapture:
                                SuspendHotkeys,
                            resumeHotkeysAfterCapture:
                                ResumeHotkeysAsync,
                            promptManifest: () =>
                                PromptManifestSnapshot(),
                            subscribePromptManifest:
                                SubscribePromptManifest,
                            dispatchPrompt:
                                DispatchPromptAsync,
                            optionsActions: this,
                            showQueue: ShowQueue,
                            subscribeCastState:
                                SubscribeCastState,
                            castRoute:
                                RouteCastToModuleAsync,
                            showScreenshotUploaded:
                                ShowScreenshotUploadedToast,
                            copyScreenshotUrl:
                                url => CopyScreenshotUrl(
                                    url),
                            showScreenshotStatus:
                                ShowScreenshotStatusToast,
                            routeScreenshotShare:
                                RouteScreenshotShareAsync,
                            themesManualFontChain:
                                () => _manualBodyChain,
                            themesClearManualFont:
                                () => _manualBodyChain =
                                    null,
                            themesApplied:
                                (themeId, paletteId) =>
                                {
                                    // pet re-palettes
                                    // live off the ini
                                    // change; options
                                    // current-theme
                                    // readout re-reads
                                    // on open
                                    RefreshPetFromConfig();
                                    WriteShellState(
                                        force: true);
                                },
                            themesRoute:
                                RouteThemesToModuleAsync,
                            raiseToast: RaiseToast,
                            subscribeToasts:
                                SubscribeToasts,
                            dispatchToastClick:
                                DispatchToastClick,
                            reportToastState:
                                ReportToastState,
                            toastSettled: ToastSettled,
                            dropToastOrigin:
                                DropToastOrigin,
                            dependencyState: depId =>
                                _moduleHost?
                                    .DependencyState(
                                        info.ModuleId,
                                        info.Generation,
                                        depId) ??
                                new CasuDeck.Contracts
                                    .ModuleDependencyState
                                {
                                    Id = depId,
                                    State = "stopped",
                                    LastError =
                                        "module host " +
                                        "not ready",
                                },
                            dependencyStates: () =>
                                _moduleHost?
                                    .DependencyStates(
                                        info.ModuleId,
                                        info.Generation) ??
                                new List<CasuDeck
                                    .Contracts
                                    .ModuleDependencyState>(),
                            keybindCaptureSuspended: () =>
                                _moduleHost?
                                    .KeybindCaptureSuspended
                                    ?? false,
                            setHoldEscArmed: (slug, armed) =>
                                ExecuteModuleActionFor(
                                    "la.keys",
                                    "keys-esc-arm:" + slug +
                                    ":" + (armed ? "1" : "0")),
                            setHoldEnterArmed:
                                (slug, armed) =>
                                ExecuteModuleActionFor(
                                    "la.keys",
                                    "keys-enter-arm:" + slug +
                                    ":" + (armed ? "1" : "0")),
                            registerOverlayElement:
                                descriptor =>
                                    _moduleHost!
                                        .RegisterOverlayElement(
                                            info.ModuleId,
                                            info.Generation,
                                            descriptor),
                            overlayElements: () =>
                                _moduleHost?
                                    .OverlayElements() ??
                                new List<CasuDeck
                                    .Contracts
                                    .OverlayElementSnapshot>(),
                            subscribeOverlayElements:
                                onChanged =>
                                    _moduleHost!
                                        .SubscribeOverlayElements(
                                            onChanged),
                            // la.broker session
                            // (contract v19):
                            // identity stamped
                            // from the generation
                            // info, engine lives
                            // in the module host.
                            brokerSession: () =>
                                _moduleHost!
                                    .BrokerSession(
                                        info.ModuleId,
                                        info.Generation),
                            shellBrokerSession: () =>
                                _moduleHost!
                                    .ShellBrokerSession()),
                    // reserved-vs-module-load rule lives
                    // in CommandRegistry (declared +
                    // hub.prompt claimable exception,
                    // cold-start safe -- snapshot 534
                    // la.prompt never loaded without it)
                    ReservedCommandIds = () =>
                        CommandRegistry
                            .ReservedIdsForModuleLoad(
                                _manifests?.Slot.Current
                                    .Commands() ??
                                Enumerable
                                    .Empty<CommandDef>()),
                    LegacyCommandIds = () =>
                        CommandRegistry
                            .DeclaredModuleCommands
                            .Select(c => c.Id).ToList(),
                    ReservedActions = () =>
                        CommandRegistry
                            .ReservedActionsForModuleLoad(
                                _manifests?.Slot.Current
                                    .Commands() ??
                                Enumerable
                                    .Empty<CommandDef>()),
                });
            // shell broker wants (step 6):
            // declared before LoadAll so matches
            // form at each provider cutover
            _shellLogiaWant = _moduleHost
                .ShellBrokerSession()
                .Consume(CasuDeck.Contracts
                    .LogiaCapabilities.Want(null));
            // themes.catalogue want (step 6): on
            // delivery, pull bundled theme font
            // families into DeckFonts registry so
            // ./Fonts/#Family resolution survives
            // the catalogue leaving core; withdrawn
            // keeps last families (font files are
            // shell pack resources either way)
            _shellThemesWant = _moduleHost
                .ShellBrokerSession()
                .Consume(CasuDeck.Contracts
                    .ThemesCapabilities.WantShell(
                        delivery =>
                        {
                            var families =
                                CasuDeck.Contracts
                                    .ThemesCapabilities
                                    .FontFamilies(
                                        _moduleHost?
                                            .ShellBrokerSession());
                            if (families != null)
                                DeckFonts
                                    .RegisterThemeFamilies(
                                        families);
                        }));
            InitSurfaces();
            _moduleHost.Changed += () =>
            {
                // may fire from unload-verify background
                // thread (zombie naming)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    RebuildBarButtons();
                    WriteShellState(force: true);
                    NotifyOptionsModulesChanged();
                }));
            };
            if (!cfg.ModulesEnabled)
            {
                _services.Log.Write(
                    "modules disabled by [hub] " +
                    "modules_enabled=false; la.pet + la.keys + la.irc + la.approvals + la.palette + la.prompt + la.options + la.library + la.cast + la.screenshots + la.search + la.themes + la.toasts + la.trackist + la.midi + la.lay + la.broker absent (hotkeys/irc/approvals/palette/prompt/options/library/cast/screenshots/search/themes/toasts/trackist/midi/lay/broker-view unavailable, broker matching is host-side and idle with no modules, current theme keeps rendering, toast raises fall back to status segment flash + approval queue/badge; screenshot watcher paused, shots accumulate in the folder)");
                return;
            }
            _services.Log.Write(
                "module host: modules_dir=" + modulesDir +
                " bundled=" + bundledDir);
            // failure toasts wait until pending swaps
            // are consumed below: a module whose
            // installed trees refuse (contract floor
            // after an extraction) but whose pending
            // staged build then loads is not a failure
            // oz needs a sticky error toast for (dec 28
            // 2026 la.prompt contract 7 vs floor 21,
            // recovered same boot, toast sat for hours).
            var loadResults = _moduleHost.LoadAll();
            // feed seam (docs/module-feed.md): a changed
            // module component stages beside the install
            // and calls this trigger; the host swap runs
            // on the ui thread (modules create windows in
            // Activate), then the staged tree promotes
            // into <modules_dir>/<id> so hash-diff + next
            // start see it installed.
            _services.Update.ModuleSwapTrigger =
                (moduleId, stagedDir) =>
                    Dispatcher.InvokeAsync(() =>
                        SwapModuleFromStaged(moduleId,
                            stagedDir)).Task;
            ConsumePendingModuleSwaps();
            foreach (var result in loadResults)
            {
                if (result.Ok) continue;
                if (_moduleHost.IsLoaded(result.ModuleId))
                    _services.Log.Write("module " +
                        result.ModuleId +
                        " initial load refused (" +
                        result.Error + "); recovered " +
                        "via pending swap, no toast");
                else
                    ShowError("module " +
                        result.ModuleId +
                        " failed to load: " +
                        result.Error);
            }
            WriteShellState(force: true);
        }

        // shell broker session for App-level seam
        // decisions (accent live-reload, step 6)
        public CasuDeck.Contracts.IBrokerSession?
            ShellBroker() =>
            _moduleHost?.ShellBrokerSession();

        // ---- dispatch ----

        // route one action to its owning module. named
        // refusal when the module is not loaded, so a
        // keybind/bar button never silently does nothing.
        public void ExecuteModuleAction(string action)
        {
            if (_moduleHost == null)
            {
                ShowError("modules not initialized; " +
                    action + " unavailable");
                return;
            }
            if (_moduleHost.TryExecute(action,
                    out var message, out var error))
            {
                if (error != "") ShowError(error);
                else if (message != null)
                    ShowInfo(message);
                return;
            }
            var states = _moduleHost.States();
            var detail = states.Count == 0
                ? "no modules loaded"
                : string.Join("; ", states.Select(
                    s => s.Describe()));
            ShowError(action + ": module not loaded (" +
                detail + ")");
        }

        // lifecycle routing without toasts: true when a
        // module took the action. keybinds register/
        // suspend report through OnHotkeyReport + log.
        public bool ExecuteModuleActionQuiet(string action)
        {
            if (_moduleHost == null) return false;
            bool ok = _moduleHost.TryExecute(action,
                out var message, out var error);
            if (error != "")
                _services.Log.Write("module action " +
                    action + ": " + error);
            return ok && error == "";
        }

        // shell-only lifecycle action on one named
        // module (la.irc legacy ui-snapshot seed);
        // named log refusal, never silent.
        public bool ExecuteModuleActionFor(
            string moduleId, string action)
        {
            if (_moduleHost == null)
            {
                _services.Log.Write(moduleId +
                    " action unavailable: modules not " +
                    "initialized");
                return false;
            }
            bool ok = _moduleHost.TryExecuteModule(
                moduleId, action, out _, out var error);
            if (!ok || error != "")
                _services.Log.Write(moduleId +
                    " action failed: " +
                    (error != "" ? error
                        : "module not loaded"));
            return ok && error == "";
        }

        // la.lay actions (contract v17): declared
        // lay-toggle/next/prev + generated
        // lay-tenant:<module-id> summon. toast-named
        // failure when the generation is down, like
        // every declared module action -- the
        // ctrl+alt+win+t chord never silently does
        // nothing.
        public void ExecuteLayAction(string action)
        {
            if (_moduleHost == null)
            {
                ShowError("modules not initialized; " +
                    action + " unavailable");
                return;
            }
            if (_moduleHost.TryExecuteModule(
                    "la.lay", action, out var message,
                    out var error))
            {
                if (error != "") ShowError(error);
                else if (message != null)
                    ShowInfo(message);
                return;
            }
            var states = _moduleHost.States();
            var detail = states.Count == 0
                ? "no modules loaded"
                : string.Join("; ", states.Select(
                    st => st.Describe()));
            ShowError(action + ": la.lay module " +
                "not loaded (" + detail + ")");
        }

        // la.options internal actions (auth/pet
        // focus): toast-named failure when the
        // generation is down, like declared actions.
        public void ExecuteOptionsAction(string action)
        {
            if (_moduleHost == null)
            {
                ShowError("modules not initialized; " +
                    action + " unavailable");
                return;
            }
            if (_moduleHost.TryExecuteModule(
                    "la.options", action, out _,
                    out var error))
            {
                if (error != "") ShowError(error);
                return;
            }
            var states = _moduleHost.States();
            var detail = states.Count == 0
                ? "no modules loaded"
                : string.Join("; ", states.Select(
                    st => st.Describe()));
            ShowError(action + ": la.options module " +
                "not loaded (" + detail + ")");
        }

        // la.library actions (declared library /
        // library-refresh + internal
        // library-playlists tab entry): toast-
        // named failure when the generation is
        // down, bar/palette rows survive
        // module-down via declared commands.
        public void ExecuteLibraryAction(string action)
        {
            if (_moduleHost == null)
            {
                ShowError("modules not initialized; " +
                    action + " unavailable");
                return;
            }
            if (_moduleHost.TryExecuteModule(
                    "la.library", action, out _,
                    out var error))
            {
                if (error != "") ShowError(error);
                return;
            }
            var states = _moduleHost.States();
            var detail = states.Count == 0
                ? "no modules loaded"
                : string.Join("; ", states.Select(
                    st => st.Describe()));
            ShowError(action + ": la.library module " +
                "not loaded (" + detail + ")");
        }

        // la.cast actions (declared cast.* +
        // internal library/queue routing):
        // toast-named failure when the
        // generation is down, bar chip/button
        // + palette rows survive module-down
        // via declared commands; library/
        // queue/player cast fall back to the
        // direct daemon verb instead (see
        // RouteCastToModuleAsync).
        public void ExecuteCastAction(string action)
        {
            if (_moduleHost == null)
            {
                ShowError("modules not initialized; " +
                    action + " unavailable");
                return;
            }
            if (_moduleHost.TryExecuteModule(
                    "la.cast", action, out _,
                    out var error))
            {
                if (error != "") ShowError(error);
                return;
            }
            var states = _moduleHost.States();
            var detail = states.Count == 0
                ? "no modules loaded"
                : string.Join("; ", states.Select(
                    st => st.Describe()));
            ShowError(action + ": la.cast module " +
                "not loaded (" + detail + ")");
        }

        // la.screenshots actions (declared
        // hub.screenshots* + tray entries):
        // toast-named failure when the
        // generation is down, bar/tray/palette
        // rows survive module-down via declared
        // commands; watcher paused by absence is
        // the named fallback (pause ini state
        // stands, backfill reports the pile
        // when the module returns).
        public void ExecuteScreenshotsAction(
            string action)
        {
            if (_moduleHost == null)
            {
                ShowError("modules not initialized; " +
                    action + " unavailable " +
                    "(la.screenshots watcher paused)");
                return;
            }
            if (_moduleHost.TryExecuteModule(
                    "la.screenshots", action, out var message,
                    out var error))
            {
                if (error != "") ShowError(error);
                else if (message != null)
                    ShowInfo(message);
                return;
            }
            var states = _moduleHost.States();
            var detail = states.Count == 0
                ? "no modules loaded"
                : string.Join("; ", states.Select(
                    st => st.Describe()));
            ShowError(action + ": la.screenshots " +
                "module not loaded (" + detail +
                "); watcher paused, shots " +
                "accumulate in the folder");
        }

        // la.search actions (declared
        // player.search): toast-named failure
        // when the generation is down, bar/
        // tray/menu/palette rows survive
        // module-down via declared commands.
        public void ExecuteSearchAction(
            string action)
        {
            if (_moduleHost == null)
            {
                ShowError("modules not " +
                    "initialized; " + action +
                    " unavailable");
                return;
            }
            if (_moduleHost.TryExecuteModule(
                    "la.search", action, out _,
                    out var error))
            {
                if (error != "") ShowError(error);
                return;
            }
            var states = _moduleHost.States();
            var detail = states.Count == 0
                ? "no modules loaded"
                : string.Join("; ", states.Select(
                    s => s.Describe()));
            ShowError(action + ": la.search module " +
                "not loaded (" + detail + ")");
        }

        // la.themes actions (declared hub.theme /
        // hub.theme.set.<id> + internal ini-edit
        // apply): toast-named failure when the
        // generation is down, palette/options
        // rows survive module-down via declared
        // commands, and the current theme keeps
        // rendering on the shell brushes.
        public void ExecuteThemesAction(
            string action)
        {
            if (_moduleHost == null)
            {
                ShowError("modules not " +
                    "initialized; " + action +
                    " unavailable (current theme " +
                    "keeps rendering)");
                return;
            }
            if (_moduleHost.TryExecuteModule(
                    "la.themes", action, out _,
                    out var error))
            {
                if (error != "") ShowError(error);
                return;
            }
            var states = _moduleHost.States();
            var detail = states.Count == 0
                ? "no modules loaded"
                : string.Join("; ", states.Select(
                    s => s.Describe()));
            ShowError(action + ": la.themes module " +
                "not loaded (" + detail +
                "); current theme keeps rendering");
        }

        // la.trackist actions (declared
        // trackist.open/reload/browser):
        // toast-named failure when the
        // generation is down, palette rows
        // survive module-down via declared
        // commands.
        public void ExecuteTrackistAction(
            string action)
        {
            if (_moduleHost == null)
            {
                ShowError("modules not " +
                    "initialized; " + action +
                    " unavailable");
                return;
            }
            if (_moduleHost.TryExecuteModule(
                    "la.trackist", action, out _,
                    out var error))
            {
                if (error != "") ShowError(error);
                return;
            }
            var states = _moduleHost.States();
            var detail = states.Count == 0
                ? "no modules loaded"
                : string.Join("; ", states.Select(
                    st => st.Describe()));
            ShowError(action + ": la.trackist " +
                "module not loaded (" + detail +
                ")");
        }

        // la.midi actions (declared midi.open/
        // toggle/panic): toast-named failure
        // when the generation is down, palette
        // rows survive module-down via declared
        // commands.
        public void ExecuteMidiAction(
            string action)
        {
            if (_moduleHost == null)
            {
                ShowError("modules not " +
                    "initialized; " + action +
                    " unavailable");
                return;
            }
            if (_moduleHost.TryExecuteModule(
                    "la.midi", action, out _,
                    out var error))
            {
                if (error != "") ShowError(error);
                return;
            }
            var states = _moduleHost.States();
            var detail = states.Count == 0
                ? "no modules loaded"
                : string.Join("; ", states.Select(
                    st => st.Describe()));
            ShowError(action + ": la.midi module " +
                "not loaded (" + detail + ")");
        }

        // options seam route: error text, or
        // null when no la.themes generation is
        // loaded (caller names it; ini untouched,
        // current theme keeps rendering).
        public Task<string?> RouteThemesToModuleAsync(
            string action)
        {
            if (_moduleHost == null)
                return Task.FromResult<string?>(null);
            if (_moduleHost.TryExecuteModule(
                    "la.themes", action, out _,
                    out var error))
                return Task.FromResult<string?>(
                    error);
            return Task.FromResult<string?>(null);
        }

        // options debug section refresh after a
        // module change; quiet when la.options is
        // down (the change itself already toasted/
        // logged), never a log line per poll.
        public void NotifyOptionsModulesChanged()
        {
            if (_moduleHost == null) return;
            if (_moduleHost.TryExecuteModule(
                    "la.options",
                    "options-refresh-modules", out _,
                    out var error) && error != "")
                _services.Log.Write(
                    "la.options refresh failed: " +
                    error);
        }

        public void TogglePet() =>
            ExecuteModuleAction("pet-toggle");
        public void PokePet() =>
            ExecuteModuleAction("pet-poke");
        public void RecallPetToy() =>
            ExecuteModuleAction("pet-toy");

        // live-apply from RefreshFromConfig: options
        // pane saves land here on every setting change
        public void RefreshPetFromConfig() =>
            _moduleHost?.NotifyConfigChanged();

        // ---- module management (palette + options) ----

        public IReadOnlyList<ModuleHost.ModuleState>
            ModuleStates() =>
            _moduleHost?.States() ??
            new List<ModuleHost.ModuleState>();

        public IReadOnlyList<
            CasuDeck.Contracts
                .ModuleSettingsRowDescriptor>
            ModuleSettingsRows() =>
            _moduleHost?.SettingsRows() ??
            new List<CasuDeck.Contracts
                .ModuleSettingsRowDescriptor>();

        public bool ModulesEnabled =>
            _services.Config.ModulesEnabled;

        public void ShowModuleList()
        {
            var states = ModuleStates();
            if (!_services.Config.ModulesEnabled)
            {
                ShowInfo("modules disabled ([hub] " +
                    "modules_enabled=false)");
                return;
            }
            if (states.Count == 0)
            {
                ShowInfo("no modules discovered " +
                    "(modules_dir + bundled empty)");
                return;
            }
            ShowInfo(string.Join("\n",
                states.Select(s => s.Describe())));
            _services.Log.Write("module list: " +
                string.Join("; ",
                    states.Select(s => s.Describe())));
        }

        // palette module.reload / options reload button:
        // hot-swap la.pet (the only module this slice;
        // options buttons pass their row's id).
        public void ReloadModule(string id = "la.pet")
        {
            if (!_services.Config.ModulesEnabled)
            {
                ShowError("modules disabled ([hub] " +
                    "modules_enabled=false); reload refused");
                return;
            }
            if (_moduleHost == null)
            {
                ShowError("module host not initialized");
                return;
            }
            var result = _moduleHost.Reload(id);
            if (result.Ok)
                ShowInfo(result.Describe());
            else
                ShowError(result.Describe() +
                    " (running generation kept)");
            WriteShellState(force: true);
            NotifyOptionsModulesChanged();
        }

        public void RollbackModule(string id = "la.pet")
        {
            if (!_services.Config.ModulesEnabled)
            {
                ShowError("modules disabled ([hub] " +
                    "modules_enabled=false); rollback " +
                    "refused");
                return;
            }
            if (_moduleHost == null)
            {
                ShowError("module host not initialized");
                return;
            }
            var result = _moduleHost.Rollback(id);
            if (result.Ok)
                ShowInfo(result.Describe());
            else
                ShowError(result.Describe());
            WriteShellState(force: true);
            NotifyOptionsModulesChanged();
        }

        public void DrainModules() =>
            _moduleHost?.DrainAll();

        // ---- component feed seam ----

        // ui thread. true = generation swapped + staged
        // tree promoted; false = running generation kept,
        // feed writes its pending marker.
        private bool SwapModuleFromStaged(string moduleId,
            string stagedDir)
        {
            if (_moduleHost == null ||
                !_services.Config.ModulesEnabled)
            {
                _services.Log.Write("module " + moduleId +
                    " feed swap refused: modules " +
                    "disabled/not initialized");
                return false;
            }
            var result = _moduleHost.ReloadFrom(moduleId,
                stagedDir, "feed-staged");
            if (!result.Ok)
            {
                _services.Log.Write("module " + moduleId +
                    " feed swap failed: " + result.Error +
                    " (running generation kept)");
                return false;
            }
            if (result.RolledBack)
            {
                // staged artifact refused; a fallback
                // generation is running again. do NOT
                // promote the refused tree or clear the
                // marker -- the feed/next start retries
                // the staged artifact, pet stays up on
                // the fallback meanwhile.
                _services.Log.Write("module " + moduleId +
                    " feed swap refused (" + result.Error +
                    "); recovered on " + result.Source +
                    " v" + result.Version +
                    ", staged tree + marker kept");
                WriteShellState(force: true);
                NotifyOptionsModulesChanged();
                return false;
            }
            PromoteStagedModule(moduleId, stagedDir);
            WriteShellState(force: true);
            NotifyOptionsModulesChanged();
            return true;
        }

        // copy the staged artifact into
        // <modules_dir>/<id> (rename-aside for any locked
        // file), then drop the staged tree + marker.
        // the running generation loads from its private
        // copy, so neither tree is locked by it.
        private void PromoteStagedModule(string moduleId,
            string stagedDir)
        {
            try
            {
                var target = Path.Combine(_modulesDir,
                    moduleId);
                Directory.CreateDirectory(target);
                // payload first, module.json last: the
                // installed manifest must never point at
                // a half-copied dll if promotion dies
                // mid-copy.
                foreach (var file in
                         Directory.EnumerateFiles(
                             stagedDir, "*",
                             SearchOption.AllDirectories)
                         .OrderBy(f => string.Equals(
                             Path.GetFileName(f),
                             ModuleManifest.FileName,
                             StringComparison
                                 .OrdinalIgnoreCase)
                             ? 1 : 0))
                {
                    var rel = file.Substring(
                        stagedDir.Length)
                        .TrimStart(Path.DirectorySeparatorChar,
                            Path.AltDirectorySeparatorChar);
                    var dst = Path.Combine(target, rel);
                    Directory.CreateDirectory(
                        Path.GetDirectoryName(dst)!);
                    try
                    {
                        File.Copy(file, dst,
                            overwrite: true);
                    }
                    catch (IOException)
                    {
                        // locked (older generation loaded
                        // in place): rename aside, copy,
                        // .bak cleaned by update sweep
                        var bak = dst + ".bak";
                        if (File.Exists(bak))
                            File.Delete(bak);
                        File.Move(dst, bak);
                        File.Copy(file, dst,
                            overwrite: true);
                    }
                }
                // verify the promoted tree before
                // dropping staged + marker: a promotion
                // that hash-fails keeps both, so the
                // next start retries instead of booting
                // a corrupt install with no marker.
                var promotedManifest = Path.Combine(
                    target, ModuleManifest.FileName);
                if (File.Exists(promotedManifest) &&
                    ModuleManifest.TryParse(
                        File.ReadAllText(
                            promotedManifest),
                        target, promotedManifest,
                        out var pm, out _) && pm != null &&
                    !pm.VerifyHash(out var promoteError))
                {
                    _services.Log.Write("module " +
                        moduleId + " promotion verify " +
                        "failed (" + promoteError +
                        "); staged tree + marker kept");
                    return;
                }
                try
                {
                    Directory.Delete(stagedDir,
                        recursive: true);
                }
                catch (Exception ex)
                {
                    _services.Log.Write("module " +
                        moduleId + " staged dir cleanup " +
                        "failed: " + ex.Message);
                }
                var marker = Path.Combine(_modulesDir,
                    PendingModuleSwap.MarkerName(moduleId));
                if (File.Exists(marker))
                    File.Delete(marker);
                _services.Log.Write("module " + moduleId +
                    " promoted to " + target);
            }
            catch (Exception ex)
            {
                // swap already live; promotion failure
                // means next start loads the older tree
                // and hash-diff re-stages. name it.
                _services.Log.Write("module " + moduleId +
                    " promotion failed (swap is live, " +
                    "next start may reload older): " +
                    ex.Message);
            }
        }

        // markers a pre-host build (or a refused swap)
        // left behind: try the swap now that the host
        // exists. success promotes + clears the marker;
        // failure keeps marker + staged tree, named in
        // log, running generation untouched.
        private void ConsumePendingModuleSwaps()
        {
            if (_moduleHost == null ||
                !Directory.Exists(_modulesDir)) return;
            foreach (var markerPath in
                     Directory.EnumerateFiles(_modulesDir,
                         "*.pending.json"))
            {
                try
                {
                    var marker = PendingModuleSwap.Parse(
                        File.ReadAllText(markerPath));
                    if (marker == null)
                    {
                        _services.Log.Write(
                            "pending module marker " +
                            markerPath + " unparsable; " +
                            "left in place");
                        continue;
                    }
                    var stagedDir = Path.Combine(
                        _modulesDir, marker.StagedDir);
                    if (!Directory.Exists(stagedDir))
                    {
                        _services.Log.Write("module " +
                            marker.ModuleId + " pending " +
                            "swap staged dir missing (" +
                            marker.StagedDir + "); marker " +
                            "left for the feed to re-stage");
                        continue;
                    }
                    // initial load may already have
                    // fallen through to this staged
                    // tree (installed trees refused):
                    // promote + clear marker without a
                    // second generation swap.
                    var running = _moduleHost.States()
                        .FirstOrDefault(st =>
                            st.Id == marker.ModuleId);
                    if (running != null &&
                        running.State == "active" &&
                        running.Source == "feed-staged" &&
                        running.Build == marker.Build)
                    {
                        _services.Log.Write("module " +
                            marker.ModuleId +
                            " pending swap build " +
                            marker.Build +
                            " already loaded at initial " +
                            "load; promoting");
                        PromoteStagedModule(
                            marker.ModuleId, stagedDir);
                        continue;
                    }
                    _services.Log.Write("module " +
                        marker.ModuleId + " consuming " +
                        "pending swap (build " +
                        marker.Build + ")");
                    SwapModuleFromStaged(marker.ModuleId,
                        stagedDir);
                }
                catch (Exception ex)
                {
                    _services.Log.Write(
                        "pending module swap consume " +
                        "failed: " + ex.Message);
                }
            }
        }
    }
}

