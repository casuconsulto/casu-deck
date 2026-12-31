using System;
using System.Collections.Generic;
using System.Linq;

namespace CasuDeck.LaPet
{
    // desktop-wide zoomies (oz dec 20 18:18 cst:
    // "current zoomies runs short spot then little
    // jumpy close spots. imagine zooming around
    // desktop like cat zoomies, crazy, extending
    // distance behavior can zoom" + 18:19 wall
    // bounces: run up wall, flip off like a cat).
    // root: dart target re-rolled every 450ms at
    // +-400x+-250 dip around the pet, so legs were
    // body-scale hops. now: a planned multi-leg
    // path across the union of monitor work areas,
    // leg length a fraction of the desktop
    // diagonal, sharp turns, wall endpoints where
    // he climbs the wall and backflips off into
    // the next leg. module-local pure math so the
    // publish stays on the la.pet channel.
    public sealed class PetZoomiesParams
    {
        // registry parameters (behaviour window,
        // expandable cat-zoomies settings):
        // distance = leg length scale, legs = leg
        // count, speed = % of the 1750 dip/s dart
        // cap (ordinary locomotion stays slow).
        public const double DistanceMin = 25;
        public const double DistanceMax = 250;
        public const double DistanceDefault = 100;
        public const double LegsMin = 2;
        public const double LegsMax = 12;
        public const double LegsDefault = 6;
        public const double SpeedMin = 40;
        public const double SpeedMax = 200;
        public const double SpeedDefault = 100;

        public double DistancePct = DistanceDefault;
        public int Legs = (int)LegsDefault;
        public double SpeedPct = SpeedDefault;
        // path shape param (slice 6 part 2):
        // zigzag = sharp alternating turns (the
        // classic), straight = shallow turns,
        // long runs, arc = consistent-sign curve
        public string Path = "zigzag";

        public double SpeedDipSec =>
            PetLocomotion.ZoomiesCapDipSec *
            PetMath.Clamp(SpeedPct, SpeedMin,
                SpeedMax) / 100;

        public static PetZoomiesParams FromOverrides(
            PetBehaviorOverrides overrides) => new()
            {
                DistancePct = PetMath.Clamp(
                    overrides.Param("cat-zoomies",
                        "distance", DistanceDefault),
                    DistanceMin, DistanceMax),
                Legs = (int)Math.Round(PetMath.Clamp(
                    overrides.Param("cat-zoomies",
                        "legs", LegsDefault),
                    LegsMin, LegsMax)),
                SpeedPct = PetMath.Clamp(
                    overrides.Param("cat-zoomies",
                        "speed", SpeedDefault),
                    SpeedMin, SpeedMax),
            };
    }

    public enum PetWallSide
    {
        None, Left, Right, Top, Bottom,
    }

    public sealed class PetZoomiesLeg
    {
        public double FromX, FromY, ToX, ToY;
        public double Heading; // rad, atan2(dy,dx)
        public PetWallSide Wall = PetWallSide.None;
        public double Length => Math.Sqrt(
            (ToX - FromX) * (ToX - FromX) +
            (ToY - FromY) * (ToY - FromY));
    }

    public sealed class PetZoomiesPlan
    {
        public List<PetZoomiesLeg> Legs = new();
        // centre bounds (work-area union inset by
        // half the pet window + 2)
        public double Left, Top, Right, Bottom;
        public double Diagonal;
        public double TotalLength =>
            Legs.Sum(l => l.Length);
        public int WallCount =>
            Legs.Count(l => l.Wall !=
                PetWallSide.None);

        // act duration derived from the path, not
        // the registry 2.8s: travel at ~68% of cap
        // (spring accel + corners), wall flip
        // ~0.65s each, settle tail.
        public int EstimatedDurMs(double speedDipSec)
        {
            var travel = TotalLength /
                Math.Max(200, speedDipSec * 0.68);
            var secs = travel + WallCount * 0.65 +
                0.5;
            return (int)PetMath.Clamp(
                secs * 1000, 2500, 30000);
        }
    }

