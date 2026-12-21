using System;
using System.Collections.Generic;
using System.Globalization;
using Laplaya.Core.Pet;

namespace CasuDeck.LaPet
{
    // viz form durations + waveform readability
    // (oz dec 21 00:44 cst: "viz behaviors stay
    // longer, likes seeing them; waveform doesn't
    // read, bunch of blocks not waveform").
    // module-local on purpose, cat-perch precedent:
    // core registry dur 8-9s (range 5.6-12.6s) and
    // core PetVizField waveform density stay as
    // shipped; the module overrides sampled
    // duration + waveform rendering, so this
    // publishes on the la.pet module channel and
    // the snapshot does not bump. ids/param names
    // stable for a later core move.
    //
    // waveform root causes, verified in code:
    // 1. canvas fed field-span coords (nx,ny in
    //    +-0.8) into a density fn documented for
    //    +-0.5: u clamped, so the outer ~19% of
    //    columns on each side repeated the edge
    //    amplitude as a solid slab -- blocks.
    // 2. fill density 0.5..1.0 across the whole
    //    mirrored column with no contour emphasis
    //    and no zero line: a filled rectangle
    //    stack, envelope edge invisible.
    // 3. blocks/meat_printer glyph palettes draw
    //    alpha rects per cell, so the form was
    //    literally rectangles.
    // fix: body-sized viz viewport (outside = 0,
    // no clamp slabs), mirrored area + bright
    // connected contour at +-height + visible
    // zero line, glyph-weight ramp forced for
    // waveform cells regardless of palette.
    public static class PetVizDurations
    {
        public static bool IsViz(string id) =>
            id is "viz-spectrum" or "viz-scope" or
                "viz-spectrogram" or "viz-waveform";

        // default sampled ranges, seconds. tacitus
        // inference from oz dec 21 ("stay longer,
        // likes seeing them"), labelled as such in
        // the registry window; spectrogram longer
        // because its history needs time to fill.
        // was 5.6-11.2s (8s acts) / 6.3-12.6s
        // (spectrogram) via core 0.7-1.4x DurMs.
        public static (double MinSec, double MaxSec)
            DefaultRange(string id) => id switch
            {
                "viz-spectrogram" => (35, 90),
                "viz-spectrum" => (25, 60),
                "viz-scope" => (25, 60),
                "viz-waveform" => (25, 60),
                _ => (0, 0),
            };

        // editable bounds for the registry sliders
        public const double ParamMinSec = 5;
        public const double ParamMaxSec = 180;

        // effective range: duration_min/duration_max
        // params (seconds) over the defaults,
        // ordered so min <= max whatever was set
        public static (double MinSec, double MaxSec)
            Range(string id,
                PetBehaviorOverrides overrides)
        {
            var d = DefaultRange(id);
            var lo = overrides.Param(id,
                "duration_min", d.MinSec);
            var hi = overrides.Param(id,
                "duration_max", d.MaxSec);
            lo = Math.Max(ParamMinSec,
                Math.Min(ParamMaxSec, lo));
            hi = Math.Max(ParamMinSec,
                Math.Min(ParamMaxSec, hi));
            return lo <= hi ? (lo, hi) : (hi, lo);
        }

        public static int SampleMs(string id,
            PetBehaviorOverrides overrides,
            Func<double> rng)
        {
            var (lo, hi) = Range(id, overrides);
            var sec = lo + PetMath.Clamp01(rng()) *
                (hi - lo);
            return (int)Math.Round(sec * 1000);
        }

        public static string RangeLabel(string id,
            PetBehaviorOverrides overrides)
        {
            var (lo, hi) = Range(id, overrides);
            return lo.ToString("0",
                    CultureInfo.InvariantCulture) +
                "-" + hi.ToString("0",
                    CultureInfo.InvariantCulture) +
                "s";
        }
    }

    // waveform glyph field: mirrored peak-envelope
    // area with a bright contour and a zero line.
    // wave[] is the host peak envelope 0..1
    // (contracts AudioBandsFrame.Wave); u,v in
    // 0..1 (left->right, bottom->top).
    public static class PetWaveform
    {
        // half-height floor so silence still shows
        // a nub on the zero line, and ceiling so
        // peaks stay inside the viewport
        public const double MinHalf = 0.035;
        public const double MaxHalf = 0.46;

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

