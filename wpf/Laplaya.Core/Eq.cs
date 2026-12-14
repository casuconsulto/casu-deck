using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplaya.Core
{
    // eqV2 state, same shape as the web player / go eq.State:
    // {"v":2,"on":bool,"mode":"graphic","gain":0,
    //  "graphic":{"count":10,"gains":[...]},
    //  "parametric":{"filters":[]}}
    public sealed class EqState
    {
        public const int BandCount = 10;
        public const double MinDb = -12;
        public const double MaxDb = 12;

        // display labels only; daemon computes real band freqs
        public static readonly string[] BandLabels =
            { "31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };

        public bool On { get; set; }
        public double Gain { get; set; }
        public double[] Gains { get; set; } = new double[BandCount];

        public EqState Clone() => new EqState
        {
            On = On,
            Gain = Gain,
            Gains = (double[])Gains.Clone(),
        };

        public void Sanitize()
        {
            Gain = Clamp(Gain);
            if (Gains == null || Gains.Length != BandCount)
            {
                var next = new double[BandCount];
                if (Gains != null)
                    Array.Copy(Gains, next, Math.Min(Gains.Length, BandCount));
                Gains = next;
            }
            for (int i = 0; i < Gains.Length; i++) Gains[i] = Clamp(Gains[i]);
        }

        public static double Clamp(double db) => Math.Min(MaxDb, Math.Max(MinDb, db));

        public JsonObject ToJsonNode()
        {
            Sanitize();
            var gains = new JsonArray();
            foreach (var g in Gains) gains.Add(Math.Round(g, 2));
            return new JsonObject
            {
                ["v"] = 2,
                ["on"] = On,
                ["mode"] = "graphic",
                ["gain"] = Math.Round(Gain, 2),
                ["graphic"] = new JsonObject
                {
                    ["count"] = BandCount,
                    ["gains"] = gains,
                },
                ["parametric"] = new JsonObject
                {
                    ["filters"] = new JsonArray(),
                },
            };
        }

        public string ToJsonString() => ToJsonNode().ToJsonString();

        public static EqState Parse(string? json)
        {
            var state = new EqState();
            if (string.IsNullOrWhiteSpace(json)) return state;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return state;
                state.On = StatusSnapshot.GetBool(r, "on");
                state.Gain = StatusSnapshot.GetDouble(r, "gain");
                if (r.TryGetProperty("graphic", out var g) &&
                    g.ValueKind == JsonValueKind.Object &&
                    g.TryGetProperty("gains", out var gains) &&
                    gains.ValueKind == JsonValueKind.Array)
                {
                    int i = 0;
                    foreach (var v in gains.EnumerateArray())
                    {
                        if (i >= BandCount) break;
                        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d))
                            state.Gains[i] = d;
                        i++;
                    }
                }
            }
            catch (JsonException)
            {
                // keep defaults
            }
            state.Sanitize();
            return state;
        }
    }

    public static class EqPresets
    {
        public static readonly IReadOnlyDictionary<string, double[]> All =
            new Dictionary<string, double[]>
            {
                ["flat"] = new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
                ["bass"] = new double[] { 6, 5, 4, 2, 0, 0, 0, 0, 0, 0 },
                ["vocal"] = new double[] { -2, -1, 0, 2, 4, 4, 3, 2, 0, -1 },
                ["lofi"] = new double[] { 4, 3, 2, 1, 0, -1, -3, -5, -7, -9 },
            };

        public static bool TryApply(string name, EqState state)
        {
            if (!All.TryGetValue((name ?? "").ToLowerInvariant(), out var gains))
                return false;
            state.Gains = (double[])gains.Clone();
            state.Sanitize();
            return true;
        }
    }
}
