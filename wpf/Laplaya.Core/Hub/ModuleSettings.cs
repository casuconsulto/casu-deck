using System;
using System.Collections.Generic;
using System.Linq;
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
    // the winner is deterministic). pattern rows
    // ('*', contract v25) merge like static pattern
    // defs, with one difference: exact rows win,
    // then the most specific pattern (most literal
    // characters), declaration order only breaking
    // ties. static All is single-authored, so its
    // order is intent; module rows arrive sorted
    // by module id, so their order across modules
    // is sort order -- a bare '*' must not shadow
    // a claimed family ('policy.*') just because
    // its module sorts first. DeclaredSettings
    // refuses a pattern row outside its claim, so
    // a pattern here is a claimed family, never a
    // wildcard over a section.
    //
    // step 8 (contract v24): rows a module
    // declared with its config sections persist
    // in DeclaredSettings and merge here too, so
    // a claimed section resolves while its
    // generation is down. live rows win over the
    // persisted copy of the same key (the running
    // generation is the truth; the table is its
    // last declaration).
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
                // declared apply (contract v24): a
                // row that left the static registry
                // keeps its exact apply tier, so
                // config-set daemon-reload/restart
                // behavior is frozen across the move.
                // legacy rows declare "" = live, the
                // pre-v24 module-row rule (the
                // module's own config refresh).
                Apply = ParseApply(row),
                Help = row.Help ?? "",
                Min = row.Min,
                Max = row.Max,
                Step = row.Step,
                SliderMin = row.SliderMin,
                SliderMax = row.SliderMax,
            };

        // unknown apply refuses by name, never a
        // silent live fall-through.
        public static OptionApply ParseApply(
            ModuleSettingsRowDescriptor row) =>
            (row.Apply ?? "").Trim().ToLowerInvariant()
                switch
            {
                "" => OptionApply.Live,
                "live" => OptionApply.Live,
                "daemon-reload" =>
                    OptionApply.DaemonReload,
                "restart" => OptionApply.Restart,
                var other => throw new
                    InvalidOperationException(
                        "settings row [" + row.Section +
                        "] " + row.Key + " apply '" +
                        other + "' unknown (want live, " +
                        "daemon-reload, or restart)"),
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
        // in declaration order: live rows first,
        // then the persisted declared-settings
        // table (claimed sections whose generation
        // is down).
        public static List<OptionDef> ExtraDefs(
            IEnumerable<ModuleSettingsRowDescriptor>?
                rows)
        {
            var defs = new List<OptionDef>();
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var row in (rows ??
                     Array.Empty<
                         ModuleSettingsRowDescriptor>())
                     .Concat(DeclaredSettings.AllRows))
            {
                if (row == null ||
                    string.IsNullOrWhiteSpace(
                        row.Section) ||
                    string.IsNullOrWhiteSpace(row.Key))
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
        // (exact, then pattern), then module rows
        // (exact, then most specific pattern).
        public static OptionDef? Find(string section,
            string key,
            IEnumerable<ModuleSettingsRowDescriptor>?
                rows)
        {
            var def = OptionsRegistry.Find(section, key);
            if (def != null) return def;
            var extras = ExtraDefs(rows);
            foreach (var extra in extras)
                if (string.Equals(extra.Section,
                        section,
                        StringComparison
                            .OrdinalIgnoreCase) &&
                    string.Equals(extra.Key, key,
                        StringComparison
                            .OrdinalIgnoreCase))
                    return extra;
            // most literal characters wins; '>'
            // keeps the first declaration on ties.
            OptionDef? best = null;
            var bestLiterals = -1;
            foreach (var extra in extras)
            {
                if (!extra.IsPattern ||
                    !string.Equals(extra.Section,
                        section,
                        StringComparison
                            .OrdinalIgnoreCase) ||
                    !OptionsRegistry.MatchesPattern(
                        extra.Key, key))
                    continue;
                var literals =
                    extra.Key.Count(c => c != '*');
                if (literals > bestLiterals)
                {
                    best = extra;
                    bestLiterals = literals;
                }
            }
            return best;
        }
    }
}
