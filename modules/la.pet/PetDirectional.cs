using System;
using Laplaya.Core.Pet;

namespace CasuDeck.LaPet
{
    // directional locomotion (oz dec 20 13:48 cst:
    // "the pet should have a walking animation for
    // each cardinal direction and rotate between
    // them as it moves as smoothly as possible").
    // heading is a continuous angle (0 = east,
    // pi/2 = south toward viewer, pi = west,
    // -pi/2 = north away); the quad density field
    // is a weighted blend of four cardinal gait
    // fields, weights cos^2/sin^2 so diagonals are
    // even blends and heading changes morph the
    // silhouette instead of snap-flipping it.
    // gait phase is untouched by heading -- legs
    // keep their cycle through a turn.
    // module-local on purpose: pet-only change
    // publishes to the module channel, no snapshot.
    public static class PetDirectional
    {
        // turn rate rad/sec (oz dec 20 14:28
        // cst: facing left while moving right
        // read odd -- 3.5 rad/s reversal took
        // ~0.9s at up to 1800 dip/s travel).
        // base 8 + error-scaled to 14: reversal
        // ~0.3s, small corrections stay smooth
        // blend, hysteresis is the speed gate
        // in the window, not turn lag
        public const double TurnRateRadSec = 8;

        public static (double E, double S,
            double W, double N) Weights(
            double heading)
        {
            var c = Math.Cos(heading);
            var s = Math.Sin(heading);
            var e = Math.Max(0, c); e *= e;
            var w = Math.Max(0, -c); w *= w;
            var so = Math.Max(0, s); so *= so;
            var n = Math.Max(0, -s); n *= n;
            var sum = e + w + so + n;
            if (sum <= 0) return (1, 0, 0, 0);
            return (e / sum, so / sum, w / sum,
                n / sum);
        }

        // shortest-arc turn toward target, rate
        // limited; returns new heading
        public static double TurnToward(
            double heading, double target,
            double dtSec)
        {
            var diff = target - heading;
            while (diff > Math.PI)
                diff -= Math.PI * 2;
            while (diff < -Math.PI)
                diff += Math.PI * 2;
            var rate = TurnRateRadSec +
                6 * Math.Abs(diff) / Math.PI;
            var step = rate * Math.Max(0, dtSec);
            return heading + Math.Clamp(diff,
                -step, step);
        }

        public static double QuadDensity(
            double nx, double ny,
            PetForms.CatPose pose, double phase,
            double amplitude, double heading)
        {
            var (e, s, w, n) = Weights(heading);
            var d = 0.0;
            if (e > 0.001)
                d += e * PetForms.QuadDensity(
                    nx, ny, pose, phase, amplitude);
            if (w > 0.001)
                d += w * PetForms.QuadDensity(
                    -nx, ny, pose, phase, amplitude);
            if (s > 0.001)
                d += s * SouthDensity(nx, ny,
                    pose, phase, amplitude);
            if (n > 0.001)
                d += n * NorthDensity(nx, ny,
                    pose, phase, amplitude);
            return PetMath.Clamp01(d);
        }

        // eye anchors per cardinal, blended the
        // same way; north = back of head, eyes
        // converge + fade (visibility weight)
        public static (double Cx, double Cy,
            double Sep, double Visible) Eyes(
            double heading)
        {
            var (e, s, w, n) = Weights(heading);
            var cx = 0.44 * e - 0.44 * w;
            var cy = -0.17 * (e + w) -
                0.20 * s - 0.30 * n;
            var sep = 0.02 * (e + w) + 0.085 * s;
            var vis = 1 - n;
            return (cx, cy, sep, vis);
        }