    public static class PetZoomiesPlanner
    {
        // bounds = union of monitor work areas
        // (dips); margin insets the centre so the
        // window stays inside. rng: Func<double>
        // 0..1, deterministic in tests.
        public static PetZoomiesPlan Plan(
            double startX, double startY,
            double left, double top,
            double right, double bottom,
            double margin, PetZoomiesParams p,
            Func<double> rng)
        {
            var plan = new PetZoomiesPlan
            {
                Left = left + margin,
                Top = top + margin,
                Right = Math.Max(left + margin,
                    right - margin),
                Bottom = Math.Max(top + margin,
                    bottom - margin),
                Diagonal = Math.Sqrt(
                    (right - left) * (right - left) +
                    (bottom - top) * (bottom - top)),
            };
            var x = PetMath.Clamp(startX, plan.Left,
                plan.Right);
            var y = PetMath.Clamp(startY, plan.Top,
                plan.Bottom);
            var distScale = PetMath.Clamp(
                p.DistancePct,
                PetZoomiesParams.DistanceMin,
                PetZoomiesParams.DistanceMax) / 100;
            var legCount = (int)PetMath.Clamp(
                p.Legs, PetZoomiesParams.LegsMin,
                PetZoomiesParams.LegsMax);
            var heading = 0.0;
            var headingPreset = false;
            var sinceWall = 99;
            for (var i = 0; i < legCount; i++)
            {
                // leg length: 0.40-0.75 of the
                // desktop diagonal at 100%
                var want = plan.Diagonal *
                    (0.40 + 0.35 * rng()) * distScale;
                var wallIntent = sinceWall >= 2 ||
                    rng() < 0.6;
                // after a wall bounce the outbound
                // heading is already the sharp turn;
                // only free endpoints turn here
                if (!headingPreset)
                    heading = PickHeading(plan, x, y,
                        heading, i == 0, want,
                        wallIntent, rng, p.Path, i);
                headingPreset = false;
                var ray = RayToEdge(plan, x, y,
                    heading, out var side);
                if (ray < plan.Diagonal * 0.12)
                {
                    // corner trap: heading points
                    // out of the desktop; aim back
                    // inward with a sharp turn
                    heading = AimInward(plan, x, y,
                        heading, rng);
                    ray = RayToEdge(plan, x, y,
                        heading, out side);
                }
                var leg = new PetZoomiesLeg
                {
                    FromX = x, FromY = y,
                    Heading = heading,
                };
                if (wallIntent &&
                    ray <= want * 1.25)
                {
                    // run to the wall itself
                    leg.ToX = x + Math.Cos(heading) *
                        ray;
                    leg.ToY = y + Math.Sin(heading) *
                        ray;
                    leg.Wall = side;
                    sinceWall = 0;
                }
                else
                {
                    var len = Math.Min(want,
                        ray * 0.92);
                    leg.ToX = x + Math.Cos(heading) *
                        len;
                    leg.ToY = y + Math.Sin(heading) *
                        len;
                    sinceWall++;
                }
                leg.ToX = PetMath.Clamp(leg.ToX,
                    plan.Left, plan.Right);
                leg.ToY = PetMath.Clamp(leg.ToY,
                    plan.Top, plan.Bottom);
                plan.Legs.Add(leg);
                x = leg.ToX; y = leg.ToY;
                if (leg.Wall != PetWallSide.None)
                {
                    heading = BounceHeading(plan, x,
                        y, heading, leg.Wall, want,
                        rng);
                    headingPreset = true;
                }
            }
            return plan;
        }

        // distance from (x,y) along heading to the
        // inset bounds; side = edge hit
        public static double RayToEdge(
            PetZoomiesPlan plan, double x, double y,
            double heading, out PetWallSide side)
        {
            var dx = Math.Cos(heading);
            var dy = Math.Sin(heading);
            var best = double.MaxValue;
            side = PetWallSide.None;
            if (dx > 1e-9)
            {
                var t = (plan.Right - x) / dx;
                if (t < best)
                { best = t; side = PetWallSide.Right; }
            }
            else if (dx < -1e-9)
            {
                var t = (plan.Left - x) / dx;
                if (t < best)
                { best = t; side = PetWallSide.Left; }
            }
            if (dy > 1e-9)
            {
                var t = (plan.Bottom - y) / dy;
                if (t < best)
                { best = t; side = PetWallSide.Bottom; }
            }
            else if (dy < -1e-9)
            {
                var t = (plan.Top - y) / dy;
                if (t < best)
                { best = t; side = PetWallSide.Top; }
            }
            return Math.Max(0, best);
        }

        public static double TurnAngle(
            double a, double b)
        {
            var d = Math.Abs(b - a) %
                (Math.PI * 2);
            return d > Math.PI
                ? Math.PI * 2 - d : d;
        }

