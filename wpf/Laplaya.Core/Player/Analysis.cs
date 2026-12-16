using System;
using System.Text.Json;

namespace Laplaya.Core.Player
{
    // one visualizer frame from the daemon `analysis` verb
    // (oz dec 15 2026). pre = summed decks x master before the
    // eq biquads; post = actual output. the eq background draws
    // post only -- it must move as nodes move, showing what the
    // eq did, not what came in. pure parse/math here; polling
    // and painting live in the wpf app.
    public sealed class AnalysisFrame
    {
        public long Seq { get; set; }
        public int SampleRate { get; set; } = 48000;
        public int Bands { get; set; }
        public double FreqMin { get; set; } = 20;
        public double FreqMax { get; set; } = 20000;
        public double DbFloor { get; set; } = -90;
        public double[] PreDb { get; set; } = Array.Empty<double>();
        public double[] PostDb { get; set; } = Array.Empty<double>();
        public double[] ScopeL { get; set; } = Array.Empty<double>();
        public double[] ScopeR { get; set; } = Array.Empty<double>();
        public double[] WaveMin { get; set; } = Array.Empty<double>();
        public double[] WaveMax { get; set; } = Array.Empty<double>();
        public double RmsL { get; set; }
        public double RmsR { get; set; }
        public double PeakL { get; set; }
        public double PeakR { get; set; }
        // mixer readout extras riding the same response
        public bool Playing { get; set; }
        public double Volume { get; set; }
        public bool Muted { get; set; }
        public double[] DeckGains { get; set; } = new double[] { 1, 0 };
        public int ActiveDeck { get; set; }
        public bool Fading { get; set; }
        public bool CrossfadeOn { get; set; }
        public double CrossfadeSecs { get; set; }
        public bool EqOn { get; set; }
        public string EqMode { get; set; } = "";
        public string Title { get; set; } = "";

        // mirrors go BandCenterFreq so spectrum x == eq node x
        public double BandCenterFreq(int band)
        {
            if (Bands <= 1) return FreqMin;
            double ratio = (double)band / (Bands - 1);
            return FreqMin * Math.Pow(FreqMax / FreqMin, ratio);
        }

        // 0 at floor, 1 at 0db. display range for spectrum fill:
        // -72..0 reads better than the full -90 floor (FL-ish).
        public double DbToRatio(double db, double displayFloor = -72)
        {
            double r = (db - displayFloor) / (0 - displayFloor);
            return r < 0 ? 0 : r > 1 ? 1 : r;
        }

        public static AnalysisFrame? Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return null;
                if (!root.TryGetProperty("analysis", out var a) ||
                    a.ValueKind != JsonValueKind.Object)
                    return null;
                var f = new AnalysisFrame
                {
                    Seq = GetLong(a, "seq"),
                    SampleRate = (int)GetNum(a, "sample_rate", 48000),
                    Bands = (int)GetNum(a, "bands"),
                    FreqMin = GetNum(a, "freq_min", 20),
                    FreqMax = GetNum(a, "freq_max", 20000),
                    DbFloor = GetNum(a, "db_floor", -90),
                    PreDb = GetArray(a, "pre_db"),
                    PostDb = GetArray(a, "post_db"),
                    ScopeL = GetArray(a, "scope_l"),
                    ScopeR = GetArray(a, "scope_r"),
                    WaveMin = GetArray(a, "wave_min"),
                    WaveMax = GetArray(a, "wave_max"),
                    RmsL = GetNum(a, "rms_l"),
                    RmsR = GetNum(a, "rms_r"),
                    PeakL = GetNum(a, "peak_l"),
                    PeakR = GetNum(a, "peak_r"),
                    Playing = GetBool(root, "playing"),
                    Volume = GetNum(root, "volume"),
                    Muted = GetBool(root, "muted"),
                    DeckGains = GetArray(root, "deck_gains"),
                    ActiveDeck = (int)GetNum(root, "active_deck"),
                    Fading = GetBool(root, "fading"),
                    CrossfadeOn = GetBool(root, "crossfade_on"),
                    CrossfadeSecs = GetNum(root, "crossfade_secs"),
                    EqOn = GetBool(root, "eq_on"),
                    EqMode = GetString(root, "eq_mode"),
                    Title = GetString(root, "title"),
                };
                if (f.Bands <= 0) f.Bands = f.PostDb.Length;
                if (f.DeckGains.Length < 2)
                    f.DeckGains = new double[] { 1, 0 };
                return f;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static double GetNum(JsonElement o, string key,
            double fallback = 0) =>
            o.TryGetProperty(key, out var v) &&
            v.ValueKind == JsonValueKind.Number
                ? v.GetDouble() : fallback;

