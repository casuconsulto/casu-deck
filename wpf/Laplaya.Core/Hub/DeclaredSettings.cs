using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;

namespace Laplaya.Core.Hub
{
    // declared module config sections + settings
    // rows (oz jan 1 2027 core-extraction step 8):
    // a module that owns an ini section declares
    // it on ICasuModule.ConfigSections beside its
    // SettingsRows; core holds no per-module rows
    // for a claimed section and no hardcoded list
    // of owners. this store is the registry
    // mechanism only: the host registers each
    // active generation's declared set here and
    // persists the whole table beside the ini
    // (declared-settings.json), so options +
    // config-set keep resolving the section's
    // rows while the generation is down -- the
    // declared-commands precedent, same shape. a
    // module that has never loaded on this
    // install has no declared rows until its
    // first cutover registers them.
    //
    // claiming a section is whole (v24) or by
    // named keys inside a shared section (v25,
    // descriptor Keys): every row the module
    // declares lives inside its claim, the
    // static registry carries no rows or
    // excluded keys overlapping the claim (a
    // leftover static row is an unfinished
    // extraction, refused by name), and no
    // second module may claim overlapping keys.
    // pattern rows are allowed inside a whole
    // claim, or where the pattern itself is a
    // claimed key (la.approvals policy.*).
    // unknown kinds, unknown apply values, and
    // defaults that fail their own validation
    // all refuse by name; the previous table
    // keeps serving on failure.
    public static class DeclaredSettings
    {
        public const string FileName =
            "declared-settings.json";
        private const string Schema =
            "casu-deck-declared-settings/v1";

        public sealed class Set
        {
            public string ModuleId { get; init; } = "";
            public IReadOnlyList<
                ModuleConfigSectionDescriptor>
                Sections { get; init; } =
                Array.Empty<
                    ModuleConfigSectionDescriptor>();
            public IReadOnlyList<
                ModuleSettingsRowDescriptor>
                Rows { get; init; } =
                Array.Empty<
                    ModuleSettingsRowDescriptor>();
        }