        // first leg: longest run available.
        // later legs: sharp turn 65-165deg off the
        // incoming heading (wall legs already had
        // their heading set by the bounce, which
        // also enforces the sharp turn; here the
        // constraint only binds after a free turn
        // endpoint, where heading is still the
        // incoming one).
        private static double PickHeading(
            PetZoomiesPlan plan, double x, double y,
            double incoming, bool first, double want,
            bool wallIntent, Func<double> rng,
            string path = "zigzag", int leg = 0)
        {
            var best = incoming;
            var bestScore = double.MinValue;
            for (var c = 0; c < 14; c++)
            {
                double h;
                if (first)
                    h = rng() * Math.PI * 2;
                else
                {
                    // path shape (slice 6 part 2)
                    double turnDeg;
                    double sign;
                    if (path == "straight")
                    {
                        turnDeg = 8 + 37 * rng();
                        sign = rng() < 0.5 ? -1 : 1;
                    }
                    else if (path == "arc")
                    {
                        turnDeg = 35 + 40 * rng();
                        sign = 1;
                    }
                    else
                    {
                        turnDeg = 65 + 100 * rng();
                        sign = leg % 2 == 0 ? 1 : -1;
                        if (rng() < 0.25) sign = -sign;
                    }
                    h = incoming + turnDeg *
                        Math.PI / 180 * sign;
                }
                var ray = RayToEdge(plan, x, y, h,
                    out _);
                // score: ray up to the wanted
                // length; wall legs prefer a ray
                // that ends near the wanted length
                // (not a stub into the near wall)
                var score = wallIntent
                    ? Math.Min(ray, want) -
                      Math.Max(0, ray - want) * 0.35
                    : Math.Min(ray, want);
                if (score > bestScore)
                { bestScore = score; best = h; }
            }
            return best;
        }

        // heading back into the desktop from an
        // edge/corner: longest ray available,
        // sharp turn preferred
        private static double AimInward(
            PetZoomiesPlan plan, double x, double y,
            double incoming, Func<double> rng)
        {
            var centre = Math.Atan2(
                (plan.Top + plan.Bottom) / 2 - y,
                (plan.Left + plan.Right) / 2 - x);
            var best = centre;
            var bestScore = -1.0;
            for (var c = 0; c < 36; c++)
            {
                var h = centre + (rng() - 0.5) *
                    Math.PI * 1.2;
                var ray = RayToEdge(plan, x, y, h,
                    out _);
                var score = Math.Min(ray,
                    plan.Diagonal * 0.6) +
                    (TurnAngle(incoming, h) >=
                        60 * Math.PI / 180
                        ? plan.Diagonal : 0);
                if (score > bestScore)
                { bestScore = score; best = h; }
            }
            return best;
        }

        // wall bounce heading: reflect across the
        // wall, jittered, but always a sharp turn
        // (>=75deg) with a desktop-scale run out.
        // grazing hits get pushed toward reversal.
        private static double BounceHeading(
            PetZoomiesPlan plan, double x, double y,
            double incoming, PetWallSide wall,
            double want, Func<double> rng)
        {
            var dx = Math.Cos(incoming);
            var dy = Math.Sin(incoming);
            if (wall is PetWallSide.Left or
                PetWallSide.Right) dx = -dx;
            else dy = -dy;
            var reflected = Math.Atan2(dy, dx);
            var valid = new List<double>();
            for (var j = -6; j <= 6; j++)
            {
                var h = reflected + j * 9 *
                    Math.PI / 180;
                if (TurnAngle(incoming, h) <
                    75 * Math.PI / 180) continue;
                var ray = RayToEdge(plan, x, y, h,
                    out _);
                if (ray >= Math.Min(want,
                        plan.Diagonal * 0.35))
                    valid.Add(h);
            }
            if (valid.Count == 0)
                return AimInward(plan, x, y,
                    incoming, rng);
            return valid[(int)(rng() *
                valid.Count) % valid.Count];
        }
    }

    // wall flip pose (oz dec 20 18:19): run up
    // the wall (vertical climb heading), flip
    // off (full rotation, heading reverses to the
    // outbound leg), land running. p 0..1 over
    // climb+flip; pure so tests pin it.
    public static class PetWallFlip
    {
        public const double ClimbFrac = 0.42;
        public const double DurationSec = 0.65;

