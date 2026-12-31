using System;
using System.Collections.Generic;

namespace CasuDeck.LaPet
{
    // directional locomotion (oz dec 20 13:48 cst
    // cardinal gaits; oz dec 20 21:03 cst 8-direction
    // upgrade: "8 main directions N NE E SE S SW W NW
    // animations, interpolate/smooth between two
    // nearest while moving"). heading is a continuous
    // angle (0 = east, pi/4 = southeast, pi/2 = south
    // toward viewer, pi = west, -pi/2 = north away).
    // eight authored gait fields -- the four diagonals
    // are distinct fields (body axis diagonal, head/
    // legs/tail placed diagonal-specific), not cardinal
    // blends. the quad density at any heading is a
    // smoothstep-weighted blend of only the two nearest
    // direction fields, so heading changes morph the
    // silhouette instead of snap-flipping it and the
    // exact 8 headings show their own field pure.
    // gait phase is untouched by heading -- legs keep
    // their cycle through a turn. sitting faces the
    // heading by the same nearest-pair blend (mirror
    // weight + eye anchors). module-local on purpose:
    // pet-only change publishes to the module channel,
    // no snapshot.
    public static class PetDirectional
    {
        // direction indices, clockwise from east
        // (screen y grows south): E SE S SW W NW N NE
        public const int DirE = 0;
        public const int DirSE = 1;
        public const int DirS = 2;
        public const int DirSW = 3;
        public const int DirW = 4;
        public const int DirNW = 5;
        public const int DirN = 6;
        public const int DirNE = 7;

        // leg indices: LF RF LH RH. walk offsets match
        // profile quad (LF 0, RF .5, LH .75, RH .25);
        // trot diagonal pairs LF+RH, RF+LH.
        public const int LegLF = 0;
        public const int LegRF = 1;
        public const int LegLH = 2;
        public const int LegRH = 3;
        private static readonly double[] LegOffset =
            { 0, 0.5, 0.75, 0.25 };

        // turn rate rad/sec (oz dec 20 14:28 cst:
        // facing left while moving right read odd --
        // 3.5 rad/s reversal took ~0.9s at up to 1800
        // dip/s travel). base 8 + error-scaled to 14:
        // reversal ~0.3s, small corrections stay smooth
        // blend, hysteresis is the speed gate in the
        // window, not turn lag
        public const double TurnRateRadSec = 8;

        public static double HeadingFor(int dir) =>
            dir * Math.PI / 4;

        // nearest-pair weights: only the two directions
        // bracketing the heading are nonzero, smoothstep
        // across the 45-degree sector (zero slope at each
        // authored direction, so the morph eases into it),
        // sum exactly 1. at an exact direction heading
        // that field carries weight 1.
        public static double[] Weights8(double heading)
        {
            var w = new double[8];
            Weights8Pair(heading, out var i, out var s);
            w[i] = 1 - s;
            w[(i + 1) % 8] = s;
            return w;
        }

