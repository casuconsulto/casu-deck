using System;
using System.Collections.Generic;
using CasuDeck.Contracts;

namespace Laplaya.Core.Pet
{
    // audio-reactive pet (oz dec 19 16:16 cst: bobbing /
    // colours / other things animate from what is
    // playing; la.playa source now, system-wide
    // loopback later behind the same host seam).
    // pure mapping here: host publishes AudioBandsFrame
    // (contracts), pet smooths + maps to render params.
    // battery mood composes underneath -- audio
    // modulates motion/density, never replaces mood.
    // shared parameter names with web pet:
    // audioReactive / audioIntensity (ini snake_case).
    public sealed class PetAudioParams
    {
        public double Bass;    // 0..1 smoothed
        public double Mids;
        public double Highs;
        public double Level;
        public double Beat;    // onset impulse, decays
        public bool Active;    // playing + audible
        public double[] Spectrum = Array.Empty<double>();
        public double[] Scope = Array.Empty<double>();
        public double[] Wave = Array.Empty<double>();
    }

    public sealed class PetAudioMapper
    {
        private double _bass, _mids, _highs, _level;
        private double _prevBass, _beat;
        private DateTime _lastFrame = DateTime.MinValue;
        private readonly List<double[]> _gram = new();
        public const int GramColumns = 28;

        public PetAudioParams Current { get; } = new();

        // one host frame (~20fps cap shell-side).
        // silence/pause: frame arrives not-playing or
        // near-floor; params decay in Tick, never snap.
        public void Push(AudioBandsFrame f, DateTime now)
        {
            _lastFrame = now;
            double Blend(double cur, double target,
                double attack, double decay) =>
                cur + (target - cur) *
                    (target > cur ? attack : decay);
            var audible = f.Playing && f.Level > 0.02;
            _bass = Blend(_bass,
                audible ? f.Bass : 0, 0.55, 0.18);
            _mids = Blend(_mids,
                audible ? f.Mids : 0, 0.5, 0.16);
            _highs = Blend(_highs,
                audible ? f.Highs : 0, 0.6, 0.22);
            _level = Blend(_level,
                audible ? f.Level : 0, 0.5, 0.15);
            // onset: bass jump over recent level
            var jump = _bass - _prevBass;
            if (audible && jump > 0.10)
                _beat = Math.Min(1,
                    _beat + jump * 2.2);
            _prevBass = _bass;
            Current.Bass = _bass;
            Current.Mids = _mids;
            Current.Highs = _highs;
            Current.Level = _level;
            Current.Active = audible ||
                _level > 0.03;
            Current.Spectrum = f.Spectrum ??
                Array.Empty<double>();
            Current.Scope = f.Scope ??
                Array.Empty<double>();
            Current.Wave = f.Wave ??
                Array.Empty<double>();
            if (audible &&
                Current.Spectrum.Length > 0)
            {
                _gram.Add((double[])Current.Spectrum
                    .Clone());
                if (_gram.Count > GramColumns)
                    _gram.RemoveAt(0);
            }
        }

        // per render frame: beat impulse + stale-frame
        // decay (host stopped / paused / daemon gone)
        public void Tick(DateTime now, double dtSec)
        {
            _beat *= Math.Pow(0.02, dtSec);
            if (_beat < 0.01) _beat = 0;
            Current.Beat = _beat;
            if (_lastFrame != DateTime.MinValue &&
                (now - _lastFrame).TotalSeconds > 0.6)
            {
                var k = Math.Pow(0.01, dtSec);
                _bass *= k; _mids *= k;
                _highs *= k; _level *= k;
                Current.Bass = _bass;
                Current.Mids = _mids;
                Current.Highs = _highs;
                Current.Level = _level;
                Current.Active = _level > 0.03;
            }
        }

        public IReadOnlyList<double[]> Gram => _gram;

        // render mapping, intensity 0..2 (100% = 1).
        // defaults are tacitus inference, labeled in
        // spec/options. reduced motion: no bob/hop,
        // density/sparkle only at half strength --
        // motion is the vestibular part, glyph churn
        // is texture.
        public (double BobPx, double HopPx,
            double Churn, double Density,
            double Sparkle, double Brightness)
            Map(double intensity, bool reducedMotion,
                double sizePx)
        {
            var i = PetMath.Clamp(intensity, 0, 2);
            if (!Current.Active || i <= 0)
                return (0, 0, 1, 0, 0, 0);
            var bob = reducedMotion ? 0 :
                Current.Bass * i * sizePx * 0.045;
            var hop = reducedMotion ? 0 :
                Current.Beat * i * sizePx * 0.06;
            var churn = 1 + Current.Mids * i *
                (reducedMotion ? 0.8 : 2.2);
            var density = Current.Mids * i *
                (reducedMotion ? 0.03 : 0.06);
            var sparkle = Current.Highs * i *
                (reducedMotion ? 0.5 : 1);
            // brightness rides level; motion/density
            // carry the read (protanomaly: never
            // colour-only)
            var bright = Current.Level * i * 0.25;
            return (bob, hop, churn, density,
                sparkle, bright);
        }
    }