        // climb heading: up the side walls;
        // tangent along floor/ceiling
        public static double ClimbHeading(
            PetWallSide wall, double incoming) =>
            wall switch
            {
                PetWallSide.Left or
                PetWallSide.Right => -Math.PI / 2,
                _ => Math.Cos(incoming) >= 0
                    ? 0 : Math.PI,
            };

        public static (double Heading,
            double RotationDeg, double Climb)
            Pose(double p, PetWallSide wall,
                double incoming, double outbound)
        {
            p = PetMath.Clamp01(p);
            var climbH = ClimbHeading(wall,
                incoming);
            // backflip direction: head goes up and
            // back over the wall side
            var dir = wall == PetWallSide.Left
                ? 1 : wall == PetWallSide.Right
                ? -1 : (Math.Cos(incoming) >= 0
                    ? -1 : 1);
            if (p < ClimbFrac)
            {
                var t = p / ClimbFrac;
                return (LerpAngle(incoming, climbH,
                        Smooth(t)),
                    0, Smooth(t));
            }
            var q = (p - ClimbFrac) /
                (1 - ClimbFrac);
            return (LerpAngle(climbH, outbound,
                    Smooth(q)),
                dir * 360 * Smooth(q),
                1 - Smooth(q));
        }

        private static double Smooth(double t)
        {
            t = PetMath.Clamp01(t);
            return t * t * (3 - 2 * t);
        }

        public static double LerpAngle(
            double a, double b, double t)
        {
            var d = (b - a) % (Math.PI * 2);
            if (d > Math.PI) d -= Math.PI * 2;
            if (d < -Math.PI) d += Math.PI * 2;
            return a + d * t;
        }
    }

    // runs a plan frame by frame: desired point
    // for the spring (overshoot past turn points
    // so he corners at speed instead of braking
    // into every leg), wall climb/flip phases,
    // heading/rotation for the renderer.
    public sealed class PetZoomiesRun
    {
        public PetZoomiesPlan Plan { get; }
        public PetZoomiesParams Params { get; }
        public int LegIndex { get; private set; }
        public bool Done { get; private set; }
        public double RotationDeg { get; private set; }
        public double Climb { get; private set; }
        // heading override during climb/flip only;
        // running legs let translation drive gait
        public double? HeadingOverride
            { get; private set; }

        private double _flipT = -1; // <0 running
        private readonly double _size;

        public PetZoomiesRun(PetZoomiesPlan plan,
            PetZoomiesParams p, double size)
        {
            Plan = plan;
            Params = p;
            _size = Math.Max(40, size);
            if (plan.Legs.Count == 0) Done = true;
        }

        public (double X, double Y) Desired(
            double cx, double cy, double dtSec)
        {
            if (Done) return (cx, cy);
            var leg = Plan.Legs[LegIndex];
            if (_flipT >= 0)
            {
                _flipT += Math.Max(0, dtSec) /
                    PetWallFlip.DurationSec;
                var outbound = LegIndex + 1 <
                        Plan.Legs.Count
                    ? Plan.Legs[LegIndex + 1].Heading
                    : leg.Heading + Math.PI;
                var pose = PetWallFlip.Pose(_flipT,
                    leg.Wall, leg.Heading, outbound);
                HeadingOverride = pose.Heading;
                RotationDeg = pose.RotationDeg;
                Climb = pose.Climb;
                // climb: up the wall from the hit
                // point; flip: arc away from it
                var climbH = PetWallFlip
                    .ClimbHeading(leg.Wall,
                        leg.Heading);
                var climbDist = _size * 0.5;
                double tx, ty;
                if (_flipT < PetWallFlip.ClimbFrac)
                {
                    var t = _flipT /
                        PetWallFlip.ClimbFrac;
                    tx = leg.ToX + Math.Cos(climbH) *
                        climbDist * t;
                    ty = leg.ToY + Math.Sin(climbH) *
                        climbDist * t;
                }
                else
                {
                    var q = (_flipT -
                        PetWallFlip.ClimbFrac) /
                        (1 - PetWallFlip.ClimbFrac);
                    tx = leg.ToX + Math.Cos(climbH) *
                            climbDist +
                        Math.Cos(outbound) *
                            _size * 1.1 * q;
                    ty = leg.ToY + Math.Sin(climbH) *
                            climbDist * (1 - q * 0.5) +
                        Math.Sin(outbound) *
                            _size * 1.1 * q;
                }
                if (_flipT >= 1)
                {
                    _flipT = -1;
                    RotationDeg = 0;
                    Climb = 0;
                    HeadingOverride = null;
                    Advance();
                }
                return (ClampX(tx), ClampY(ty));
            }
            HeadingOverride = null;
            RotationDeg = 0;
            Climb = 0;
            var dx = leg.ToX - cx;
            var dy = leg.ToY - cy;
            var dist = Math.Sqrt(dx * dx + dy * dy);
            // reached, or passed the turn point
            var passed = (cx - leg.ToX) *
                    Math.Cos(leg.Heading) +
                (cy - leg.ToY) *
                    Math.Sin(leg.Heading) > 0;
            var reach = leg.Wall !=
                    PetWallSide.None
                ? _size * 0.42 : _size * 0.55;
            if (dist < reach || passed)
            {
                if (leg.Wall != PetWallSide.None)
                {
                    _flipT = 0;
                    return Desired(cx, cy, 0);
                }
                Advance();
                if (Done) return (cx, cy);
                return Desired(cx, cy, 0);
            }
            // overshoot turn points (not walls, not
            // the final settle point) so the spring
            // keeps him at dart speed through legs
            var last = LegIndex ==
                Plan.Legs.Count - 1;
            var over = leg.Wall != PetWallSide.None
                || last ? 0 : _size * 0.9;
            return (ClampX(leg.ToX +
                    Math.Cos(leg.Heading) * over),
                ClampY(leg.ToY +
                    Math.Sin(leg.Heading) * over));
        }

