using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaPalette
{
    // la.palette entry (oz dec 19 15:43 boundary
    // rule: own window/interface = own
    // hotswappable module; dec 20 17:55 cst
    // continue extractions, sequence after
    // la.approvals). naming: la.* module
    // namespace + the surface's own vocabulary --
    // hub.palette, palette_group_by_owner, and
    // the palette window all say palette.
    //
    // channel proof (dec 20 2026): this comment-only
    // change ships snapshot-free on the la.palette
    // channel.
    //
    // owns the palette window, search surface
    // (fuzzy tiers title/id/keywords/owner/
    // description + keybind chord tiers in core,
    // group-by-owner default on via ini toggle,
    // description wrap), keybind rows (right
    // arrow expands, capture/rebind, duplicates
    // block, overlaps warn), pet preview
    // sub-mode, and pinned/topmost presentation.
    // shell lends contracts v6: the one composed
    // command registry snapshot/dispatch (module
    // command aggregation incl. theme commands +
    // pet.preview; no duplicate registry), bind
    // table/rebind persistence + la.keys
    // suspend/resume for capture, window
    // registration (topmost/ceremony/fullscreen
    // tracking; user-summoned transient, so not
    // fullscreen-hidden) + pin chrome,
    // settings/ini/log.
    //
    // swap: snapshot carries open/query/saved
    // query/pet-preview mode/selection/expanded
    // action/group toggle/pinned, and the new
    // generation reopens on it. capture state
    // NEVER rides the snapshot: drain ends any
    // capture, resumes hotkeys, and discards the
    // half-captured chord unpersisted. restart
    // restore: none -- palette is a transient
    // surface, deliberately not reopened on
    // boot; pin + group persist in ini as
    // before. fallback: bundled artifact + host
    // last-good; module absent = named dispatch
    // failure, ctrl+alt+win+/ and ctrl+alt+win+c
    // never silent dead. palette owner palette,
    // hub.palette id + bar/keybind slugs
    // preserved.
    public sealed class PaletteModule : ICasuModule
    {
        public string Id => "la.palette";
        public string Version =>
            typeof(PaletteModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: palette speaks v19
        // (pet.preview broker want); a shell contract
        // bump must not silently re-version it
        // v21: commands declared in-module
        // (core-extraction step 3); floor 21
        // refuses pre-move generations by name
        public int ContractVersion => 21;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = PaletteCommands.All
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
            .Where(o => o.Section == "ui" &&
                o.Key == "palette_group_by_owner")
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
        private PaletteWindow? _window;
        private IDisposable? _windowHandle;
        private IDisposable? _petPreviewWant;
        private bool _drained;

        // snapshot restore state (open only; a
        // closed palette starts fresh next open,
        // as the compiled-in surface did)
        private bool _restoreOpen;
        private string _restoreQuery = "";
        private string _restoreSavedQuery = "";
        private bool _restorePetPreview;
        private string _restoreSelectedId = "";
        private string? _restoreExpandedAction;
        private bool _restoreGroupByOwner = true;
        private bool? _restorePinned;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            // pet preview entries are la.pet's domain
            // (core-extraction step 2): declare the
            // want; the window invokes entries per
            // refresh and names absence in the
            // sub-mode footer. receiver refreshes an
            // open preview when the provider matches
            // or withdraws mid-browse.
            _petPreviewWant = host.Broker.Consume(
                PetCapabilities.WantPreview(
                    _ => _window?
                        .RefreshPetPreviewFromBroker()));
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            if (_restoreOpen)
            {
                _restoreOpen = false;
                OpenPalette(restore: true);
            }
        }

        public void OnConfigChanged() =>
            _window?.ApplyConfigChanged();

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.palette generation not active");
            switch (action)
            {
                case "palette":
                    TogglePalette();
                    return null;
                case "palette-show":
                    ShowPalette();
                    return null;
                case "palette-pet-preview":
                    ShowPetPreview();
                    return null;
                default:
                    throw new InvalidOperationException(
                        "unknown la.palette action " +
                        action);
            }
        }

        private void TogglePalette()
        {
            if (_window != null && _window.IsVisible)
            {
                _window.TryClose();
                return;
            }
            OpenPalette(restore: false);
        }

        private void ShowPalette()
        {
            if (_window != null && _window.IsVisible)
            {
                _window.FocusQuery();
                return;
            }
            OpenPalette(restore: false);
        }

        private void ShowPetPreview()
        {
            if (_window == null || !_window.IsVisible)
                OpenPalette(restore: false);
            if (_window == null) return;
            _window.Show();
            _window.EnterPetPreview();
        }

        private bool PinnedIntent()
        {
            if (_restorePinned.HasValue)
                return _restorePinned.Value;
            var ini = _host?.GetIniValue(
                "windows", "topmost.palette");
            // only irc/prompt/palette/cast/pet
            // default pinned (core WindowTopmost)
            return ini == null || ini.Trim() != "0";
        }

        private void OpenPalette(bool restore)
        {
            if (_host == null || _drained) return;
            if (_window != null && _window.IsVisible)
            {
                _window.FocusQuery();
                return;
            }
            bool pinned = PinnedIntent();
            var window = new PaletteWindow(_host);
            _window = window;
            _windowHandle = _host.RegisterWindow(
                window,
                new ModuleWindowDescriptor
                {
                    Key = "palette",
                    Title = "casu-deck command palette",
                    DefaultPinned = pinned,
                    // user-summoned transient: stays
                    // over fullscreen like la.irc;
                    // ceremony drop still clears it
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _host.AttachWindowPin(window, "palette",
                pinned);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_window, window))
                {
                    _window = null;
                    _windowHandle?.Dispose();
                    _windowHandle = null;
                }
            };
            if (restore)
            {
                window.RestoreState(_restoreQuery,
                    _restoreSavedQuery,
                    _restorePetPreview,
                    _restoreSelectedId,
                    _restoreExpandedAction,
                    _restoreGroupByOwner);
            }
            _restorePinned = null;
            window.Show();
            window.FocusQuery();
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
                ["query"] = open
                    ? _window!.QueryText : "",
                ["saved_query"] = open
                    ? _window!.SavedQuery : "",
                ["pet_preview"] = open &&
                    _window!.PetPreviewMode,
                ["selected_id"] = open
                    ? _window!.SelectedId : "",
                ["expanded_action"] = open
                    ? _window!.ExpandedAction : null,
                ["group_by_owner"] = open
                    ? _window!.GroupByOwnerEffective
                    : _host?.GetPaletteConfig()
                        .GroupByOwner ?? true,
                ["pinned"] = open && _host != null
                    ? _host.IsWindowPinned(_window!)
                    : PinnedIntent(),
                // capture slug/spec deliberately
                // absent: a half-captured chord
                // never persists across a swap
            };
            return obj.ToJsonString();
        }

        public void RestoreSnapshot(string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(snapshotJson))
                return;
            try
            {
                var obj = JsonNode.Parse(snapshotJson)
                    as JsonObject;
                if (obj == null ||
                    (obj["v"]?.GetValue<int>() ?? 0) != 1)
                {
                    _host?.Log("la.palette snapshot " +
                        "incompatible; fresh start");
                    return;
                }
                _restoreOpen =
                    obj["open"]?.GetValue<bool>()
                    ?? false;
                if (!_restoreOpen) return;
                _restoreQuery =
                    obj["query"]?.GetValue<string>()
                    ?? "";
                _restoreSavedQuery =
                    obj["saved_query"]
                        ?.GetValue<string>() ?? "";
                _restorePetPreview =
                    obj["pet_preview"]
                        ?.GetValue<bool>() ?? false;
                _restoreSelectedId =
                    obj["selected_id"]
                        ?.GetValue<string>() ?? "";
                _restoreExpandedAction =
                    obj["expanded_action"]
                        ?.GetValue<string>();
                _restoreGroupByOwner =
                    obj["group_by_owner"]
                        ?.GetValue<bool>() ?? true;
                _restorePinned =
                    obj["pinned"]?.GetValue<bool>();
                _host?.Log("la.palette snapshot " +
                    "restored (open, query=\"" +
                    _restoreQuery + "\", selected=" +
                    _restoreSelectedId +
                    ", pet_preview=" +
                    _restorePetPreview + ")");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.palette snapshot restore", ex);
            }
        }

        public void Drain()
        {
            _drained = true;
            _petPreviewWant?.Dispose();
            _petPreviewWant = null;
            // DrainWindow ends capture + resumes
            // hotkeys before the real close path,
            // even for a never-shown window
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