        // south: walking toward viewer. head big
        // and front, ears up, chest below, front
        // legs step toward viewer alternating
        // (paw grows + drops on its beat), hind
        // paws peek at the sides, tail curls out
        // one side. phase offsets match profile
        // walk (LF 0, RF .5) so blends agree.
        public static double SouthDensity(
            double nx, double ny,
            PetForms.CatPose pose, double phase,
            double amplitude)
        {
            var a = PetMath.Clamp01(amplitude);
            var bob = 0.016 * Math.Sin(
                phase * Math.PI * 4 + 0.6) * a;
            var hx = pose.HeadX;
            var hy = -0.20 + pose.HeadY + bob;
            // chest/body behind head, widening down
            var d = Ellipse(nx, ny, 0, 0.10,
                0.26, 0.30);
            d = Math.Min(d, Ellipse(nx, ny, 0,
                0.30, 0.30, 0.18));
            // head front + muzzle
            d = Math.Min(d, Ellipse(nx, ny, hx,
                hy, 0.20, 0.175));
            d = Math.Min(d, Ellipse(nx, ny, hx,
                hy + 0.09, 0.10, 0.07));
            d = Math.Min(d, Ear(nx, ny,
                hx - 0.125, hy - 0.125,
                0.16 * pose.EarScale *
                    pose.EarLScale, 0.068,
                pose.EarLTilt));
            d = Math.Min(d, Ear(nx, ny,
                hx + 0.125, hy - 0.125,
                0.13 * pose.EarScale *
                    pose.EarRScale, 0.064,
                pose.EarRTilt));
            // tail curling out the right side,
            // sway counter-phase
            var sway = 0.04 * Math.Sin(
                phase * Math.PI * 2 + 1.2) * a +
                pose.TailFlick;
            d = Math.Min(d, Capsule(nx, ny, 0.24,
                0.30, 0.42 + sway, 0.18, 0.036));
            d = Math.Min(d, Capsule(nx, ny,
                0.42 + sway, 0.18,
                0.48 + sway * 1.3, -0.02, 0.028));
            // front legs stepping toward viewer:
            // paw drops + grows on its beat
            double FrontLeg(double hipX,
                double off)
            {
                var t = (phase + off) % 1;
                var step = Math.Max(0, Math.Sin(
                    t * Math.PI * 2));
                var pawY = 0.40 + 0.07 * step * a;
                var pawR = 0.075 + 0.03 * step * a;
                var leg = Capsule(nx, ny, hipX,
                    0.18, hipX * 1.15, pawY - 0.06,
                    0.040);
                leg = Math.Min(leg, Ellipse(nx,
                    ny, hipX * 1.15, pawY, pawR,
                    pawR * 0.62));
                return leg;
            }
            d = Math.Min(d, FrontLeg(-0.13, 0));
            d = Math.Min(d, FrontLeg(0.13, 0.5));
            // hind paws peeking at sides,
            // opposite beats
            double HindPaw(double x, double off)
            {
                var t = (phase + off) % 1;
                var step = Math.Max(0, Math.Sin(
                    t * Math.PI * 2));
                return Ellipse(nx, ny, x,
                    0.42 - 0.05 * step * a, 0.07,
                    0.042);
            }
            d = Math.Min(d, HindPaw(-0.30, 0.75));
            d = Math.Min(d, HindPaw(0.30, 0.25));
            return Soft(d, ny);
        }

