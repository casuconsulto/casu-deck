using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplaya.Core
{
    // one parametric band, FL Parametric EQ 2 style: filter type,
    // frequency, gain (amount), q (resonance / width). "off" is
    // additive to eqV2 -- absent means enabled, so web/daemon
    // states without it keep working.
    public sealed class EqFilter
    {
        public string Type { get; set; } = "peaking";
        public double Freq { get; set; } = 1000;
        public double Q { get; set; } = 1;
        public double Gain { get; set; }
        public bool Off { get; set; }

        public EqFilter Clone() => new EqFilter
        {
            Type = Type, Freq = Freq, Q = Q, Gain = Gain, Off = Off,
        };

        public void Sanitize()
        {
            if (Array.IndexOf(EqState.FilterTypes, Type) < 0) Type = "peaking";
            Freq = EqState.ClampRange(Freq, EqState.FreqMin, EqState.FreqMax);
            Q = EqState.ClampRange(Q, 0.1, 18);
            Gain = EqState.ClampRange(Gain, -18, 18);
        }

        // true when gain does nothing for this type (cut/pass/notch
        // shapes are set by freq + q alone)
        public bool GainApplies =>
            Type == "peaking" || Type == "lowshelf" || Type == "highshelf";
    }

    // eqV2 state, same shape as the web player / go eq.State:
    // {"v":2,"on":bool,"mode":"graphic"|"parametric","gain":0,
    //  "graphic":{"count":10,"gains":[...]},
    //  "parametric":{"filters":[{type,freq,q,gain,off?}]}}
    public sealed class EqState
    {
        public const int BandCount = 10;
        public const double MinDb = -12;
        public const double MaxDb = 12;
        public const double FreqMin = 20;
        public const double FreqMax = 20000;
        public const int MaxFilters = 32;

        public static readonly string[] FilterTypes =
        {
            "peaking", "lowshelf", "highshelf",
            "lowpass", "highpass", "bandpass", "notch",
        };

        // display labels only; daemon computes real band freqs
        public static readonly string[] BandLabels =
            { "31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };

        public bool On { get; set; }
        public string Mode { get; set; } = "graphic";
        public double Gain { get; set; }
        public double[] Gains { get; set; } = new double[BandCount];
        public List<EqFilter> Filters { get; set; } = DefaultFilters();

        // FL-style 7 band starter: hp, shelf, 3 peaking, shelf, lp
        public static List<EqFilter> DefaultFilters() => new List<EqFilter>
        {
            new EqFilter { Type = "highpass", Freq = 30, Q = 0.707 },
            new EqFilter { Type = "lowshelf", Freq = 120, Q = 0.707 },
            new EqFilter { Type = "peaking", Freq = 400, Q = 1 },
            new EqFilter { Type = "peaking", Freq = 1000, Q = 1 },
            new EqFilter { Type = "peaking", Freq = 3000, Q = 1 },
            new EqFilter { Type = "highshelf", Freq = 8000, Q = 0.707 },
            new EqFilter { Type = "lowpass", Freq = 18000, Q = 0.707 },
        };

        public EqState Clone()
        {
            var copy = new EqState
            {
                On = On,
                Mode = Mode,
                Gain = Gain,
                Gains = (double[])Gains.Clone(),
                Filters = new List<EqFilter>(),
            };
            foreach (var f in Filters) copy.Filters.Add(f.Clone());
            return copy;
        }

        public void Sanitize()
        {
            Mode = Mode == "parametric" ? "parametric" : "graphic";
            Gain = Clamp(Gain);
            if (Gains == null || Gains.Length != BandCount)
            {
                var next = new double[BandCount];
                if (Gains != null)
                    Array.Copy(Gains, next, Math.Min(Gains.Length, BandCount));
                Gains = next;
            }
            for (int i = 0; i < Gains.Length; i++) Gains[i] = Clamp(Gains[i]);
            if (Filters == null) Filters = DefaultFilters();
            if (Filters.Count > MaxFilters)
                Filters.RemoveRange(MaxFilters, Filters.Count - MaxFilters);
            foreach (var f in Filters) f.Sanitize();
        }

        public static double Clamp(double db) => ClampRange(db, MinDb, MaxDb);

        public static double ClampRange(double v, double lo, double hi) =>
            double.IsNaN(v) || double.IsInfinity(v) ? lo
            : Math.Min(hi, Math.Max(lo, v));

        // log-freq axis helpers for the curve editor
        public static double FreqToRatio(double freq) =>
            Math.Log(ClampRange(freq, FreqMin, FreqMax) / FreqMin) /
            Math.Log(FreqMax / FreqMin);

        public static double RatioToFreq(double ratio) =>
            FreqMin * Math.Pow(FreqMax / FreqMin, ClampRange(ratio, 0, 1));

        // summed magnitude response (db) of the enabled parametric
        // filters at freq, rbj biquads -- same coefficients the
        // daemon realizes, so the drawn curve is the heard curve.
        public double ResponseDb(double freq, double sampleRate = 48000)
        {
            double total = Gain;
            foreach (var f in Filters)
            {
                if (f.Off) continue;
                total += FilterResponseDb(f, freq, sampleRate);
            }
            return total;
        }

        public static double FilterResponseDb(EqFilter f, double freq,
            double sampleRate = 48000)
        {
            double a = Math.Pow(10, f.Gain / 40);
            double w = 2 * Math.PI * f.Freq / sampleRate;
            double sin = Math.Sin(w), cos = Math.Cos(w);
            double alpha = sin / (2 * f.Q);
            double b0, b1, b2, a0, a1, a2;
            switch (f.Type)
            {
                case "lowshelf":
                    double t1 = 2 * Math.Sqrt(a) * alpha;
                    b0 = a * ((a + 1) - (a - 1) * cos + t1);
                    b1 = 2 * a * ((a - 1) - (a + 1) * cos);
                    b2 = a * ((a + 1) - (a - 1) * cos - t1);
                    a0 = (a + 1) + (a - 1) * cos + t1;
                    a1 = -2 * ((a - 1) + (a + 1) * cos);
                    a2 = (a + 1) + (a - 1) * cos - t1;
                    break;
                case "highshelf":
                    double t2 = 2 * Math.Sqrt(a) * alpha;
                    b0 = a * ((a + 1) + (a - 1) * cos + t2);
                    b1 = -2 * a * ((a - 1) + (a + 1) * cos);
                    b2 = a * ((a + 1) + (a - 1) * cos - t2);
                    a0 = (a + 1) - (a - 1) * cos + t2;
                    a1 = 2 * ((a - 1) - (a + 1) * cos);
                    a2 = (a + 1) - (a - 1) * cos - t2;
                    break;
                case "lowpass":
                    b0 = (1 - cos) / 2; b1 = 1 - cos; b2 = (1 - cos) / 2;
                    a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                    break;
                case "highpass":
                    b0 = (1 + cos) / 2; b1 = -(1 + cos); b2 = (1 + cos) / 2;
                    a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                    break;
                case "bandpass":
                    b0 = alpha; b1 = 0; b2 = -alpha;
                    a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                    break;
                case "notch":
                    b0 = 1; b1 = -2 * cos; b2 = 1;
                    a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                    break;
                default: // peaking
                    b0 = 1 + alpha * a; b1 = -2 * cos; b2 = 1 - alpha * a;
                    a0 = 1 + alpha / a; a1 = -2 * cos; a2 = 1 - alpha / a;
                    break;
            }
            // |H(e^jw)|^2 via cosines, no complex type needed
            double cw = Math.Cos(2 * Math.PI * freq / sampleRate);
            double cw2 = Math.Cos(4 * Math.PI * freq / sampleRate);
            double num = b0 * b0 + b1 * b1 + b2 * b2
                + 2 * (b0 * b1 + b1 * b2) * cw + 2 * b0 * b2 * cw2;
            double den = a0 * a0 + a1 * a1 + a2 * a2
                + 2 * (a0 * a1 + a1 * a2) * cw + 2 * a0 * a2 * cw2;
            if (num <= 0 || den <= 0) return -60;
            return 10 * Math.Log10(num / den);
        }

        public JsonObject ToJsonNode()
        {
            Sanitize();
            var gains = new JsonArray();
            foreach (var g in Gains) gains.Add(Math.Round(g, 2));
            var filters = new JsonArray();
            foreach (var f in Filters)
            {
                var node = new JsonObject
                {
                    ["type"] = f.Type,
                    ["freq"] = Math.Round(f.Freq, 1),
                    ["q"] = Math.Round(f.Q, 3),
                    ["gain"] = Math.Round(f.Gain, 2),
                };
                if (f.Off) node["off"] = true;
                filters.Add(node);
            }
            return new JsonObject
            {
                ["v"] = 2,
                ["on"] = On,
                ["mode"] = Mode,
                ["gain"] = Math.Round(Gain, 2),
                ["graphic"] = new JsonObject
                {
                    ["count"] = BandCount,
                    ["gains"] = gains,
                },
                ["parametric"] = new JsonObject
                {
                    ["filters"] = filters,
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
                if (r.TryGetProperty("mode", out var mode) &&
                    mode.ValueKind == JsonValueKind.String)
                    state.Mode = mode.GetString() ?? "graphic";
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
                if (r.TryGetProperty("parametric", out var p) &&
                    p.ValueKind == JsonValueKind.Object &&
                    p.TryGetProperty("filters", out var filters) &&
                    filters.ValueKind == JsonValueKind.Array &&
                    filters.GetArrayLength() > 0)
                {
                    // empty array = old wpf graphic-only serialization,
                    // keep the default parametric bands instead
                    state.Filters = new List<EqFilter>();
                    foreach (var el in filters.EnumerateArray())
                    {
                        if (el.ValueKind != JsonValueKind.Object) continue;
                        var f = new EqFilter
                        {
                            Freq = StatusSnapshot.GetDouble(el, "freq", 1000),
                            Q = StatusSnapshot.GetDouble(el, "q", 1),
                            Gain = StatusSnapshot.GetDouble(el, "gain"),
                            Off = StatusSnapshot.GetBool(el, "off"),
                        };
                        if (el.TryGetProperty("type", out var t) &&
                            t.ValueKind == JsonValueKind.String)
                            f.Type = t.GetString() ?? "peaking";
                        state.Filters.Add(f);
                    }
                    if (state.Filters.Count == 0)
                        state.Filters = DefaultFilters();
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

        private static EqFilter F(string type, double freq, double q,
            double gain = 0) =>
            new EqFilter { Type = type, Freq = freq, Q = q, Gain = gain };

        // parametric presets, FL-ish starting points
        public static readonly IReadOnlyDictionary<string, Func<List<EqFilter>>>
            Parametric = new Dictionary<string, Func<List<EqFilter>>>
            {
                ["flat"] = () => EqState.DefaultFilters(),
                ["bass"] = () => new List<EqFilter>
                {
                    F("highpass", 25, 0.707),
                    F("lowshelf", 100, 0.707, 6),
                    F("peaking", 250, 1, 2),
                    F("peaking", 1000, 1, 0),
                    F("highshelf", 8000, 0.707, 1),
                },
                ["vocal"] = () => new List<EqFilter>
                {
                    F("highpass", 80, 0.707),
                    F("peaking", 300, 1, -2),
                    F("peaking", 1200, 0.9, 2),
                    F("peaking", 3500, 1, 4),
                    F("highshelf", 9000, 0.707, 2),
                },
                ["lofi"] = () => new List<EqFilter>
                {
                    F("highpass", 120, 0.707),
                    F("lowshelf", 200, 0.707, 3),
                    F("peaking", 800, 0.8, 2),
                    F("lowpass", 3500, 0.707),
                },
                ["telephone"] = () => new List<EqFilter>
                {
                    F("highpass", 400, 0.9),
                    F("peaking", 1500, 0.8, 4),
                    F("lowpass", 3000, 0.9),
                },
                ["deharsh"] = () => new List<EqFilter>
                {
                    F("peaking", 2500, 2, -3),
                    F("peaking", 4500, 2.5, -4),
                    F("peaking", 7000, 3, -3),
                    F("highshelf", 10000, 0.707, -2),
                },
            };

        public static bool TryApplyParametric(string name, EqState state)
        {
            if (!Parametric.TryGetValue((name ?? "").ToLowerInvariant(),
                    out var make))
                return false;
            state.Filters = make();
            state.Mode = "parametric";
            state.Sanitize();
            return true;
        }
    }
}
