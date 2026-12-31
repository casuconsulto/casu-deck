using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPet
{
    // behaviour registry/settings model (oz dec 20
    // 14:52 cst): the preview window is also the
    // per-behaviour settings interface. module-local
    // on purpose -- a core change would rebuild shell
    // + every module and bump the snapshot for a pet
    // window (published via module channel).
    // probability reuses the existing
    // [pet] action_weights editor values (0-300%,
    // 100 default, only-changed persist); enable/
    // disable and params persist beside it as
    // behavior_disabled / behavior_params, parsed
    // here from the ini section the host hands over.
    public sealed class PetBehaviorSetting
    {
        public string BehaviorId = "";
        public string Key = "";
        public string Label = "";
        public string Help = "";
        public bool IsBool;
        public double Min, Max, Default, Value;
        // unit suffix + slider step; percent
        // params keep "%"/10, absolute params
        // (zoomies legs) carry their own
        public string Unit = "%";
        public double Step = 10;
        // stepped choice settings (surface_perching
        // off/window/uia): slider value indexes the
        // labels, readout shows the word, not "1"
        public string[]? Choices;
        public string Id => BehaviorId + "." + Key;
        public string ValueLabel => Choices != null
            ? Choices[Math.Max(0, Math.Min(
                Choices.Length - 1, (int)Math.Round(
                    Value)))] +
              (Value != Default ? " *" : "")
            : IsBool
            ? (Value > 0 ? "on" : "off")
            : Value.ToString("0",
                CultureInfo.InvariantCulture) + Unit +
              (Value != Default ? " *" : "");
        public string SearchText =>
            (Id + " " + BehaviorId + " " + Key + " " +
             Label).ToLowerInvariant();
    }

    public sealed class PetBehaviorOverrides
    {
        public HashSet<string> Disabled =
            new HashSet<string>();
        // "act-id.cooldown" / "act-id.duration" -> pct
        public Dictionary<string, double> Params =
            new Dictionary<string, double>();

        public bool IsEnabled(string id) =>
            !Disabled.Contains(id);
        public double Param(string id, string key,
            double fallback = 100) =>
            Params.TryGetValue(id + "." + key,
                out var v) ? v : fallback;

        public void SetEnabled(string id, bool on)
        {
            if (on) Disabled.Remove(id);
            else Disabled.Add(id);
        }

        public void SetParam(string id, string key,
            double value, double fallback = 100)
        {
            value = Math.Round(value);
            if (value == fallback)
                Params.Remove(id + "." + key);
            else Params[id + "." + key] = value;
        }

        public void ResetBehavior(string id)
        {
            Disabled.Remove(id);
            foreach (var k in Params.Keys
                .Where(k => k.StartsWith(id + "."))
                .ToList())
                Params.Remove(k);
        }

        // cooldown param extends the registry cooldown
        // (100-500%): core sampling still gates at the
        // registry value, this gate only ever holds an
        // act back longer, never lets it fire sooner
        // than the registry allows.
        public bool CooldownHeld(PetBehavior act,
            long lastRunMs, long nowMs)
        {
            var pct = Param(act.Id, "cooldown");
            if (pct <= 100 || act.CooldownMs <= 0 ||
                lastRunMs <= 0) return false;
            return nowMs - lastRunMs <
                act.CooldownMs * pct / 100.0;
        }

        public double DurationScale(string id) =>
            Math.Max(0.1, Param(id, "duration") / 100.0);

        // every behaviour the registry window lists:
        // the shared registry's desktop acts via the
        // module adapter (PetRegistryAdapter.cs, oz
        // dec 21 2026), cat-perch + examine-content
        // included as ordinary registry acts. reading
        // this also applies registry values onto the
        // core entries, so the window and core
        // sampling can never disagree.
        public static IReadOnlyList<PetBehavior>
            AllBehaviors
        {
            get
            {
                if (!PetRegistryAdapter.AppliedToCore)
                    PetRegistryAdapter.ApplyToRegistry();
                return PetRegistryAdapter.All;
            }
        }

        // module-declared acts (no core entry):
        // probability persists in behavior_params,
        // core action_weights parsing drops ids core
        // does not know. keyed by id here rather than
        // a registry flag so the vendored json stays
        // byte-identical to themes (PET-REGISTRY.md:
        // add moduleDeclared upstream if wanted)
        public static bool IsModuleDeclared(
            string id) =>
            id == PetPerch.BehaviorId ||
            id == PetExamine.BehaviorId ||
            // chains: probability in behavior_params
            PetRegistryAdapter.ChainById(id) != null;

        public static PetBehavior? ById(string id) =>
            AllBehaviors.FirstOrDefault(
                b => b.Id == id);

        // per-act extra parameters beyond
        // cooldown/duration (oz dec 20 18:18
        // zoomies distance/legs/speed): key ->
        // (min, max, default). parse + settings
        // panel both read this table.
        public static (double Min, double Max,
            double Default)? ParamSpec(
            string id, string key)
        {
            if (key == "cooldown") return (100, 500, 100);
            if (key == "duration") return (25, 300, 100);
            // declared act params (parametric
            // slice 1): editor value pins the
            // param, sampling fills it otherwise
            var declared = AllBehaviors
                .FirstOrDefault(b => b.Id == id)?
                .Params.FirstOrDefault(
                    ps => ps.Key == key) ??
                PetRegistryAdapter.ChainById(id)?
                    .Params.FirstOrDefault(
                        ps => ps.Key == key);
            if (declared != null)
            {
                // choice/emoji editor shape (slice
                // 6): weighted choice and emoji pin
                // via a sampled sentinel at 0, so
                // every real value is pinnable and
                // default = sampled per instance;
                // default-rule choice pins by option
                // index, default = resting option
                if (declared.Kind == "emoji")
                    return (0, PetRegistryAdapter
                        .EmojiEntries.Count, 0);
                if (declared.Kind == "choice" &&
                    declared.SampleRule ==
                        "weighted")
                    return (0,
                        declared.Options.Length, 0);
                return (declared.Min, declared.Max,
                    declared.Default);
            }
            // viz sampled duration range, seconds
            // (oz dec 21 00:44 cst: stay longer;
            // defaults tacitus inference, PetViz.cs)
            if (PetVizDurations.IsViz(id) &&
                key is "duration_min" or
                    "duration_max")
            {
                var d = PetVizDurations
                    .DefaultRange(id);
                return (PetVizDurations.ParamMinSec,
                    PetVizDurations.ParamMaxSec,
                    key == "duration_min"
                        ? d.MinSec : d.MaxSec);
            }
            if (id == PetExamine.BehaviorId)
                return key switch
                {
                    "probability" => (0, 300, 100),
                    // paw taps at the block edge
                    "taps" => (1, 5, 3),
                    // rub / knock phase inclusion %
                    "rub" => (0, 100, 60),
                    "knock" => (0, 100, 35),
                    _ => null,
                };
            if (id == PetPerch.BehaviorId)
                return key switch
                {
                    // probability lives here, not
                    // action_weights: core parsing
                    // drops ids core does not know
                    "probability" => (0, 300, 100),
                    // loaf share of perches %
                    "loaf" => (0, 100, 35),
                    // tail hang length scale %
                    "tail" => (25, 200, 100),
                    _ => null,
                };
            if (id != "cat-zoomies") return null;
            return key switch
            {
                "distance" => (
                    PetZoomiesParams.DistanceMin,
                    PetZoomiesParams.DistanceMax,
                    PetZoomiesParams.DistanceDefault),
                "legs" => (
                    PetZoomiesParams.LegsMin,
                    PetZoomiesParams.LegsMax,
                    PetZoomiesParams.LegsDefault),
                "speed" => (
                    PetZoomiesParams.SpeedMin,
                    PetZoomiesParams.SpeedMax,
                    PetZoomiesParams.SpeedDefault),
                _ => null,
            };
        }

        public static PetBehaviorOverrides Parse(
            IReadOnlyDictionary<string, string>? section)
        {
            var o = new PetBehaviorOverrides();
            if (section == null) return o;
            var known = new HashSet<string>(
                AllBehaviors.Select(b => b.Id)
                    .Concat(PetRegistryAdapter.Chains
                        .Select(c => c.Id)));
            if (section.TryGetValue(
                    "behavior_disabled", out var dis))
                foreach (var id in dis.Split(','))
                {
                    var t = id.Trim();
                    if (known.Contains(t))
                        o.Disabled.Add(t);
                }
            if (section.TryGetValue(
                    "behavior_params", out var raw))
                foreach (var part in raw.Split(','))
                {
                    var kv = part.Split('=');
                    if (kv.Length != 2) continue;
                    var key = kv[0].Trim();
                    var dot = key.LastIndexOf('.');
                    if (dot <= 0) continue;
                    var id = key.Substring(0, dot);
                    var param = key.Substring(dot + 1);
                    if (!known.Contains(id)) continue;
                    var spec = ParamSpec(id, param);
                    if (spec == null) continue;
                    if (!double.TryParse(kv[1].Trim(),
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out var v) ||
                        !double.IsFinite(v)) continue;
                    v = Math.Round(Math.Max(
                        spec.Value.Min,
                        Math.Min(spec.Value.Max, v)));
                    if (v != spec.Value.Default)
                        o.Params[key] = v;
                }
            return o;
        }

        public string FormatDisabled() => string.Join(
            ",", AllBehaviors.Select(b => b.Id)
                .Concat(PetRegistryAdapter.Chains
                    .Select(c => c.Id))
                .Where(id => Disabled.Contains(id)));

        public string FormatParams() => string.Join(
            ",", Params
                .OrderBy(kv => kv.Key,
                    StringComparer.Ordinal)
                .Select(kv => kv.Key + "=" +
                    kv.Value.ToString("0",
                        CultureInfo.InvariantCulture)));
    }

    // one list row in the registry window: either a
    // behaviour, or one of its settings surfaced by
    // fuzzy search (oz: type a setting id/name and it
    // appears in the list).
    public sealed class PetRegistryRow
    {
        public PetBehavior Behavior =
            new PetBehavior();
        public PetBehaviorSetting? Setting;
        public bool IsSetting => Setting != null;
    }

    public static class PetBehaviorRegistry
    {
        public static List<PetBehaviorSetting>
            SettingsFor(PetBehavior act,
                IReadOnlyDictionary<string, double>
                    weights,
                PetBehaviorOverrides overrides,
                PetPerchMode perchMode =
                    PetPerchMode.Window)
        {
            // cat-perch probability persists in
            // behavior_params (core action_weights
            // drops unknown ids); every other act
            // reads the weights editor value
            double W() => PetBehaviorOverrides
                    .IsModuleDeclared(act.Id)
                ? overrides.Param(act.Id,
                    "probability")
                : weights.TryGetValue(act.Id,
                    out var w) ? w : 100;
            var settings = new List<PetBehaviorSetting>
            {
                new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "enabled",
                    Label = "enabled",
                    Help = "off = never sampled " +
                        "(manual preview still works)",
                    IsBool = true, Min = 0, Max = 1,
                    Default = 1,
                    Value = overrides.IsEnabled(act.Id)
                        ? 1 : 0,
                },
                new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "probability",
                    Label = "probability",
                    Help = "sampling weight multiplier; " +
                        "registry weight " +
                        act.Weight.ToString("0.##",
                            CultureInfo
                                .InvariantCulture) +
                        ", 100% = default, 0% = never",
                    Min = 0, Max = 300, Default = 100,
                    Value = W(),
                },
                new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "cooldown",
                    Label = "cooldown",
                    Help = "extends registry cooldown " +
                        (act.CooldownMs / 1000.0)
                            .ToString("0.#") +
                        "s; 100% = registry value",
                    Min = 100, Max = 500, Default = 100,
                    Value = overrides.Param(
                        act.Id, "cooldown"),
                },
                new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "duration",
                    Label = "duration",
                    Help = PetVizDurations.IsViz(
                            act.Id)
                        ? "scales sampled viz " +
                          "duration " +
                          PetVizDurations.RangeLabel(
                              act.Id, overrides) +
                          " (duration_min/max " +
                          "below; defaults tacitus " +
                          "inference, oz dec 21: viz " +
                          "stays longer); 100% = " +
                          "that range"
                        : "scales sampled duration " +
                          "range; 100% = registry " +
                          "range",
                    Min = 25, Max = 300, Default = 100,
                    Value = overrides.Param(
                        act.Id, "duration"),
                },
            };
            // declared act params (parametric
            // slice 1): slider pins the value;
            // default = sampled per instance.
            // choice/emoji (slice 6): labelled
            // slider, sampled sentinel at 0 for
            // weighted kinds so every option/emoji
            // is pinnable exactly.
            foreach (var ps in act.Params)
            {
                if (ps.Kind == "emoji")
                {
                    var entries = PetRegistryAdapter
                        .EmojiEntries;
                    settings.Add(
                        new PetBehaviorSetting
                        {
                            BehaviorId = act.Id,
                            Key = ps.Key,
                            Label = ps.Key,
                            Help = "emoji registry " +
                                "pin; sampled = " +
                                "weighted from " +
                                "renderable entries, " +
                                "a pinned emoji the " +
                                "host font cannot " +
                                "render refuses the " +
                                "act by name",
                            Min = 0,
                            Max = entries.Count,
                            Default = 0,
                            Unit = "", Step = 1,
                            Choices = new[] { "sampled" }
                                .Concat(entries
                                    .Select(e =>
                                        e.Text + " " +
                                        e.CodepointHex))
                                .ToArray(),
                            Value = overrides.Param(
                                act.Id, ps.Key, 0),
                        });
                    continue;
                }
                if (ps.Kind == "choice")
                {
                    var weighted =
                        ps.SampleRule == "weighted";
                    settings.Add(
                        new PetBehaviorSetting
                        {
                            BehaviorId = act.Id,
                            Key = ps.Key,
                            Label = ps.Key,
                            Help = weighted
                                ? "weighted choice " +
                                  string.Join("/",
                                      ps.Options
                                          .Select(o =>
                                              o.Value +
                                              ":" +
                                              o.Weight)) +
                                  "; sampled = " +
                                  "rolled per act, " +
                                  "pin holds it exact"
                                : "morph target; " +
                                  "default is the " +
                                  "act's own, pin " +
                                  "retargets it",
                            Min = 0,
                            Max = weighted
                                ? ps.Options.Length
                                : ps.Options.Length -
                                  1,
                            Default = weighted
                                ? 0 : ps.Default,
                            Unit = "", Step = 1,
                            Choices = (weighted
                                    ? new[]
                                        { "sampled" }
                                    : Array
                                        .Empty<string>())
                                .Concat(ps.Options
                                    .Select(o =>
                                        o.Value))
                                .ToArray(),
                            Value = overrides.Param(
                                act.Id, ps.Key,
                                weighted
                                    ? 0
                                    : ps.Default),
                        });
                    continue;
                }
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = ps.Key,
                    Label = ps.Key,
                    Help = "declared " + ps.Kind +
                        " param " + ps.Min + ".." +
                        ps.Max + "; pinned here, " +
                        "sampled " +
                        ps.EffSampleMin + ".." +
                        ps.EffSampleMax +
                        " per act when at default " +
                        ps.Default,
                    Min = ps.Min, Max = ps.Max,
                    Default = ps.Default,
                    Unit = ps.Kind == "angle"
                        ? "deg" : "",
                    Step = ps.Kind == "angle"
                        ? 5 : 5,
                    Value = overrides.Param(
                        act.Id, ps.Key, ps.Default),
                });
            }
            // zoomies path parameters (oz dec 20
            // 18:18): how far, how many legs, how
            // fast -- desktop-scale by default
            if (act.Id == "cat-zoomies")
            {
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "distance",
                    Label = "distance",
                    Help = "leg length scale; 100% " +
                        "= 0.40-0.75x desktop " +
                        "diagonal per leg",
                    Min = PetZoomiesParams
                        .DistanceMin,
                    Max = PetZoomiesParams
                        .DistanceMax,
                    Default = PetZoomiesParams
                        .DistanceDefault,
                    Value = overrides.Param(act.Id,
                        "distance",
                        PetZoomiesParams
                            .DistanceDefault),
                });
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "legs",
                    Label = "legs",
                    Help = "legs per zoomies run, " +
                        "sharp turns + wall flips " +
                        "between them",
                    Min = PetZoomiesParams.LegsMin,
                    Max = PetZoomiesParams.LegsMax,
                    Default = PetZoomiesParams
                        .LegsDefault,
                    Unit = "",
                    Step = 1,
                    Value = overrides.Param(act.Id,
                        "legs",
                        PetZoomiesParams.LegsDefault),
                });
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "speed",
                    Label = "speed",
                    Help = "dart speed; 100% = " +
                        "1750 dip/s, ordinary " +
                        "travel stays slow",
                    Min = PetZoomiesParams.SpeedMin,
                    Max = PetZoomiesParams.SpeedMax,
                    Default = PetZoomiesParams
                        .SpeedDefault,
                    Value = overrides.Param(act.Id,
                        "speed",
                        PetZoomiesParams
                            .SpeedDefault),
                });
            }
            // surface perching (oz dec 20 21:47 cst):
            // source choice is the labelled config
            // [pet] surface_perching, surfaced here
            // so the opt-in is one slider step with
            // its privacy shape spelled out
            if (act.Id == PetPerch.BehaviorId)
            {
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "surface_perching",
                    Label = "surface_perching",
                    Help = "[pet] surface_perching: " +
                        "off = never perch; window = " +
                        "window/taskbar edges only " +
                        "(geometry already probed for " +
                        "the jet trail, default); uia " +
                        "= + text lines / bubble / " +
                        "image edges from the " +
                        "foreground app's accessibility " +
                        "bounds, opt-in, geometry only " +
                        "-- text and names are never " +
                        "read, logged or sent",
                    Min = 0, Max = 2, Default = 1,
                    Unit = "", Step = 1,
                    Choices = new[]
                        { "off", "window", "uia" },
                    Value = (double)perchMode,
                });
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "loaf",
                    Label = "loaf",
                    Help = "share of perches taken " +
                        "as a loaf instead of sitting",
                    Min = 0, Max = 100, Default = 35,
                    Value = overrides.Param(act.Id,
                        "loaf", 35),
                });
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "tail",
                    Label = "tail",
                    Help = "tail hang length over " +
                        "the edge; 100% = default " +
                        "drape",
                    Min = 25, Max = 200, Default = 100,
                    Value = overrides.Param(act.Id,
                        "tail"),
                });
            }
            // viz duration range (oz dec 21 00:44
            // cst): sampled min-max seconds, long
            // defaults (tacitus inference, labelled);
            // generic duration % scales on top
            if (PetVizDurations.IsViz(act.Id))
            {
                var d = PetVizDurations
                    .DefaultRange(act.Id);
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "duration_min",
                    Label = "duration_min",
                    Help = "viz stays at least this " +
                        "long (seconds, sampled " +
                        "min-max with duration_max; " +
                        "default " + d.MinSec +
                        "s tacitus inference -- oz " +
                        "dec 21 likes seeing viz " +
                        "forms, they stay longer)",
                    Min = PetVizDurations
                        .ParamMinSec,
                    Max = PetVizDurations
                        .ParamMaxSec,
                    Default = d.MinSec,
                    Unit = "s", Step = 5,
                    Value = overrides.Param(act.Id,
                        "duration_min", d.MinSec),
                });
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "duration_max",
                    Label = "duration_max",
                    Help = "viz stays at most this " +
                        "long before re-forming " +
                        "(seconds; default " +
                        d.MaxSec + "s tacitus " +
                        "inference)",
                    Min = PetVizDurations
                        .ParamMinSec,
                    Max = PetVizDurations
                        .ParamMaxSec,
                    Default = d.MaxSec,
                    Unit = "s", Step = 5,
                    Value = overrides.Param(act.Id,
                        "duration_max", d.MaxSec),
                });
            }
            // examine-content (oz dec 21 00:45 cst):
            // approach a content block edge, stare,
            // paw tap, rub, knock attempt. geometry
            // only, local only (PetExamine.cs);
            // surface source is the shared
            // [pet] surface_perching switch.
            if (act.Id == PetExamine.BehaviorId)
            {
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "surface_perching",
                    Label = "surface_perching",
                    Help = "[pet] surface_perching " +
                        "(shared with cat-perch): " +
                        "off = never examine; " +
                        "window = window edges " +
                        "only (geometry already " +
                        "probed, default); uia = + " +
                        "text-line / bubble / image " +
                        "block edges from the " +
                        "foreground app's " +
                        "accessibility bounds, " +
                        "opt-in, geometry only -- " +
                        "text and names are never " +
                        "read, logged or sent. " +
                        "active input / caret / " +
                        "cursor always avoided",
                    Min = 0, Max = 2, Default = 1,
                    Unit = "", Step = 1,
                    Choices = new[]
                        { "off", "window", "uia" },
                    Value = (double)perchMode,
                });
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "taps",
                    Label = "taps",
                    Help = "paw taps/bats at the " +
                        "block edge per examine " +
                        "(visual only, never " +
                        "clicks anything)",
                    Min = 1, Max = 5, Default = 3,
                    Unit = "", Step = 1,
                    Value = overrides.Param(act.Id,
                        "taps", 3),
                });
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "rub",
                    Label = "rub",
                    Help = "share of examines that " +
                        "include rubbing against " +
                        "the block edge %",
                    Min = 0, Max = 100, Default = 60,
                    Value = overrides.Param(act.Id,
                        "rub", 60),
                });
                settings.Add(new PetBehaviorSetting
                {
                    BehaviorId = act.Id,
                    Key = "knock",
                    Label = "knock",
                    Help = "share of examines that " +
                        "end in a knock attempt " +
                        "(one big paw swing at the " +
                        "edge, visual only) %",
                    Min = 0, Max = 100, Default = 35,
                    Value = overrides.Param(act.Id,
                        "knock", 35),
                });
            }
            return settings;
        }

        // fuzzy over behaviours AND their settings:
        // behaviour hits rank by id/meta like the
        // palette preview search; setting hits rank
        // by setting id/label so "explode-idle.prob"
        // or "probability" surfaces the field itself.
        public static List<PetRegistryRow> Search(
            IReadOnlyDictionary<string, double> weights,
            PetBehaviorOverrides overrides,
            string? query,
            PetPerchMode perchMode =
                PetPerchMode.Window)
        {
            var q = (query ?? "").Trim()
                .ToLowerInvariant();
            var rows = new List<(PetRegistryRow Row,
                int Score)>();
            foreach (var act in
                PetBehaviorOverrides.AllBehaviors)
            {
                if (q == "")
                {
                    rows.Add((new PetRegistryRow
                        { Behavior = act }, 0));
                    continue;
                }
                var entry = new PetPreviewEntry
                {
                    Behavior = act,
                    Multiplier = PetBehaviorOverrides
                            .IsModuleDeclared(act.Id)
                        ? overrides.Param(act.Id,
                            "probability")
                        : weights.TryGetValue(act.Id,
                            out var w) ? w : 100,
                };
                var score = Math.Max(
                    CommandRegistry.FuzzyScore(
                        act.Id, q) * 2,
                    CommandRegistry.FuzzyScore(
                        entry.SearchText, q));
                if (score > 0)
                    rows.Add((new PetRegistryRow
                        { Behavior = act }, score));
                foreach (var s in SettingsFor(
                    act, weights, overrides,
                    perchMode))
                {
                    var ss = Math.Max(
                        CommandRegistry.FuzzyScore(
                            s.Id, q) * 2,
                        CommandRegistry.FuzzyScore(
                            s.SearchText, q));
                    // a bare behaviour-id query should
                    // not flood the list with its four
                    // settings; setting rows need the
                    // query to reach past the act id
                    // (a dot, the key, or the label)
                    if (ss > 0 && (q.Contains(".") ||
                        q.Contains(s.Key) ||
                        CommandRegistry.FuzzyScore(
                            s.Key, q) > 0 &&
                        !act.Id.Contains(q)))
                        rows.Add((new PetRegistryRow
                        {
                            Behavior = act,
                            Setting = s,
                        }, ss));
                }
            }
            // chain rows (slice 2): enable/weight
            // via the same settings shape; double-
            // click previews the chain
            foreach (var def in
                PetRegistryAdapter.Chains)
            {
                var pseudo = def.AsBehavior();
                if (q == "")
                {
                    rows.Add((new PetRegistryRow
                        { Behavior = pseudo }, 0));
                    continue;
                }
                var score = Math.Max(
                    CommandRegistry.FuzzyScore(
                        def.Id, q) * 2,
                    CommandRegistry.FuzzyScore(
                        def.Id + " chain " +
                        string.Join(" ", def.Steps
                            .Select(st => st.ActId)),
                        q));
                if (score > 0)
                    rows.Add((new PetRegistryRow
                        { Behavior = pseudo },
                        score));
                foreach (var st in SettingsFor(
                    pseudo, weights, overrides,
                    perchMode))
                {
                    var ss = Math.Max(
                        CommandRegistry.FuzzyScore(
                            st.Id, q) * 2,
                        CommandRegistry.FuzzyScore(
                            st.SearchText, q));
                    if (ss > 0 && (q.Contains(".") ||
                        q.Contains(st.Key)))
                        rows.Add((new PetRegistryRow
                        {
                            Behavior = pseudo,
                            Setting = st,
                        }, ss));
                }
            }
            if (q == "") return rows
                .Select(r => r.Row).ToList();
            return rows
                .OrderByDescending(r => r.Score)
                .ThenBy(r => r.Row.Behavior.Id,
                    StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Row.IsSetting ? 1 : 0)
                .Select(r => r.Row).ToList();
        }

        // double-click contract (oz dec 20): a
        // behaviour row triggers only; controls
        // (checkbox/arrow/slider/button) never
        // trigger; a setting row expands its
        // behaviour instead of triggering it.
        public static string DoubleClickAction(
            PetRegistryRow row, bool onControl) =>
            onControl ? "none"
            : row.IsSetting ? "expand"
            : "preview";
    }
}