        // north: walking away. rump toward
        // viewer (big, low), back tapers up to
        // head far/small at top, ears small,
        // tail up center toward viewer swaying,
        // hind legs step alternating, front
        // paws peek past the shoulders.
        public static double NorthDensity(
            double nx, double ny,
            PetForms.CatPose pose, double phase,
            double amplitude)
        {
            var a = PetMath.Clamp01(amplitude);
            var bob = 0.012 * Math.Sin(
                phase * Math.PI * 4 + 0.6) * a;
            // back: rump low/wide -> shoulders
            var d = Ellipse(nx, ny, 0, 0.16,
                0.28, 0.26);
            d = Math.Min(d, Ellipse(nx, ny, 0,
                -0.08, 0.20, 0.24));
            // head far, small, top center
            var hx = pose.HeadX * 0.5;
            var hy = -0.34 + pose.HeadY + bob;
            d = Math.Min(d, Ellipse(nx, ny, hx,
                hy, 0.13, 0.115));
            d = Math.Min(d, Ear(nx, ny,
                hx - 0.08, hy - 0.08,
                0.11 * pose.EarScale *
                    pose.EarLScale, 0.048,
                pose.EarLTilt));
            d = Math.Min(d, Ear(nx, ny,
                hx + 0.08, hy - 0.08,
                0.09 * pose.EarScale *
                    pose.EarRScale, 0.045,
                pose.EarRTilt));
            // tail up center toward viewer:
            // thick base at rump, tip high,
            // sway is the main read
            var sway = 0.07 * Math.Sin(
                phase * Math.PI * 2 + 1.2) * a +
                pose.TailFlick;
            d = Math.Min(d, Capsule(nx, ny, 0,
                0.28, sway * 0.4, 0.02, 0.045));
            d = Math.Min(d, Capsule(nx, ny,
                sway * 0.4, 0.02, sway, -0.28,
                0.034));
            d = Math.Min(d, Capsule(nx, ny, sway,
                -0.28, sway * 1.2, -0.48, 0.026));
            // hind legs stepping (near pair),
            // beats match profile LH .75 RH .25
            double HindLeg(double hipX,
                double off)
            {
                var t = (phase + off) % 1;
                var swing = Math.Sin(
                    t * Math.PI * 2);
                var lift = Math.Max(0, Math.Sin(
                    t * Math.PI * 2 + 0.9));
                var footX = hipX + 0.03 * swing * a;
                var footY = 0.46 - 0.08 * lift * a;
                var leg = Capsule(nx, ny, hipX,
                    0.24, footX, footY - 0.05,
                    0.044);
                leg = Math.Min(leg, Ellipse(nx,
                    ny, footX, footY, 0.075, 0.045));
                return leg;
            }
            d = Math.Min(d, HindLeg(-0.17, 0.75));
            d = Math.Min(d, HindLeg(0.17, 0.25));
            // front paws peeking past shoulders
            double FrontPaw(double x, double off)
            {
                var t = (phase + off) % 1;
                var step = Math.Max(0, Math.Sin(
                    t * Math.PI * 2));
                return Ellipse(nx, ny, x,
                    -0.02 + 0.04 * step * a,
                    0.055, 0.036);
            }
            d = Math.Min(d, FrontPaw(-0.24, 0));
            d = Math.Min(d, FrontPaw(0.24, 0.5));
            return Soft(d, ny);
        }

        private static double Soft(double d,
            double ny)
        {
            var density = PetMath.Clamp01(
                0.5 - d / 0.11);
            if (ny < -0.44)
                density *= PetMath.Clamp01(
                    1 - (-ny - 0.44) / 0.18);
            return density;
        }

        private static double Ellipse(double nx,
            double ny, double cx, double cy,
            double rx, double ry)
        {
            var dx = (nx - cx) / rx;
            var dy = (ny - cy) / ry;
            return (Math.Sqrt(dx * dx + dy * dy) -
                1) * Math.Min(rx, ry);
        }

        private static double Capsule(double nx,
            double ny, double ax, double ay,
            double bx, double by, double r)
        {
            var px = nx - ax; var py = ny - ay;
            var ex = bx - ax; var ey = by - ay;
            var t = PetMath.Clamp01(
                (px * ex + py * ey) /
                Math.Max(1e-9, ex * ex + ey * ey));
            var dx = px - ex * t;
            var dy = py - ey * t;
            return Math.Sqrt(dx * dx + dy * dy) - r;
        }

        private static double Ear(double nx,
            double ny, double cx, double cy,
            double h, double w, double tilt)
        {
            // triangle-ish: capsule tapering is
            // approximated by two capsules
            var tipX = cx + tilt;
            var tipY = cy - h;
            var d = Capsule(nx, ny, cx - w * 0.6,
                cy + h * 0.35, tipX, tipY, w * 0.55);
            d = Math.Min(d, Capsule(nx, ny,
                cx + w * 0.6, cy + h * 0.35,
                tipX, tipY, w * 0.55));
            return d;
        }
    }
}

// channel publish carries directional gaits
// fixture centroid
// centroid threshold
// head width fixture
