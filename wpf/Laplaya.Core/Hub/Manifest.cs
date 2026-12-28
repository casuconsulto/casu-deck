using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Laplaya.Core.Hub
{
    // declarative interface manifests (casu-deck phase 1, oz
    // dec 15 2026 ~16:05 + ~17:07 cst): a manifest declares
    // objects, function declarations, layout tree, and
    // couplings; the hub renderer realizes it. surface syntax
    // pinned here: json, schema casu-deck-manifest/v1, files
    // *.manifest.json. a manifest is data -- no script, no
    // expression language, no reflection, no file/network
    // access. object types, properties, predicates, state
    // paths, and actions are allowlisted catalogs; unknown
    // keys reject the whole load. validation is whole-manifest:
    // one bad coupling, nothing swaps, last good stays up.
    //
    // watcher invariant (oz dec 15 2026 ~17:07 cst): a file
    // change trigger only re-renders the affected surface and
    // atomically swaps its generated commands. it never
    // updates or reloads the mcp connector in place, never
    // restarts the daemon, and never mutates in-flight
    // dialogues. hot reload is a presentation swap, not a
    // service lifecycle event.
    public sealed class ManifestObject
    {
        public string Id { get; set; } = "";
        public string Type { get; set; } = "";
        public string Label { get; set; } = "";
        public string Text { get; set; } = "";
        public string Role { get; set; } = "";        // heading|muted|body
        public string Orientation { get; set; } = ""; // row|column (stack)
        public double Spacing { get; set; }
        public bool Grow { get; set; }
        public bool Multiline { get; set; }
        // field sizing in lines (oz dec 16 2026): multiline
        // fields start at MinLines, grow with content to
        // MaxLines, then scroll internally. 0 = renderer
        // default (2 / 8). never a fixed giant textarea.
        public int MinLines { get; set; }
        public int MaxLines { get; set; }
        public bool Primary { get; set; }
        public bool Checked { get; set; }
        public string Placeholder { get; set; } = "";
        public string Tooltip { get; set; } = "";
        public double Min { get; set; }
        public double Max { get; set; } = 1;
        public double Step { get; set; }
        public double Value { get; set; }
        // couplings: named references, checked at load
        public string OnClick { get; set; } = "";     // function id
        public string OnSubmit { get; set; } = "";    // function id
        public string Bind { get; set; } = "";        // state path -> text
        public string VisibleWhen { get; set; } = ""; // boolean state path
        public string EnabledWhen { get; set; } = ""; // boolean state path
        public List<ManifestObject> Children { get; set; } =
            new List<ManifestObject>();

        public IEnumerable<ManifestObject> Walk()
        {
            yield return this;
            foreach (var child in Children)
                foreach (var o in child.Walk())
                    yield return o;
        }
    }

    public sealed class ManifestFunction
    {
        public string Id { get; set; } = "";       // module.name
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Keywords { get; set; } = "";
        public string Action { get; set; } = "";   // registered action
        // palette functions become command-registry entries;
        // surface-local handlers (dispatch the field, close
        // this surface) declare palette=false explicitly --
        // they need surface context a bare palette run lacks.
        public bool Palette { get; set; } = true;
    }

    public sealed class InterfaceManifest
    {
        public string Module { get; set; } = "";
        public string SurfaceId { get; set; } = "";
        public string Title { get; set; } = "";
        public double Width { get; set; } = 620;
        public double Height { get; set; } = 360;
        public ManifestObject Root { get; set; } = new ManifestObject();
        public List<ManifestFunction> Functions { get; set; } =
            new List<ManifestFunction>();
        public string Source { get; set; } = ""; // file or "embedded"

        public ManifestFunction? Function(string id) =>
            Functions.FirstOrDefault(f =>
                string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));

        // generated commands: identical entry shape to
        // code-registered commands, so palette/cheatsheet/
        // settings cannot tell (or care) which lane declared it.
        public List<CommandDef> Commands() => Functions
            .Where(f => f.Palette)
            .Select(f => new CommandDef
            {
                Id = f.Id,
                Module = Module,
                Title = f.Title,
                Description = f.Description,
                Action = f.Action,
                Keywords = f.Keywords,
            }).ToList();
    }

    public sealed class ManifestLoadResult
    {
        public InterfaceManifest? Manifest { get; set; }
        public List<string> Errors { get; set; } = new List<string>();
        public bool Ok => Manifest != null && Errors.Count == 0;
    }

    public static class ManifestCatalog
    {
        public const string Schema = "casu-deck-manifest/v1";
        // safety caps: bounded by construction
        public const int MaxBytes = 64 * 1024;
        public const int MaxObjects = 128;
        public const int MaxDepth = 12;
        public const int MaxFunctions = 64;
        public const int MaxCouplings = 256;
        public const int MaxChildren = 64;
        public const int MaxString = 500;
        public const int MaxText = 2000;

        public static readonly HashSet<string> ObjectTypes =
            new HashSet<string>
            {
                "stack", "text", "button", "field", "toggle",
                "slider", "separator", "spacer",
            };

        // state paths a coupling may read. adding one is a
        // catalog change with a host that supplies it, never
        // a manifest inventing a path into the app.
        public static readonly HashSet<string> StatePaths =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "hub.manifest.source", "hub.manifest.error",
                "hub.prompt.has-text", "hub.prompt.text-length",
                "status.hub.daemon-online",
                "status.player.loaded", "status.player.playing",
                "status.player.paused", "status.player.title",
                "status.player.artist",
            };

        public static readonly HashSet<string> BooleanPaths =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "hub.prompt.has-text", "status.hub.daemon-online",
                "status.player.loaded", "status.player.playing",
                "status.player.paused",
            };

        // hub built-in verbs a function may bind beside
        // module-registered dispatch actions. "prompt"
        // is the bundled hub.prompt surface function
        // itself (core-extraction step 3: la.prompt
        // declares the command in-module and owns
        // dispatch; the manifest entry must stay
        // bindable before any module has declared,
        // serving module-down with a named failure).
        public static readonly HashSet<string> BuiltinActions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "close-surface", "prompt-dispatch",
                "prompt",
            };
    }

    // multiline field height math, pure for tests: lines of
    // text at the theme font, plus vertical padding and
    // border. renderer sets MinHeight/MaxHeight from this and
    // lets the box auto-grow between them.
    public static class ManifestFieldSizing
    {
        public const int DefaultMinLines = 2;
        public const int DefaultMaxLines = 8;

        public static int EffectiveMinLines(ManifestObject o) =>
            o.MinLines > 0 ? o.MinLines : DefaultMinLines;

        public static int EffectiveMaxLines(ManifestObject o) =>
            Math.Max(EffectiveMinLines(o),
                o.MaxLines > 0 ? o.MaxLines : DefaultMaxLines);

        public static double HeightForLines(int lines,
            double fontSize = 12, double paddingVertical = 10,
            double borderVertical = 2)
        {
            // consolas-ish line height ~1.33x font size, rounded
            // up so a line is never half-clipped
            double line = Math.Ceiling(fontSize * 1.34);
            return lines * line + paddingVertical + borderVertical;
        }
    }

    public static class ManifestParser
    {
        private static readonly Regex IdRe = new Regex(
            "^[a-z][a-z0-9-]{0,63}$", RegexOptions.Compiled);
        private static readonly Regex ModuleRe = new Regex(
            "^[a-z][a-z0-9-]{0,31}$", RegexOptions.Compiled);
        private static readonly Regex FunctionRe = new Regex(
            "^[a-z][a-z0-9-]*(\\.[a-z][a-z0-9-]*)+$",
            RegexOptions.Compiled);

        // allowed keys per object type; anything else rejects.
        private static readonly Dictionary<string, HashSet<string>>
            ObjectKeys = new Dictionary<string, HashSet<string>>
        {
            ["stack"] = Keys("orientation", "spacing", "children"),
            ["text"] = Keys("text", "role"),
            ["button"] = Keys("label", "primary"),
            ["field"] = Keys("multiline", "placeholder",
                "minLines", "maxLines"),
            ["toggle"] = Keys("label", "checked"),
            ["slider"] = Keys("label", "min", "max", "step", "value"),
            ["separator"] = Keys(),
            ["spacer"] = Keys(),
        };

        private static HashSet<string> Keys(params string[] extra)
        {
            var keys = new HashSet<string>
            {
                "id", "type", "grow", "tooltip",
                "onClick", "onSubmit", "bind",
                "visibleWhen", "enabledWhen",
            };
            foreach (var k in extra) keys.Add(k);
            return keys;
        }

        public static ManifestLoadResult Parse(string json,
            string source, IReadOnlyCollection<string> allowedActions,
            IReadOnlyCollection<string>? reservedCommandIds = null)
        {
            var result = new ManifestLoadResult();
            var errors = result.Errors;
            if (Encoding.UTF8.GetByteCount(json ?? "") >
                ManifestCatalog.MaxBytes)
            {
                errors.Add(source + ": manifest exceeds " +
                    ManifestCatalog.MaxBytes + " byte cap");
                return result;
            }
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json ?? ""); }
            catch (Exception ex)
            {
                errors.Add(source + ": invalid json: " + ex.Message);
                return result;
            }
            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(source + ": root must be an object");
                    return result;
                }
                RejectUnknown(root, errors, source,
                    "schema", "module", "surface", "functions");
                var schema = Str(root, "schema", errors, source);
                if (schema != ManifestCatalog.Schema)
                    errors.Add(source + ": schema must be " +
                        ManifestCatalog.Schema + ", got \"" + schema + "\"");
                var module = Str(root, "module", errors, source);
                if (!ModuleRe.IsMatch(module))
                    errors.Add(source + ": bad module \"" + module + "\"");

                var manifest = new InterfaceManifest
                {
                    Module = module,
                    Source = source,
                };

                if (!root.TryGetProperty("surface", out var surface) ||
                    surface.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(source + ": surface object required");
                    return result;
                }
                RejectUnknown(surface, errors, source + " surface",
                    "id", "title", "width", "height", "root");
                manifest.SurfaceId = Str(surface, "id", errors, source);
                if (!FunctionRe.IsMatch(manifest.SurfaceId) ||
                    !manifest.SurfaceId.StartsWith(module + ".",
                        StringComparison.OrdinalIgnoreCase))
                    errors.Add(source + ": surface id \"" +
                        manifest.SurfaceId + "\" must be " + module +
                        ".* namespaced");
                manifest.Title = Str(surface, "title", errors, source);
                manifest.Width = Num(surface, "width", 620, errors, source);
                manifest.Height = Num(surface, "height", 360, errors, source);
                if (manifest.Width < 200 || manifest.Width > 4000 ||
                    manifest.Height < 120 || manifest.Height > 3000)
                    errors.Add(source + ": surface size out of range");

                // functions first: couplings resolve against them
                ParseFunctions(root, manifest, allowedActions,
                    reservedCommandIds, errors, source);

                if (!surface.TryGetProperty("root", out var rootObj) ||
                    rootObj.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(source + ": surface.root object required");
                    return result;
                }
                var ids = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);
                int objects = 0, couplings = 0;
                manifest.Root = ParseObject(rootObj, 0, ids,
                    ref objects, ref couplings, errors, source);
                if (manifest.Root.Type != "stack")
                    errors.Add(source + ": surface root must be a stack");
                if (objects > ManifestCatalog.MaxObjects)
                    errors.Add(source + ": object count " + objects +
                        " exceeds cap " + ManifestCatalog.MaxObjects);
                if (couplings > ManifestCatalog.MaxCouplings)
                    errors.Add(source + ": coupling count " + couplings +
                        " exceeds cap " + ManifestCatalog.MaxCouplings);

                // coupling targets must be declared functions
                foreach (var o in manifest.Root.Walk())
                {
                    foreach (var target in new[] { o.OnClick, o.OnSubmit })
                        if (target != "" && manifest.Function(target) == null)
                            errors.Add(source + ": object " + o.Id +
                                " couples to undeclared function " + target);
                }

                if (errors.Count == 0) result.Manifest = manifest;
                return result;
            }
        }

        private static void ParseFunctions(JsonElement root,
            InterfaceManifest manifest,
            IReadOnlyCollection<string> allowedActions,
            IReadOnlyCollection<string>? reservedCommandIds,
            List<string> errors, string source)
        {
            if (!root.TryGetProperty("functions", out var fns))
                return;
            if (fns.ValueKind != JsonValueKind.Array)
            {
                errors.Add(source + ": functions must be an array");
                return;
            }
            if (fns.GetArrayLength() > ManifestCatalog.MaxFunctions)
                errors.Add(source + ": function count exceeds cap " +
                    ManifestCatalog.MaxFunctions);
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var allowed = new HashSet<string>(allowedActions,
                StringComparer.OrdinalIgnoreCase);
            foreach (var a in ManifestCatalog.BuiltinActions)
                allowed.Add(a);
            var reserved = new HashSet<string>(
                reservedCommandIds ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            foreach (var el in fns.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(source + ": function must be an object");
                    continue;
                }
                RejectUnknown(el, errors, source + " function",
                    "id", "title", "description", "keywords",
                    "action", "palette");
                var fn = new ManifestFunction
                {
                    Id = Str(el, "id", errors, source),
                    Title = Str(el, "title", errors, source),
                    Description = Str(el, "description", errors, source),
                    Keywords = Str(el, "keywords", errors, source),
                    Action = Str(el, "action", errors, source),
                    Palette = Bool(el, "palette", true, errors, source),
                };
                if (!FunctionRe.IsMatch(fn.Id) ||
                    !fn.Id.StartsWith(manifest.Module + ".",
                        StringComparison.OrdinalIgnoreCase))
                    errors.Add(source + ": function id \"" + fn.Id +
                        "\" must be " + manifest.Module + ".* namespaced");
                if (!seen.Add(fn.Id))
                    errors.Add(source + ": duplicate function id " + fn.Id);
                if (fn.Palette && reserved.Contains(fn.Id))
                    errors.Add(source + ": function " + fn.Id +
                        " collides with a code-registered command");
                if (!allowed.Contains(fn.Action))
                    errors.Add(source + ": function " + fn.Id +
                        " binds unregistered action \"" + fn.Action +
                        "\" (unbound function is a load error, " +
                        "never a dead button)");
                if (fn.Palette && fn.Title.Trim() == "")
                    errors.Add(source + ": palette function " + fn.Id +
                        " needs a title");
                manifest.Functions.Add(fn);
            }
        }

        private static ManifestObject ParseObject(JsonElement el,
            int depth, HashSet<string> ids, ref int objects,
            ref int couplings, List<string> errors, string source)
        {
            objects++;
            var o = new ManifestObject();
            if (depth > ManifestCatalog.MaxDepth)
            {
                errors.Add(source + ": layout depth exceeds cap " +
                    ManifestCatalog.MaxDepth);
                return o;
            }
            o.Id = Str(el, "id", errors, source);
            o.Type = Str(el, "type", errors, source);
            if (!IdRe.IsMatch(o.Id))
                errors.Add(source + ": bad object id \"" + o.Id + "\"");
            else if (!ids.Add(o.Id))
                errors.Add(source + ": duplicate object id " + o.Id);
            if (!ManifestCatalog.ObjectTypes.Contains(o.Type))
            {
                errors.Add(source + ": object " + o.Id +
                    " has unknown type \"" + o.Type + "\"");
                return o;
            }
            RejectUnknown(el, errors, source + " object " + o.Id,
                ObjectKeys[o.Type].ToArray());

            o.Label = Str(el, "label", errors, source);
            o.Text = Str(el, "text", errors, source,
                ManifestCatalog.MaxText);
            o.Role = Str(el, "role", errors, source);
            if (o.Role != "" && o.Role != "heading" &&
                o.Role != "muted" && o.Role != "body")
                errors.Add(source + ": object " + o.Id +
                    " bad role \"" + o.Role + "\"");
            o.Orientation = Str(el, "orientation", errors, source);
            if (o.Type == "stack" && o.Orientation != "row" &&
                o.Orientation != "column")
                errors.Add(source + ": stack " + o.Id +
                    " orientation must be row|column");
            o.Spacing = Num(el, "spacing", 0, errors, source);
            if (o.Spacing < 0 || o.Spacing > 64)
                errors.Add(source + ": object " + o.Id +
                    " spacing out of range 0-64");
            o.Grow = Bool(el, "grow", false, errors, source);
            o.Multiline = Bool(el, "multiline", false, errors, source);
            o.MinLines = (int)Num(el, "minLines", 0, errors, source);
            o.MaxLines = (int)Num(el, "maxLines", 0, errors, source);
            if (o.MinLines < 0 || o.MinLines > 20 ||
                o.MaxLines < 0 || o.MaxLines > 20 ||
                (o.MinLines > 0 && o.MaxLines > 0 &&
                 o.MaxLines < o.MinLines))
                errors.Add(source + ": field " + o.Id +
                    " minLines/maxLines out of range");
            o.Primary = Bool(el, "primary", false, errors, source);
            o.Checked = Bool(el, "checked", false, errors, source);
            o.Placeholder = Str(el, "placeholder", errors, source);
            o.Tooltip = Str(el, "tooltip", errors, source);
            o.Min = Num(el, "min", 0, errors, source);
            o.Max = Num(el, "max", 1, errors, source);
            o.Step = Num(el, "step", 0, errors, source);
            o.Value = Num(el, "value", 0, errors, source);
            if (o.Type == "slider" && o.Max <= o.Min)
                errors.Add(source + ": slider " + o.Id + " max <= min");

            o.OnClick = Str(el, "onClick", errors, source);
            o.OnSubmit = Str(el, "onSubmit", errors, source);
            o.Bind = Str(el, "bind", errors, source);
            o.VisibleWhen = Str(el, "visibleWhen", errors, source);
            o.EnabledWhen = Str(el, "enabledWhen", errors, source);
            foreach (var c in new[]
                     { o.OnClick, o.OnSubmit, o.Bind,
                       o.VisibleWhen, o.EnabledWhen })
                if (c != "") couplings++;
            if (o.Bind != "" &&
                !ManifestCatalog.StatePaths.Contains(o.Bind))
                errors.Add(source + ": object " + o.Id +
                    " binds unknown state path \"" + o.Bind + "\"");
            foreach (var (path, kind) in new[]
                     { (o.VisibleWhen, "visibleWhen"),
                       (o.EnabledWhen, "enabledWhen") })
                if (path != "" &&
                    !ManifestCatalog.BooleanPaths.Contains(path))
                    errors.Add(source + ": object " + o.Id + " " + kind +
                        " must name a boolean state path, got \"" +
                        path + "\"");
            if ((o.Type == "button" || o.Type == "toggle") &&
                o.Label.Trim() == "")
                errors.Add(source + ": object " + o.Id + " needs a label");

            if (el.TryGetProperty("children", out var children))
            {
                if (o.Type != "stack")
                    errors.Add(source + ": object " + o.Id +
                        " (" + o.Type + ") cannot have children");
                else if (children.ValueKind != JsonValueKind.Array)
                    errors.Add(source + ": stack " + o.Id +
                        " children must be an array");
                else
                {
                    if (children.GetArrayLength() >
                        ManifestCatalog.MaxChildren)
                        errors.Add(source + ": stack " + o.Id +
                            " child count exceeds cap " +
                            ManifestCatalog.MaxChildren);
                    foreach (var child in children.EnumerateArray())
                    {
                        if (child.ValueKind != JsonValueKind.Object)
                        {
                            errors.Add(source + ": stack " + o.Id +
                                " child must be an object");
                            continue;
                        }
                        o.Children.Add(ParseObject(child, depth + 1,
                            ids, ref objects, ref couplings,
                            errors, source));
                    }
                }
            }
            return o;
        }

        private static void RejectUnknown(JsonElement el,
            List<string> errors, string where, params string[] allowed)
        {
            var set = new HashSet<string>(allowed);
            foreach (var prop in el.EnumerateObject())
                if (!set.Contains(prop.Name))
                    errors.Add(where + ": unknown key \"" + prop.Name +
                        "\" (manifests are data; no script, no " +
                        "extra surface)");
        }

        private static string Str(JsonElement el, string key,
            List<string> errors, string source,
            int max = ManifestCatalog.MaxString)
        {
            if (!el.TryGetProperty(key, out var v)) return "";
            if (v.ValueKind != JsonValueKind.String)
            {
                errors.Add(source + ": \"" + key + "\" must be a string");
                return "";
            }
            var s = v.GetString() ?? "";
            if (s.Length > max)
                errors.Add(source + ": \"" + key + "\" exceeds " +
                    max + " chars");
            return s;
        }

        private static bool Bool(JsonElement el, string key,
            bool fallback, List<string> errors, string source)
        {
            if (!el.TryGetProperty(key, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            errors.Add(source + ": \"" + key + "\" must be a boolean");
            return fallback;
        }

        private static double Num(JsonElement el, string key,
            double fallback, List<string> errors, string source)
        {
            if (!el.TryGetProperty(key, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number &&
                v.TryGetDouble(out var n) &&
                !double.IsNaN(n) && !double.IsInfinity(n))
                return n;
            errors.Add(source + ": \"" + key + "\" must be a number");
            return fallback;
        }
    }

    // per-object ui state, keyed module + object id, surviving
    // hot reloads. same id = same object, state carries; a
    // renamed id is a new object and starts fresh -- the
    // renderer does not guess.
    public sealed class ManifestObjectState
    {
        public string Text { get; set; } = "";
        public bool Checked { get; set; }
        public double Number { get; set; }
        public double Scroll { get; set; }
        public int SelectionStart { get; set; }
        public int SelectionLength { get; set; }
        public bool Focused { get; set; }
    }

    public sealed class ManifestStateStore
    {
        private readonly Dictionary<string, ManifestObjectState> _map =
            new Dictionary<string, ManifestObjectState>(
                StringComparer.OrdinalIgnoreCase);

        private static string Key(string module, string objectId) =>
            module + "/" + objectId;

        public ManifestObjectState? Get(string module, string objectId) =>
            _map.TryGetValue(Key(module, objectId), out var s) ? s : null;

        public void Put(string module, string objectId,
            ManifestObjectState state) =>
            _map[Key(module, objectId)] = state;

        public int Count => _map.Count;
    }

    // one manifest slot: current (last good) + atomic swap.
    // a failed load records the error and changes nothing --
    // surface, commands, and state all stay on last good.
    public sealed class ManifestSlot
    {
        public InterfaceManifest Current { get; private set; }
        public string LastError { get; private set; } = "";
        public int Generation { get; private set; }
        public ManifestStateStore State { get; } =
            new ManifestStateStore();

        public ManifestSlot(InterfaceManifest initial)
        {
            Current = initial;
            Generation = 1;
        }

        public ManifestLoadResult TrySwap(string json, string source,
            IReadOnlyCollection<string> allowedActions,
            IReadOnlyCollection<string>? reservedCommandIds = null)
        {
            var result = ManifestParser.Parse(json, source,
                allowedActions, reservedCommandIds);
            if (!result.Ok || result.Manifest == null)
            {
                LastError = string.Join("\n", result.Errors);
                return result;
            }
            // identity pin: a slot reloads its own surface; a
            // file that suddenly declares another module/surface
            // is an error, not a silent surface replacement.
            if (!string.Equals(result.Manifest.Module, Current.Module,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(result.Manifest.SurfaceId,
                    Current.SurfaceId, StringComparison.OrdinalIgnoreCase))
            {
                result.Errors.Add(source + ": declares " +
                    result.Manifest.SurfaceId + " but this slot is " +
                    Current.SurfaceId + "; keeping last good");
                result.Manifest = null;
                LastError = string.Join("\n", result.Errors);
                return result;
            }
            Current = result.Manifest;
            LastError = "";
            Generation++;
            return result;
        }
    }

    // shipped manifests, embedded so the app always has a
    // last-good even if the bundled file beside the exe is
    // missing; the file on disk (or ini override dir) is what
    // the watcher hot-reloads.
    public static class BundledManifests
    {
        public const string PromptFile = "hub-prompt.manifest.json";

        public static string PromptJson()
        {
            var asm = typeof(BundledManifests).Assembly;
            using var stream = asm.GetManifestResourceStream(
                "Laplaya.Core.manifests." + PromptFile);
            if (stream == null)
                throw new InvalidOperationException(
                    "embedded manifest missing: " + PromptFile);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
    }
}
