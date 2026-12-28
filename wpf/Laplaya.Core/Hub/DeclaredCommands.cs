using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplaya.Core.Hub
{
    // declared module commands (oz dec 27 2026
    // core-extraction step 3): modules declare their
    // commands as ModuleCommandDescriptors on the
    // generation; core holds no per-module command
    // definitions and no hardcoded concat of module
    // lists. this store is the dispatch table of
    // declared descriptors: the host registers each
    // active generation's set here and persists the
    // whole table beside the ini
    // (declared-commands.json), so ids/actions stay
    // reserved + bindable and bar buttons keep
    // their meaning while a generation is down --
    // dispatch then names the dead module instead
    // of the row vanishing (the la.pet step-2 gap,
    // closed for every module). a module that has
    // never loaded on this install has no declared
    // rows until its first cutover registers them.
    //
    // unknown or colliding declarations fail loud:
    // registering a set whose id/action another
    // module already declared throws naming both
    // owners, and Require() on an undeclared id
    // throws instead of returning a silent null a
    // caller could fall through on.
    public static class DeclaredCommands
    {
        public const string FileName =
            "declared-commands.json";
        private const string Schema =
            "casu-deck-declared-commands/v1";

        private static readonly object Gate = new object();
        private static Dictionary<string,
            IReadOnlyList<CommandDef>> _sets =
            new Dictionary<string,
                IReadOnlyList<CommandDef>>(
                StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyDictionary<string,
            IReadOnlyList<CommandDef>> Sets
        {
            get { lock (Gate) return _sets; }
        }

        // every declared def, module-id order so
        // palette/bindable composition never shuffles
        // between reads of the same table.
        public static IReadOnlyList<CommandDef> All =>
            CommandRegistry.FlattenModuleSets(Sets);

        public static bool IsEmpty
        {
            get { lock (Gate) return _sets.Count == 0; }
        }

        // register (or atomically replace) one
        // module's declared set. incomplete
        // descriptors and cross-module id/action
        // collisions throw by name; the previous
        // table keeps serving on failure.
        public static void Register(string moduleId,
            IEnumerable<CommandDef> commands)
        {
            if (string.IsNullOrWhiteSpace(moduleId))
                throw new ArgumentException(
                    "declared commands need a module id");
            var defs = commands.ToList();
            foreach (var c in defs)
            {
                if (string.IsNullOrWhiteSpace(c.Id) ||
                    string.IsNullOrWhiteSpace(c.Module) ||
                    string.IsNullOrWhiteSpace(c.Title) ||
                    string.IsNullOrWhiteSpace(c.Action))
                    throw new InvalidOperationException(
                        "declared command from " +
                        moduleId + " needs id, module, " +
                        "title, action: '" + c.Id + "'");
            }
            var ids = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var actions = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var c in defs)
            {
                if (!ids.Add(c.Id))
                    throw new InvalidOperationException(
                        "duplicate declared command id " +
                        c.Id + " in " + moduleId);
                if (!actions.Add(c.Action))
                    throw new InvalidOperationException(
                        "duplicate declared command " +
                        "action " + c.Action + " in " +
                        moduleId);
            }
            lock (Gate)
            {
                foreach (var kv in _sets)
                {
                    if (string.Equals(kv.Key, moduleId,
                            StringComparison
                                .OrdinalIgnoreCase))
                        continue;
                    foreach (var other in kv.Value)
                    {
                        if (ids.Contains(other.Id))
                            throw new
                                InvalidOperationException(
                                "declared command id " +
                                other.Id + " claimed by " +
                                moduleId + " and " +
                                kv.Key);
                        if (actions.Contains(
                                other.Action))
                            throw new
                                InvalidOperationException(
                                "declared command " +
                                "action " +
                                other.Action +
                                " claimed by " +
                                moduleId + " and " +
                                kv.Key);
                    }
                }
                var next = new Dictionary<string,
                    IReadOnlyList<CommandDef>>(_sets,
                    StringComparer.OrdinalIgnoreCase)
                {
                    [moduleId] = defs,
                };
                _sets = next;
            }
        }

        public static CommandDef? Find(string id) =>
            All.FirstOrDefault(c => string.Equals(
                c.Id, id,
                StringComparison.OrdinalIgnoreCase));

        // unknown declared id = loud failure, never
        // a silent fall-through (dispatch-table law:
        // unknown value fails by name).
        public static CommandDef Require(string id) =>
            Find(id) ?? throw new
                InvalidOperationException(
                "unknown declared command id '" + id +
                "': no loaded or persisted module " +
                "declares it");

        public static void Clear()
        {
            lock (Gate)
                _sets = new Dictionary<string,
                    IReadOnlyList<CommandDef>>(
                    StringComparer.OrdinalIgnoreCase);
        }

        public static string PathFor(string baseDir) =>
            Path.Combine(baseDir, FileName);

        // seed from the persisted table when nothing
        // is registered yet (startup, before modules
        // load: bar-button parse + manifest
        // validation read declared ids). absent file
        // = first run, empty table, no error.
        // corrupt file throws naming the path; the
        // caller logs it and continues empty rather
        // than trusting half a table.
        public static int SeedFromFile(string path)
        {
            if (!IsEmpty) return All.Count;
            if (!File.Exists(path)) return 0;
            var sets = Parse(File.ReadAllText(path),
                path);
            foreach (var kv in sets)
                Register(kv.Key, kv.Value);
            return All.Count;
        }

        // persist the whole table atomically: tmp
        // beside the target, then replace, so a
        // crash mid-write never leaves half a table
        // for the next startup to seed from.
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
            IReadOnlyDictionary<string,
                IReadOnlyList<CommandDef>> sets)
        {
            var modules = new JsonObject();
            foreach (var kv in sets.OrderBy(
                         kv => kv.Key,
                         StringComparer
                             .OrdinalIgnoreCase))
            {
                var arr = new JsonArray();
                foreach (var c in kv.Value)
                    arr.Add(new JsonObject
                    {
                        ["id"] = c.Id,
                        ["module"] = c.Module,
                        ["title"] = c.Title,
                        ["description"] = c.Description,
                        ["action"] = c.Action,
                        ["keywords"] = c.Keywords,
                        ["legacy_id"] = c.LegacyId,
                    });
                modules[kv.Key] = arr;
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

        public static Dictionary<string,
            List<CommandDef>> Parse(string json,
            string source)
        {
            JsonObject? obj;
            try
            {
                obj = JsonNode.Parse(json) as JsonObject;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "declared commands " + source +
                    " invalid: " + ex.Message);
            }
            if (obj == null ||
                obj["schema"]?.GetValue<string>() !=
                    Schema ||
                obj["modules"] is not JsonObject modules)
                throw new InvalidOperationException(
                    "declared commands " + source +
                    " schema not supported (want " +
                    Schema + ")");
            var sets = new Dictionary<string,
                List<CommandDef>>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var kv in modules)
            {
                if (kv.Value is not JsonArray arr)
                    throw new InvalidOperationException(
                        "declared commands " + source +
                        ": module " + kv.Key +
                        " is not an array");
                var defs = new List<CommandDef>();
                foreach (var node in arr)
                {
                    if (node is not JsonObject c)
                        throw new
                            InvalidOperationException(
                            "declared commands " +
                            source + ": entry in " +
                            kv.Key + " is not an object");
                    string S(string key) =>
                        c[key]?.GetValue<string>() ?? "";
                    defs.Add(new CommandDef
                    {
                        Id = S("id"),
                        Module = S("module"),
                        Title = S("title"),
                        Description = S("description"),
                        Action = S("action"),
                        Keywords = S("keywords"),
                        LegacyId = c["legacy_id"]
                            ?.GetValue<bool>() ?? false,
                    });
                }
                sets[kv.Key] = defs;
            }
            return sets;
        }
    }
}