        private static readonly object Gate = new object();
        private static Dictionary<string, Set> _sets =
            new Dictionary<string, Set>(
                StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyDictionary<string, Set>
            Sets
        {
            get { lock (Gate) return _sets; }
        }

        public static bool IsEmpty
        {
            get { lock (Gate) return _sets.Count == 0; }
        }

        // every declared row, module-id order so
        // options composition never shuffles
        // between reads of the same table.
        public static IReadOnlyList<
            ModuleSettingsRowDescriptor> AllRows =>
            Sets.OrderBy(kv => kv.Key,
                    StringComparer.OrdinalIgnoreCase)
                .SelectMany(kv => kv.Value.Rows)
                .ToList();

        public static string? OwnerOf(string section)
        {
            foreach (var kv in Sets)
                foreach (var s in kv.Value.Sections)
                    if (Same(s.Section, section))
                        return kv.Key;
            return null;
        }

        // owner of one key: a whole-section claim
        // owns every key; a partial claim owns
        // its exact keys and keys its patterns
        // match. null = static registry / nobody.
        public static string? OwnerOf(string section,
            string key)
        {
            foreach (var kv in Sets)
                foreach (var s in kv.Value.Sections)
                {
                    if (!Same(s.Section, section))
                        continue;
                    var keys = KeysOf(s);
                    if (keys.Length == 0)
                        return kv.Key;
                    foreach (var claimed in keys)
                        if (KeyMatches(claimed, key))
                            return kv.Key;
                }
            return null;
        }

        private static string[] KeysOf(
            ModuleConfigSectionDescriptor s) =>
            s.Keys ?? Array.Empty<string>();

        // claimed key covers a concrete key:
        // exact, or pattern match.
        private static bool KeyMatches(string claimed,
            string key) =>
            Same(claimed, key) ||
            (claimed.Contains("*") &&
             OptionsRegistry.MatchesPattern(
                 claimed, key));

        // two claimed/static keys overlap: exact
        // vs pattern by match; pattern vs pattern
        // by compatible literal prefix + suffix
        // (conservative: a possible overlap
        // refuses by name rather than silently
        // double-owning a family).
        private static bool KeysOverlap(string a,
            string b)
        {
            if (Same(a, b)) return true;
            var aPat = a.Contains("*");
            var bPat = b.Contains("*");
            if (!aPat && !bPat) return false;
            if (!aPat)
                return OptionsRegistry.MatchesPattern(
                    b, a);
            if (!bPat)
                return OptionsRegistry.MatchesPattern(
                    a, b);
            var aPre = a.Substring(0, a.IndexOf('*'));
            var bPre = b.Substring(0, b.IndexOf('*'));
            if (!aPre.StartsWith(bPre,
                    StringComparison.OrdinalIgnoreCase) &&
                !bPre.StartsWith(aPre,
                    StringComparison.OrdinalIgnoreCase))
                return false;
            var aSuf = a.Substring(
                a.LastIndexOf('*') + 1);
            var bSuf = b.Substring(
                b.LastIndexOf('*') + 1);
            return aSuf.EndsWith(bSuf,
                       StringComparison
                           .OrdinalIgnoreCase) ||
                   bSuf.EndsWith(aSuf,
                       StringComparison
                           .OrdinalIgnoreCase);
        }

        // a declared row/excluded key sits inside
        // a claim: whole claim takes everything;
        // partial claim takes exact keys it names
        // or its patterns match, and a pattern
        // key only where that exact pattern is
        // claimed.
        private static bool WithinClaim(
            ModuleConfigSectionDescriptor s, string key)
        {
            var keys = KeysOf(s);
            if (keys.Length == 0) return true;
            foreach (var claimed in keys)
            {
                if (key.Contains("*"))
                {
                    if (Same(claimed, key)) return true;
                }
                else if (KeyMatches(claimed, key))
                    return true;
            }
            return false;
        }

        private static bool ClaimsOverlap(
            ModuleConfigSectionDescriptor a,
            ModuleConfigSectionDescriptor b)
        {
            if (!Same(a.Section, b.Section))
                return false;
            var aKeys = KeysOf(a);
            var bKeys = KeysOf(b);
            if (aKeys.Length == 0 || bKeys.Length == 0)
                return true;
            foreach (var x in aKeys)
                foreach (var y in bKeys)
                    if (KeysOverlap(x, y)) return true;
            return false;
        }

        // shape + static-registry + cross-module
        // validation, no mutation: the host runs
        // this at stage time so a bad declaration
        // refuses the generation by name before
        // cutover, and Register runs it again so
        // the persisted table can never hold a
        // set stage would have refused.
        public static void Validate(string moduleId,
            IEnumerable<ModuleConfigSectionDescriptor>
                sections,
            IEnumerable<ModuleSettingsRowDescriptor>
                rows)
        {
            if (string.IsNullOrWhiteSpace(moduleId))
                throw new ArgumentException(
                    "declared settings need a module id");
            var sectionList = sections.ToList();
            var rowList = rows.ToList();
            if (sectionList.Count == 0)
                throw new InvalidOperationException(
                    "declared settings from " + moduleId +
                    " claim no config section");
            var claimed = new Dictionary<string,
                ModuleConfigSectionDescriptor>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var s in sectionList)
            {
                if (string.IsNullOrWhiteSpace(s.Section))
                    throw new InvalidOperationException(
                        "declared config section from " +
                        moduleId + " needs a section name");
                if (claimed.ContainsKey(s.Section))
                    throw new InvalidOperationException(
                        "duplicate declared config " +
                        "section [" + s.Section + "] in " +
                        moduleId);
                claimed[s.Section] = s;
                var keys = KeysOf(s);
                var seenKeys = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var k in keys)
                {
                    if (string.IsNullOrWhiteSpace(k))
                        throw new InvalidOperationException(
                            "claimed key in [" +
                            s.Section + "] from " +
                            moduleId + " is empty");
                    if (!seenKeys.Add(k))
                        throw new InvalidOperationException(
                            "duplicate claimed key [" +
                            s.Section + "] " + k +
                            " in " + moduleId);
                }
                // the claim leaves the static
                // registry: a leftover static
                // row/excluded key overlapping it is
                // domain still in core, named here
                // instead of silently shadowing the
                // module's declaration. rows outside
                // a partial claim stay static.
                foreach (var def in OptionsRegistry.All)
                    if (Same(def.Section, s.Section) &&
                        WithinClaim(s, def.Key))
                        throw new InvalidOperationException(
                            "config section [" + s.Section +
                            "] claimed by " + moduleId +
                            " still has static registry " +
                            "row " + def.Key +
                            " in core (unfinished " +
                            "extraction)");
                foreach (var e in OptionsRegistry.Excluded)
                    if (Same(e.Section, s.Section) &&
                        (keys.Length == 0 ||
                         keys.Any(k =>
                             KeysOverlap(k, e.Key))))
                        throw new InvalidOperationException(
                            "config section [" + s.Section +
                            "] claimed by " + moduleId +
                            " still has static excluded " +
                            "key " + e.Key + " in core " +
                            "(unfinished extraction)");
                var excluded = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var x in s.ExcludedKeys ??
                         Array.Empty<
                             ModuleConfigExcludedKeyDescriptor>())
                {
                    if (string.IsNullOrWhiteSpace(x.Key) ||
                        string.IsNullOrWhiteSpace(x.Reason))
                        throw new InvalidOperationException(
                            "excluded key in [" + s.Section +
                            "] from " + moduleId +
                            " needs key + reason: '" +
                            x.Key + "'");
                    if (!excluded.Add(x.Key))
                        throw new InvalidOperationException(
                            "duplicate excluded key [" +
                            s.Section + "] " + x.Key +
                            " in " + moduleId);
                    if (!WithinClaim(s, x.Key))
                        throw new InvalidOperationException(
                            "excluded key [" + s.Section +
                            "] " + x.Key + " from " +
                            moduleId + " is outside its " +
                            "claimed keys (" +
                            string.Join(", ", keys) + ")");
                }
            }
            var kinds = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {
                "bool", "int", "double", "enum", "text",
                "secret",
            };
            var seenRows = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var r in rowList)
            {
                if (string.IsNullOrWhiteSpace(r.Section) ||
                    string.IsNullOrWhiteSpace(r.Key) ||
                    string.IsNullOrWhiteSpace(r.Label))
                    throw new InvalidOperationException(
                        "declared settings row from " +
                        moduleId + " needs section, key, " +
                        "label: [" + r.Section + "] " +
                        r.Key);
                if (!claimed.TryGetValue(r.Section,
                        out var claim))
                    throw new InvalidOperationException(
                        "declared settings row [" +
                        r.Section + "] " + r.Key + " from " +
                        moduleId + " is outside its " +
                        "declared config sections (" +
                        string.Join(", ",
                            claimed.Keys) + ")");
                if (!WithinClaim(claim, r.Key))
                    throw new InvalidOperationException(
                        "declared settings row [" +
                        r.Section + "] " + r.Key + " from " +
                        moduleId + (r.Key.Contains("*")
                            ? " is a pattern outside its " +
                              "claimed keys (a pattern " +
                              "row needs the pattern " +
                              "itself claimed, or a " +
                              "whole-section claim)"
                            : " is outside its claimed " +
                              "keys (" + string.Join(
                                  ", ", KeysOf(claim)) +
                              ")"));
                if (!kinds.Contains(r.Kind ?? ""))
                    throw new InvalidOperationException(
                        "declared settings row [" +
                        r.Section + "] " + r.Key + " kind '" +
                        r.Kind + "' unknown");
                ModuleSettings.ParseApply(r);
                if (!seenRows.Add(r.Section + "\0" + r.Key))
                    throw new InvalidOperationException(
                        "duplicate declared settings row [" +
                        r.Section + "] " + r.Key + " in " +
                        moduleId);
                foreach (var x in claim.ExcludedKeys ??
                         Array.Empty<
                             ModuleConfigExcludedKeyDescriptor>())
                    if (KeysOverlap(x.Key, r.Key))
                        throw new InvalidOperationException(
                            "declared settings row [" +
                            r.Section + "] " + r.Key +
                            " from " + moduleId +
                            " is also an excluded key");
                var def = ModuleSettings.ToOptionDef(r);
                if (def.Kind == OptionKind.Enum &&
                    def.Choices.Length == 0)
                    throw new InvalidOperationException(
                        "declared settings row [" +
                        r.Section + "] " + r.Key + " from " +
                        moduleId + " is enum with no " +
                        "choices");
                if (!OptionsRegistry.TryValidate(def,
                        def.Default, out var normalized,
                        out var error) ||
                    normalized != def.Default)
                    throw new InvalidOperationException(
                        "declared settings row [" +
                        r.Section + "] " + r.Key + " from " +
                        moduleId + " default '" +
                        def.Default + "' invalid: " +
                        error);
            }
            lock (Gate)
            {
                foreach (var kv in _sets)
                {
                    if (Same(kv.Key, moduleId)) continue;
                    foreach (var s in kv.Value.Sections)
                        foreach (var mine in sectionList)
                            if (ClaimsOverlap(mine, s))
                                throw new
                                    InvalidOperationException(
                                    "config section [" +
                                    s.Section +
                                    "] claimed by " +
                                    moduleId + " and " +
                                    kv.Key);
                    foreach (var other in kv.Value.Rows)
                        foreach (var mine in rowList)
                            if (Same(other.Section,
                                    mine.Section) &&
                                KeysOverlap(other.Key,
                                    mine.Key))
                                throw new
                                    InvalidOperationException(
                                    "declared settings " +
                                    "row [" +
                                    other.Section + "] " +
                                    other.Key +
                                    " claimed by " +
                                    moduleId + " and " +
                                    kv.Key);
                }
            }
        }

        // register (or atomically replace) one
        // module's declared set.
        public static void Register(string moduleId,
            IEnumerable<ModuleConfigSectionDescriptor>
                sections,
            IEnumerable<ModuleSettingsRowDescriptor>
                rows)
        {
            var sectionList = sections.ToList();
            var rowList = rows.ToList();
            Validate(moduleId, sectionList, rowList);
            lock (Gate)
            {
                var next = new Dictionary<string, Set>(
                    _sets, StringComparer.OrdinalIgnoreCase)
                {
                    [moduleId] = new Set
                    {
                        ModuleId = moduleId,
                        Sections = sectionList,
                        Rows = rowList,
                    },
                };
                _sets = next;
            }
        }

        public static OptionDef? Find(string section,
            string key)
        {
            foreach (var row in AllRows)
                if (Same(row.Section, section) &&
                    Same(row.Key, key))
                    return ModuleSettings.ToOptionDef(row);
            foreach (var row in AllRows)
                if (Same(row.Section, section) &&
                    row.Key.Contains("*") &&
                    OptionsRegistry.MatchesPattern(
                        row.Key, key))
                    return ModuleSettings.ToOptionDef(row);
            return null;
        }

        // ini.example parity over declared sets: a
        // row (exact) or an excluded key (exact or
        // pattern) covers the key.
        public static bool IsCovered(string section,
            string key)
        {
            if (Find(section, key) != null) return true;
            foreach (var set in Sets.Values)
                foreach (var s in set.Sections)
                {
                    if (!Same(s.Section, section))
                        continue;
                    foreach (var x in s.ExcludedKeys ??
                             Array.Empty<
                                 ModuleConfigExcludedKeyDescriptor>())
                        if (Same(x.Key, key) ||
                            (x.Key.Contains("*") &&
                             OptionsRegistry.MatchesPattern(
                                 x.Key, key)))
                            return true;
                }
            return false;
        }

        public static void Clear()
        {
            lock (Gate)
                _sets = new Dictionary<string, Set>(
                    StringComparer.OrdinalIgnoreCase);
        }

        public static string PathFor(string baseDir) =>
            Path.Combine(baseDir, FileName);

        // seed from the persisted table when
        // nothing is registered yet (startup,
        // before modules load). absent file =
        // first run, empty table, no error.
        // corrupt file throws naming the path; the
        // caller logs it and continues empty.
        public static int SeedFromFile(string path)
        {
            if (!IsEmpty) return AllRows.Count;
            if (!File.Exists(path)) return 0;
            var sets = Parse(File.ReadAllText(path),
                path);
            foreach (var kv in sets)
                Register(kv.Key, kv.Value.Sections,
                    kv.Value.Rows);
            return AllRows.Count;
        }

        public static void SaveToFile(string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, Serialize(Sets));
            if (File.Exists(path))
                File.Replace(tmp, path, null);
            else
                File.Move(tmp, path);
        }

        public static string Serialize(
            IReadOnlyDictionary<string, Set> sets)
        {
            var modules = new JsonObject();
            foreach (var kv in sets.OrderBy(
                         kv => kv.Key,
                         StringComparer.OrdinalIgnoreCase))
            {
                var sections = new JsonArray();
                foreach (var s in kv.Value.Sections)
                {
                    var excluded = new JsonArray();
                    foreach (var x in s.ExcludedKeys ??
                             Array.Empty<
                                 ModuleConfigExcludedKeyDescriptor>())
                        excluded.Add(new JsonObject
                        {
                            ["key"] = x.Key,
                            ["reason"] = x.Reason,
                        });
                    var keys = new JsonArray();
                    foreach (var k in KeysOf(s))
                        keys.Add(k);
                    sections.Add(new JsonObject
                    {
                        ["section"] = s.Section,
                        ["keys"] = keys,
                        ["excluded_keys"] = excluded,
                    });
                }
                var rows = new JsonArray();
                foreach (var r in kv.Value.Rows)
                {
                    var choices = new JsonArray();
                    foreach (var c in r.Choices ??
                             Array.Empty<string>())
                        choices.Add(c);
                    rows.Add(new JsonObject
                    {
                        ["section"] = r.Section,
                        ["key"] = r.Key,
                        ["label"] = r.Label,
                        ["group"] = r.Group,
                        ["kind"] = r.Kind,
                        ["default"] = r.Default,
                        ["help"] = r.Help,
                        ["min"] = Num(r.Min),
                        ["max"] = Num(r.Max),
                        ["step"] = Num(r.Step),
                        ["slider_min"] = Num(r.SliderMin),
                        ["slider_max"] = Num(r.SliderMax),
                        ["choices"] = choices,
                        ["apply"] = r.Apply ?? "",
                    });
                }
                modules[kv.Key] = new JsonObject
                {
                    ["sections"] = sections,
                    ["rows"] = rows,
                };
            }
            var obj = new JsonObject
            {
                ["schema"] = Schema,
                ["modules"] = modules,
            };
            return obj.ToJsonString(
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                    TypeInfoResolver = new System.Text
                        .Json.Serialization.Metadata
                        .DefaultJsonTypeInfoResolver(),
                });
        }

        private static JsonNode? Num(double? value) =>
            value.HasValue
                ? JsonValue.Create(value.Value)
                : null;

        public static Dictionary<string, Set> Parse(
            string json, string source)
        {
            JsonObject? obj;
            try
            {
                obj = JsonNode.Parse(json) as JsonObject;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "declared settings " + source +
                    " invalid: " + ex.Message);
            }
            if (obj == null ||
                obj["schema"]?.GetValue<string>() !=
                    Schema ||
                obj["modules"] is not JsonObject modules)
                throw new InvalidOperationException(
                    "declared settings " + source +
                    " schema not supported (want " +
                    Schema + ")");
            var sets = new Dictionary<string, Set>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var kv in modules)
            {
                if (kv.Value is not JsonObject entry ||
                    entry["sections"] is not JsonArray
                        sectionNodes ||
                    entry["rows"] is not JsonArray rowNodes)
                    throw new InvalidOperationException(
                        "declared settings " + source +
                        ": module " + kv.Key +
                        " is not a sections/rows object");
                var sections = new List<
                    ModuleConfigSectionDescriptor>();
                foreach (var node in sectionNodes)
                {
                    if (node is not JsonObject s)
                        throw new InvalidOperationException(
                            "declared settings " + source +
                            ": section in " + kv.Key +
                            " is not an object");
                    var excluded = new List<
                        ModuleConfigExcludedKeyDescriptor>();
                    if (s["excluded_keys"] is JsonArray xs)
                        foreach (var xNode in xs)
                        {
                            if (xNode is not JsonObject x)
                                throw new InvalidOperationException(
                                    "declared settings " +
                                    source + ": excluded key " +
                                    "in " + kv.Key +
                                    " is not an object");
                            excluded.Add(new
                                ModuleConfigExcludedKeyDescriptor
                            {
                                Key = Str(x, "key"),
                                Reason = Str(x, "reason"),
                            });
                        }
                    var keys = new List<string>();
                    if (s["keys"] is JsonArray ks)
                        foreach (var kNode in ks)
                            keys.Add(
                                kNode?.GetValue<string>() ??
                                "");
                    sections.Add(new
                        ModuleConfigSectionDescriptor
                    {
                        Section = Str(s, "section"),
                        Keys = keys.ToArray(),
                        ExcludedKeys = excluded.ToArray(),
                    });
                }
                var rows = new List<
                    ModuleSettingsRowDescriptor>();
                foreach (var node in rowNodes)
                {
                    if (node is not JsonObject r)
                        throw new InvalidOperationException(
                            "declared settings " + source +
                            ": row in " + kv.Key +
                            " is not an object");
                    var choices = new List<string>();
                    if (r["choices"] is JsonArray cs)
                        foreach (var c in cs)
                            choices.Add(
                                c?.GetValue<string>() ??
                                "");
                    rows.Add(new ModuleSettingsRowDescriptor
                    {
                        Section = Str(r, "section"),
                        Key = Str(r, "key"),
                        Label = Str(r, "label"),
                        Group = Str(r, "group"),
                        Kind = Str(r, "kind"),
                        Default = Str(r, "default"),
                        Help = Str(r, "help"),
                        Min = Num(r, "min"),
                        Max = Num(r, "max"),
                        Step = Num(r, "step"),
                        SliderMin = Num(r, "slider_min"),
                        SliderMax = Num(r, "slider_max"),
                        Choices = choices.ToArray(),
                        Apply = Str(r, "apply"),
                    });
                }
                sets[kv.Key] = new Set
                {
                    ModuleId = kv.Key,
                    Sections = sections,
                    Rows = rows,
                };
            }
            return sets;
        }

        private static string Str(JsonObject obj,
            string key) =>
            obj[key]?.GetValue<string>() ?? "";

        private static double? Num(JsonObject obj,
            string key) =>
            obj[key] == null
                ? null
                : obj[key]!.GetValue<double>();

        private static bool Same(string? a, string? b) =>
            string.Equals(a, b,
                StringComparison.OrdinalIgnoreCase);
    }
}