        private static long GetLong(JsonElement o, string key) =>
            o.TryGetProperty(key, out var v) &&
            v.ValueKind == JsonValueKind.Number
                ? (long)v.GetDouble() : 0;

        private static bool GetBool(JsonElement o, string key) =>
            o.TryGetProperty(key, out var v) &&
            v.ValueKind == JsonValueKind.True;

        private static string GetString(JsonElement o, string key) =>
            o.TryGetProperty(key, out var v) &&
            v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? "" : "";

        private static double[] GetArray(JsonElement o, string key)
        {
            if (!o.TryGetProperty(key, out var v) ||
                v.ValueKind != JsonValueKind.Array)
                return Array.Empty<double>();
            var arr = new double[v.GetArrayLength()];
            int i = 0;
            foreach (var item in v.EnumerateArray())
                arr[i++] = item.ValueKind == JsonValueKind.Number
                    ? item.GetDouble() : 0;
            return arr;
        }
    }

    // spectrum ballistics: fast attack (eq changes read
    // instantly), slower decay, peak hold with fall. per-band.
    public sealed class SpectrumSmoother
    {
        private double[] _value = Array.Empty<double>();
        private double[] _peak = Array.Empty<double>();

        public double[] Value => _value;
        public double[] Peak => _peak;

        // attack/decay are per-frame blend factors 0..1 at the
        // caller's poll rate (~30fps): attack .65, decay .18.
        public void Push(double[] db, double attack = 0.65,
            double decay = 0.18, double peakFallDb = 0.9)
        {
            if (db == null) return;
            if (_value.Length != db.Length)
            {
                _value = (double[])db.Clone();
                _peak = (double[])db.Clone();
                return;
            }
            for (int i = 0; i < db.Length; i++)
            {
                double blend = db[i] > _value[i] ? attack : decay;
                _value[i] += (db[i] - _value[i]) * blend;
                if (_value[i] >= _peak[i]) _peak[i] = _value[i];
                else _peak[i] = Math.Max(_value[i], _peak[i] - peakFallDb);
            }
        }

        public void Reset()
        {
            _value = Array.Empty<double>();
            _peak = Array.Empty<double>();
        }
    }


    // spectrum display modes (oz dec 16 2026): silhouette =
    // filled shape, height is amplitude; heat = FL Parametric
    // EQ 2 style -- x is still log freq, the column takes the
    // whole y, amplitude is color: red most energy, blue
    // least (inverse of visible light, apt for db quoted
    // negative). persisted [ui] spectrum_mode, shared by the
    // eq background and the visualizer spectrum.
    public static class SpectrumDisplay
    {
        public const string Silhouette = "silhouette";
        public const string Heat = "heat";

        public static string Normalize(string? mode) =>
            string.Equals((mode ?? "").Trim(), Heat,
                StringComparison.OrdinalIgnoreCase)
                ? Heat : Silhouette;

        public static string Toggle(string? mode) =>
            Normalize(mode) == Heat ? Silhouette : Heat;

        // t 0..1 (DbToRatio: 0 = floor, 1 = 0db) -> rgb.
        // deep blue -> blue -> cyan -> green -> yellow ->
        // orange -> red. pure, so tests pin the ends:
        // least energy blue-dominant, most red-dominant.
        public static (byte R, byte G, byte B) HeatColor(double t)
        {
            (double R, double G, double B)[] stops =
            {
                (10, 10, 60), (0, 60, 255), (0, 220, 255),
                (0, 230, 90), (250, 230, 0), (255, 120, 0),
                (255, 0, 0),
            };
            double pos = Math.Max(0, Math.Min(0.999, t)) *
                (stops.Length - 1);
            int i = (int)pos;
            double f = pos - i;
            byte Mix(double a, double b) =>
                (byte)Math.Round(a + (b - a) * f);
            return (Mix(stops[i].R, stops[i + 1].R),
                Mix(stops[i].G, stops[i + 1].G),
                Mix(stops[i].B, stops[i + 1].B));
        }
    }

    // meter ballistics for rms/peak bars (mixer readout).
    public sealed class MeterSmoother
    {
        public double Value { get; private set; }
        public double Peak { get; private set; }

        public void Push(double level, double decay = 0.82,
            double peakDecay = 0.965)
        {
            Value = Math.Max(level, Value * decay);
            Peak = Math.Max(level, Peak * peakDecay);
            if (Value < 0.0005) Value = 0;
            if (Peak < 0.0005) Peak = 0;
        }
    }
}