        // wrap crossing completed mid-run (slice
        // 3): a wall leg that resolved as wrap
        // instead of climb/flip is done -- he came
        // in the other side, next leg owns travel.
        // non-wall legs are untouched (plan path
        // is not unwrapped; only edge contact
        // negotiates).
        public void Wrapped()
        {
            if (Done) return;
            if (Plan.Legs[LegIndex].Wall !=
                    PetWallSide.None)
            {
                _flipT = -1;
                RotationDeg = 0;
                Climb = 0;
                HeadingOverride = null;
                Advance();
            }
        }

        private void Advance()
        {
            LegIndex++;
            if (LegIndex >= Plan.Legs.Count)
                Done = true;
        }

        private double ClampX(double x) =>
            PetMath.Clamp(x, Plan.Left, Plan.Right);
        private double ClampY(double y) =>
            PetMath.Clamp(y, Plan.Top, Plan.Bottom);
    }

    // orbiting glyphs (oz dec 20 18:19: "orbiting
    // glyphs always same glyph"): each orbit slot
    // (scar ring) gets a different glyph from the
    // theme ramp, reshuffled per epoch -- epoch
    // advances on acts and on a slow time bucket.
    // colours are the renderer's existing
    // palette/battery hues, untouched here.
    public static class PetOrbitGlyphs
    {
        // distinct non-space ramp glyphs, denser
        // half preferred (orbit reads at small px)
        public static List<string> Pool(string ramp)
        {
            var seen = new List<string>();
            foreach (var ch in ramp)
            {
                if (ch == ' ') continue;
                var s = ch.ToString();
                if (!seen.Contains(s)) seen.Add(s);
            }
            if (seen.Count == 0) seen.Add("*");
            return seen;
        }

        public static long EpochFor(
            double timeFrames, long actEpoch) =>
            actEpoch * 100000 +
            (long)(Math.Max(0, timeFrames) / 1200);

        // count glyphs, all different while the
        // pool lasts; deterministic per epoch,
        // reshuffled when the epoch moves
        public static List<string> Glyphs(
            int count, string ramp, long epoch)
        {
            var pool = Pool(ramp);
            var outp = new List<string>();
            var cycle = 0;
            while (outp.Count < count)
            {
                var shuffled = pool.ToList();
                // fisher-yates on the web hash
                for (var i = shuffled.Count - 1;
                     i > 0; i--)
                {
                    var j = (int)(PetMath.Hash(
                        i + cycle * 131,
                        (int)(epoch % 100000),
                        (int)(epoch / 100000) + 7) *
                        (i + 1)) % (i + 1);
                    (shuffled[i], shuffled[j]) =
                        (shuffled[j], shuffled[i]);
                }
                foreach (var g in shuffled)
                {
                    if (outp.Count >= count) break;
                    // avoid a repeat across the
                    // cycle seam
                    if (outp.Count > 0 &&
                        outp[outp.Count - 1] == g &&
                        shuffled.Count > 1)
                        continue;
                    outp.Add(g);
                }
                cycle++;
            }
            return outp;
        }
    }