        // envelope at u, lightly bridged with
        // neighbours so the contour is connected
        // between columns instead of stepping
        // block-to-block; bridging only ever
        // raises a valley toward its neighbours,
        // peaks keep their height.
        public static double EnvelopeAt(
            double[] wave, double u)
        {
            var here = Math.Abs(At(wave, u));
            var left = Math.Abs(At(wave,
                u - 1.0 / 56));
            var right = Math.Abs(At(wave,
                u + 1.0 / 56));
            var bridge = 0.5 * (left + right);
            return PetMath.Clamp01(Math.Max(here,
                bridge * 0.82));
        }

        // rendered half-height (fraction of field
        // height) for a column at u: follows the
        // envelope, monotonic in amplitude.
        public static double HalfHeight(
            double[] wave, double u) =>
            MinHalf + (MaxHalf - MinHalf) *
                EnvelopeAt(wave, u);

        public static double[] ColumnHeights(
            double[] wave, int cols)
        {
            var heights = new double[Math.Max(1, cols)];
            for (var c = 0; c < heights.Length; c++)
                heights[c] = HalfHeight(wave,
                    (c + 0.5) / heights.Length);
            return heights;
        }

        // density 0..1 (oz dec 21 screenshot:
        // block rows, contour still not readable
        // at 28-col grid): a continuous LINE
        // envelope, not filled block rows. fill
        // is faint texture only; the ink lives
        // on the curve -- gaussian core around
        // the envelope segment between
        // neighbouring columns, perpendicular
        // distance so steep risers stay
        // connected instead of stepping. zero
        // line thin. eye holes are carved by
        // the canvas over this, unconditional.
        public static double Density(
            double[] wave, double u, double v)
        {
            if (u < 0 || u > 1 || v < 0 || v > 1)
                return 0;
            var half = HalfHeight(wave, u);
            var d = Math.Abs(v - 0.5);
            var density = 0.0;
            if (d <= half)
            {
                // faint area texture: reads as
                // body, never competes with line
                density = 0.06 + 0.10 *
                    (1 - d / Math.Max(half, 0.01));
            }
            // line envelope: distance from
            // (u,d) to the curve segment through
            // neighbouring column heights
            var du = 1.0 / 28;
            var slope = (HalfHeight(wave, u + du) -
                HalfHeight(wave, u - du)) /
                (2 * du);
            var dist = Math.Abs(d - half) /
                Math.Sqrt(1 + slope * slope);
            var line = Math.Exp(
                -Math.Pow(dist / 0.032, 2));
            density = Math.Max(density, line);
            // zero-crossing line: always present,
            // thin, under the envelope line
            if (d < 0.020)
                density = Math.Max(density, 0.88);
            density = PetMath.Clamp01(density);
            // gaussian tail is not ink: far
            // outside the envelope reads void
            return density < 0.001 ? 0 : density;
        }
    }

    // viz viewport mapping: canvas field coords
    // (nx,ny, body radius ~0.44, field half 0.8)
    // -> viz uv. the form is body-sized; outside
    // the viewport density is 0 instead of the
    // old clamp, which repeated edge values as
    // slabs. waveform renders module-side
    // (PetWaveform); other modes keep core
    // PetVizField density at correct coords.
    public static class PetVizViewport
    {
        public const double HalfExtent = 0.46;

        public static bool TryMap(double nx, double ny,
            out double u, out double v)
        {
            u = nx / (2 * HalfExtent) + 0.5;
            v = 0.5 - ny / (2 * HalfExtent);
            return u >= 0 && u <= 1 &&
                v >= 0 && v <= 1;
        }

        public static double Density(string mode,
            double nx, double ny, PetAudioParams p,
            IReadOnlyList<double[]> gram)
        {
            if (!TryMap(nx, ny, out var u, out var v))
                return 0;
            if (mode == "waveform")
                return PetWaveform.Density(
                    p.Wave, u, v);
            // core density takes nx,ny in +-0.5
            return PetVizField.Density(mode,
                u - 0.5, 0.5 - v, p, gram);
        }
    }
}
