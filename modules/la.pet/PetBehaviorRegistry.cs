using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Laplaya.Core.Hub;
using Laplaya.Core.Pet;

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
        public string Id => BehaviorId + "." + Key;
        public string ValueLabel => IsBool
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
                PetBehaviors.All.Select(b => b.Id));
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
            ",", PetBehaviors.All
                .Where(b => Disabled.Contains(b.Id))
                .Select(b => b.Id));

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
                PetBehaviorOverrides overrides)
        {
            double W() => weights.TryGetValue(act.Id,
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
                    Help = "scales sampled duration " +
                        "range; 100% = registry range",
                    Min = 25, Max = 300, Default = 100,
                    Value = overrides.Param(
                        act.Id, "duration"),
                },
            };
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
            string? query)
        {
            var q = (query ?? "").Trim()
                .ToLowerInvariant();
            var rows = new List<(PetRegistryRow Row,
                int Score)>();
            foreach (var act in PetBehaviors.All)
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
                    Multiplier = weights.TryGetValue(
                        act.Id, out var w) ? w : 100,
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
                    act, weights, overrides))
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
