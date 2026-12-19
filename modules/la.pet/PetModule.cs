using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;
using Laplaya.Core.Pet;

namespace CasuDeck.LaPet
{
    // la.pet module entry (hot-swap tier 2, oz go dec 19
    // 2026): the desktop tacitus pet as a loadable
    // generation. commands/settings descriptors derive
    // from the same core registries the shell uses
    // (PetCommands / OptionsRegistry pet group) so there
    // is one source of truth; behaviour lives in
    // PetWindow, unchanged from the compiled-in shape.
    // state persists in ini [pet] (enabled, clicks,
    // scars, home pos) through the host context; the
    // snapshot carries live toy/floating/visibility
    // across a generation swap.
    public sealed class PetModule : ICasuModule
    {
        public string Id => "la.pet";
        // la.pet's OWN artifact version (oz ruling dec
        // 19 2026: la.pet is not on the deck build):
        // <semver base>+pet.<commit count over pet
        // paths>.<sha7>, stamped into the assembly
        // informational version by the csproj and into
        // module.json by the same computation; host
        // refuses drift between them. generation (host
        // swap count) is a different number, shown
        // separately. dev fallback when unstamped.
        public string Version { get; } =
            typeof(PetModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion
                is { Length: > 0 } v &&
            v.Contains("+pet.")
                ? v
                : "1.0.0+pet.dev";
        public int ContractVersion =>
            CasuDeck.Contracts.ContractVersion.Current;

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
                Choices = o.Choices,
            }).ToList();

        private IModuleHostContext? _host;
        private PetWindow? _pet;
        private bool _drained;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            _pet = new PetWindow(host);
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
                    _host.RequestOptions("pet");
                    return null;
                case "pet-poke":
                    if (!_pet.Settings.Enabled)
                        return Toggle();
                    if (!_pet.IsVisible) _pet.ShowPet();
                    // explicit manual trigger: editor 0
                    // does not disable pet.poke
                    _pet.Poke(manual: true);
                    return null;
                case "pet-toy":
                    if (!_pet.Settings.Enabled)
                        return Toggle();
                    if (!_pet.IsVisible) _pet.ShowPet();
                    _pet.RecallToy();
                    return "la.pet toy recalled";
                default:
                    throw new InvalidOperationException(
                        "unknown la.pet action '" + action +
                        "'");
            }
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
