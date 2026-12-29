using System;

namespace CasuDeck.LaPet
{
    // z modality (oz dec 27-28 2026, spec slice 5):
    // position is (x, y, z), scale is how z renders.
    // scale alone reads as growing, so the couplings
    // are the modality: screen-speed scales with z
    // (same world-speed), y drifts toward a horizon
    // as z recedes (soft floor, acts may override),
    // glyph density shifts (near larger/sparser, far
    // finer). depth is never colour alone
    // (protanomaly): scale + density + horizon-y are
    // the channels.
    //
    // z in [-1, 1]: -1 far, 0 neutral plane, +1 near.
    // cat and toy both track z (oz dec 28); contact
    // batting tests paw and toy in the same depth
    // plane, bat impulse carries a z component, and
    // resting surfaces carry their z so an anchored
    // body keeps its surface's depth.
    public static class PetDepth
    {
        public const double MinZ = -1;
        public const double MaxZ = 1;
        // readability floor / screen-eating ceiling
        public const double MinScale = 0.55;
        public const double MaxScale = 1.65;
        // paw/toy depth-plane tolerance: inside it
        // contact can land, outside it whiffs past
        public const double PlaneTolerance = 0.38;

        public static double ClampZ(double z) =>
            PetMath.Clamp(z, MinZ, MaxZ);

        // exponential scale: equal z steps read as
        // equal depth steps, neutral plane = 1.
        public static double Scale(double z,
            double intensityPct = 100)
        {
            var t = ClampZ(z) *
                PetMath.Clamp(intensityPct, 0, 200) /
                100;
            var s = Math.Exp(t * 0.5);
            return PetMath.Clamp(s, MinScale,
                MaxScale);
        }

        // same world-speed at any depth: screen
        // speed is the scale, so far is slow/small,
        // near is fast/huge.
        public static double SpeedFactor(double z,
            double intensityPct = 100) =>
            Scale(z, intensityPct);

        // horizon drift in dips: far rises toward
        // the horizon line, near sinks below it.
        // soft: caller adds it as a render offset,
        // acts/locomotion keep owning real y.
        public static double HorizonOffset(double z,
            double domainHeight,
            double intensityPct = 100)
        {
            var t = ClampZ(z) *
                PetMath.Clamp(intensityPct, 0, 200) /
                100;
            return t * Math.Max(0, domainHeight) *
                0.06;
        }

        // glyph grid columns: near sparser (bigger
        // glyphs), far finer. base 28 at neutral.
        public static int GlyphCols(double z,
            double intensityPct = 100)
        {
            var t = ClampZ(z) *
                PetMath.Clamp(intensityPct, 0, 200) /
                100;
            var cols = 28 * (1 - 0.22 * t);
            return (int)Math.Round(
                PetMath.Clamp(cols, 20, 38));
        }

        // ease z toward target at bounded rate
        // (depth travel takes time; no teleport pop)
        public static double Step(double z,
            double target, double dtSec,
            double ratePerSec = 0.55)
        {
            var d = ClampZ(target) - ClampZ(z);
            var maxStep = Math.Max(0, ratePerSec) *
                Math.Max(0, dtSec);
            if (Math.Abs(d) <= maxStep)
                return ClampZ(target);
            return ClampZ(z + Math.Sign(d) *
                maxStep);
        }

        // contact depth plane: quality multiplier
        // 0..1, 0 = whiff past (paw nearer/farther
        // than the toy plane), 1 = same plane.
        public static double PlaneQuality(
            double pawZ, double toyZ)
        {
            var d = Math.Abs(ClampZ(pawZ) -
                ClampZ(toyZ));
            if (d >= PlaneTolerance) return 0;
            return 1 - d / PlaneTolerance;
        }

        // bat impulse z component: depth param in
        // [-100, 100] (negative = away/shrinking,
        // positive = toward viewer), scaled by
        // strength + contact quality like xy is.
        public static double ImpulseVz(
            double strength, double depthParam,
            double quality)
        {
            var q = PetMath.Clamp01(quality);
            var scale = 0.30 + 0.70 * q;
            return PetMath.Clamp(depthParam,
                    -100, 100) / 100 *
                (0.4 + PetMath.Clamp(strength,
                    0, 100) / 100) * 1.6 * scale;
        }

        // toy z physics step: vz in z-units/s,
        // damped, soft bounce at the limits so a
        // full-send away settles far, not vanishes.
        public static (double Z, double Vz) StepToy(
            double z, double vz, double dtSec)
        {
            if (dtSec <= 0) return (ClampZ(z), vz);
            vz *= Math.Exp(-1.1 * dtSec);
            z += vz * dtSec;
            if (z < MinZ)
            {
                z = MinZ;
                vz = Math.Abs(vz) * 0.35;
            }
            if (z > MaxZ)
            {
                z = MaxZ;
                vz = -Math.Abs(vz) * 0.35;
            }
            if (Math.Abs(vz) < 0.02) vz = 0;
            return (ClampZ(z), vz);
        }

        // stationary/display acts lock z for their
        // duration (oz dec 29: drifted in z while
        // sleeping and during keyboard display --
        // those stay still). lock beats whim and
        // beats the kind opinion: no z travel
        // mid-sleep to reach an opinion plane.
        public static bool LocksZ(string kind) =>
            kind is "cat-loaf" or "cat-sleep-curl"
                or "nap" or "cat-stare"
                or "cat-knead" or "keyboard"
                or "cat-perch" or "examine"
            || kind.StartsWith("viz-");

        // act depth targets: what an act wants z
        // to do while it runs. null = act has no
        // depth opinion, whim drift owns z.
        // sampled param (depth -100..100) overrides
        // the kind default when declared.
        public static double? ActTarget(string kind,
            double? depthParam)
        {
            if (depthParam is { } p)
                return ClampZ(p / 100);
            return kind switch
            {
                // zoomies toward the viewer, growing
                "cat-zoomies" => 0.85,
                // loaf at max near scale
                "cat-loaf" => 1.0,
                "nap" => 0.6,
                // hide-peek far and tiny
                "shrink-peek" => -0.85,
                "cat-stare" => -0.4,
                "cat-sleep-curl" => 0.5,
                _ => null,
            };
        }
    }
}
