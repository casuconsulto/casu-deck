using System;

namespace CasuDeck.LaPet
{
    // slice 6 part 2 pure math (oz dec 31 2026):
    // pounce / hide-peek / mirror / chase-tail /
    // bonk geometry + desktop z-gait direction
    // interpolation. window owns live state
    // (cursor/toy/edges), canvas owns rendering;
    // everything here is deterministic given its
    // inputs so tests pin the shapes.
    public static class PetZGait
    {
        // direction-vector gait blend (web terrarium
        // prototype, oz dec 29): movement direction
        // is a vector, animation blends lateral /
        // +z toward / -z away by direction weights,
        // never a hard cut. vz is scaled to dip/s
        // equivalents by the caller (z units/s x
        // body size) so the weights compare like
        // quantities. still = lateral resting set.
        public static (double Lateral, double Toward,
            double Away) Weights(double vx, double vy,
                double vzDipSec)
        {
            var lat = Math.Sqrt(vx * vx + vy * vy);
            var z = Math.Abs(vzDipSec);
            var tot = lat + z;
            if (tot < 1e-6) return (1, 0, 0);
            return (lat / tot,
                vzDipSec > 0 ? z / tot : 0,
                vzDipSec < 0 ? z / tot : 0);
        }

        // gait pose from weights + step phase:
        // lateral = bob + squeeze sway, toward =
        // pitch forward (taller, reaches viewer),
        // away = pitch back (shorter, recedes).
        // blended linearly -- diagonal approach
        // reads diagonal.
        public static (double ScaleX, double ScaleY,
            double BobFrac) Pose(double lateral,
                double toward, double away,
                double phase)
        {
            var step = Math.Sin(phase * Math.PI * 2);
            var bob = Math.Abs(step) * 0.05 * lateral
                + Math.Abs(step) * 0.03 * toward;
            var scaleY = 1 + 0.10 * toward
                - 0.12 * away
                + step * 0.03 * lateral;
            var scaleX = 1 - 0.06 * toward
                - 0.04 * away
                - step * 0.02 * lateral;
            return (scaleX, scaleY, bob);
        }
    }

    public static class PetPounce
    {
        // phases by act progress: stalk (0-.35,
        // low creep), crouch + butt-wiggle
        // (.35-.55), launch (.55-.8, parabola),
        // land (.8-1, squash + dignity check).
        public static string Phase(double p) =>
            p < 0.35 ? "stalk"
            : p < 0.55 ? "crouch"
            : p < 0.8 ? "launch" : "land";

        // launch arc height fraction of body size:
        // arc param 20..160 (% body) peaks mid-
        // launch, zero at both ends.
        public static double ArcLift(double p,
            double arcPct)
        {
            if (p is < 0.55 or > 0.8) return 0;
            var t = (p - 0.55) / 0.25;
            return Math.Sin(Math.PI * t) *
                PetMath.Clamp(arcPct, 20, 160) / 100;
        }

        // miss roll: miss param is percent chance
        // the landing point is offset past/beside
        // the target. load-bearing (spec): a pounce
        // that cannot miss is a teleport.
        public static bool Misses(double missPct,
            double roll) =>
            roll < PetMath.Clamp(missPct, 0, 60) / 100;

        public static (double X, double Y) MissOffset(
            double bodyDip, double rollA, double rollB)
        {
            var ang = rollA * Math.PI * 2;
            var dist = bodyDip * (0.55 + 0.5 * rollB);
            return (Math.Cos(ang) * dist,
                Math.Sin(ang) * dist * 0.7);
        }
    }

    public static class PetHidePeek
    {
        // body offset toward the hiding edge: peek
        // fraction stays visible, the rest tucks
        // behind the edge line. offset is in body
        // fractions along the edge normal; bob
        // makes the peek breathe in/out a little.
        public static (double Ox, double Oy) Offset(
            string edge, double peekPct, double p)
        {
            var tuck = 1 - PetMath.Clamp(
                peekPct, 10, 80) / 100;
            var bob = Math.Sin(p * Math.PI * 3) *
                0.05 * Math.Sin(Math.PI *
                    PetMath.Clamp01(p));
            var d = Math.Max(0, tuck * 0.42 - bob);
            return edge switch
            {
                "left" => (-d, 0),
                "right" => (d, 0),
                "top" => (0, -d),
                "bottom" => (0, d),
                _ => (-d, 0),
            };
        }

        public static string NearestEdge(double x,
            double y, double left, double top,
            double right, double bottom)
        {
            var dl = x - left;
            var dr = right - x;
            var dt = y - top;
            var db = bottom - y;
            var m = Math.Min(Math.Min(dl, dr),
                Math.Min(dt, db));
            return m == dl ? "left"
                : m == dr ? "right"
                : m == dt ? "top" : "bottom";
        }
    }

