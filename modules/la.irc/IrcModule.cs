using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaIrc
{
    // la.irc entry (oz dec 19 15:43 boundary rule:
    // own window/interface = own hotswappable
    // module; dec 20 17:55 cst continue extractions,
    // sequence after keybinds). owns the slide-out /
    // pop-out window, bouncer client (ws + rest
    // against api.casuconsulto.click/bownser/*),
    // ansi viewer, notifications, grouping/layout,
    // composer (readline/vim, slash, caret), share /
    // slice image export. the shell lends contracts
    // v4: window registration (topmost/ceremony/
    // fullscreen) + pin chrome, commands, settings
    // rows, ini/log, toast sink, share upload,
    // vim shell, text selection, resolved config
    // snapshot. auth is the paired device identity
    // (deck-auth token-irc + relay exchange, in
    // BouncerClient); no credential prompt here.
    // no -- tacitus tag
    // anywhere on this surface.
    //
    // channel proof (dec 20 2026): comment-only
    // changes ship snapshot-free on the la.irc channel;
    // proofs verify drain unload (weakref dead, no zombie).
    // swap: host captures the snapshot (open window,
    // scroll, draft+caret, selection, grouping/
    // layout, pop-out geometry), drains this
    // generation (ws down, viewers + window closed),
    // the next generation restores and reopens
    // before oz can type; session retries from ini,
    // never from the snapshot. fallback: bundled
    // artifact + host last-good, same as la.pet;
    // module absent = named dispatch failure, never
    // a silent dead ctrl+alt+win+i.
    public sealed class IrcModule : ICasuModule
    {
        public string Id => "la.irc";
        public string Version =>
            typeof(IrcModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: irc speaks v20 (v4
        // window seam + v17 overlay element
        // registration for la.lay + v20 declared
        // tray item); a shell contract bump must
        // not silently re-version it
        // v22: irc domain in-module + upload
        // rules via broker want (step 4);
        // floor 22 refuses pre-move generations
        // by name (core irc types are gone)
        public int ContractVersion => 22;

        // declared surfaces (contract v20): the
        // tray item; the overlay element folds
        // into this declaration in slice 4
        public IReadOnlyList<SurfaceDescriptor>
            Surfaces { get; } = new[]
        {
            new SurfaceDescriptor
            {
                Id = "irc.tray",
                Kind = SurfaceKinds.TrayItem,
                Title = "irc (la.irc)",
                Priority = 140,
                Action = "irc",
            },
        };

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = IrcCommands.All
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
            SettingsRows { get; } = OptionsRegistry.All
            .Where(o => o.Group == "irc")
            .Select(o => new ModuleSettingsRowDescriptor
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
        private IrcSession? _session;
        private IrcWindow? _window;
        private IrcSurface? _overlaySurface;
        private IOverlayElementHandle? _overlayHandle;
        private IDisposable? _windowHandle;
        private IDisposable? _uploadWant;
        private bool _drained;
        private bool _snapshotRestored;
        private bool _snapshotOpen;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            // upload staging rules are shared
            // domain (step 4): want upload.rules,
            // absence refuses staging by name
            _uploadWant = host.Broker.Consume(
                UploadCapabilities.Want(null));
            _session = new IrcSession(host);
            _window = new IrcWindow(_session);
            _windowHandle = host.RegisterWindow(
                _window,
                new ModuleWindowDescriptor
                {
                    Key = "irc",
                    Title = "la.irc",
                    // slide-out defaults topmost (core
                    // WindowTopmost); ceremony drop
                    // overrides regardless
                    DefaultPinned = true,
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            host.AttachWindowPin(_window, "irc");
            RegisterOverlayElement(host);
        }

        // la.lay:irc (contract v17): one element,
        // irc.full. factory mints a fresh surface
        // per overlay host bound to the shared
        // session; lifecycle callbacks act on that
        // tracked surface; focus lands in composer.
        // esc/close inside the overlay surface
        // routes to lay.toggle (the descriptor has
        // no tenant->host dismiss callback; toggle
        // from the open overlay is dismiss).
        private void RegisterOverlayElement(
            IModuleHostContext host)
        {
            _overlayHandle =
                host.RegisterOverlayElement(
                    new OverlayElementDescriptor
                    {
                        Id = "irc.full",
                        Title = "la.irc",
                        CreateSurface = () =>
                        {
                            _overlaySurface =
                                CreateSurface(
                                    new IrcSurfaceHost
                                    {
                                        CloseRequested =
                                            () => host
                                                .DispatchCommand(
                                                    "lay.toggle"),
                                        SummonRequested =
                                            () => host
                                                .DispatchCommand(
                                                    "lay.irc"),
                                    });
                            return _overlaySurface;
                        },
                        PreferredWidth = 980,
                        PreferredHeight = 720,
                        Anchor = "center-right",
                        Pinnable = true,
                        Focus = () => _overlaySurface?
                            .FocusComposer(),
                        OnSummoned = () =>
                            _overlaySurface?
                                .OnSummoned(),
                        OnDismissed = () =>
                            _overlaySurface?
                                .OnDismissed(),
                        OnDrain = () =>
                        {
                            _overlaySurface?
                                .DrainSurface();
                            _overlaySurface = null;
                        },
                    });
        }

        // overlay surface factory: a fresh surface
        // instance per host, bound to the one shared
        // session (never reparented, never two
        // parents). focus lands in the composer via
        // IrcSurface.FocusComposer; summon/dismiss
        // via OnSummoned/OnDismissed; drain via
        // DrainSurface (session outlives it).
        internal IrcSurface CreateSurface(
            IrcSurfaceHost surfaceHost)
        {
            if (_session == null || _drained)
                throw new InvalidOperationException(
                    "la.irc generation not active");
            return new IrcSurface(_session,
                surfaceHost);
        }

        public void Activate()
        {
            if (_window == null || _host == null ||
                _drained)
                return;
            if (_snapshotRestored)
            {
                if (_snapshotOpen)
                    _window.ShowPanel();
                return;
            }
            // restart restore: ini [bouncer]
            // restore.json, honouring restore_state
            if (!_host.GetIrcConfig().RestoreState)
                return;
            var json = _host.GetIniValue("bouncer",
                "restore.json");
            if (string.IsNullOrWhiteSpace(json))
                return;
            try
            {
                if (_window.RestoreSnapshotJson(json))
                {
                    _host.Log("la.irc restart restore: " +
                        "reopening panel (" +
                        _window.SelectedConversationId +
                        ")");
                    _window.ShowPanel();
                }
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.irc restart restore", ex);
            }
        }

        public void OnConfigChanged() =>
            _window?.ApplyConfigChanged();

        public string? ExecuteCommand(string action)
        {
            if (_window == null || _host == null ||
                _drained)
                throw new InvalidOperationException(
                    "la.irc generation not active");
            switch (action)
            {
                case "irc":
                    bool opening = !_window.IsVisible;
                    _window.TogglePanel();
                    if (opening)
                        _host.BringWindowToFront(
                            _window, "irc");
                    return null;
                case "irc-next":
                    return Panel(() =>
                        _window.NavStep(1));
                case "irc-prev":
                    return Panel(() =>
                        _window.NavStep(-1));
                case "irc-back":
                    return Panel(() => _window.NavBack());
                case "irc-forward":
                    return Panel(() =>
                        _window.NavForward());
                case "irc-unread":
                    return Panel(() =>
                        _window.NavUnread());
                case "irc-part":
                    return Panel(() =>
                        _window.PartCurrent());
                case "irc-join":
                    return Panel(() =>
                        _window.FocusJoin());
                case "irc-search":
                    return Panel(() =>
                        _window.FocusSearch());
                case "irc-notify-cycle":
                    return Panel(() =>
                        _window.CycleNotifyMode());
                case "irc-notify-patterns":
                    return Panel(() =>
                        _window.OpenNotifyEditor());
                default:
                    if (action.StartsWith(
                            "irc-open:",
                            StringComparison.Ordinal))
                    {
                        _window.OpenConversation(
                            action.Substring(
                                "irc-open:".Length));
                        return null;
                    }
                    if (action.StartsWith(
                            "irc-restore-legacy:",
                            StringComparison.Ordinal))
                    {
                        RestoreLegacy(action.Substring(
                            "irc-restore-legacy:"
                                .Length));
                        return null;
                    }
                    throw new InvalidOperationException(
                        "unknown la.irc action " + action);
            }
        }

        // palette irc-* commands: open panel, then act
        private string? Panel(Action act)
        {
            _window!.ShowPanel();
            _host!.BringWindowToFront(_window, "irc");
            act();
            return null;
        }

        private void RestoreLegacy(string json)
        {
            var obj = JsonNode.Parse(json) as JsonObject
                ?? throw new InvalidOperationException(
                    "legacy irc snapshot is not an object");
            bool B(string k) =>
                obj[k]?.GetValue<bool>() ?? false;
            string S(string k) =>
                obj[k]?.GetValue<string>() ?? "";
            double? D(string k) =>
                obj[k]?.GetValue<double>();
            _window!.RestoreLegacy(B("open"),
                B("pop_out"), S("selected"),
                S("draft"), D("left"), D("top"),
                D("width"), D("height"));
            _host!.Log("la.irc legacy ui snapshot " +
                "seeded (open=" + B("open") +
                ", selected=" + S("selected") + ")");
        }

        public string? CaptureSnapshot() =>
            _window?.CaptureSnapshotJson();

        public void RestoreSnapshot(string? snapshotJson)
        {
            if (_window == null ||
                string.IsNullOrWhiteSpace(snapshotJson))
                return;
            _snapshotOpen =
                _window.RestoreSnapshotJson(snapshotJson);
            _snapshotRestored = true;
            _host?.Log("la.irc snapshot restored " +
                "(open=" + _snapshotOpen +
                ", selected=" +
                _window.SelectedConversationId + ")");
        }

        public void Drain()
        {
            _drained = true;
            _uploadWant?.Dispose();
            _uploadWant = null;
            _overlayHandle?.Dispose();
            _overlayHandle = null;
            _window?.DrainWindow();
            _windowHandle?.Dispose();
            _windowHandle = null;
        }

        public void Dispose()
        {
            Drain();
            _window = null;
            _session = null;
            _host = null;
        }
    }
}
