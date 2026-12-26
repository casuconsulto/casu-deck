using System;
using System.Collections.Generic;
using CasuDeck.Contracts;

namespace Laplaya.Core.Hub
{
    // module-declared settings rows merged into the
    // options registry (oz dec 26 2026: external
    // modules -- la.logos phoneme_model_dir -- were
    // refused by hub_config_set as unknown because
    // only the compiled-in registry was consulted,
    // and their rows never rendered in options).
    // rows are a declaration-populated table: the
    // host validates them at load, this folds the
    // active generations' rows over the static
    // registry for every consumer (config-set,
    // options render/save, secret checks).
    //
    // collision rules, in order: a static registry
    // def always wins (in-repo modules declare rows
    // the registry already carries); among module
    // rows the first declaration of a section/key
    // wins (host feeds rows sorted by module id, so
    // the winner is deterministic); pattern keys
    // ('*') are refused -- a module declares exact
    // keys, never a wildcard over a section.
    public static class ModuleSettings
    {
        public static OptionDef ToOptionDef(
            ModuleSettingsRowDescriptor row) =>
            new OptionDef
            {
                Section = row.Section ?? "",
                Key = row.Key ?? "",
                Label = row.Label ?? "",
                Group = string.IsNullOrWhiteSpace(
                    row.Group)
                    ? row.Section ?? ""
                    : row.Group,
                Kind = ParseKind(row.Kind),
                Choices = row.Choices ??
                    Array.Empty<string>(),
                Default = row.Default ?? "",
                // module rows apply through the
                // module's own config refresh; a row
                // whose help says "applies on brain
                // restart" is the module's business,
                // never a daemon restart from here
                Apply = OptionApply.Live,
                Help = row.Help ?? "",
                Min = row.Min,
                Max = row.Max,
                Step = row.Step,
            };

        private static OptionKind ParseKind(string? kind) =>
            (kind ?? "").Trim().ToLowerInvariant() switch
            {
                "bool" => OptionKind.Bool,
                "int" => OptionKind.Int,
                "double" => OptionKind.Double,
                "enum" => OptionKind.Enum,
                "secret" => OptionKind.Secret,
                _ => OptionKind.Text,
            };

        // module rows that add something the static
        // registry does not already carry, as defs,
        // in declaration order.
        public static List<OptionDef> ExtraDefs(
            IEnumerable<ModuleSettingsRowDescriptor>?
                rows)
        {
            var defs = new List<OptionDef>();
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows ??
                     Array.Empty<
                         ModuleSettingsRowDescriptor>())
            {
                if (row == null ||
                    string.IsNullOrWhiteSpace(
                        row.Section) ||
                    string.IsNullOrWhiteSpace(row.Key) ||
                    row.Key.Contains("*"))
                    continue;
                var id = row.Section + "\0" + row.Key;
                if (!seen.Add(id)) continue;
                if (OptionsRegistry.Find(
                        row.Section, row.Key) != null)
                    continue;
                defs.Add(ToOptionDef(row));
            }
            return defs;
        }

        // merged lookup: static registry first
        // (exact, then pattern), then module rows.
        public static OptionDef? Find(string section,
            string key,
            IEnumerable<ModuleSettingsRowDescriptor>?
                rows)
        {
            var def = OptionsRegistry.Find(section, key);
            if (def != null) return def;
            foreach (var extra in ExtraDefs(rows))
                if (string.Equals(extra.Section,
                        section,
                        StringComparison
                            .OrdinalIgnoreCase) &&
                    string.Equals(extra.Key, key,
                        StringComparison
                            .OrdinalIgnoreCase))
                    return extra;
            return null;
        }
    }
}