    public static class PetMirror
    {
        // mirror target: anchor + cursor delta from
        // act start, axis-flipped per param. lag is
        // applied by the caller smoothing toward
        // this target with LagAlpha.
        public static (double X, double Y) Target(
            double anchorX, double anchorY,
            double cursorStartX, double cursorStartY,
            double cursorX, double cursorY,
            string flip)
        {
            var dx = cursorX - cursorStartX;
            var dy = cursorY - cursorStartY;
            if (flip is "x" or "both") dx = -dx;
            if (flip is "y" or "both") dy = -dy;
            return (anchorX + dx, anchorY + dy);
        }

        // exponential smoothing factor for a lag in
        // ms: lag 0 = glued, 1200 = eerie drift.
        public static double LagAlpha(double lagMs,
            double dtSec)
        {
            var lag = PetMath.Clamp(lagMs, 0, 1200);
            if (lag <= 1) return 1;
            return 1 - Math.Exp(
                -dtSec * 1000 / lag);
        }
    }

    public static class PetChaseTail
    {
        // circle around the anchor: radius param is
        // % of body size, speed param scales
        // revolutions over the act (110% = ~2.2
        // turns). starts at angle 0 (beside anchor)
        // so entry does not jump.
        public static (double X, double Y) Point(
            double anchorX, double anchorY,
            double bodyDip, double radiusPct,
            double speedPct, double p)
        {
            var turns = 2 * PetMath.Clamp(
                speedPct, 50, 200) / 100;
            var ang = p * turns * Math.PI * 2;
            var r = bodyDip * PetMath.Clamp(
                radiusPct, 30, 160) / 100;
            return (anchorX + Math.Cos(ang) * r,
                anchorY + Math.Sin(ang) * r * 0.72);
        }

        public static bool Catches(double catchPct,
            double roll) =>
            roll < PetMath.Clamp(catchPct, 0, 80) / 100;
    }

    public static class PetBonk
    {
        // headbutt contact: head point ahead of the
        // body centre toward facing, dip peaks at
        // progress .55. contact quality like bat:
        // centre hit full, glancing partial. the
        // impulse lands on collision, never timer.
        public const double DipStart = 0.35;
        public const double DipEnd = 0.75;

        public static (double X, double Y) HeadAt(
            double petX, double petY, double bodyDip,
            double facing, double p)
        {
            var t = PetMath.Clamp01(
                (p - DipStart) / (DipEnd - DipStart));
            var dip = Math.Sin(Math.PI * t);
            return (petX + facing * bodyDip *
                    (0.30 + 0.22 * dip),
                petY - bodyDip * 0.18 +
                    bodyDip * 0.16 * dip);
        }

        public static double? ContactQuality(
            double headX, double headY,
            double targetX, double targetY,
            double targetRadius, double bodyDip)
        {
            var reach = targetRadius +
                Math.Max(10, bodyDip * 0.20);
            var d = Math.Sqrt(
                Math.Pow(headX - targetX, 2) +
                Math.Pow(headY - targetY, 2));
            if (d > reach) return null;
            return PetMath.Clamp01(1 - d / reach);
        }

        // bonk impulse: mostly horizontal shove,
        // strength-scaled, quality-scaled. bat's
        // sibling, head-first.
        public static (double Vx, double Vy) Impulse(
            double strength, double dirSign,
            double quality)
        {
            var s = PetMath.Clamp01(strength / 100);
            var q = 0.30 + 0.70 *
                PetMath.Clamp01(quality);
            var speed = (80 + 620 * s * s) * q;
            return ((dirSign < 0 ? -1 : 1) * speed,
                -speed * 0.28);
        }
    }

    // expected sightings/hour at defaults
    // (visibility budget, oz dec 28): decision
    // cycle = mean act duration + mean idle pause,
    // share = weight/total, capped by cooldown
    // (entry-only). same model as the terrarium
    // sightingsPerHour; desktop pool here.
    public static class PetSightings
    {
        public static System.Collections.Generic
            .Dictionary<string, double> PerHour(
                System.Collections.Generic
                    .IEnumerable<PetBehavior> pool)
        {
            var list = new System.Collections
                .Generic.List<PetBehavior>(pool);
            var total = 0.0;
            var durSum = 0.0;
            foreach (var b in list)
            {
                total += b.Weight;
                durSum += (b.DurMs > 0
                    ? b.DurMs : 3000) * b.Weight;
            }
            var outMap = new System.Collections
                .Generic.Dictionary<string, double>();
            if (total <= 0) return outMap;
            var meanDur = durSum / total;
            var cycles = 3600000 / (meanDur + 6500);
            foreach (var b in list)
            {
                var raw = cycles * b.Weight / total;
                var cap = b.CooldownMs > 0
                    ? 3600000.0 / b.CooldownMs
                    : double.PositiveInfinity;
                outMap[b.Id] = Math.Round(
                    Math.Min(raw, cap) * 10) / 10;
            }
            return outMap;
        }
    }
}