    // orbit formation variety (oz dec 29: "more
    // than just the same circle always circling...
    // occasionally turns off or changes to other
    // things, and those things can interact with
    // other behaviors"). formation epochs ~24s,
    // weighted pick, renderer blends positions
    // across the change; acts override the read:
    // zoomies scatter, loaf/sleep tighten to a
    // halo, poke bursts the radius. positions are
    // body units (radius ~0.52 = the old ring).
    public static class PetOrbitFormation
    {
        public const double EpochSec = 24;

        public static string ForEpoch(long epoch)
        {
            // splitmix64: PetMath.Hash clusters
            // badly on sequential epoch inputs
            // (only 3 formations ever picked)
            var z = unchecked((ulong)epoch +
                0x9E3779B97F4A7C15UL);
            z = unchecked((z ^ (z >> 30)) *
                0xBF58476D1CE4E5B9UL);
            z = unchecked((z ^ (z >> 27)) *
                0x94D049BB133111EBUL);
            z ^= z >> 31;
            var roll = (z >> 11) /
                (double)(1UL << 53);
            return roll switch
            {
                < 0.30 => "ring",
                < 0.45 => "ellipse",
                < 0.60 => "spiral",
                < 0.72 => "halo",
                < 0.85 => "scatter",
                < 0.93 => "wake",
                _ => "off",
            };
        }

        public static long EpochFor(double timeSec) =>
            (long)(Math.Max(0, timeSec) / EpochSec);

        // act interaction: returns formation +
        // radius scale for the running acts
        public static (string Formation, double Radius)
            ForActs(string formation,
                IEnumerable<string> actKinds,
                double pokeAmp)
        {
            var kinds = actKinds.ToList();
            var radius = 1 + Math.Min(30,
                Math.Max(0, pokeAmp)) / 30 * 0.5;
            if (kinds.Any(k => k is "cat-zoomies"
                    or "comet" or "dart"))
                return ("scatter", radius * 1.35);
            if (kinds.Any(k => k is "cat-loaf"
                    or "cat-sleep-curl" or "nap"))
                return ("halo", radius * 0.78);
            if (kinds.Any(k => k is "cat-bat"
                    or "cat-knock"))
                return ("ellipse", radius * 1.12);
            return (formation, radius);
        }

        public static (double X, double Y,
            double Alpha) Position(string formation,
            int i, int count, double timeSec,
            double heading)
        {
            var n = Math.Max(1, count);
            var slot = i * Math.PI * 2 / n;
            var spin = timeSec * 0.55;
            switch (formation)
            {
                case "off":
                    return (Math.Cos(slot + spin) * 0.52,
                        Math.Sin(slot + spin) * 0.52, 0);
                case "ellipse":
                {
                    var a = slot + spin;
                    return (Math.Cos(a) * 0.62,
                        Math.Sin(a) * 0.34, 0.85);
                }
                case "spiral":
                {
                    var r = 0.30 + 0.34 *
                        (n == 1 ? 0.5 :
                            (double)i / (n - 1));
                    var a = slot * 1.6 + spin;
                    return (Math.Cos(a) * r,
                        Math.Sin(a) * r, 0.85);
                }
                case "halo":
                {
                    var a = slot + spin * 0.7;
                    return (Math.Cos(a) * 0.46,
                        -0.34 + Math.Sin(a) * 0.16,
                        0.9);
                }
                case "scatter":
                {
                    var h1 = PetMath.Hash(i, 41, 7);
                    var h2 = PetMath.Hash(i, 43, 11);
                    var a = h1 * Math.PI * 2 +
                        spin * (0.3 + h2 * 0.5);
                    var r = 0.38 + h2 * 0.38;
                    return (Math.Cos(a) * r,
                        Math.Sin(a) * r, 0.8);
                }
                case "wake":
                {
                    // trailing behind heading,
                    // lateral sine spread
                    var back = 0.30 + 0.09 * i;
                    var lat = Math.Sin(
                        timeSec * 2 + i * 1.3) *
                        0.10 * (1 + i * 0.15);
                    var bx = -Math.Cos(heading);
                    var by = -Math.Sin(heading);
                    return (bx * back - by * lat,
                        by * back + bx * lat, 0.8);
                }
                default: // ring
                {
                    var a = slot + spin;
                    return (Math.Cos(a) * 0.52,
                        Math.Sin(a) * 0.52, 0.85);
                }
            }
        }
    }
}