        // allocation-free nearest pair (oz dec 30
        // 2026 walk jitter: Weights8 allocated a
        // double[8] per glyph cell per frame --
        // quad + tail density both call it, ~1500
        // arrays/frame at 60fps, GC pauses presented
        // as actor stutter). dir i carries 1-s,
        // dir i+1 carries s, everything else 0.
        public static void Weights8Pair(
            double heading, out int dir, out double s)
        {
            var twoPi = Math.PI * 2;
            var h = heading % twoPi;
            if (h < 0) h += twoPi;
            var sector = h / (Math.PI / 4);
            dir = (int)Math.Floor(sector) % 8;
            var frac = sector - Math.Floor(sector);
            s = frac * frac * (3 - 2 * frac);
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

        // one authored direction field, pure
        public static double DirectionDensity(int dir,
            double nx, double ny,
            PetForms.CatPose pose, double phase,
            double amplitude)
        {
            switch (((dir % 8) + 8) % 8)
            {
                case DirE:
                    return PetForms.QuadDensity(
                        nx, ny, pose, phase, amplitude);
                case DirSE:
                    return DiagonalDensity(nx, ny,
                        pose, phase, amplitude, 1, 1);
                case DirS:
                    return SouthDensity(nx, ny,
                        pose, phase, amplitude);
                case DirSW:
                    return DiagonalDensity(nx, ny,
                        pose, phase, amplitude, -1, 1);
                case DirW:
                    return PetForms.QuadDensity(
                        -nx, ny, pose, phase, amplitude);
                case DirNW:
                    return DiagonalDensity(nx, ny,
                        pose, phase, amplitude, -1, -1);
                case DirN:
                    return NorthDensity(nx, ny,
                        pose, phase, amplitude);
                default: // DirNE
                    return DiagonalDensity(nx, ny,
                        pose, phase, amplitude, 1, -1);
            }
        }

        public static double QuadDensity(
            double nx, double ny,
            PetForms.CatPose pose, double phase,
            double amplitude, double heading)
        {
            Weights8Pair(heading, out var dir,
                out var s);
            var d = 0.0;
            if (1 - s > 0.001)
                d += (1 - s) * DirectionDensity(
                    dir, nx, ny, pose, phase,
                    amplitude);
            if (s > 0.001)
                d += s * DirectionDensity(
                    (dir + 1) % 8, nx, ny, pose,
                    phase, amplitude);
            return PetMath.Clamp01(d);
        }

        // eye anchors per direction, blended by the
        // same nearest pair; anchors sit ON the
        // authored head of each field (oz dec 20
        // 21:19 cst eye holes disappeared: diagonal
        // anchors were up-left of the diagonal head
        // and sitting anchors walked off the sitting
        // head entirely, so the holes carved void
        // beside the cat). only true north hides
        // them (back of head); NE/NW keep most of
        // the hole (visibility scales clearance
        // radius, below -- never a hash gate that
        // speckles glyphs back into the hole).
        // order E SE S SW W NW N NE: cx cy sep visible
        private static readonly double[,] EyeTable =
        {
            { 0.44, -0.17, 0.025, 1.0 },   // E
            { 0.36, -0.07, 0.050, 1.0 },   // SE
            { 0.00, -0.20, 0.085, 1.0 },   // S
            { -0.36, -0.07, 0.050, 1.0 },  // SW
            { -0.44, -0.17, 0.025, 1.0 },  // W
            { -0.35, -0.28, 0.035, 0.75 }, // NW
            { 0.00, -0.32, 0.030, 0.0 },   // N
            { 0.35, -0.28, 0.035, 0.75 },  // NE
        };

        // how much of pose.HeadX the quad head (and
        // so the eye anchors) actually carries per
        // direction: profile/diagonal/south heads
        // take it whole on their side, north head
        // takes half. canvas adds HeadX * this so
        // act head shifts never leave eyes behind.
        private static readonly double[] EyeHeadX =
            { 1, 1, 1, -1, -1, -1, 0.5, 1 };

        public static double EyeHeadXFactor(
            double heading)
        {
            Weights8Pair(heading, out var dir,
                out var s);
            return (1 - s) * EyeHeadX[dir] +
                s * EyeHeadX[(dir + 1) % 8];
        }

        public static (double Cx, double Cy,
            double Sep, double Visible) Eyes(
            double heading)
        {
            Weights8Pair(heading, out var dir,
                out var s);
            var next = (dir + 1) % 8;
            double Blend(int col) =>
                (1 - s) * EyeTable[dir, col] +
                s * EyeTable[next, col];
            return (Blend(0), Blend(1), Blend(2),
                Blend(3));
        }

        // sitting faces the heading: mirror weight
        // (1 = east-facing sitting field as authored,
        // 0 = mirrored west, 0.5 = south/north symmetric
        // blend) + sitting eye anchors, nearest-pair
        // blended like the gait. the sitting head is
        // centred (hx 0, hy -0.235) at EVERY heading --
        // the mirror blend only flips tail/paw
        // asymmetry, it never moves the head -- so
        // sitting anchors stay on that head: cx is a
        // small heading lean only, sep narrows a
        // little east/west, cy never leaves the head.
        // (the 21:03 table put cx at +-0.28 east/west,
        // outside the head ellipse rx 0.185: sitting
        // cat, no eye holes, oz screenshot 21:19.)
        // only true north hides them; NE/NW keep
        // most of the hole.
        // order E SE S SW W NW N NE:
        // mirror cx cy sep visible (cy is pre-canvas
        // offset, same convention as Eyes)
        private static readonly double[,] SitTable =
        {
            { 1.00, 0.045, -0.25, 0.055, 1.0 },
            { 0.85, 0.030, -0.25, 0.070, 1.0 },
            { 0.50, 0.00, -0.25, 0.085, 1.0 },
            { 0.15, -0.030, -0.25, 0.070, 1.0 },
            { 0.00, -0.045, -0.25, 0.055, 1.0 },
            { 0.15, -0.030, -0.25, 0.065, 0.8 },
            { 0.50, 0.00, -0.25, 0.050, 0.0 },
            { 0.85, 0.030, -0.25, 0.065, 0.8 },
        };

        public static (double Mirror, double Cx,
            double Cy, double Sep, double Visible)
            SittingFace(double heading)
        {
            Weights8Pair(heading, out var dir,
                out var s);
            var next = (dir + 1) % 8;
            double Blend(int col) =>
                (1 - s) * SitTable[dir, col] +
                s * SitTable[next, col];
            return (Blend(0), Blend(1), Blend(2),
                Blend(3), Blend(4));
        }

        // eye-hole clearance (oz dec 20 21:19 cst
        // guarantee; size calibrated 21:45 cst
        // screenshot, eyes HUGE in la.pet 0.4.72):
        // visibility scales the hole, it never
        // hash-gates cells inside it -- inside the
        // clearance ellipse the canvas draws
        // nothing, unconditionally: no density,
        // audio-density, battery, palette or hash
        // value can fill it. size 0 only at true
        // north (visible 0).
        // calibration numbers: pre-8-direction hole
        // was a disc radius 0.04 (Near() 0.0016),
        // clearing 1-2 cells, no ring. the 21:19
        // fix overshot to radius 0.052 + a 0.06-wide
        // ring force-drawn at level floor 0.95:
        // hole 1-4 cells by anchor phase, ring 8-12
        // top-glyph cells -- the ring mass, not the
        // hole, read HUGE. now a vertical ellipse
        // (cat-eye aspect, same direction as the
        // keyboard eyes) rx 0.032 x ry 0.044,
        // area-equivalent radius 0.0375, under the
        // prior 0.04. the two eyes keep their
        // phase asymmetry (one may clear a vertical
        // pair, the other a single/horizontal-ish
        // cell; eyeR sep 0.88 in canvas) -- nothing
        // here symmetrizes them.
        // guarantee without size: an ellipse this
        // small can fall between cell centres
        // (pitch 1.6/28 = 0.0571, half-diagonal
        // 0.0404) and clear nothing, so at visible
        // >= 0.25 the cell centre nearest each
        // anchor always clears too (snap). phase
        // sweep: hole is 1-2 cells at every anchor
        // phase, never 0, never 3+ -- fixture
        // bounds it across headings/forms/themes.
        public const double EyeClearRx = 0.032;
        public const double EyeClearRy = 0.044;
        public const double EyeSnapMinVisible = 0.25;
        // ink ring around the hole: cells inside
        // this scaled ellipse (2x axes: outer
        // 0.064 x 0.088, was disc radius 0.112) are
        // force-drawn at a level floor (canvas), so
        // the void reads against dense ink in every
        // palette/theme. phase sweep: 2-6 ring
        // cells at visible >= 0.75, was 8-12.
        public const double EyeRingScale = 2.0;
        // 0.85, not 0.95: top-glyph ring cells
        // overpowered the face; 0.85 still lands
        // >= 0.75 of every ramp (braille_fog len 7
        // rounds to 5/6, blocks len 5 to 3/4) --
        // dense ink, not a halo
        public const double EyeRingLevelFloor = 0.85;
        // ring cells force-draw only where the field
        // has at least this much mass, so eyes never
        // float a ring in empty space off the body
        public const double EyeRingMinDensity = 0.08;
        // canvas glyph grid the snap guarantees on
        public const int EyeGridCols = 28;

        public static double EyeScale(double visible)
        {
            var v = PetMath.Clamp01(visible);
            return Math.Sqrt(
                v / (v + 0.16 * (1 - v)));
        }

        // largest hole extent (ry scaled); canvas
        // glitch-tear reach rides this
        public static double EyeClearRadius(
            double visible) =>
            EyeClearRy * EyeScale(visible);

        private static double EyeNorm(double nx,
            double ny, (double X, double Y) eye,
            double scale)
        {
            var dx = (nx - eye.X) /
                (EyeClearRx * scale);
            var dy = (ny - eye.Y) /
                (EyeClearRy * scale);
            return dx * dx + dy * dy;
        }

        private static double NearestCentre(
            double coord)
        {
            var idx = Math.Round(
                (coord / PetForms.FieldSpan + 0.5) *
                    EyeGridCols - 0.5);
            return ((idx + 0.5) / EyeGridCols - 0.5) *
                PetForms.FieldSpan;
        }

        public static bool InEyeHoleAt(double nx,
            double ny, (double X, double Y) eye,
            double visible)
        {
            var s = EyeScale(visible);
            if (s <= 0) return false;
            if (EyeNorm(nx, ny, eye, s) < 1)
                return true;
            // snap guarantee: nearest cell centre
            // always clears while the eye is
            // meaningfully visible
            return visible >= EyeSnapMinVisible &&
                Math.Abs(nx - NearestCentre(eye.X)) <
                    1e-9 &&
                Math.Abs(ny - NearestCentre(eye.Y)) <
                    1e-9;
        }

        public static bool InEyeHole(double nx,
            double ny, (double X, double Y) eyeL,
            (double X, double Y) eyeR,
            double visible) =>
            InEyeHoleAt(nx, ny, eyeL, visible) ||
            InEyeHoleAt(nx, ny, eyeR, visible);

        public static bool InEyeRingAt(double nx,
            double ny, (double X, double Y) eye,
            double visible)
        {
            var s = EyeScale(visible);
            if (s <= 0) return false;
            return !InEyeHoleAt(nx, ny, eye,
                    visible) &&
                EyeNorm(nx, ny, eye, s) <
                    EyeRingScale * EyeRingScale;
        }

        public static bool InEyeRing(double nx,
            double ny, (double X, double Y) eyeL,
            (double X, double Y) eyeR,
            double visible) =>
            InEyeRingAt(nx, ny, eyeL, visible) ||
            InEyeRingAt(nx, ny, eyeR, visible);

        // diagonal gait field (SE/SW toward viewer,
        // NE/NW away): body axis runs diagonal in a
        // projected frame -- u = head direction on
        // screen (x full, y foreshortened 0.38: screen
        // y is depth), v = perpendicular. hips sit
        // opposite the travel corner, head at the travel
        // corner (bigger/lower toward viewer, smaller/
        // higher away), four legs placed along the axis
        // with near/far side separation and ground lines
        // split by side, tail curves out of the rear
        // corner and up. leg beats match profile walk
        // (LF 0, RF .5, LH .75, RH .25; near-front = LF,
        // far-hind = RH so trot pairs stay diagonal).
        public static double DiagonalDensity(
            double nx, double ny,
            PetForms.CatPose pose, double phase,
            double amplitude, int sx, int sy)
        {
            var a = PetMath.Clamp01(amplitude);
            var toward = sy > 0;
            var k = toward ? 1.0 : 0.88; // depth scale
            var ux = sx / Math.Sqrt(1 + 0.38 * 0.38);
            var uy = sy * 0.38 /
                Math.Sqrt(1 + 0.38 * 0.38);
            var vx = -uy;
            var vy = ux;
            var cx = 0.0;
            var cy = toward ? 0.02 : -0.02;
            var flex = 0.02 * Math.Sin(
                phase * Math.PI * 2) * a;
            var bob = 0.016 * Math.Sin(
                phase * Math.PI * 4 + 0.6) * a;
            // body barrel along the diagonal axis,
            // chest toward travel, hips opposite
            var axisAng = Math.Atan2(uy, ux);
            var d = EllipseRot(nx, ny + flex,
                cx - ux * 0.03, cy - uy * 0.03,
                0.33 * k, 0.16 * k, axisAng);
            d = Math.Min(d, Ellipse(nx, ny,
                cx + ux * 0.16, cy + uy * 0.16,
                0.17 * k, 0.155 * k));
            d = Math.Min(d, Ellipse(nx, ny,
                cx - ux * 0.26, cy - uy * 0.26,
                0.18 * k, 0.165 * k));
            // head at the travel corner, muzzle
            // pushed further along the axis
            var hx = cx + ux * 0.40 + pose.HeadX * sx;
            var hy = cy + uy * 0.40 -
                (toward ? 0.22 : 0.13) +
                pose.HeadY + bob;
            var headR = toward ? 0.150 : 0.115;
            d = Math.Min(d, Capsule(nx, ny,
                cx + ux * 0.18, cy + uy * 0.18 - 0.04,
                hx, hy + 0.05, 0.085 * k));
            d = Math.Min(d, Ellipse(nx, ny, hx, hy,
                headR, headR * 0.90));
            d = Math.Min(d, Ellipse(nx, ny,
                hx + ux * 0.11, hy + uy * 0.11 + 0.03,
                0.070 * k, 0.055 * k));
            // ears split across the head perp axis:
            // far ear smaller/higher, near ear bigger
            d = Math.Min(d, Ear(nx, ny,
                hx - vx * 0.085 * sx,
                hy - 0.085 * k - Math.Abs(vy) * 0.02,
                0.12 * k * pose.EarScale *
                    pose.EarLScale, 0.050 * k,
                pose.EarLTilt));
            d = Math.Min(d, Ear(nx, ny,
                hx + vx * 0.085 * sx,
                hy - 0.075 * k,
                0.105 * k * pose.EarScale *
                    pose.EarRScale, 0.047 * k,
                pose.EarRTilt));
            // tail out of the rear corner, curving up:
            // SE tail upper-left, NE tail left-mid --
            // placement is diagonal-specific, never the
            // cardinal center/side curl
            var sway = 0.05 * Math.Sin(
                phase * Math.PI * 2 + 1.2) * a +
                pose.TailFlick;
            var tbx = cx - ux * 0.36;
            var tby = cy - uy * 0.36 - 0.04;
            var tmx = tbx - sx * 0.16;
            var tmy = tby - 0.20;
            var ttx = tmx + sx * 0.03 + sway;
            var tty = tmy - 0.22;
            d = Math.Min(d, Capsule(nx, ny, tbx, tby,
                tmx, tmy, 0.034 * k));
            d = Math.Min(d, Capsule(nx, ny, tmx, tmy,
                ttx, tty, 0.027 * k));
            // four legs along the axis: front pair at
            // the chest, hind pair at the hips, near
            // side lower/bigger, far side higher/thinner.
            // foot swing runs along the travel axis.
            double Leg(double along, double side,
                double off, double r)
            {
                var hipX = cx + ux * along +
                    vx * side;
                var hipY = cy + uy * along +
                    vy * side + 0.05;
                var near = vy * side > 0;
                var groundY = near ? 0.42 : 0.355;
                var t = (phase + off) % 1;
                if (t < 0) t += 1;
                var swing = Math.Sin(t * Math.PI * 2);
                var lift = Math.Max(0, Math.Sin(
                    t * Math.PI * 2 + 0.9));
                var footX = hipX + vx * side * 0.35 +
                    ux * 0.09 * swing * a;
                var footY = groundY -
                    0.08 * lift * a +
                    uy * 0.03 * swing * a;
                var kneeX = (hipX + footX) / 2;
                var kneeY = (hipY + footY) / 2;
                var leg = Capsule(nx, ny, hipX, hipY,
                    kneeX, kneeY, r);
                leg = Math.Min(leg, Capsule(nx, ny,
                    kneeX, kneeY, footX, footY,
                    r * 0.85));
                leg = Math.Min(leg, Ellipse(nx, ny,
                    footX + ux * 0.02, footY + 0.02,
                    0.055 * k, 0.032 * k));
                return leg;
            }
            // near side is +v when vy>0 (SE/NW frame)
            // else -v; assign beats so LF/RH and RF/LH
            // stay the diagonal pairs in every diagonal
            var nearSide = vy > 0 ? 0.13 : -0.13;
            d = Math.Min(d, Leg(0.20, -nearSide, 0.5,
                0.030 * k));  // RF far-front
            d = Math.Min(d, Leg(-0.24, -nearSide, 0.25,
                0.030 * k));  // RH far-hind
            d = Math.Min(d, Leg(0.20, nearSide, 0,
                0.038 * k));  // LF near-front
            d = Math.Min(d, Leg(-0.24, nearSide, 0.75,
                0.038 * k));  // LH near-hind
            return Soft(d, ny);
        }

        // paw contact anchors per direction/leg, field
        // units, matching the authored fields (profile
        // feet, south front/hind paws, north hind feet +
        // front peek, diagonal frame feet). the walking
        // glyph trail issues from these points.
        public static (double X, double Y) PawAnchor(
            int dir, int leg)
        {
            switch (((dir % 8) + 8) % 8)
            {
                case DirE:
                    return leg switch
                    {
                        LegLF => (0.30, 0.36),
                        LegRF => (0.22, 0.36),
                        LegLH => (-0.30, 0.36),
                        _ => (-0.22, 0.36),
                    };
                case DirW:
                    var e = PawAnchor(DirE, leg);
                    return (-e.X, e.Y);
                case DirS:
                    return leg switch
                    {
                        LegLF => (-0.15, 0.40),
                        LegRF => (0.15, 0.40),
                        LegLH => (-0.30, 0.42),
                        _ => (0.30, 0.42),
                    };
                case DirN:
                    return leg switch
                    {
                        LegLF => (-0.24, -0.02),
                        LegRF => (0.24, -0.02),
                        LegLH => (-0.17, 0.46),
                        _ => (0.17, 0.46),
                    };
                case DirSE:
                    return DiagonalPaw(1, 1, leg);
                case DirSW:
                    return DiagonalPaw(-1, 1, leg);
                case DirNW:
                    return DiagonalPaw(-1, -1, leg);
                default:
                    return DiagonalPaw(1, -1, leg);
            }
        }

        private static (double X, double Y)
            DiagonalPaw(int sx, int sy, int leg)
        {
            var ux = sx / Math.Sqrt(1 + 0.38 * 0.38);
            var uy = sy * 0.38 /
                Math.Sqrt(1 + 0.38 * 0.38);
            var vx = -uy;
            var vy = ux;
            var nearSide = vy > 0 ? 0.13 : -0.13;
            double along, side;
            switch (leg)
            {
                case LegLF:
                    along = 0.20; side = nearSide; break;
                case LegRF:
                    along = 0.20; side = -nearSide; break;
                case LegLH:
                    along = -0.24; side = nearSide; break;
                default:
                    along = -0.24; side = -nearSide; break;
            }
            var hipX = ux * along + vx * side;
            var near = vy * side > 0;
            var footX = hipX + vx * side * 0.35;
            var footY = (near ? 0.42 : 0.355) + 0.02;
            return (footX, footY);
        }

        // paw contact point at a heading/phase: anchors
        // nearest-pair blended, plus foot swing along
        // the projected travel axis. at a footfall the
        // lift is zero and the point is on the ground
        // line of its side.
        public static (double X, double Y) PawContact(
            double heading, int leg, double phase,
            double amplitude)
        {
            Weights8Pair(heading, out var dir,
                out var s);
            var pa = PawAnchor(dir, leg);
            var pb = PawAnchor((dir + 1) % 8, leg);
            var x = (1 - s) * pa.X + s * pb.X;
            var y = (1 - s) * pa.Y + s * pb.Y;
            var a = PetMath.Clamp01(amplitude);
            var t = (phase + LegOffset[leg]) % 1;
            if (t < 0) t += 1;
            var swing = Math.Sin(t * Math.PI * 2);
            var lift = Math.Max(0, Math.Sin(
                t * Math.PI * 2 + 0.9));
            var tx = Math.Cos(heading);
            var ty = Math.Sin(heading) * 0.45;
            var tl = Math.Sqrt(tx * tx + ty * ty);
            if (tl > 0) { tx /= tl; ty /= tl; }
            x += tx * 0.09 * swing * a;
            y += ty * 0.03 * swing * a -
                0.08 * lift * a;
            return (x, y);
        }

        // gait phase at which a leg's foot lands:
        // lift = max(0, sin(2pi(phase+off)+0.9)) returns
        // to zero descending at 2pi(phase+off)+0.9 = pi
        public static double FootfallPhase(int leg)
        {
            var p = (Math.PI - 0.9) / (Math.PI * 2) -
                LegOffset[leg];
            p %= 1;
            if (p < 0) p += 1;
            return p;
        }

        // legs whose footfall phase was crossed moving
        // prev -> cur (wrap-aware; a jump of a full
        // cycle or more reports each leg once)
        public static List<int> Footfalls(
            double prev, double cur)
        {
            var legs = new List<int>();
            foreach (var e in FootfallEvents(prev, cur))
                legs.Add(e.Leg);
            return legs;
        }

        // footfalls with where in the interval each
        // landed: fraction 0 = at prev phase, 1 = at
        // cur. spawn position backdates by fraction
        // (oz dec 28 2026: puffs "desynced from
        // location... come from random places not
        // connected to the foot steps" -- spawning at
        // the current centre puts every puff a frame
        // of travel ahead of the paw that made it,
        // and a hitch stacks several footfalls on one
        // spot the pet has already left).
        public static List<(int Leg, double Fraction)>
            FootfallEvents(double prev, double cur)
        {
            var events =
                new List<(int Leg, double Fraction)>();
            var delta = cur - prev;
            delta %= 1;
            if (delta < 0) delta += 1;
            if (delta <= 0) return events;
            for (var leg = 0; leg < 4; leg++)
            {
                var at = FootfallPhase(leg) - prev;
                at %= 1;
                if (at < 0) at += 1;
                if (at > 0 && at <= delta)
                    events.Add((leg, at / delta));
            }
            events.Sort((a, b) =>
                a.Fraction.CompareTo(b.Fraction));
            return events;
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

        private static double EllipseRot(double nx,
            double ny, double cx, double cy,
            double rx, double ry, double ang)
        {
            var dx = nx - cx;
            var dy = ny - cy;
            var c = Math.Cos(ang);
            var s = Math.Sin(ang);
            var lx = (dx * c + dy * s) / rx;
            var ly = (-dx * s + dy * c) / ry;
            return (Math.Sqrt(lx * lx + ly * ly) -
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

    // walking glyph trail (oz dec 20 21:04 cst:
    // instead of a jetstream behind the pet while
    // walking -- "looks pooping glyphs" -- glyphs
    // issue from step/paw contact points timed to
    // gait footfalls, a small puff/settle at each
    // step; the jet act keeps its jetstream). pure
    // decision + sizing here; the window spawns.
    public static class PetStepTrail
    {
        public enum Mode
        {
            None,
            StepPuffs,
            Jetstream,
        }

        // jetstream is comet-only (oz dec 30 2026:
        // zoomies glyph explosions "all over the
        // place, almost none where the steps are
        // occurring... places from where it
        // previously stepped, where it is about to
        // step, random"). root: cat-zoomies is a
        // dart act, so it got the rear jetstream --
        // spawn behind centre in a random box,
        // velocity 30-55% of 1750 dip/s opposite
        // travel, no drag, 0.65-1.1s life, bounce
        // off panes/edges: glyphs land 340-1060dip
        // from the step that shed them and bounce
        // into future steps. a running cat sheds
        // at footfalls like a walking one; comet
        // has no steps, it keeps the jetstream.
        public static bool IsJetKind(string kind) =>
            kind == "comet";

        public static Mode ModeFor(bool cometJet,
            bool moving)
        {
            if (cometJet) return Mode.Jetstream;
            return moving ? Mode.StepPuffs : Mode.None;
        }

        // glyphs per footfall from the emission
        // setting (100 default -> 3, 0 -> none);
        // four footfalls per gait cycle
        public static int PuffsPerStep(
            double glyphEmission)
        {
            if (glyphEmission <= 0) return 0;
            return Math.Clamp(
                1 + (int)Math.Round(glyphEmission / 50),
                1, 6);
        }

        // catch-up cap: after a hitch the interval
        // holds footfalls from long ago; only the
        // last ~80ms worth spawn, older ones are
        // dropped instead of bursting along a path
        // the pet may not have taken (turn/teleport
        // during the gap makes interpolation a lie)
        public const double CatchUpWindowSec = 0.08;

        public static bool Spawnable(double fraction,
            double dtSec)
        {
            if (dtSec <= CatchUpWindowSec) return true;
            return fraction >=
                1 - CatchUpWindowSec / dtSec;
        }

        // puff spawn point for one footfall: centre
        // and heading interpolated to the fraction of
        // the frame interval when the paw landed,
        // contact offset from that heading. heading
        // interpolates the short way around.
        //
        // z audit (oz dec 31 2026: poofs in wrong
        // places, z not in the calculation?): centre
        // (horizon-shifted by caller) and contact
        // scale (widthDip carries DepthScale) were
        // z-correct; what was missing is everything
        // else that scales with the z-sized body --
        // the rendered act offset/scale/rotation
        // (zoomies hop alone is 0.07 body sizes,
        // ~17dip at z=+1 vs ~6dip at z=-1, so the
        // error grew toward the viewer) and the
        // previous width (z ease resizes in 8dip
        // quanta; a footfall before the resize
        // spawned with the new width's contact
        // offset). all interpolate by fraction like
        // centre/heading. rendered paw ground point
        // = centre + offset + R(rot) * actScale *
        // contact * width/FieldSpan, the canvas
        // transform order exactly.
        public static (double X, double Y,
            double Heading) SpawnPoint(
            double prevCx, double prevCy,
            double prevHeading,
            double cx, double cy, double heading,
            int leg, double fraction,
            double amplitude, double widthDip,
            double prevWidthDip = -1,
            double prevOffsetX = 0,
            double prevOffsetY = 0,
            double offsetX = 0, double offsetY = 0,
            double prevActScale = 1,
            double actScale = 1,
            double prevRotDeg = 0,
            double rotDeg = 0)
        {
            var f = PetMath.Clamp01(fraction);
            var dh = heading - prevHeading;
            while (dh > Math.PI) dh -= Math.PI * 2;
            while (dh < -Math.PI) dh += Math.PI * 2;
            var h = prevHeading + dh * f;
            var contact = PetDirectional.PawContact(
                h, leg,
                PetDirectional.FootfallPhase(leg),
                amplitude);
            var w0 = prevWidthDip > 0
                ? prevWidthDip : widthDip;
            var scale = (w0 + (widthDip - w0) * f) /
                PetForms.FieldSpan *
                (prevActScale +
                    (actScale - prevActScale) * f);
            var rad = (prevRotDeg +
                (rotDeg - prevRotDeg) * f) *
                Math.PI / 180;
            var lx = contact.X * scale;
            var ly = contact.Y * scale;
            return (
                prevCx + (cx - prevCx) * f +
                    prevOffsetX +
                    (offsetX - prevOffsetX) * f +
                    lx * Math.Cos(rad) -
                    ly * Math.Sin(rad),
                prevCy + (cy - prevCy) * f +
                    prevOffsetY +
                    (offsetY - prevOffsetY) * f +
                    lx * Math.Sin(rad) +
                    ly * Math.Cos(rad),
                h);
        }

        // puff glyph size / drift / settle gravity
        // at a depth plane (oz dec 31 z audit):
        // these were fixed dip values while the body
        // scales 0.61..1.65 with z, so far poofs
        // were 2-3.5x the body glyph size and fell
        // ~0.66 body lengths, near poofs shrank to
        // detached specks. same world puff, screen
        // size by plane: scale by DepthScale at
        // spawn; the puff keeps its plane's size
        // for its life (it is a mark at that depth,
        // horizon already baked into spawn y).
        public static double PuffFontPx(
            double rand01, double depthScale) =>
            (9 + PetMath.Clamp01(rand01) * 8) *
            depthScale;

        public static double JetFontPx(
            double rand01, double depthScale) =>
            (11 + PetMath.Clamp01(rand01) * 13) *
            depthScale;

        public const double BaseGravity = 520;

        public static double PuffGravity(
            double depthScale) =>
            BaseGravity * depthScale;

        // emission speed threshold in world speed:
        // screen speed already carries the z speed
        // coupling, so a far cat at the same world
        // speed fell under a fixed dip/s threshold
        // and shed nothing (dec 31 z audit)
        public static bool ThresholdMet(
            double speedDipSec,
            double thresholdSetting,
            double depthScale) =>
            speedDipSec / Math.Max(0.01, depthScale) >
            Math.Max(30, thresholdSetting * 15);
    }
}

// channel publish carries 8-direction gaits +
// paw-contact step trail; eye size calibration
// (ellipse + snap, ring de-powered) rides the
// module channel, snapshot-free
