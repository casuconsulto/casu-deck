using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPet
{
    // la.pet module entry (hot-swap tier 2, oz go dec 19
    // 2026): the desktop tacitus pet as a loadable
    // generation. the pet domain lives in this module
    // (oz dec 27 2026 core-extraction step 2: the old
    // Laplaya.Core/Pet brain moved here whole);
    // commands derive from PetCommands here, settings
    // rows from the core OptionsRegistry pet group
    // until row registration moves (spec step 8), and
    // la.palette/la.themes reach pet data through
    // la.broker capabilities (PetBrokerProvider).
    // behaviour lives in PetWindow, unchanged.
    // selective ci (dec 19 2026): a commit touching only
    // modules/la.pet rebuilds + republishes just this
    // module artifact; shell/daemon carry hash-verified
    // from the previous edge release (docs/module-feed.md).
    // module channels (dec 20 2026): that publish now
    // moves only this module's channel manifest+artifact;
    // the edge snapshot does not bump.
    // state persists in ini [pet] (enabled, clicks,
    // scars, home pos) through the host context; the
    // snapshot carries live toy/floating/visibility
    // across a generation swap.
    public sealed class PetModule : ICasuModule
    {
        public string Id => "la.pet";
        // the module's own version stamp, read from the
        // assembly ci stamped (per-artifact versioning,
        // docs/module-feed.md): 0.4.<pet-input-commits>
        // +build.<n>.<input-sha>. never the deck snapshot.
        // module.json is generated from the same stamp;
        // the host refuses drift between the two.
        public string Version =>
            typeof(PetModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.4.0";
        // pinned, not Current: a shell contract
        // bump must not silently re-version it.
        // v25: theme catalogue left core (step
        // 6); pet palette feature arrives via
        // themes.catalogue want, floor 25 refuses
        // generations referencing core
        // ThemeCatalogue by name
        public int ContractVersion => 25;

        // declared surfaces (contract v20): the
        // keyboard chip (set from PetWindow gates)
        // and the tray item, checked while the pet
        // is out. static part mirrors module.json.
        public IReadOnlyList<SurfaceDescriptor>
            Surfaces => new[]
        {
            new SurfaceDescriptor
            {
                Id = "pet.keyboard",
                Kind = SurfaceKinds.StatusChip,
                Title = "pet keyboard",
                Zone = "trailing",
                Priority = 10,
                OptionsGroup = "pet",
            },
            new SurfaceDescriptor
            {
                Id = "pet.tray",
                Kind = SurfaceKinds.TrayItem,
                Title = "pet (la.pet)",
                Priority = 150,
                Action = "pet-toggle",
                IsChecked = () =>
                    _pet?.Settings.Enabled ?? false,
            },
        };

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = PetCommands.All
            .Select(c => new ModuleCommandDescriptor
            {
                Id = c.Id,
                Module = c.Module,
                Title = c.Title,
                Description = c.Description,
                Action = c.Action,
                Keywords = c.Keywords,
            }).ToList();

        // core pet rows + module-declared wrap
        // rows (slice 3; la.logia precedent --
        // module owns its domain, no core rent
        // for two toggles)
        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } = OptionsRegistry.All
            .Where(o => o.Section == "pet")
            .Select(o => new ModuleSettingsRowDescriptor
            {
                Section = o.Section,
                Key = o.Key,
                Label = o.Label,
                Group = o.Group,
                Kind = o.Kind.ToString().ToLowerInvariant(),
                Default = o.Default,
                Help = o.Help,
                Min = o.Min,
                Max = o.Max,
                Step = o.Step,
                Choices = o.Choices,
            }).Concat(new[]
            {
                new ModuleSettingsRowDescriptor
                {
                    Section = "pet",
                    Key = "wrap_enabled",
                    Label = "wrap through walls",
                    Group = "pet",
                    Kind = "bool",
                    Default = "1",
                    Help = "toroidal travel: cross " +
                        "a screen edge, re-enter " +
                        "opposite (split-body); " +
                        "edges also roll parkour/" +
                        "wall-run/cling. reduced " +
                        "motion disables wrap.",
                },
                new ModuleSettingsRowDescriptor
                {
                    Section = "pet",
                    Key = "gravity_room",
                    Label = "gravity in room",
                    Group = "pet",
                    Kind = "bool",
                    Default = "1",
                    Help = "terrarium gravity: floor " +
                        "and shelves are ground, " +
                        "ascent by jump/climb, " +
                        "landing squash. flipping " +
                        "on mid-air drops him.",
                },
                new ModuleSettingsRowDescriptor
                {
                    Section = "pet",
                    Key = "gravity_desktop",
                    Label = "gravity on desktop",
                    Group = "pet",
                    Kind = "bool",
                    Default = "0",
                    Help = "desktop gravity: work-" +
                        "area bottom is ground, " +
                        "window tops are platforms, " +
                        "sides climbable, window " +
                        "closing under him drops " +
                        "him. off = toy soft-settles " +
                        "to window outlines instead.",
                },
                new ModuleSettingsRowDescriptor
                {
                    Section = "pet",
                    Key = "toy_wrap",
                    Label = "toy wraps too",
                    Group = "pet",
                    Kind = "bool",
                    Default = "1",
                    Help = "toy crosses edges with " +
                        "velocity kept; rally " +
                        "through the wall.",
                },
            }).ToList();

        private IModuleHostContext? _host;
        private PetWindow? _pet;
        private PetPreviewWindow? _previewWindow;
        private IDisposable? _previewHandle;
        private IDisposable[] _brokerHandles =
            Array.Empty<IDisposable>();
        private IDisposable? _themesWant;
        private bool _drained;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            // broker capabilities first: provider
            // methods callable from Initialize onward,
            // matches flip at cutover
            // (PetBrokerProvider.cs)
            _brokerHandles = PetBrokerProvider
                .Register(host.Broker,
                    () => host.GetIniSection("pet"));
            // themes.catalogue want, pet-feature
            // only (step 6): degrade to
            // full/rainbow when la.themes is down
            PetTheme.SetBroker(host.Broker);
            _themesWant = host.Broker.Consume(
                ThemesCapabilities.WantPetFeature(
                    null));
            // shared behaviour registry -> pet
            // entries before any window samples
            // (PetRegistryAdapter.cs header)
            host.Log(PetRegistryAdapter
                .ApplyToRegistry());
            _pet = new PetWindow(host);
            // right-click menu routes through the same
            // command actions as palette/keybinds;
            // pet.settings opens the theme window pet
            // section (oz dec 21 2026)
            _pet.CommandRouter =
                action => ExecuteCommand(action);
        }

        public void Activate()
        {
            if (_pet == null || _drained) return;
            if (_pet.Settings.Enabled) _pet.ShowPet();
        }

        public void OnConfigChanged()
        {
            if (_pet == null || _host == null || _drained)
                return;
            var settings =
                PetWindow.ResolveSettings(_host);
            if (!settings.Enabled)
            {
                _pet.ApplySettings(settings);
                return;
            }
            _pet.ApplySettings(settings);
            if (!_pet.IsVisible) _pet.ShowPet();
        }

        public string? ExecuteCommand(string action)
        {
            if (_pet == null || _host == null || _drained)
                throw new InvalidOperationException(
                    "la.pet generation not active");
            switch (action)
            {
                case "pet-toggle":
                    return Toggle();
                case "pet-settings":
                    // theme window, pet section (oz dec
                    // 21 2026: still wrong place in
                    // options). shell routes
                    // theme-picker-pet to la.themes;
                    // absent themes = named failure
                    // shell-side, never silent options.
                    _host.DispatchCommand(
                        "theme-picker-pet");
                    return null;
                case "pet-click-through":
                    return ToggleClickThrough();
                case "pet-wrap":
                    return ToggleWrap();
                case "pet-room":
                    if (!_pet.Settings.Enabled)
                        Toggle();
                    if (!_pet.IsVisible)
                        _pet.ShowPet();
                    return _pet.ToggleRoom();
                case "pet-room-reset":
                    return _pet.ResetRoom();
                case "pet-gravity":
                    return ToggleGravity();
                case "pet-depth":
                    return ToggleDepth();
                case "pet-poke":
                    if (!_pet.Settings.Enabled)
                        return Toggle();
                    if (!_pet.IsVisible) _pet.ShowPet();
                    // explicit manual trigger: editor 0
                    // does not disable pet.poke
                    _pet.Poke(manual: true);
                    return null;
                case "pet-preview":
                    _host.RequestPalette("pet-preview");
                    return null;
                case "pet-preview-window":
                    ShowPreviewWindow();
                    return null;
                case "pet-toy":
                    if (!_pet.Settings.Enabled)
                        return Toggle();
                    if (!_pet.IsVisible) _pet.ShowPet();
                    _pet.RecallToy();
                    return "la.pet toy recalled";
                default:
                    if (PetPreview.TryParseAction(action,
                            out var actId, out var stack,
                            out var actParams,
                            out var actStringParams))
                    {
                        if (!_pet.Settings.Enabled)
                            Toggle();
                        if (!_pet.IsVisible)
                            _pet.ShowPet();
                        return _pet.PreviewAct(
                            actId, stack,
                            actParams.Count > 0
                                ? actParams
                                : null,
                            actStringParams.Count > 0
                                ? actStringParams
                                : null);
                    }
                    if (action.StartsWith("pet-follow-"))
                        return SetFollowMode(action
                            .Substring("pet-follow-".Length));
                    throw new InvalidOperationException(
                        "unknown la.pet action '" + action +
                        "'");
            }
        }

        // dispatch window (oz dec 19 16:21): own
        // window/interface surface, module-owned,
        // registered for ceremony/fullscreen policy
        private void ShowPreviewWindow()
        {
            if (_previewWindow != null)
            {
                _previewWindow.Activate();
                return;
            }
            _previewWindow = new PetPreviewWindow(
                _pet!.Settings.ActionWeights,
                _pet.BehaviorOverrides,
                _pet.PerchMode,
                (actId, stack) =>
                {
                    if (!_pet!.Settings.Enabled)
                        Toggle();
                    if (!_pet.IsVisible)
                        _pet.ShowPet();
                    return _pet.PreviewAct(actId, stack);
                },
                (weights, overrides, perchMode) =>
                {
                    // registry window edits persist to
                    // ini [pet] and apply live; empty
                    // string clears the key (host ini
                    // write shape)
                    _ = _host!.SetIniValuesAsync(new[]
                    {
                        new ModuleIniWrite
                        {
                            Section = "pet",
                            Key = "action_weights",
                            Value = PetSettingsResolver
                                .FormatActionWeights(
                                    weights),
                        },
                        new ModuleIniWrite
                        {
                            Section = "pet",
                            Key = "behavior_disabled",
                            Value = overrides
                                .FormatDisabled(),
                        },
                        new ModuleIniWrite
                        {
                            Section = "pet",
                            Key = "behavior_params",
                            Value = overrides
                                .FormatParams(),
                        },
                        // labelled config key is the
                        // source of truth for the
                        // perch source choice
                        new ModuleIniWrite
                        {
                            Section = "pet",
                            Key = "surface_perching",
                            Value = PetPerchConfig
                                .ModeName(perchMode),
                        },
                    });
                    _pet!.ApplyBehaviorConfig(
                        weights, overrides);
                    _pet.ApplyPerchMode(perchMode);
                });
            _previewHandle = _host!.RegisterWindow(
                _previewWindow,
                new ModuleWindowDescriptor
                {
                    Key = "pet-preview",
                    Title = "la.pet behaviour registry",
                    DefaultPinned = false,
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _previewWindow.Closed += (_, _) =>
            {
                _previewHandle?.Dispose();
                _previewHandle = null;
                _previewWindow = null;
            };
            _previewWindow.Show();
        }

        private string SetFollowMode(string mode)
        {
            var normalized =
                PetSettingsResolver.NormalizeChaseMode(mode);
            _ = _host!.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "pet", Key = "chase_mode",
                    Value = normalized,
                },
            });
            var settings = _pet!.Settings.Clone();
            settings.ChaseMode = normalized;
            _pet.ApplySettings(settings);
            return "la.pet follow: " +
                PetContextMenu.FollowLabel(normalized);
        }

        private string ToggleClickThrough()
        {
            var on = !_pet!.Settings.ClickThrough;
            _ = _host!.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "pet",
                    Key = "click_through",
                    Value = on ? "true" : "false",
                },
            });
            var settings = _pet.Settings.Clone();
            settings.ClickThrough = on;
            _pet.ApplySettings(settings);
            return on
                ? "la.pet click-through on " +
                  "(clicks land below + count " +
                  "as pokes)"
                : "la.pet click-through off";
        }

        private string ToggleDepth()
        {
            var on = !_pet!.Settings.DepthEnabled;
            _ = _host!.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "pet",
                    Key = "depth_enabled",
                    Value = on ? "true" : "false",
                },
            });
            var settings = _pet.Settings.Clone();
            settings.DepthEnabled = on;
            _pet.ApplySettings(settings);
            return on
                ? "la.pet depth on (z)"
                : "la.pet depth off (flat cat)";
        }

        private string ToggleWrap()
        {
            var on = !_pet!.Settings.WrapEnabled;
            _ = _host!.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "pet",
                    Key = "wrap_enabled",
                    Value = on ? "true" : "false",
                },
            });
            var settings = _pet.Settings.Clone();
            settings.WrapEnabled = on;
            _pet.ApplySettings(settings);
            return on
                ? "la.pet wrap on (pac-man)"
                : "la.pet wrap off (walls are walls)";
        }

        // gravity toggle targets the surface he is
        // on: room open = room gravity, else desktop
        // gravity. flipping on mid-air drops him --
        // feature, named in the return string.
        private string ToggleGravity()
        {
            var inRoom = _pet!.RoomOpen;
            var on = inRoom
                ? !_pet.Settings.GravityRoom
                : !_pet.Settings.GravityDesktop;
            _ = _host!.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "pet",
                    Key = inRoom
                        ? "gravity_room"
                        : "gravity_desktop",
                    Value = on ? "true" : "false",
                },
            });
            var settings = _pet.Settings.Clone();
            if (inRoom) settings.GravityRoom = on;
            else settings.GravityDesktop = on;
            _pet.ApplySettings(settings);
            return on
                ? "la.pet gravity on (" +
                  (inRoom ? "room" : "desktop") +
                  "; mid-air counts)"
                : "la.pet gravity off (" +
                  (inRoom ? "room" : "desktop") +
                  "; toy soft-settles)";
        }

        private string Toggle()
        {
            var enabled = !_pet!.Settings.Enabled;
            _ = _host!.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "pet", Key = "enabled",
                    Value = enabled ? "true" : "false",
                },
            });
            var settings = _pet.Settings.Clone();
            settings.Enabled = enabled;
            _pet.ApplySettings(settings);
            if (enabled) _pet.ShowPet();
            return enabled
                ? "la.pet out" : "la.pet tucked away";
        }

        // snapshot schema v1: live state ini does not
        // carry. restore tolerates anything else as
        // fresh start (host logs).
        public string? CaptureSnapshot()
        {
            if (_pet == null) return null;
            var (homeX, homeY, placed, toyPlaced) =
                _pet.SnapshotState;
            var obj = new JsonObject
            {
                ["schema"] = 1,
                ["clicks"] = _pet.Settings.Clicks,
                ["scars"] = _pet.Settings.Scars,
                ["enabled"] = _pet.Settings.Enabled,
                ["visible"] = _pet.IsVisible,
                ["floating"] = _pet.Floating,
                ["placed"] = placed,
                ["home_x"] = homeX,
                ["home_y"] = homeY,
                ["toy_placed"] = toyPlaced,
                ["toy_x"] = _pet.Toy.X,
                ["toy_y"] = _pet.Toy.Y,
            };
            return obj.ToJsonString();
        }

        public void RestoreSnapshot(string? snapshotJson)
        {
            if (_pet == null ||
                string.IsNullOrWhiteSpace(snapshotJson))
                return;
            var obj = JsonNode.Parse(snapshotJson)
                as JsonObject
                ?? throw new InvalidOperationException(
                    "snapshot is not a json object");
            int schema = obj["schema"]?.GetValue<int>()
                ?? 0;
            if (schema != 1)
                throw new InvalidOperationException(
                    "snapshot schema " + schema +
                    " not supported (want 1)");
            double D(string key, double fallback) =>
                obj[key]?.GetValue<double>() ?? fallback;
            bool B(string key) =>
                obj[key]?.GetValue<bool>() ?? false;
            // clicks/scars: snapshot wins over ini (it is
            // newer than the last persisted poke)
            var settings = _pet.Settings.Clone();
            settings.Clicks =
                obj["clicks"]?.GetValue<int>()
                ?? settings.Clicks;
            settings.Scars =
                obj["scars"]?.GetValue<int>()
                ?? settings.Scars;
            _pet.ApplySettings(settings);
            if (B("placed"))
                _pet.RestoreState(
                    D("home_x", 0), D("home_y", 0),
                    B("floating"), B("toy_placed"),
                    D("toy_x", 0), D("toy_y", 0));
            _host?.Log("la.pet snapshot restored " +
                "(clicks " + settings.Clicks + ", scars " +
                settings.Scars + ")");
        }

        public void Drain()
        {
            _drained = true;
            foreach (var handle in _brokerHandles)
                handle.Dispose();
            _brokerHandles =
                Array.Empty<IDisposable>();
            _themesWant?.Dispose();
            _themesWant = null;
            if (_host != null)
                PetTheme.ClearBroker(_host.Broker);
            _previewWindow?.Close();
            _pet?.ClosePet();
        }

        public void Dispose()
        {
            Drain();
            _pet = null;
            _host = null;
        }
    }
}

