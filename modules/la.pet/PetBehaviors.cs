using System;
using System.Collections.Generic;
using System.Linq;

namespace CasuDeck.LaPet
{
    // living behaviours registry, ported as data from
    // web pet.js BEHAVIORS (38 web entries, oz dec 18
    // 2026; +13 desktop-invented toy-carry/toy-catch
    // + 11 cat acts dec 19):
    // click progression, idle autonomy, chase /
    // scroll easter eggs, glyph forms + cloud shapes,
    // per-page entries, out-of-cage set. desktop maps
    // pages[] to per-app scopes in a later slice
    // (docs/la-pet.md); sampling rules are identical.
    public sealed class PetBehavior
    {
        public string Id = "";
        public string Kind = "";
        public string Glyph = "";
        public string Shape = "";
        public string[] Pages = Array.Empty<string>();
        public string[] Triggers = Array.Empty<string>();
        public int MinClicks;
        public double Weight;
        public int CooldownMs;
        public int DurMs;
        // ranged duration (oz dec 20 01:42 cst):
        // sampled min-max per instance; 0 = derive
        // 0.7-1.4x DurMs. loaf/sleep long ranges.
        public int DurMinMs;
        public int DurMaxMs;
        public Dictionary<string, double> Affinity =
            new();
        public bool OutOfCage;
        public bool Invented;
        // form affinity + movement component (oz
        // dec 19 16:35 cst, PetForms.cs): form =
        // any|cat|viz, movement = PetMovement id.
        public string Form = PetForms.Any;
        public string Movement = PetMovement.Stay;
        // declared parameters (oz dec 27 2026,
        // parametric slice 1): empty for most
        // acts; instance values ride
        // PetActInstance.Params
        public PetParamSpec[] Params =
            Array.Empty<PetParamSpec>();
        // edge preference (oz dec 28 slice 3):
        // "" = balanced; "wrap" / "parkour" bias
        // the edge-resolution roll, never zero an
        // outcome (whim floor, PetEdgeRoll).
        // registry edgePreference, adapter-filled.
        public string EdgePreference = "";
    }

    public sealed class PetSampleContext
    {
        public string Trigger = "";
        public int Clicks;
        public string Page = "";
        public bool OutOfCage;
        public BatteryParams? Batt;
        public IReadOnlyDictionary<string, long> LastRun =
            new Dictionary<string, long>();
        public long NowMs;
        public string Exclude = "";
        public IReadOnlyCollection<string> Disabled =
            Array.Empty<string>();
        public IReadOnlyDictionary<string, double> Weights =
            new Dictionary<string, double>();
        public IReadOnlyCollection<string> AlsoInclude =
            Array.Empty<string>();
        // desktop divergence (oz dec 19 14:01 cst:
        // "click gating serves a different purpose on
        // the desktop version"): idle/wander/autonomous
        // pools ignore minClicks entirely -- a resident
        // companion's autonomous behaviour is not
        // starved behind click counts. click-triggered
        // pool keeps the ladder. purpose detail pending
        // oz; do not invent doctrine for it.
        public bool IgnoreMinClicks;
        // current body form (PetForms): form-
        // matching acts sample heavier (oz dec 19)
        public string Form = PetForms.Cloud;
    }

    public static class PetBehaviors
    {
        private static PetBehavior B(string id, string kind,
            string[] triggers, int minClicks, double weight,
            int cooldown, int dur,
            Dictionary<string, double> affinity,
            string glyph = "", string shape = "",
            string[]? pages = null, bool outOfCage = false,
            bool invented = false,
            string form = PetForms.Any,
            string movement = PetMovement.Stay,
            PetParamSpec[]? parms = null,
            string edge = "") => new()
            {
                Id = id,
                Kind = kind,
                Triggers = triggers,
                MinClicks = minClicks,
                Weight = weight,
                CooldownMs = cooldown,
                DurMs = dur,
                Affinity = affinity,
                Glyph = glyph,
                Shape = shape,
                Pages = pages ?? Array.Empty<string>(),
                OutOfCage = outOfCage,
                Invented = invented,
                Form = form,
                Movement = movement,
                Params = parms ??
                    Array.Empty<PetParamSpec>(),
                EdgePreference = edge,
            };