    // glyph-field visualizer forms (oz dec 19 16:17
    // cst: turn into la.playa visualizers as a glyph
    // field with his own flair). modes mirror
    // VisualizerWindow.Modes: spectrum / scope /
    // spectrogram / waveform (mixer/panel/343 are
    // window layouts, not forms). density 0..1 per
    // cell; eye holes + palette + battery applied by
    // the canvas over this field.
    public static class PetVizField
    {
        public static readonly string[] Modes =
        {
            "spectrum", "scope", "spectrogram",
            "waveform",
        };

        private static double At(double[] a, double t)
        {
            if (a.Length == 0) return 0;
            var x = PetMath.Clamp01(t) *
                (a.Length - 1);
            var i = (int)x;
            var f = x - i;
            var j = Math.Min(i + 1, a.Length - 1);
            return a[i] * (1 - f) + a[j] * f;
        }

        // spectrogram intensity encoding (oz dec 19
        // 16:30 cst: "reads odd in ascii... it is
        // color coded so it needs to work with that
        // in mind"; protanomaly: nothing by colour
        // alone). magnitude -> glyph weight class,
        // legible monochrome; colour is secondary
        // reinforcement only, applied canvas-side.
        // thresholds widen at the top: spectrum
        // magnitudes bunch high, equal steps would
        // saturate everything to @.
        public const string IntensityRamp = " .:+#%@";
        private static readonly double[] ClassEdges =
            { 0.03, 0.12, 0.28, 0.45, 0.65, 0.85 };

        // 0 = void .. 6 = hottest. monotonic.
        public static int IntensityClass(double mag)
        {
            var c = 0;
            foreach (var e in ClassEdges)
                if (mag >= e) c++;
            return c;
        }

        public static char IntensityGlyph(double mag) =>
            IntensityRamp[IntensityClass(mag)];

        // viz anchor (oz dec 19 16:31 cst: "when he
        // is doing a visualization thing he probably
        // shouldn't move around... weird to see a
        // spectrum flying around"). any viz form
        // active = locomotion suspended in place;
        // internal bob/churn animation stays. user
        // drag moves the anchor (form continues
        // there) -- grabbing him is intent, not a
        // cancel. re-form resumes movement.
        public static bool Anchors(
            IEnumerable<string> actKinds)
        {
            foreach (var k in actKinds)
                if (k.StartsWith("viz-")) return true;
            return false;
        }

        // nx,ny in -0.5..0.5 cell centres
        public static double Density(string mode,
            double nx, double ny, PetAudioParams p,
            IReadOnlyList<double[]> gram)
        {
            var u = nx + 0.5;       // 0..1 left->right
            var v = 0.5 - ny;       // 0..1 bottom->top
            switch (mode)
            {
                case "spectrum":
                {
                    // silhouette bars from the floor,
                    // peak cap brighter (density 1)
                    var h = At(p.Spectrum, u);
                    if (v <= h)
                        return 0.45 + 0.55 *
                            (1 - v / Math.Max(h, 0.01));
                    return Math.Abs(v - h) < 0.04
                        ? 1 : 0;
                }
                case "scope":
                {
                    var y = At(p.Scope, u); // -1..1
                    var target = 0.5 + y * 0.42;
                    var d = Math.Abs(v - target);
                    return d < 0.05 ? 1 :
                        d < 0.12 ? 0.45 : 0;
                }
                case "waveform":
                {
                    var amp = Math.Abs(At(p.Wave, u));
                    var d = Math.Abs(v - 0.5);
                    return d <= amp * 0.48
                        ? 0.5 + 0.5 *
                            (1 - d / Math.Max(
                                amp * 0.48, 0.01))
                        : 0;
                }
                case "spectrogram":
                {
                    if (gram.Count == 0) return 0;
                    // history left(old)->right(new),
                    // one column per gram frame
                    var col = Math.Min(gram.Count - 1,
                        (int)(u * gram.Count));
                    // top = high freq; spectrum bins
                    // are log bands daemon-side
                    return At(gram[col], v);
                }
                default:
                    return 0;
            }
        }
    }
}
