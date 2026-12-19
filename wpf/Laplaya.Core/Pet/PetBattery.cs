using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Laplaya.Core.Pet
{
    // battery behaviour, ported 1:1 from web pet.js
    // (themes repo, oz dec 18 2026): effective state is
    // latest value per dimension merged across partials;
    // batteryBehavior is deterministic, weights are
    // tacitus's (PET-BATTERY.md), concept + merge rule
    // are oz's. pems freeform is never faked into a
    // numeric signal; no data = neutral.
    public sealed class BatteryParams
    {
        public double Energy = 0.45;
        public double Agitation;
        public double Glitch;
        public double Jitter;
        public double Droop;
        public double Pace;
        public double Calm = 0.3;
        public double Softness;
        public double Sparkle;
        public double Hop;
        public double Brightness = 1;
        public double Saturation = 1;
        public double Speed = 1;
        public double Blink = 1;
        public double Confidence;
        public double Freshness;
        public string Mood = "unknown";

        public double Get(string key) => key switch
        {
            "energy" => Energy,
            "agitation" => Agitation,
            "glitch" => Glitch,
            "jitter" => Jitter,
            "droop" => Droop,
            "pace" => Pace,
            "calm" => Calm,
            "softness" => Softness,
            "sparkle" => Sparkle,
            "hop" => Hop,
            "brightness" => Brightness,
            "saturation" => Saturation,
            "speed" => Speed,
            "blink" => Blink,
            "confidence" => Confidence,
            "freshness" => Freshness,
            _ => 0,
        };
    }

    public static class PetBattery
    {
        public static readonly string[] Dims =
        {
            "craving", "anxiety", "depression",
            "discontent", "satisfaction", "comfort",
            "inspiration", "contentment",
        };

        private static readonly Dictionary<string, string>
            ApiNames = new()
            {
                ["Cravings"] = "craving",
                ["Craving"] = "craving",
                ["Anxiety"] = "anxiety",
                ["Depression"] = "depression",
                ["Discontent"] = "discontent",
                ["Skip"] = "discontent",
                ["Satisfaction"] = "satisfaction",
                ["Comfort"] = "comfort",
                ["Inspiration"] = "inspiration",
                ["Contentment"] = "contentment",
            };

        private static double Clamp(double x, double lo,
            double hi) => Math.Max(lo, Math.Min(hi, x));

        private static double Clamp01(double x) =>
            Clamp(x, 0, 1);

        // latest.json shape (or flat vector) ->
        // (vector, agesHours). malformed json = empty
        // vector (neutral), never a throw: battery is
        // decoration, failure must not break the pet.
        public static (Dictionary<string, double?> Vector,
            Dictionary<string, double> Ages)
            Normalize(string? json, DateTimeOffset now)
        {
            var vector = new Dictionary<string, double?>();
            foreach (var k in Dims) vector[k] = null;
            var ages = new Dictionary<string, double>();
            if (string.IsNullOrWhiteSpace(json))
                return (vector, ages);
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                var latest = root.ValueKind ==
                        JsonValueKind.Object &&
                    root.TryGetProperty("latest", out var l)
                        ? l : root;
                if (latest.ValueKind != JsonValueKind.Object)
                    return (vector, ages);
                foreach (var prop in latest.EnumerateObject())
                {
                    var k = ApiNames.TryGetValue(prop.Name,
                        out var mapped) ? mapped : prop.Name;
                    if (Array.IndexOf(Dims, k) < 0) continue;
                    var entry = prop.Value;
                    if (entry.ValueKind ==
                        JsonValueKind.Object)
                    {
                        if (entry.TryGetProperty("value",
                                out var v) &&
                            v.ValueKind ==
                                JsonValueKind.Number)
                            vector[k] = Clamp(
                                v.GetDouble(), 0, 10);
                        if (entry.TryGetProperty("timestamp",
                                out var ts) &&
                            ts.ValueKind ==
                                JsonValueKind.String &&
                            DateTimeOffset.TryParse(
                                ts.GetString(), out var when))
                            ages[k] = Math.Max(0,
                                (now - when).TotalHours);
                    }
                    else if (entry.ValueKind ==
                        JsonValueKind.Number)
                    {
                        vector[k] = Clamp(
                            entry.GetDouble(), 0, 10);
                    }
                }
                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("ages", out var a) &&
                    a.ValueKind == JsonValueKind.Object)
                {
                    foreach (var k in Dims)
                        if (a.TryGetProperty(k, out var av) &&
                            av.ValueKind ==
                                JsonValueKind.Number)
                            ages[k] = Math.Max(0,
                                av.GetDouble());
                }
            }
            catch (JsonException) { /* neutral */ }
            return (vector, ages);
        }

        // merge partial score objects (chronological)
        // into the effective state: later non-null
        // values overwrite only their own dimension.
        public static Dictionary<string, double?>
            EffectiveState(
                IEnumerable<IReadOnlyDictionary<
                    string, double?>> entries)
        {
            var outv = new Dictionary<string, double?>();
            foreach (var k in Dims) outv[k] = null;
            foreach (var scores in entries)
            {
                foreach (var k in Dims)
                {
                    double? v = null;
                    if (scores.TryGetValue(k, out var direct))
                        v = direct;
                    if (v == null)
                        foreach (var pair in ApiNames)
                            if (pair.Value == k &&
                                scores.TryGetValue(pair.Key,
                                    out var alt) && alt != null)
                                v = alt;
                    if (v != null && double.IsFinite(v.Value))
                        outv[k] = Clamp(v.Value, 0, 10);
                }
            }
            return outv;
        }

        public static BatteryParams Behavior(
            IReadOnlyDictionary<string, double?> vector,
            IReadOnlyDictionary<string, double> agesHours)
        {
            var n = new Dictionary<string, double?>();
            var known = 0;
            foreach (var k in Dims)
            {
                double? v = vector.TryGetValue(k, out var raw)
                    ? raw : null;
                n[k] = v == null || !double.IsFinite(v.Value)
                    ? null
                    : Clamp(v.Value, 0, 10) / 10;
                if (n[k] != null) known++;
            }
            if (known == 0) return new BatteryParams();
            var confidence = (double)known / Dims.Length;
            double Val(string k) => n[k] ?? 0;
            var freshSum = 0.0;
            foreach (var k in Dims)
            {
                if (n[k] == null) continue;
                var age = agesHours.TryGetValue(k, out var a)
                    && double.IsFinite(a)
                        ? Math.Max(0, a) : 24;
                freshSum += Math.Max(0.15,
                    Math.Exp(-age / 40));
            }
            var freshness = freshSum / known;
            var stale = 1 - freshness;
            var pairs = new[]
            {
                ("craving", "satisfaction"),
                ("anxiety", "comfort"),
                ("depression", "inspiration"),
                ("discontent", "contentment"),
            };
            double netSum = 0, chargeSum = 0;
            int netCount = 0, numbPairs = 0;
            foreach (var (neg, pos) in pairs)
            {
                if (n[neg] == null || n[pos] == null)
                    continue;
                netSum += n[pos]!.Value - n[neg]!.Value;
                netCount++;
                chargeSum +=
                    (n[neg]!.Value + n[pos]!.Value) / 2;
                if (n[neg] < 0.3 && n[pos] < 0.3)
                    numbPairs++;
            }
            var pairNet = netCount > 0
                ? netSum / netCount : 0;
            var charge = netCount > 0
                ? chargeSum / netCount : 0;
            var numb = netCount > 0
                ? (double)numbPairs / netCount : 0;
            var posAvg = (Val("satisfaction") +
                Val("comfort") + Val("inspiration") +
                Val("contentment")) / 4;
            var softness = Val("comfort");
            var glitch = Clamp01(
                Math.Pow(Val("craving"), 1.3) * 1.05);
            var energy = Clamp01(0.30 + 0.55 * posAvg +
                0.25 * pairNet - 0.45 * Val("depression") -
                0.25 * numb);
            if (Val("depression") >= 0.7)
                energy = Math.Min(energy, 0.35);
            var agitation = Clamp01(
                0.55 * Val("craving") +
                0.35 * Val("anxiety") +
                0.30 * Val("discontent") +
                0.20 * charge - 0.25 * softness);
            var jitter = Clamp01(
                (0.9 * Val("anxiety") +
                 0.2 * Val("craving")) *
                (1 - 0.55 * softness));
            var droop = Clamp01(0.85 * Val("depression") +
                0.25 * stale - 0.15 * Val("contentment"));
            var pace = Clamp01(0.9 * Val("discontent") *
                (1 - 0.6 * Val("contentment")));
            var calm = Clamp01(0.6 * Val("satisfaction") +
                0.4 * Val("contentment") -
                0.4 * Val("craving") - 0.2 * Val("anxiety"));
            var sparkle = Clamp01(Math.Pow(
                    Val("inspiration"), 1.2)) *
                (1 - 0.7 * glitch) *
                (0.3 + 0.7 * freshness);
            var hop = Val("depression") >= 0.7 ? 0 :
                Clamp01((Val("contentment") - 0.55) * 1.6) *
                Clamp01(energy + 0.25);
            var brightness = Clamp(0.55 + 0.6 * Clamp01(
                0.5 + 0.4 * Val("inspiration") +
                0.2 * Val("satisfaction") -
                0.45 * Val("depression")) - 0.12 * stale,
                0.55, 1.15);
            var saturation = Clamp(
                (0.35 + 0.65 * freshness) *
                (1 - 0.45 * numb) *
                (1 - 0.3 * Val("depression")) +
                0.15 * Val("inspiration"), 0.15, 1);
            var speed = Clamp((0.65 + 0.7 * energy +
                0.45 * agitation -
                0.35 * Val("depression")) *
                (0.7 + 0.3 * freshness), 0.45, 1.6);
            var blink = Clamp(1 + 1.1 * Val("anxiety") -
                0.45 * Val("satisfaction") - 0.3 * stale,
                0.4, 2.2);
            var mood = glitch > 0.6 ? "glitchy"
                : droop > 0.6 ? "droopy"
                : jitter > 0.6 ? "jittery"
                : pace > 0.6 ? "pacing"
                : sparkle > 0.55 ? "sparking"
                : calm > 0.55 ? "settled"
                : numb > 0.5 ? "numb"
                : freshness < 0.35 ? "drowsy" : "idle";
            return new BatteryParams
            {
                Energy = energy,
                Agitation = agitation,
                Glitch = glitch,
                Jitter = jitter,
                Droop = droop,
                Pace = pace,
                Calm = calm,
                Softness = softness,
                Sparkle = sparkle,
                Hop = hop,
                Brightness = brightness,
                Saturation = saturation,
                Speed = speed,
                Blink = blink,
                Confidence = confidence,
                Freshness = freshness,
                Mood = mood,
            };
        }
    }
}
