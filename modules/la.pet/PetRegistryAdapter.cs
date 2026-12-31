using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CasuDeck.LaPet
{
    // desktop adapter over the shared pet behaviour
    // registry (oz dec 21 2026; themes PET-REGISTRY.md
    // is the contract, pet-registry.json there is the
    // source of truth). pet-registry.json beside this
    // file is a byte-identical vendored copy, embedded
    // in the module assembly: sync discipline is
    // registry changes land in themes first, then the
    // copy here is re-vendored (cp, never hand-edit)
    // and this module republishes on its channel.
    // module-local on purpose, cat-perch precedent:
    // core PetBehavior stays the runtime shape and
    // core PetBehaviors.All stays the compiled-in
    // fallback list, so no core/contracts/shell change
    // and the deck snapshot does not bump. at module
    // init ApplyToRegistry() overwrites the core entries'
    // fields from the registry, so every existing
    // consumer (core sampling, palette preview
    // commands, options probability editor) reads
    // registry values without knowing the registry
    // exists. cat-perch + examine-content have no core
    // entry; their Behavior objects come straight
    // from here (PetPerch/PetExamine), no hand copy.
    // generation swap: the new generation re-applies
    // its own vendored values over the shared core
    // objects; unload leaves the last applied values,
    // which the bundled fallback then re-applies.
    //
    // translation rules (PET-REGISTRY.md desktop
    // adapter):
    // - kind "cat" + cat field -> desktop kind via
    //   CatKinds (inspect->cat-curious, tail->
    //   cat-flick, sleep->cat-curl, perch->cat-perch).
    // - invented "tacitus"|"desktop" -> Invented true;
    //   absent -> false. unknown value refuses.
    // - durMinMs/durMaxMs -> DurMinMs/DurMaxMs, so
    //   core DurRange reads the long settled ranges
    //   (nap/loaf/sleep-curl/perch/examine) from data;
    //   its hardcoded switch is now unreachable for
    //   those ids and goes with the next core change.
    // - movement: registry declares approach-toy on
    //   toy-fling/hub-toy-showoff/toy-catch and dart
    //   on scroll-follow (web declarations). desktop
    //   toy/scroll geometry owns those, so movement
    //   is ignored (-> stay) for toy/toy-catch/scroll
    //   kinds -- declaration is information, not a
    //   behaviour change. toy-carry/cat-knock keep
    //   approach-toy (core already moved that way).
    // - triggers/minClicks are desktop's own tuning
    //   already; IgnoreMinClicks doctrine unchanged.
    // - platforms: desktop runs all 60; an act
    //   without "desktop" is filtered out, never
    //   faked. desktop-only acts carry platformNote
    //   upstream for the web side.
    // - viz duration_min/max params and zoomies/
    //   perch/examine params stay adapter-local
    //   (PetVizDurations etc) until a second consumer
    //   needs them in the registry.
    public static class PetRegistryAdapter
    {
        public const string ResourceName =
            "CasuDeck.LaPet.pet-registry.json";

        private static readonly Dictionary<string,
            string> CatKinds = new()
            {
                ["rub"] = "cat-rub",
                ["poke"] = "cat-poke",
                ["inspect"] = "cat-curious",
                ["knead"] = "cat-knead",
                ["loaf"] = "cat-loaf",
                ["stretch"] = "cat-stretch",
                ["tail"] = "cat-flick",
                ["zoomies"] = "cat-zoomies",
                ["stare"] = "cat-stare",
                ["knock"] = "cat-knock",
                ["sleep"] = "cat-curl",
                ["bat"] = "cat-bat",
                ["ear"] = "cat-ear",
                ["perch"] = "cat-perch",
                ["wrap"] = "cat-wrap",
                ["fall"] = "cat-fall",
                ["climb"] = "cat-climb",
                ["pounce"] = "cat-pounce",
                ["hide-peek"] = "cat-hide-peek",
                ["mirror"] = "cat-mirror",
                ["chase-tail"] = "cat-chase-tail",
                ["bonk"] = "cat-bonk",
            };

        // movement values desktop geometry implements;
        // anything else in the registry is a sync
        // error, refused loudly instead of silently
        // becoming stay
        private static readonly HashSet<string>
            KnownMovements = new()
            {
                PetMovement.Stay,
                PetMovement.ArcCursor,
                PetMovement.PounceCursor,
                PetMovement.ApproachRetreatCursor,
                PetMovement.ApproachCursor,
                PetMovement.ApproachToy,
                PetMovement.ApproachHome,
                PetMovement.Dart,
                PetMovement.ArcRelative,
                PetMovement.Wrap,
            };

        private static readonly Lazy<Parsed> _parsed =
            new(() => Parse(ReadEmbedded()));

        private sealed class Parsed
        {
            public List<PetBehavior> Acts = new();
            public List<PetChainDef> Chains = new();
            public List<PetEmojiEntry> Emoji = new();
            public Dictionary<string, string> Aliases =
                new();
            public string Sha256 = "";
        }

        // every desktop act, registry order
        public static IReadOnlyList<PetBehavior> All =>
            _parsed.Value.Acts;

        public static IReadOnlyDictionary<string,
            string> Aliases => _parsed.Value.Aliases;

        // behaviour chains (parametric slice 2):
        // registry "chains" section; desktop-only
        // for now, web ignores the section (named
        // gap in themes PET-REGISTRY.md)
        public static IReadOnlyList<PetChainDef>
            Chains => _parsed.Value.Chains;

        public static PetChainDef? ChainById(
            string id) =>
            Chains.FirstOrDefault(c => c.Id == id);

        // emoji registry (slice 6 part 1): data
        // entries for emoji-form; renderability is
        // probed against the host font at runtime
        // (PetEmojiBitmap), never assumed here
        public static IReadOnlyList<PetEmojiEntry>
            EmojiEntries => _parsed.Value.Emoji;

        // vendored-copy identity for diagnostics/log:
        // compare against themes pet-registry.json
        // sha256 to prove sync
        public static string SourceSha256 =>
            _parsed.Value.Sha256;

        public static PetBehavior? ById(string id) =>
            All.FirstOrDefault(b => b.Id == id);

        // legacy web ids resolve through aliases, not
        // as acts (registry contract)
        public static PetBehavior? Resolve(string id)
        {
            var hit = ById(id);
            if (hit != null) return hit;
            return Aliases.TryGetValue(id, out var real)
                ? ById(real)
                : null;
        }

        private static string ReadEmbedded()
        {
            var asm = typeof(PetRegistryAdapter)
                .Assembly;
            using var stream = asm
                .GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException(
                    "pet registry resource missing: " +
                    ResourceName + " (vendored " +
                    "pet-registry.json not embedded)");
            using var reader = new StreamReader(
                stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        // parse + translate. throws on any shape the
        // adapter does not understand: a drifted or
        // half-synced registry must fail the module
        // load loudly (host keeps last-good generation)
        // rather than run a silently wrong pet.
        public static IReadOnlyList<PetBehavior>
            ParseActs(string json) => Parse(json).Acts;

        private static Parsed Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var form = root.GetProperty("form")
                .GetInt32();
            if (form != 1)
                throw new InvalidOperationException(
                    "pet registry form " + form +
                    " unsupported (adapter speaks 1)");
            // hash the LF-normalized text: a windows
            // checkout may carry CRLF, and the sync
            // identity must match themes either way
            var parsed = new Parsed
            {
                Sha256 = Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8
                        .GetBytes(json.Replace(
                            "\r\n", "\n"))))
                    .ToLowerInvariant(),
            };
            if (root.TryGetProperty("aliases",
                    out var aliases))
                foreach (var a in aliases
                    .EnumerateObject())
                    parsed.Aliases[a.Name] =
                        a.Value.GetString() ?? "";
            if (root.TryGetProperty("emoji",
                    out var emojiSection) &&
                emojiSection.TryGetProperty(
                    "entries", out var emojiArr))
            {
                foreach (var ee in emojiArr
                    .EnumerateArray())
                {
                    var hex = Str(ee, "codepoint");
                    if (!int.TryParse(hex,
                            System.Globalization
                                .NumberStyles.HexNumber,
                            System.Globalization
                                .CultureInfo
                                .InvariantCulture,
                            out var cp))
                        throw new
                            InvalidOperationException(
                            "pet emoji codepoint '" +
                            hex + "' is not hex");
                    parsed.Emoji.Add(new PetEmojiEntry
                    {
                        Codepoint = cp,
                        Category = Str(ee, "category"),
                        Weight = ee.TryGetProperty(
                                "weight", out var ew)
                            ? ew.GetDouble() : 0,
                        Exclusions = Strings(ee,
                            "exclusions").ToArray(),
                    });
                }
                PetEmojiRegistry.Validate(
                    parsed.Emoji);
                _emojiCount = parsed.Emoji.Count;
            }
            var seen = new HashSet<string>();
            foreach (var act in root
                .GetProperty("acts").EnumerateArray())
            {
                var platforms = Strings(act,
                    "platforms");
                if (!platforms.Contains("desktop"))
                    continue;
                var b = Translate(act);
                if (!seen.Add(b.Id))
                    throw new InvalidOperationException(
                        "pet registry duplicate act " +
                        b.Id);
                parsed.Acts.Add(b);
            }
            if (parsed.Acts.Count == 0)
                throw new InvalidOperationException(
                    "pet registry has no desktop acts");
            if (root.TryGetProperty("chains",
                    out var chainArr))
            {
                var chainSeen = new HashSet<string>();
                foreach (var ce in chainArr
                    .EnumerateArray())
                {
                    var platforms = Strings(ce,
                        "platforms");
                    if (platforms.Count > 0 &&
                        !platforms.Contains("desktop"))
                        continue;
                    var def = TranslateChain(ce);
                    if (!chainSeen.Add(def.Id))
                        throw new
                            InvalidOperationException(
                            "pet registry duplicate " +
                            "chain " + def.Id);
                    if (parsed.Acts.Any(a =>
                            a.Id == def.Id))
                        throw new
                            InvalidOperationException(
                            "pet registry chain " +
                            def.Id + " collides " +
                            "with an act id");
                    PetChains.Validate(def, id =>
                        parsed.Acts.FirstOrDefault(
                            a => a.Id == id));
                    parsed.Chains.Add(def);
                }
            }
            return parsed;
        }

        private static PetBehavior Translate(
            JsonElement act)
        {
            var id = Str(act, "id");
            var kind = Str(act, "kind");
            if (kind == "cat")
            {
                var cat = Str(act, "cat");
                if (!CatKinds.TryGetValue(cat,
                        out var mapped))
                    throw new InvalidOperationException(
                        "pet registry act " + id +
                        ": unknown cat '" + cat + "'");
                kind = mapped;
            }
            var invented = act.TryGetProperty(
                    "invented", out var inv)
                ? inv.GetString()
                : null;
            if (invented is not (null or "tacitus"
                    or "desktop"))
                throw new InvalidOperationException(
                    "pet registry act " + id +
                    ": unknown invented '" + invented +
                    "'");
            var movement = Str(act, "movement",
                PetMovement.Stay);
            if (!KnownMovements.Contains(movement))
                throw new InvalidOperationException(
                    "pet registry act " + id +
                    ": unknown movement '" + movement +
                    "'");
            // web movement declarations desktop
            // geometry owns (see header): ignore for
            // toy/scroll kinds, keep everywhere else
            if (kind is "toy" or "toy-catch" or
                    "scroll")
                movement = PetMovement.Stay;
            // edge preference (slice 3): declared
            // bias for the edge-resolution roll;
            // absent = balanced, unknown refuses
            var edgePref = Str(act,
                "edgePreference");
            if (edgePref != "" &&
                !PetEdgeRoll.Known(edgePref))
                throw new InvalidOperationException(
                    "pet registry act " + id +
                    ": unknown edgePreference '" +
                    edgePref + "'");
            var affinity = new Dictionary<string,
                double>();
            if (act.TryGetProperty("affinity",
                    out var aff))
                foreach (var kv in aff
                    .EnumerateObject())
                    affinity[kv.Name] =
                        kv.Value.GetDouble();
            // declared params (parametric slice
            // 1; choice/emoji slice 6): validated by
            // core, unknown kind/key or bad range
            // refuses load
            var parms = ParseParams(act,
                _emojiCount);
            var durMin = Int(act, "durMinMs");
            var durMax = Int(act, "durMaxMs");
            if ((durMin > 0) != (durMax > 0) ||
                durMax < durMin)
                throw new InvalidOperationException(
                    "pet registry act " + id +
                    ": bad dur range " + durMin +
                    "-" + durMax);
            var behavior = new PetBehavior
            {
                Id = id,
                Kind = kind,
                Glyph = Str(act, "glyph"),
                Shape = Str(act, "shape"),
                Pages = Strings(act, "pages")
                    .ToArray(),
                Triggers = Strings(act, "triggers")
                    .ToArray(),
                MinClicks = Int(act, "minClicks"),
                Weight = act.GetProperty("weight")
                    .GetDouble(),
                CooldownMs = Int(act, "cooldownMs"),
                DurMs = Int(act, "durMs"),
                DurMinMs = durMin,
                DurMaxMs = durMax,
                Affinity = affinity,
                OutOfCage = act.TryGetProperty(
                        "outOfCage", out var ooc) &&
                    ooc.ValueKind ==
                        JsonValueKind.True,
                Invented = invented != null,
                Form = Str(act, "form", PetForms.Any),
                Movement = movement,
                Params = parms,
                EdgePreference = edgePref,
            };
            PetActParams.ValidateSpecs(behavior);
            return behavior;
        }

        // emoji entry count of the parse in flight
        // (editor slider range for emoji params);
        // set before acts translate, read by
        // ParseParams. parse is single-threaded
        // behind the Lazy.
        private static int _emojiCount;

        private static PetParamSpec[] ParseParams(
            JsonElement el, int emojiCount = 0)
        {
            var parms = new List<PetParamSpec>();
            if (el.TryGetProperty("params",
                    out var paramArr))
                foreach (var pe in paramArr
                    .EnumerateArray())
                {
                    var spec = new PetParamSpec
                    {
                        Key = Str(pe, "key"),
                        Kind = Str(pe, "kind",
                            "number"),
                        Min = Dbl(pe, "min"),
                        Max = Dbl(pe, "max"),
                        Default = Dbl(pe, "default"),
                        SampleMin = pe.TryGetProperty(
                                "sampleMin", out var smin)
                            ? smin.GetDouble()
                            : double.NaN,
                        SampleMax = pe.TryGetProperty(
                                "sampleMax", out var smax)
                            ? smax.GetDouble()
                            : double.NaN,
                        SampleRule = Str(pe, "sample",
                            "weighted"),
                    };
                    if (pe.TryGetProperty("options",
                            out var optArr))
                        spec.Options = optArr
                            .EnumerateArray()
                            .Select(oe =>
                                new PetParamOption
                                {
                                    Value = Str(oe,
                                        "value"),
                                    Weight = oe
                                        .TryGetProperty(
                                            "weight",
                                            out var ow)
                                        ? ow.GetDouble()
                                        : 0,
                                }).ToArray();
                    if (pe.TryGetProperty("default",
                            out var def) &&
                        def.ValueKind ==
                            JsonValueKind.String)
                        spec.DefaultText =
                            def.GetString() ?? "";
                    // editor slider shape for string
                    // params: choice = option index
                    // (weighted choices get a sampled
                    // sentinel at 0 in the editor,
                    // handled there), emoji = 0
                    // sampled, 1..n pin by registry
                    // order
                    if (spec.Kind == "choice")
                    {
                        spec.Min = 0;
                        spec.Max = Math.Max(0,
                            spec.Options.Length - 1);
                        var di = Array.FindIndex(
                            spec.Options, o =>
                                o.Value ==
                                spec.DefaultText);
                        spec.Default = di >= 0 ? di : 0;
                    }
                    else if (spec.Kind == "emoji")
                    {
                        spec.Min = 0;
                        spec.Max = emojiCount;
                        spec.Default = 0;
                    }
                    parms.Add(spec);
                }
            return parms.ToArray();
        }

        private static PetChainDef TranslateChain(
            JsonElement ce)
        {
            var affinity = new Dictionary<string,
                double>();
            if (ce.TryGetProperty("affinity",
                    out var aff))
                foreach (var kv in aff
                    .EnumerateObject())
                    affinity[kv.Name] =
                        kv.Value.GetDouble();
            var def = new PetChainDef
            {
                Id = Str(ce, "id"),
                Weight = ce.TryGetProperty("weight",
                        out var w)
                    ? w.GetDouble() : 0,
                CooldownMs = Int(ce, "cooldownMs"),
                Triggers = Strings(ce, "triggers")
                    .ToArray(),
                Affinity = affinity,
                Form = Str(ce, "form", PetForms.Cat),
                Params = ParseParams(ce),
                LoopFrom = ce.TryGetProperty(
                        "loopFrom", out var lf)
                    ? lf.GetInt32() : -1,
                LoopCountParam = Str(ce,
                    "loopCountParam"),
                LoopCountOffset = Int(ce,
                    "loopCountOffset"),
            };
            if (def.Triggers.Length == 0)
                def.Triggers = new[] { "idle" };
            if (ce.TryGetProperty("steps",
                    out var steps))
                foreach (var se in steps
                    .EnumerateArray())
                {
                    var step = new PetChainStep
                    {
                        ActId = Str(se, "act"),
                        Wait = Str(se, "wait",
                            "act-complete"),
                        WaitMs = Int(se, "waitMs"),
                        TimeoutMs = Int(se,
                            "timeoutMs"),
                        Travel = Str(se, "travel"),
                    };
                    if (se.TryGetProperty("params",
                            out var sp))
                        foreach (var kv in sp
                            .EnumerateObject())
                        {
                            // range [min,max] or a
                            // fixed number
                            if (kv.Value.ValueKind ==
                                JsonValueKind.Array)
                            {
                                var arr = kv.Value
                                    .EnumerateArray()
                                    .Select(v =>
                                        v.GetDouble())
                                    .ToArray();
                                if (arr.Length != 2)
                                    throw new
                                        InvalidOperationException(
                                        "pet chain " +
                                        def.Id +
                                        " step param " +
                                        kv.Name +
                                        " range must " +
                                        "be [min,max]");
                                step.Params[kv.Name] =
                                    new
                                    PetChainParamRange
                                    {
                                        Min = arr[0],
                                        Max = arr[1],
                                    };
                            }
                            else
                            {
                                var v = kv.Value
                                    .GetDouble();
                                step.Params[kv.Name] =
                                    new
                                    PetChainParamRange
                                    { Min = v, Max = v };
                            }
                        }
                    if (se.TryGetProperty("strings",
                            out var ss))
                        foreach (var kv in ss
                            .EnumerateObject())
                            step.StringParams[kv.Name] =
                                kv.Value.GetString()
                                ?? "";
                    def.Steps.Add(step);
                }
            return def;
        }

        private static string Str(JsonElement el,
            string name, string fallback = "") =>
            el.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? fallback
                : fallback;

        private static double Dbl(JsonElement el,
            string name) =>
            el.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.Number
                ? v.GetDouble()
                : 0;

        private static int Int(JsonElement el,
            string name) =>
            el.TryGetProperty(name, out var v)
                ? v.GetInt32()
                : 0;

        private static List<string> Strings(
            JsonElement el, string name)
        {
            var list = new List<string>();
            if (el.TryGetProperty(name, out var v) &&
                v.ValueKind == JsonValueKind.Array)
                foreach (var item in v
                    .EnumerateArray())
                    if (item.GetString() is { } s)
                        list.Add(s);
            return list;
        }

        private static bool _applied;

        // overwrite core entries from the registry
        // (see header). idempotent; returns a log
        // line naming act count + vendored hash +
        // any core act the registry does not know
        // (drift the other way: core grew an act the
        // registry has not absorbed -- it keeps its
        // compiled-in values and is named, not hidden)
        public static string ApplyToRegistry()
        {
            var byId = All.ToDictionary(b => b.Id);
            var unknown = new List<string>();
            foreach (var core in PetBehaviors.All)
            {
                if (!byId.TryGetValue(core.Id,
                        out var reg))
                {
                    unknown.Add(core.Id);
                    continue;
                }
                core.Kind = reg.Kind;
                core.Glyph = reg.Glyph;
                core.Shape = reg.Shape;
                core.Pages = reg.Pages;
                core.Triggers = reg.Triggers;
                core.MinClicks = reg.MinClicks;
                core.Weight = reg.Weight;
                core.CooldownMs = reg.CooldownMs;
                core.DurMs = reg.DurMs;
                core.DurMinMs = reg.DurMinMs;
                core.DurMaxMs = reg.DurMaxMs;
                core.Affinity = reg.Affinity;
                core.OutOfCage = reg.OutOfCage;
                core.Invented = reg.Invented;
                core.Form = reg.Form;
                core.Movement = reg.Movement;
                core.Params = reg.Params;
                core.EdgePreference =
                    reg.EdgePreference;
            }
            _applied = true;
            return "la.pet registry adapter: " +
                All.Count + " desktop acts from " +
                "vendored pet-registry.json sha256 " +
                SourceSha256.Substring(0, 12) +
                (unknown.Count > 0
                    ? "; core acts not in registry " +
                      "(compiled-in values kept): " +
                      string.Join(",", unknown)
                    : "; core fully covered");
        }

        public static bool AppliedToCore => _applied;
    }
}