        public static readonly IReadOnlyList<PetBehavior>
            All = new List<PetBehavior>
        {
            B("flinch", "flinch", new[] { "click" }, 0, 3, 0, 500, new Dictionary<string, double>(), glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false),
            B("hop-burst", "hop", new[] { "click", "idle", "page" }, 3, 2, 20000, 1400, new Dictionary<string, double> { ["hop"] = 3, ["energy"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false),
            B("scatter", "scatter", new[] { "click" }, 5, 1, 45000, 1500, new Dictionary<string, double> { ["agitation"] = 2, ["glitch"] = 2 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false),
            B("glyph-heart", "glyph", new[] { "click", "idle" }, 8, 1.4, 60000, 2600, new Dictionary<string, double> { ["calm"] = 2, ["sparkle"] = 1 }, glyph: "♥", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false, parms: new[] { new PetParamSpec { Key = "target", Kind = "choice", SampleRule = "default", DefaultText = "♥", Options = new[] { new PetParamOption { Value = "♥", Weight = 3 },new PetParamOption { Value = "★", Weight = 2 },new PetParamOption { Value = "♪", Weight = 2 },new PetParamOption { Value = "☾", Weight = 1 },new PetParamOption { Value = "✿", Weight = 1 },new PetParamOption { Value = "⚡", Weight = 1 },new PetParamOption { Value = "o", Weight = 1 },new PetParamOption { Value = "z", Weight = 1 } } } }),
            B("glyph-star", "glyph", new[] { "click", "idle" }, 8, 1.4, 60000, 2600, new Dictionary<string, double> { ["sparkle"] = 3 }, glyph: "★", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false, parms: new[] { new PetParamSpec { Key = "target", Kind = "choice", SampleRule = "default", DefaultText = "★", Options = new[] { new PetParamOption { Value = "♥", Weight = 3 },new PetParamOption { Value = "★", Weight = 2 },new PetParamOption { Value = "♪", Weight = 2 },new PetParamOption { Value = "☾", Weight = 1 },new PetParamOption { Value = "✿", Weight = 1 },new PetParamOption { Value = "⚡", Weight = 1 },new PetParamOption { Value = "o", Weight = 1 },new PetParamOption { Value = "z", Weight = 1 } } } }),
            B("glyph-note", "glyph", new[] { "click", "idle", "page" }, 13, 1.2, 60000, 2600, new Dictionary<string, double> { ["energy"] = 1, ["sparkle"] = 1 }, glyph: "♪", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false, parms: new[] { new PetParamSpec { Key = "target", Kind = "choice", SampleRule = "default", DefaultText = "♪", Options = new[] { new PetParamOption { Value = "♥", Weight = 3 },new PetParamOption { Value = "★", Weight = 2 },new PetParamOption { Value = "♪", Weight = 2 },new PetParamOption { Value = "☾", Weight = 1 },new PetParamOption { Value = "✿", Weight = 1 },new PetParamOption { Value = "⚡", Weight = 1 },new PetParamOption { Value = "o", Weight = 1 },new PetParamOption { Value = "z", Weight = 1 } } } }),
            B("shape-heart", "shape", new[] { "click", "idle" }, 13, 1.2, 90000, 3400, new Dictionary<string, double> { ["calm"] = 2 }, glyph: "", shape: "heart", pages: Array.Empty<string>(), outOfCage: false, invented: false, parms: new[] { new PetParamSpec { Key = "target", Kind = "choice", SampleRule = "default", DefaultText = "heart", Options = new[] { new PetParamOption { Value = "heart", Weight = 3 },new PetParamOption { Value = "star", Weight = 2 },new PetParamOption { Value = "moon", Weight = 2 },new PetParamOption { Value = "spiral", Weight = 1 } } } }),
            B("shape-star", "shape", new[] { "click", "idle" }, 13, 1.2, 90000, 3400, new Dictionary<string, double> { ["sparkle"] = 2, ["energy"] = 1 }, glyph: "", shape: "star", pages: Array.Empty<string>(), outOfCage: false, invented: false, parms: new[] { new PetParamSpec { Key = "target", Kind = "choice", SampleRule = "default", DefaultText = "star", Options = new[] { new PetParamOption { Value = "heart", Weight = 3 },new PetParamOption { Value = "star", Weight = 2 },new PetParamOption { Value = "moon", Weight = 2 },new PetParamOption { Value = "spiral", Weight = 1 } } } }),
            B("shape-moon", "shape", new[] { "idle" }, 0, 1, 120000, 3800, new Dictionary<string, double> { ["droop"] = 2, ["calm"] = 1 }, glyph: "", shape: "moon", pages: Array.Empty<string>(), outOfCage: false, invented: false, parms: new[] { new PetParamSpec { Key = "target", Kind = "choice", SampleRule = "default", DefaultText = "moon", Options = new[] { new PetParamOption { Value = "heart", Weight = 3 },new PetParamOption { Value = "star", Weight = 2 },new PetParamOption { Value = "moon", Weight = 2 },new PetParamOption { Value = "spiral", Weight = 1 } } } }),
            B("shape-spiral", "shape", new[] { "click", "idle" }, 21, 1, 90000, 3400, new Dictionary<string, double> { ["glitch"] = 2, ["agitation"] = 1 }, glyph: "", shape: "spiral", pages: Array.Empty<string>(), outOfCage: false, invented: false, parms: new[] { new PetParamSpec { Key = "target", Kind = "choice", SampleRule = "default", DefaultText = "spiral", Options = new[] { new PetParamOption { Value = "heart", Weight = 3 },new PetParamOption { Value = "star", Weight = 2 },new PetParamOption { Value = "moon", Weight = 2 },new PetParamOption { Value = "spiral", Weight = 1 } } } }),
            B("spin", "spin", new[] { "click", "idle" }, 21, 1, 60000, 1800, new Dictionary<string, double> { ["energy"] = 2, ["agitation"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false),
            B("toy-fling", "toy", new[] { "idle", "click" }, 34, 1.1, 75000, 2200, new Dictionary<string, double> { ["energy"] = 2, ["pace"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false),
            B("nap", "nap", new[] { "idle" }, 0, 1, 180000, 5200, new Dictionary<string, double> { ["droop"] = 3 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false),
            B("sparkle-burst", "sparkle", new[] { "click", "idle", "page" }, 3, 1.3, 40000, 2000, new Dictionary<string, double> { ["sparkle"] = 3 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false),
            B("wave", "wave", new[] { "click", "page" }, 3, 1.4, 30000, 1600, new Dictionary<string, double> { ["calm"] = 1, ["energy"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false),
            B("zoom-chase", "chase", new[] { "click", "tap", "idle" }, 0, 1.6, 25000, 4600, new Dictionary<string, double> { ["energy"] = 2, ["pace"] = 2 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false, movement: PetMovement.ApproachCursor, parms: new[] { new PetParamSpec { Key = "distance", Kind = "number", Min = 40, Max = 200, Default = 100, SampleMin = 70, SampleMax = 150 }, new PetParamSpec { Key = "spring", Kind = "number", Min = 40, Max = 200, Default = 100, SampleMin = 60, SampleMax = 160 } }),
            B("scroll-follow", "scroll", new[] { "scroll" }, 0, 1, 90000, 9000, new Dictionary<string, double> { ["pace"] = 1, ["energy"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false),
            B("glance-page", "wave", new[] { "page" }, 0, 1, 45000, 1200, new Dictionary<string, double>(), glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false),
            B("echo-ghost", "echo", new[] { "idle", "click" }, 13, 0.9, 90000, 3000, new Dictionary<string, double> { ["glitch"] = 1, ["calm"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, parms: new[] { new PetParamSpec { Key = "delay", Kind = "integer", Min = 0, Max = 900, Default = 300, SampleMin = 120, SampleMax = 600 }, new PetParamSpec { Key = "count", Kind = "integer", Min = 1, Max = 4, Default = 2, SampleMin = 1, SampleMax = 3 }, new PetParamSpec { Key = "offset", Kind = "number", Min = 20, Max = 200, Default = 100, SampleMin = 60, SampleMax = 160 } }),
            B("melt-reform", "melt", new[] { "idle", "click" }, 21, 0.9, 120000, 3600, new Dictionary<string, double> { ["droop"] = 2, ["softness"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true),
            B("constellation", "constellation", new[] { "idle" }, 0, 0.9, 150000, 4200, new Dictionary<string, double> { ["sparkle"] = 2, ["calm"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true),
            B("comet", "comet", new[] { "idle", "tap" }, 21, 0.7, 120000, 2400, new Dictionary<string, double> { ["energy"] = 2, ["sparkle"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, movement: PetMovement.Dart),
            B("yawn", "yawn", new[] { "idle", "click" }, 5, 1, 90000, 2200, new Dictionary<string, double> { ["droop"] = 2 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true),
            B("hiccup", "hiccup", new[] { "click", "idle" }, 8, 0.9, 60000, 900, new Dictionary<string, double> { ["agitation"] = 1, ["jitter"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true),
            B("dash-checkin-perk", "hop", new[] { "page", "idle" }, 0, 1.2, 90000, 1400, new Dictionary<string, double> { ["energy"] = 1 }, glyph: "", shape: "", pages: new[] { "dashboard" }, outOfCage: false, invented: false),
            B("hub-toy-showoff", "toy", new[] { "idle" }, 0, 1.1, 90000, 2200, new Dictionary<string, double> { ["energy"] = 1 }, glyph: "", shape: "", pages: new[] { "hub" }, outOfCage: false, invented: false),
            // desktop-invented (oz dec 19 14:26 cst):
            // fetch + carry the toy, drop near mouse /
            // home / mid-wander. own entry (not a
            // toy-fling extension) so the probability
            // editor weights/disables carry separately
            // from flinging; kind toy-carry is state,
            // not an act-stack slot (PetToyCarry).
            // minClicks 13 = mid-ladder for click pool;
            // autonomous pools ignore it (oz ruling).
            B("toy-carry", "toy-carry", new[] { "idle", "click" }, 13, 1.1, 90000, 14000, new Dictionary<string, double> { ["energy"] = 1, ["pace"] = 1, ["calm"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, movement: PetMovement.ApproachToy),
            // desktop-invented (oz dec 19 14:44 cst):
            // catch a ball thrown directly at him
            // mid-flight instead of waiting for it to
            // settle. reactive, never sampled: the
            // "toy" trigger matches no sampling pool,
            // the entry exists so the probability
            // editor weights/disables the catch
            // separately from fling/carry (0 = act
            // off, ball passes through). kind
            // toy-catch is the lunge transform;
            // outcome shared with the settled catch
            // (PetToyCatch.cs + PetWindow).
            B("toy-catch", "toy-catch", new[] { "toy" }, 0, 1.1, 0, 900, new Dictionary<string, double> { ["energy"] = 2, ["pace"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true),
            // cat behaviours (oz dec 19 14:46 cst:
            // "ideally i think of the pet mostly as a
            // cat because of how tacitus is a glitch
            // cat. but it obviously has dog like
            // features with the toy and everything...
            // a lot of the pet's behaviors can be
            // inspired by cat type behaviors").
            // desktop-invented, ids are the mirror
            // names for web adoption (web registry has
            // no cat acts yet, verified pet.js dec 19;
            // relayed to the dashboard chat separately).
            // cursor acts run up to the mouse; poke is
            // visual only, never moves oz's cursor.
            // long cooldowns + modest weights keep the
            // idle pool from turning into a cat-only
            // show; editor weights/disables each.
            B("cat-rub-cursor", "cat-rub", new[] { "idle" }, 0, 1.0, 120000, 3400, new Dictionary<string, double> { ["calm"] = 2, ["sparkle"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.ArcCursor),
            B("cat-poke-cursor", "cat-poke", new[] { "idle" }, 0, 0.9, 90000, 2000, new Dictionary<string, double> { ["energy"] = 1, ["pace"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.PounceCursor),
            B("cat-curious", "cat-curious", new[] { "idle" }, 0, 0.9, 100000, 3800, new Dictionary<string, double> { ["calm"] = 1, ["sparkle"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.ApproachRetreatCursor),
            B("cat-knead", "cat-knead", new[] { "idle", "click" }, 3, 0.9, 140000, 3200, new Dictionary<string, double> { ["calm"] = 2, ["softness"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay),
            B("cat-loaf", "cat-loaf", new[] { "idle" }, 0, 0.8, 180000, 6500, new Dictionary<string, double> { ["calm"] = 2, ["droop"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay),
            B("cat-stretch", "cat-stretch", new[] { "idle", "click" }, 5, 0.9, 120000, 2600, new Dictionary<string, double> { ["droop"] = 1, ["energy"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay),
            B("cat-tail-flick", "cat-flick", new[] { "idle", "click" }, 3, 0.8, 60000, 1300, new Dictionary<string, double> { ["agitation"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay),
            B("cat-zoomies", "cat-zoomies", new[] { "idle" }, 0, 0.7, 150000, 2800, new Dictionary<string, double> { ["energy"] = 3, ["pace"] = 2 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Dart, edge: "parkour", parms: new[] { new PetParamSpec { Key = "speed", Kind = "number", Min = 40, Max = 200, Default = 100, SampleMin = 70, SampleMax = 150 }, new PetParamSpec { Key = "legs", Kind = "integer", Min = 2, Max = 12, Default = 6, SampleMin = 4, SampleMax = 9 }, new PetParamSpec { Key = "path", Kind = "choice", SampleRule = "weighted", DefaultText = "", Options = new[] { new PetParamOption { Value = "zigzag", Weight = 3 }, new PetParamOption { Value = "straight", Weight = 2 }, new PetParamOption { Value = "arc", Weight = 2 } } }, new PetParamSpec { Key = "depth", Kind = "number", Min = -100, Max = 100, Default = 85, SampleMin = 40, SampleMax = 100 } }),
            B("cat-stare", "cat-stare", new[] { "idle" }, 0, 0.7, 160000, 4200, new Dictionary<string, double> { ["calm"] = 1, ["glitch"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay),
            // explicit wrap bit (oz dec 28 slice 3):
            // deliberate step-off-and-back-in through
            // the nearest edge, invocable away from
            // edges. visibility budget: weight 1.0
            // (idle-pool comparable), cooldown 45s
            // class -- seeable, not special. gated
            // off under reduced motion / wrap off.
            B("cat-wrap", "cat-wrap", new[] { "idle" }, 0, 1.0, 45000, 3000, new Dictionary<string, double> { ["energy"] = 2, ["pace"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Wrap, edge: "wrap"),
            // gravity acts (oz dec 28 slice 4):
            // fall = performed drop with bounces,
            // climb = deliberate ascent to a platform
            // above. sampled only while gravity is on
            // (room or desktop); explicit preview
            // forces gravity for the act, like cat-wrap
            // preview forces wrap. visibility budget:
            // weights 1.2/1.0, cooldowns 30s/45s --
            // rarity by weight, seeable in a session.
            B("cat-fall", "cat-fall", new[] { "idle" }, 0, 1.2, 30000, 2600, new Dictionary<string, double> { ["energy"] = 2, ["pace"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay, parms: new[]
                {
                    new PetParamSpec
                    {
                        Key = "bounces",
                        Kind = "integer",
                        Min = 0, Max = 3,
                        Default = 1,
                        SampleMin = 0,
                        SampleMax = 2,
                    },
                    new PetParamSpec
                    {
                        Key = "dignity",
                        Kind = "choice",
                        Options = new[]
                        {
                            new PetParamOption { Value = "dignified", Weight = 3 },
                            new PetParamOption { Value = "flail", Weight = 2 },
                        },
                    },
                }),
            B("cat-climb", "cat-climb", new[] { "idle" }, 0, 1.0, 45000, 4200, new Dictionary<string, double> { ["energy"] = 1, ["calm"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay),
            B("bat-toy", "cat-knock", new[] { "idle" }, 0, 3.0, 45000, 2200, new Dictionary<string, double> { ["energy"] = 2, ["agitation"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.ApproachToy, parms: new[]
                {
                    // strength 0..100, sampled
                    // gentle..full-send; angle is
                    // launch degrees above
                    // horizontal (slice 1)
                    new PetParamSpec
                    {
                        Key = "strength",
                        Kind = "number",
                        Min = 0, Max = 100,
                        Default = 50,
                        SampleMin = 5,
                        SampleMax = 100,
                    },
                    new PetParamSpec
                    {
                        Key = "angle",
                        Kind = "angle",
                        Min = -30, Max = 75,
                        Default = 25,
                        SampleMin = 5,
                        SampleMax = 50,
                    },
                    // depth: toy impulse z (slice 5);
                    // fallback parity with registry
                    // so params read 3 pre-apply too
                    new PetParamSpec
                    {
                        Key = "depth",
                        Kind = "number",
                        Min = -100, Max = 100,
                        Default = -35,
                        SampleMin = -80,
                        SampleMax = 40,
                    },
                }),
            B("cat-bat-cursor", "cat-bat", new[] { "idle" }, 0, 3.0, 45000, 2400, new Dictionary<string, double> { ["energy"] = 2, ["sparkle"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.PounceCursor),
            B("cat-ear-twitch", "cat-ear", new[] { "idle" }, 0, 1.2, 45000, 1600, new Dictionary<string, double> { ["calm"] = 1, ["sparkle"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay),
            B("cat-sleep-curl", "cat-curl", new[] { "idle" }, 0, 0.7, 240000, 7500, new Dictionary<string, double> { ["droop"] = 3, ["calm"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay),
            // audio visualizer forms (oz dec 19 16:17
            // cst: turn into la.playa visualizers as a
            // glyph field with his own flair). modes
            // mirror VisualizerWindow.Modes spectrum /
            // scope / spectrogram / waveform; sampled
            // only from the "audio" pool while music
            // plays (PetWindow slow tick), editor
            // weights/disables each. kind viz-<mode>
            // morphs the density field; eye holes,
            // palette, battery persist over it.
            // stacking: viz is a shape-class morph --
            // last morph in stack wins, transforms
            // compose; exclusive acts (explode/scatter/
            // nap/melt) clear it like any act.
            B("viz-spectrum", "viz-spectrum", new[] { "audio" }, 0, 1.0, 90000, 8000, new Dictionary<string, double> { ["energy"] = 2, ["sparkle"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Viz),
            B("viz-scope", "viz-scope", new[] { "audio" }, 0, 0.9, 90000, 8000, new Dictionary<string, double> { ["energy"] = 1, ["pace"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Viz),
            B("viz-spectrogram", "viz-spectrogram", new[] { "audio" }, 0, 0.8, 120000, 9000, new Dictionary<string, double> { ["calm"] = 1, ["sparkle"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Viz),
            B("viz-waveform", "viz-waveform", new[] { "audio" }, 0, 0.9, 90000, 8000, new Dictionary<string, double> { ["energy"] = 1, ["calm"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Viz),
            // keyboard transform (oz dec 19 14:01 cst,
            // built 16:18 cst): occasionally while
            // typing he becomes a glyph keyboard,
            // pressed caps animate, typing idle
            // returns him to cat. reactive, never
            // sampled: the "typing" trigger matches
            // no sampling pool, the entry exists so
            // the probability editor weights/disables
            // it (0 = never transforms, exactly; the
            // opt-in [pet] keyboard_transform switch
            // still owns whether keys are observed at
            // all). kind keyboard is state under the
            // act stack like toy-carry, not a stack
            // slot (PetKeyboard.cs): non-exclusive
            // acts compose over the board, exclusive
            // acts (explode/scatter/nap/melt/cat-curl)
            // end it, viz/shape morphs yield to it
            // while typing. cooldown/dur here are
            // nominal; [pet] keyboard_* config owns
            // the real probability/cooldown/idle.
            B("keyboard-transform", "keyboard", new[] { "typing" }, 0, 1.0, 75000, 10000, new Dictionary<string, double> { ["energy"] = 1, ["pace"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Keyboard),
            B("trackist-note", "glyph", new[] { "click", "idle", "page" }, 0, 1.6, 45000, 2600, new Dictionary<string, double> { ["sparkle"] = 1 }, glyph: "♪", shape: "", pages: new[] { "trackist" }, outOfCage: false, invented: false),
            B("giggle-glitch-burst", "scatter", new[] { "page", "click" }, 0, 1.4, 60000, 1500, new Dictionary<string, double> { ["glitch"] = 2 }, glyph: "", shape: "", pages: new[] { "gigglebitch" }, outOfCage: false, invented: false),
            B("kinesys-waveform", "shape", new[] { "page", "idle" }, 0, 1.4, 75000, 3400, new Dictionary<string, double> { ["energy"] = 1 }, glyph: "", shape: "spiral", pages: new[] { "kinesys" }, outOfCage: false, invented: false),
            B("builder-think", "constellation", new[] { "page" }, 0, 1.2, 60000, 3000, new Dictionary<string, double> { ["sparkle"] = 1 }, glyph: "", shape: "", pages: new[] { "gigglebitch", "kinesys" }, outOfCage: false, invented: false),
            B("explode-teleport", "explode", new[] { "outclick" }, 0, 1.5, 20000, 3400, new Dictionary<string, double> { ["glitch"] = 2, ["energy"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: true, invented: false, parms: new[] { new PetParamSpec { Key = "scatter", Kind = "number", Min = 40, Max = 200, Default = 100, SampleMin = 70, SampleMax = 150 }, new PetParamSpec { Key = "reassemble", Kind = "choice", SampleRule = "weighted", DefaultText = "", Options = new[] { new PetParamOption { Value = "elsewhere", Weight = 4 }, new PetParamOption { Value = "home", Weight = 2 }, new PetParamOption { Value = "origin", Weight = 1 } } }, new PetParamSpec { Key = "spin", Kind = "number", Min = 0, Max = 200, Default = 100, SampleMin = 50, SampleMax = 150 } }),
            B("explode-idle", "explode", new[] { "idle" }, 0, 0.25, 0, 3400, new Dictionary<string, double> { ["glitch"] = 2, ["energy"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: false, parms: new[] { new PetParamSpec { Key = "scatter", Kind = "number", Min = 40, Max = 200, Default = 100, SampleMin = 70, SampleMax = 150 }, new PetParamSpec { Key = "reassemble", Kind = "choice", SampleRule = "weighted", DefaultText = "", Options = new[] { new PetParamOption { Value = "elsewhere", Weight = 4 }, new PetParamOption { Value = "home", Weight = 2 }, new PetParamOption { Value = "origin", Weight = 1 } } }, new PetParamSpec { Key = "spin", Kind = "number", Min = 0, Max = 200, Default = 100, SampleMin = 50, SampleMax = 150 } }),
            B("barrel-roll", "barrel-roll", new[] { "outclick" }, 0, 1.3, 8000, 1400, new Dictionary<string, double> { ["energy"] = 2 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: true, invented: false, movement: PetMovement.ArcRelative, parms: new[] { new PetParamSpec { Key = "direction", Kind = "choice", SampleRule = "weighted", DefaultText = "", Options = new[] { new PetParamOption { Value = "right", Weight = 1 }, new PetParamOption { Value = "left", Weight = 1 } } }, new PetParamSpec { Key = "revolutions", Kind = "integer", Min = 1, Max = 3, Default = 1, SampleMin = 1, SampleMax = 2 }, new PetParamSpec { Key = "travel", Kind = "number", Min = 0, Max = 200, Default = 100, SampleMin = 50, SampleMax = 150 } }),
            B("orbit-loop", "loop", new[] { "outclick" }, 3, 1.2, 12000, 2200, new Dictionary<string, double> { ["pace"] = 2, ["energy"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: true, invented: false, movement: PetMovement.ArcRelative, parms: new[] { new PetParamSpec { Key = "radius", Kind = "number", Min = 40, Max = 200, Default = 100, SampleMin = 70, SampleMax = 150 }, new PetParamSpec { Key = "revolutions", Kind = "integer", Min = 1, Max = 4, Default = 1, SampleMin = 1, SampleMax = 3 }, new PetParamSpec { Key = "center", Kind = "choice", SampleRule = "weighted", DefaultText = "", Options = new[] { new PetParamOption { Value = "self", Weight = 4 }, new PetParamOption { Value = "cursor", Weight = 2 }, new PetParamOption { Value = "toy", Weight = 2 } } } }),
            B("dive-swoop", "dive", new[] { "outclick" }, 3, 1.2, 12000, 1800, new Dictionary<string, double> { ["energy"] = 1, ["agitation"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: true, invented: false),
            B("shrink-peek", "shrink", new[] { "outclick" }, 5, 1, 15000, 1600, new Dictionary<string, double> { ["calm"] = 1, ["jitter"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: true, invented: false),
            B("glyph-rain", "rain", new[] { "outclick" }, 8, 1, 20000, 2400, new Dictionary<string, double> { ["sparkle"] = 2 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: true, invented: false),
            B("split-echo", "echo", new[] { "outclick" }, 13, 0.9, 20000, 2200, new Dictionary<string, double> { ["glitch"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: true, invented: false, parms: new[] { new PetParamSpec { Key = "delay", Kind = "integer", Min = 0, Max = 900, Default = 300, SampleMin = 120, SampleMax = 600 }, new PetParamSpec { Key = "count", Kind = "integer", Min = 1, Max = 4, Default = 2, SampleMin = 1, SampleMax = 3 }, new PetParamSpec { Key = "offset", Kind = "number", Min = 20, Max = 200, Default = 100, SampleMin = 60, SampleMax = 160 } }),
            // slice 6 part 2 acts (oz dec 31):
            // pounce/hide-peek/mirror/chase-tail/
            // bonk, parametric, fallback parity
            // with the registry. visibility:
            // weights 1.0-1.4, cooldowns 30-45s
            // entry-only, ~5.6-7.8 sightings/hr
            // by the registry model.
            B("cat-pounce", "cat-pounce", new[] { "idle" }, 0, 1.4, 45000, 3200, new Dictionary<string, double> { ["energy"] = 3, ["pace"] = 2 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.PounceCursor, edge: "wrap", parms: new[] { new PetParamSpec { Key = "target", Kind = "choice", SampleRule = "weighted", DefaultText = "", Options = new[] { new PetParamOption { Value = "cursor", Weight = 4 }, new PetParamOption { Value = "toy", Weight = 3 }, new PetParamOption { Value = "point", Weight = 2 } } }, new PetParamSpec { Key = "arc", Kind = "number", Min = 20, Max = 160, Default = 80, SampleMin = 40, SampleMax = 130 }, new PetParamSpec { Key = "miss", Kind = "number", Min = 0, Max = 60, Default = 20, SampleMin = 5, SampleMax = 40 } }),
            B("cat-hide-peek", "cat-hide-peek", new[] { "idle" }, 0, 1.1, 45000, 3600, new Dictionary<string, double> { ["calm"] = 2, ["glitch"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay, parms: new[] { new PetParamSpec { Key = "edge", Kind = "choice", SampleRule = "weighted", DefaultText = "", Options = new[] { new PetParamOption { Value = "nearest", Weight = 5 }, new PetParamOption { Value = "left", Weight = 1 }, new PetParamOption { Value = "right", Weight = 1 }, new PetParamOption { Value = "top", Weight = 1 }, new PetParamOption { Value = "bottom", Weight = 1 } } }, new PetParamSpec { Key = "peek", Kind = "number", Min = 10, Max = 80, Default = 35, SampleMin = 20, SampleMax = 55 } }),
            B("cat-mirror", "cat-mirror", new[] { "idle" }, 0, 1.0, 45000, 4200, new Dictionary<string, double> { ["glitch"] = 2, ["pace"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay, parms: new[] { new PetParamSpec { Key = "lag", Kind = "integer", Min = 0, Max = 1200, Default = 350, SampleMin = 120, SampleMax = 800 }, new PetParamSpec { Key = "flip", Kind = "choice", SampleRule = "weighted", DefaultText = "", Options = new[] { new PetParamOption { Value = "none", Weight = 3 }, new PetParamOption { Value = "x", Weight = 3 }, new PetParamOption { Value = "y", Weight = 1 }, new PetParamOption { Value = "both", Weight = 2 } } } }),
            B("cat-chase-tail", "cat-chase-tail", new[] { "idle" }, 0, 1.2, 45000, 3400, new Dictionary<string, double> { ["energy"] = 3, ["agitation"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.Stay, parms: new[] { new PetParamSpec { Key = "radius", Kind = "number", Min = 30, Max = 160, Default = 80, SampleMin = 50, SampleMax = 120 }, new PetParamSpec { Key = "speed", Kind = "number", Min = 50, Max = 200, Default = 110, SampleMin = 80, SampleMax = 160 }, new PetParamSpec { Key = "catch", Kind = "number", Min = 0, Max = 80, Default = 25, SampleMin = 10, SampleMax = 45 } }),
            B("cat-bonk", "cat-bonk", new[] { "idle" }, 0, 1.3, 30000, 2200, new Dictionary<string, double> { ["energy"] = 2, ["sparkle"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, form: PetForms.Cat, movement: PetMovement.ApproachCursor, edge: "wrap", parms: new[] { new PetParamSpec { Key = "target", Kind = "choice", SampleRule = "weighted", DefaultText = "", Options = new[] { new PetParamOption { Value = "cursor", Weight = 4 }, new PetParamOption { Value = "toy", Weight = 3 }, new PetParamOption { Value = "point", Weight = 2 } } }, new PetParamSpec { Key = "strength", Kind = "number", Min = 0, Max = 100, Default = 55, SampleMin = 25, SampleMax = 90 } }),
            // emoji-form (oz dec 31 slice 6 part 1):
            // become/build/mosaic x self/other/glyphs
            // over the registry emoji section; mosaic
            // heaviest. fallback parity with registry
            // so params read pre-apply too. visibility:
            // weight 1.4, cooldown 45s entry-only,
            // ~12 sightings/hr by the registry model.
            B("emoji-form", "emoji-form", new[] { "idle" }, 0, 1.4, 45000, 4200, new Dictionary<string, double> { ["sparkle"] = 2, ["calm"] = 1 }, glyph: "", shape: "", pages: Array.Empty<string>(), outOfCage: false, invented: true, parms: new[]
                {
                    new PetParamSpec
                    {
                        Key = "emoji", Kind = "emoji",
                    },
                    new PetParamSpec
                    {
                        Key = "mode", Kind = "choice",
                        Options = new[]
                        {
                            new PetParamOption { Value = "become", Weight = 2 },
                            new PetParamOption { Value = "build", Weight = 2 },
                            new PetParamOption { Value = "mosaic", Weight = 5 },
                        },
                    },
                    new PetParamSpec
                    {
                        Key = "fill", Kind = "choice",
                        Options = new[]
                        {
                            new PetParamOption { Value = "self", Weight = 3 },
                            new PetParamOption { Value = "other", Weight = 2 },
                            new PetParamOption { Value = "glyphs", Weight = 3 },
                        },
                    },
                    new PetParamSpec
                    {
                        Key = "hold", Kind = "integer",
                        Min = 800, Max = 6000,
                        Default = 2600,
                        SampleMin = 1600,
                        SampleMax = 4200,
                    },
                    new PetParamSpec
                    {
                        Key = "scale", Kind = "number",
                        Min = 60, Max = 160,
                        Default = 100,
                        SampleMin = 80,
                        SampleMax = 130,
                    },
                }),
        };

        public static PetBehavior? ById(string id) =>
            All.FirstOrDefault(b => b.Id == id);

        // click progression ladder: total clicks unlock
        // deeper behaviours (0/3/5/8/13/21/34)
        public static int ClickTier(int totalClicks)
        {
            var tiers = new[] { 0, 3, 5, 8, 13, 21, 34 };
            var tier = 0;
            for (var i = 0; i < tiers.Length; i++)
                if (totalClicks >= tiers[i]) tier = i;
            return tier;
        }

        // behaviour ids a settings object disables:
        // wander/follow disable sampled chase/scroll/
        // comet acts (already out); off/sometimes gate
        // scroll by its own switch/intensity.
        public static List<string> DisabledBehaviors(
            PetSettings settings)
        {
            var off = new List<string>();
            if (settings.ChaseMode != "sometimes")
                off.Add("zoom-chase");
            if (settings.ChaseMode is "wander" or "follow")
            {
                off.Add("scroll-follow");
                off.Add("comet");
            }
            else if (!settings.ScrollFollow ||
                     settings.ScrollIntensity <= 0)
                off.Add("scroll-follow");
            return off;
        }

        // weighted sample; deterministic given rng.
        // battery affinity multiplies weight:
        // w * (1 + sum(affinity[k] * batt[k])).
        // ctx.Weights = per-act probability editor
        // percent, 0 disables. AlsoInclude force-admits
        // past trigger/outOfCage scoping only.
        
        public static (int Min, int Max) DurRange(
            PetBehavior b)
        {
            if (b.DurMinMs > 0 && b.DurMaxMs >=
                    b.DurMinMs)
                return (b.DurMinMs, b.DurMaxMs);
            // long settled ranges (oz dec 20:
            // loaf lasts longer, sleeping loaf)
            switch (b.Id)
            {
                case "cat-loaf": return (12000, 45000);
                case "cat-sleep-curl":
                    return (20000, 60000);
                case "nap": return (15000, 40000);
            }
            return ((int)(b.DurMs * 0.7),
                (int)(b.DurMs * 1.4));
        }

        public static int SampleDuration(
            PetBehavior b, Func<double> rng)
        {
            var (min, max) = DurRange(b);
            if (max <= min) return min;
            return min + (int)(rng() * (max - min));
        }

        public static PetBehavior? Sample(
            PetSampleContext ctx, Func<double> rng,
            IReadOnlyList<PetBehavior>? extra = null)
        {
            var pool = new List<PetBehavior>();
            // extra = chain pseudo-behaviours (slice
            // 2) sampling in the same pool/roll as
            // acts, kind "chain"
            var candidates = extra == null
                ? All
                : All.Concat(extra).ToList();
            foreach (var b in candidates)
            {
                var forced =
                    ctx.AlsoInclude.Contains(b.Id);
                if (!forced)
                {
                    if (!b.Triggers.Contains(ctx.Trigger))
                        continue;
                    // idle pool runs docked or floating
                    // (oz dec 28 visibility: requiring
                    // OutOfCage == floating emptied the
                    // idle pool whenever he was out,
                    // incl. all of follow/wander);
                    // out-of-cage-only acts still never
                    // idle-sample
                    if (ctx.Trigger == "idle"
                            ? b.OutOfCage
                            : b.OutOfCage != ctx.OutOfCage)
                        continue;
                }
                if (!ctx.IgnoreMinClicks &&
                    ctx.Clicks < b.MinClicks) continue;
                if (b.Pages.Length > 0 &&
                    !b.Pages.Contains(ctx.Page)) continue;
                if (ctx.Exclude != "" &&
                    b.Id == ctx.Exclude) continue;
                if (ctx.Disabled.Contains(b.Id)) continue;
                if (ctx.Weights.TryGetValue(b.Id,
                        out var mult) && !(mult > 0))
                    continue;
                if (ctx.LastRun.TryGetValue(b.Id,
                        out var last) &&
                    ctx.NowMs - last < b.CooldownMs)
                    continue;
                pool.Add(b);
            }
            if (pool.Count == 0) return null;
            var weights = pool.Select(b =>
            {
                var w = b.Weight *
                    PetForms.AffinityFactor(b.Form,
                        ctx.Form);
                if (ctx.Weights.TryGetValue(b.Id, out var m))
                    w *= Math.Max(0, m) / 100;
                if (ctx.Batt != null)
                    foreach (var pair in b.Affinity)
                        w *= 1 + pair.Value *
                            ctx.Batt.Get(pair.Key);
                return w;
            }).ToList();
            var total = weights.Sum();
            var roll = rng() * total;
            for (var i = 0; i < pool.Count; i++)
            {
                roll -= weights[i];
                if (roll <= 0) return pool[i];
            }
            return pool[pool.Count - 1];
        }

        // cloud shape masks: nx,ny in -1..1 -> density
        // 0..1. shape carries the read, never colour
        // alone (protanomaly).
        public static double ShapeDensity(string shape,
            double nx, double ny)
        {
            var r = Math.Sqrt(nx * nx + ny * ny);
            switch (shape)
            {
                case "heart":
                {
                    var x = nx * 1.15;
                    var y = -ny * 1.15 + 0.25;
                    var q = Math.Pow(
                        x * x + y * y - 0.55, 3) -
                        x * x * y * y * y;
                    return PetMath.Clamp01(0.5 - q * 2.2);
                }
                case "star":
                {
                    var ang = Math.Atan2(ny, nx);
                    var starR = 0.55 +
                        0.38 * Math.Cos(ang * 5);
                    return PetMath.Clamp01(
                        (starR - r) * 3 + 0.5);
                }
                case "moon":
                {
                    var outer = PetMath.Clamp01(
                        (0.85 - r) * 3 + 0.5);
                    var cut = Math.Sqrt(
                        (nx - 0.42) * (nx - 0.42) +
                        (ny + 0.18) * (ny + 0.18));
                    return outer * PetMath.Clamp01(
                        (cut - 0.62) * 3 + 0.5);
                }
                case "spiral":
                {
                    var a2 = Math.Atan2(ny, nx);
                    var band = Math.Abs(
                        ((r * 2.6 - a2 / (Math.PI * 2)) % 1
                            + 1) % 1 - 0.5);
                    return PetMath.Clamp01(
                            (0.5 - band) * 2.4) *
                        PetMath.Clamp01((1 - r) * 2);
                }
                default:
                    return PetMath.Clamp01(1 - r);
            }
        }
    }

    // free-float movement math (web chaseDesired /
    // wanderDecision / wanderTarget / floatStep).
    // desktop view = work area of the pet's monitor;
    // coordinates are window-centre dips.
    public static class PetMotion
    {
        public static (double X, double Y) ChaseDesired(
            double px, double py, double viewW,
            double viewH, double size)
        {
            var off = size * 0.62;
            var x = px + off;
            var y = py + off * 0.72;
            if (x > viewW - size / 2 - 8) x = px - off;
            if (y > viewH - size / 2 - 8)
                y = py - off * 0.72;
            return (
                PetMath.Clamp(x, size / 2 + 4,
                    Math.Max(size / 2 + 4,
                        viewW - size / 2 - 4)),
                PetMath.Clamp(y, size / 2 + 4,
                    Math.Max(size / 2 + 4,
                        viewH - size / 2 - 4)));
        }

        public static string WanderDecision(double roll,
            bool hasMouse, BatteryParams? batt)
        {
            var energy = batt?.Energy ?? 0.5;
            var pace = batt?.Pace ?? 0;
            var droop = batt?.Droop ?? 0;
            var chaseW = hasMouse
                ? 0.16 + 0.22 * energy + 0.12 * pace : 0;
            var playW = 0.08 + 0.14 * energy;
            var restW = Math.Max(0.04,
                0.16 + 0.3 * droop - 0.1 * energy);
            var roamW = Math.Max(0.2,
                1 - chaseW - playW - restW);
            var total = chaseW + playW + restW + roamW;
            var r = PetMath.Clamp(roll, 0, 0.999999) *
                total;
            if (r < chaseW) return "chase";
            if (r < chaseW + playW) return "play";
            if (r < chaseW + playW + restW) return "rest";
            return "roam";
        }

        public static (double X, double Y) WanderTarget(
            double rx, double ry, double viewW,
            double viewH, double size, double posX,
            double posY)
        {
            var m = size / 2 + 10;
            var x = m + PetMath.Clamp(rx, 0, 1) *
                Math.Max(0, viewW - 2 * m);
            var y = m + PetMath.Clamp(ry, 0, 1) *
                Math.Max(0, viewH - 2 * m);
            var dx = x - posX;
            var dy = y - posY;
            if (Math.Sqrt(dx * dx + dy * dy) < size * 1.6)
            {
                x = PetMath.Clamp(viewW - x, m,
                    Math.Max(m, viewW - m));
                y = PetMath.Clamp(viewH - y, m,
                    Math.Max(m, viewH - m));
            }
            return (x, y);
        }

        // one spring step toward desired; dt in 60fps
        // frame units, speedPct = chaseSpeed setting
        public static (double X, double Y, double Vx,
            double Vy) FloatStep(double x, double y,
            double vx, double vy, double desiredX,
            double desiredY, double speedPct, double dt)
        {
            dt = PetMath.Clamp(dt, 0.25, 3);
            var speed = PetMath.Clamp(speedPct, 25, 200) /
                100;
            var k = 0.055 * speed;
            var damp = Math.Pow(0.80, dt);
            vx = (vx + (desiredX - x) * k * dt) * damp;
            vy = (vy + (desiredY - y) * k * dt) * damp;
            var maxV = 30 * speed;
            var sp = Math.Sqrt(vx * vx + vy * vy);
            if (sp > maxV)
            {
                vx *= maxV / sp;
                vy *= maxV / sp;
            }
            return (x + vx * dt, y + vy * dt, vx, vy);
        }

        // idle act chance per 4s check (desktop
        // retune dec 19: web chance over a click-
        // starved pool read as sitting + occasional
        // chase). neutral battery, intensity 100:
        // ~0.32/check, acts land roughly every
        // 15-40s with cooldowns/durations, not a
        // screensaver. battery weighting + editor
        // zero-disable still govern the pool.
        public static double IdleChance(
            BatteryParams? batt, double intensity)
        {
            if (intensity <= 0) return 0;
            var energy = batt?.Energy ?? 0.45;
            var pace = batt?.Pace ?? 0;
            var chance = 0.18 + 0.30 * energy +
                0.15 * pace;
            return PetMath.Clamp(
                chance * intensity / 100, 0, 0.85);
        }

        public static double ScrollThreshold(
            double intensity) =>
            intensity <= 0
                ? double.PositiveInfinity
                : Math.Max(4, Math.Round(
                    14 * 100 / intensity));

        // emission budget (jet trail, slice 2 renderer;
        // core ported now): threshold + rate cap +
        // adaptive shedding on slow frames
        public const int EmissionCap = 90;

        public static double EmissionRate(
            double speedPxFrame, double intensity,
            double frameMs, double? threshold)
        {
            if (intensity <= 0) return 0;
            var thr = threshold == null ||
                    !double.IsFinite(threshold.Value)
                ? 5
                : PetMath.Clamp(threshold.Value, 0, 20);
            var over = Math.Max(0, speedPxFrame - thr);
            var rate = Math.Min(80, over * 7) *
                intensity / 100;
            if (frameMs > 40) rate *= 0.25;
            else if (frameMs > 25) rate *= 0.5;
            return rate;
        }
    }
}
