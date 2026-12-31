using System;
using System.Collections.Generic;

namespace CasuDeck.LaPet
{
    // locomotion velocity (oz dec 20 14:28 cst:
    // ordinary travel horrendously fast, zoomies
    // should stay really fast). root: core
    // FloatStep cap was 30 dip/frame = 1800
    // dip/s at chase_speed 100 for EVERY mode.
    // module-local spring with decoupled
    // stiffness + per-mode velocity cap dip/s
    // (defaults inference): ordinary amble,
    // chase/toy brisk, catch lunge, zoomies
    // genuinely fast. chase_speed setting
    // scales ordinary/chase caps.
    public static class PetLocomotion
    {
        public const double OrdinaryCapDipSec = 430;
        public const double ChaseCapDipSec = 640;
        public const double LungeCapDipSec = 950;
        public const double ZoomiesCapDipSec = 1750;

        public static double CapFor(bool zoomies,
            bool lunge, bool chase,
            double chaseSpeedPct)
        {
            if (zoomies) return ZoomiesCapDipSec;
            if (lunge) return LungeCapDipSec;
            var scale = PetMath.Clamp(
                chaseSpeedPct, 25, 200) / 100;
            return (chase ? ChaseCapDipSec
                : OrdinaryCapDipSec) * scale;
        }

        // spring toward desired, velocity capped
        // dip/s; vx/vy dip/frame at 60fps (the
        // window's existing units), dt frames
        public static (double X, double Y,
            double Vx, double Vy) Step(
            double x, double y, double vx, double vy,
            double desiredX, double desiredY,
            double capDipSec, double dtFrames)
        {
            // substepped at <=1 frame (oz dec 28
            // 2026 skippy walking): one explicit
            // 2-frame step is not two 1-frame steps,
            // so trajectory -- and presented speed --
            // depended on frame rate and hitched
            // with timer jitter. substeps make
            // 30/60/hitchy land on the same path;
            // dt<=1 is bit-identical to before.
            // no dt floor: it was a speed pulse
            // whenever real dt ran under it.
            var total = PetMath.Clamp(dtFrames, 0, 3);
            if (total <= 0) return (x, y, vx, vy);
            var steps = Math.Max(1,
                (int)Math.Ceiling(total));
            var dt = total / steps;
            // stiffness rises with cap so zoomies
            // still corners; ordinary stays soft
            var k = 0.028 + capDipSec / 1750 * 0.05;
            var damp = Math.Pow(0.80, dt);
            var maxV = capDipSec / 60;
            for (var i = 0; i < steps; i++)
            {
                vx = (vx + (desiredX - x) * k * dt) *
                    damp;
                vy = (vy + (desiredY - y) * k * dt) *
                    damp;
                var sp = Math.Sqrt(vx * vx + vy * vy);
                if (sp > maxV)
                {
                    vx *= maxV / sp;
                    vy *= maxV / sp;
                }
                x += vx * dt;
                y += vy * dt;
            }
            return (x, y, vx, vy);
        }
    }

    // locomotion state (oz dec 20 14:43 cst:
    // moving down stayed in sitting animation;
    // movement around desktop should be
    // locomotion). root: stand target gated on
    // instantaneous spring velocity >55 dip/s
    // sampled BEFORE the move step; spring
    // equilibrium speed falls under that near
    // targets / slow drift / wander-rest, so he
    // translated while sitting. state now keys
    // on actual translation per frame with
    // hysteresis: enter sustained >14 dip/s,
    // exit <7 dip/s held 0.35s. direction-free
    // (south/down included), idle sit only
    // when stationary.
    public sealed class PetLocomotionState
    {
        public const double EnterDipSec = 14;
        public const double ExitDipSec = 7;
        public bool Moving { get; private set; }
        public double SpeedDipSec { get; private set; }
        private double _stillSecs;

        // returns stand target 0/1
        public double Update(double dx, double dy,
            double dtSec, bool blocked)
        {
            var dt = Math.Max(0.001, dtSec);
            var inst = Math.Sqrt(dx * dx +
                dy * dy) / dt;
            var alpha = Math.Min(1, dt * 8);
            SpeedDipSec += (inst - SpeedDipSec) *
                alpha;
            if (blocked)
            {
                Moving = false;
                _stillSecs = 0;
                return 0;
            }
            if (!Moving &&
                SpeedDipSec > EnterDipSec)
            {
                Moving = true;
                _stillSecs = 0;
            }
            else if (Moving)
            {
                if (SpeedDipSec < ExitDipSec)
                {
                    _stillSecs += dt;
                    if (_stillSecs > 0.35)
                        Moving = false;
                }
                else _stillSecs = 0;
            }
            return Moving ? 1 : 0;
        }
    }

    // longer tail (oz dec 20 14:43 cst addendum:
    // tail longer again sitting + quad +
    // north/south, extents recheck, tail
    // persistence). module-local extension
    // density continuing the core tail tip in
    // every form/heading, so pet-only stays
    // channel-publishable; canvas max-blends it
    // under the same form/stand weights. tips
    // stay inside field half 0.8 with fade.
    public static class PetTail
    {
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

        private static double Dens(double d) =>
            PetMath.Clamp01(0.5 - d / 0.11);

        // sitting extension: core tip lerps
        // ground-curl (0.58,0.40) -> loaf wrap
        // (-0.20,0.43); extension continues the
        // same morph, never vanishes in loaf
        public static double SittingDensity(
            double nx, double ny,
            PetForms.CatPose pose)
        {
            var wrap = PetMath.Clamp01(
                pose.TailWrap);
            double Lerp(double a, double b) =>
                a + (b - a) * wrap;
            var tipX = Lerp(0.58 +
                pose.TailFlick, -0.20);
            var tipY = Lerp(0.40 -
                Math.Abs(pose.TailFlick) * 0.6,
                0.43);
            var endX = Lerp(0.74 +
                pose.TailFlick * 1.3, -0.36);
            var endY = Lerp(0.30 -
                Math.Abs(pose.TailFlick) * 0.6,
                0.38);
            var midX = (tipX + endX) / 2;
            var midY = (tipY + endY) / 2 - 0.03;
            var d = Math.Min(
                Capsule(nx, ny, tipX, tipY,
                    midX, midY, 0.030),
                Capsule(nx, ny, midX, midY,
                    endX, endY, 0.022));
            var density = Dens(d);
            if (nx > 0.62 && ny > 0.2)
                density *= PetMath.Clamp01(
                    1 - (nx - 0.62) / 0.18);
            return density;
        }

        // quad extension per direction, blended by
        // the same nearest-pair 8-direction weights
        // as the gait field (oz dec 20 21:03 cst):
        // cardinals keep their authored extensions,
        // diagonals continue the diagonal tail tip
        // out of the rear corner
        public static double QuadDensity(
            double nx, double ny,
            PetForms.CatPose pose, double phase,
            double amplitude, double heading)
        {
            var a = PetMath.Clamp01(amplitude);
            PetDirectional.Weights8Pair(heading,
                out var dir0, out var dirS);
            var sway = 0.05 * Math.Sin(
                phase * Math.PI * 2 + 1.2) * a +
                pose.TailFlick;
            double East(double x, double y) =>
                Dens(Math.Min(
                    Capsule(x, y, -0.56 + sway * 1.2,
                        -0.64, -0.52 + sway * 1.4,
                        -0.76, 0.018),
                    Capsule(x, y, -0.60 + sway,
                        -0.52, -0.56 + sway * 1.2,
                        -0.64, 0.022)));
            double South()
            {
                var ssway = 0.04 * Math.Sin(
                    phase * Math.PI * 2 + 1.2) * a +
                    pose.TailFlick;
                return Dens(Math.Min(
                    Capsule(nx, ny,
                        0.48 + ssway * 1.3, -0.02,
                        0.60 + ssway * 1.5, -0.20,
                        0.024),
                    Capsule(nx, ny,
                        0.60 + ssway * 1.5, -0.20,
                        0.62 + ssway * 1.6, -0.38,
                        0.018)));
            }
            double North()
            {
                var nsway = 0.07 * Math.Sin(
                    phase * Math.PI * 2 + 1.2) * a +
                    pose.TailFlick;
                return Dens(Capsule(nx, ny,
                    nsway * 1.2, -0.48,
                    nsway * 1.5, -0.68, 0.020));
            }
            // diagonal tip (matches DiagonalDensity:
            // rear-corner curve) continued up/out
            double Diagonal(int sx, int sy)
            {
                var tipX = -sx * 0.46 + sway;
                var tipY = sy > 0 ? -0.57 : -0.35;
                return Dens(Math.Min(
                    Capsule(nx, ny, tipX, tipY,
                        tipX - sx * 0.04 + sway * 0.2,
                        tipY - 0.14, 0.020),
                    Capsule(nx, ny,
                        tipX - sx * 0.04 + sway * 0.2,
                        tipY - 0.14,
                        tipX - sx * 0.02 + sway * 0.4,
                        tipY - 0.24, 0.015)));
            }
            var d = 0.0;
            for (var k = 0; k < 2; k++)
            {
                var dir = (dir0 + k) % 8;
                var w = k == 0 ? 1 - dirS : dirS;
                if (w <= 0.001) continue;
                var ext = dir switch
                {
                    PetDirectional.DirE =>
                        East(nx, ny),
                    PetDirectional.DirW =>
                        East(-nx, ny),
                    PetDirectional.DirS => South(),
                    PetDirectional.DirN => North(),
                    PetDirectional.DirSE =>
                        Diagonal(1, 1),
                    PetDirectional.DirSW =>
                        Diagonal(-1, 1),
                    PetDirectional.DirNW =>
                        Diagonal(-1, -1),
                    _ => Diagonal(1, -1),
                };
                d += w * ext;
            }
            if (ny < -0.62)
                d *= PetMath.Clamp01(
                    1 - (-ny - 0.62) / 0.18);
            return PetMath.Clamp01(d);
        }
    }

    // cursor contact geometry (oz dec 20 14:46
    // cst: bat way far from cursor, should
    // appear physical contact). root: perform
    // froze at dist<=216 dip or progress>=35%,
    // pounce target 0.72*window short, paw
    // reaches ~0.4 body -- gap over 100 dip.
    // contact acts now position the centre so
    // the paw/head endpoint lands ON the
    // target at contact frames; cursor motion
    // re-targets with velocity lead.
    public static class PetContact
    {
        // paw centre offset, body units, at the
        // contact instant per kind (sitting form,
        // facing +1; mirror x for facing -1)
        public static (double X, double Y)?
            Endpoint(string kind) => kind switch
            {
                // bat smack / exploratory touch
                "cat-bat" => (0.525, 0.105),
                "cat-poke" => (0.265, 0.335),
                "cat-knock" => (0.365, 0.245),
                // rub: head side; curious: nose
                "cat-rub" => (0.24, -0.20),
                "cat-curious" => (0.30, -0.22),
                _ => null,
            };

        public static bool IsContact(string kind) =>
            Endpoint(kind) != null;

        // bat-toy due-ness floor (oz dec 30: still
        // never sees him bat the toy, after the
        // dec 29 reach fix + weight 3.0). weights
        // alone do not guarantee a sighting: perch/
        // examine owned movement ~half the session
        // and contact acts sampled into them
        // whiffed in place, keyboard/viz anchors
        // froze approaches, carry-seek/chase/
        // exclusive states wasted rolls. contact
        // acts now win movement (window side), and
        // this floor bounds the gap: no bat contact
        // for DueAfterSecs of eligible idle time =>
        // the next successful idle roll is bat-toy
        // instead of a weighted sample. eligibility
        // (toy visible/enabled, not carried/dragged,
        // editor on, no exclusive) is the caller's;
        // due never overrides a gate.
        public const double BatDueAfterSecs = 600;

        public static bool BatDue(
            double secsSinceContact, bool eligible) =>
            eligible &&
            secsSinceContact >= BatDueAfterSecs;

        // centre position so endpoint == target
        public static (double X, double Y)
            CentreFor(string kind, double tx,
                double ty, double bodyDip,
                double facing)
        {
            var e = Endpoint(kind)!.Value;
            return (tx - facing * e.X * bodyDip,
                ty - e.Y * bodyDip);
        }

        // endpoint world position given centre
        public static (double X, double Y)
            EndpointAt(string kind, double cx,
                double cy, double bodyDip,
                double facing)
        {
            var e = Endpoint(kind)!.Value;
            return (cx + facing * e.X * bodyDip,
                cy + e.Y * bodyDip);
        }

        // which side the paw swings on: the side
        // the target is on, never the side he
        // happened to travel from (oz dec 29:
        // batting opposite the mouse -- heading
        // kept the approach direction, so arriving
        // from beyond the target mirrored the paw
        // away from it). dx is target-minus-centre,
        // wrap-unwrapped by the caller.
        public static double FacingFor(double dx) =>
            dx >= 0 ? 1 : -1;

        public static double HeadingFor(
            double dx, double dy) =>
            Math.Atan2(dy, dx);

        // contact centre clamped to where the body
        // can actually go. margin is body-based,
        // not window-half-based: the window is
        // body x FieldSpan, so clamping the centre
        // a window-half from the floor held him
        // ~57dip above the paw-reach centre for a
        // toy resting on the floor -- every
        // bat-toy whiffed, toy never moved (oz
        // dec 29: never seen it bat the toy).
        // the field margin may sit offscreen
        // during contact, same scoped exception
        // as wrap split-body; the body stays in.
        public static (double X, double Y)
            CentreClamped(string kind, double tx,
                double ty, double bodyDip,
                double facing, double left,
                double top, double right,
                double bottom)
        {
            var (cx, cy) = CentreFor(kind, tx, ty,
                bodyDip, facing);
            var m = bodyDip * 0.05;
            return (
                PetMath.Clamp(cx, left + m,
                    Math.Max(left + m, right - m)),
                PetMath.Clamp(cy, top + m,
                    Math.Max(top + m, bottom - m)));
        }

        // two-phase bat (oz dec 20 14:46):
        // exploratory slow reach + gentle touch
        // (p~0.40), pull back (0.40-0.55), then
        // playful smacks x3, contact at each
        // smack peak. returns paw pose offsets.
        public static (double Dx, double Dy,
            double Scale, bool Contact)
            BatPose(double p)
        {
            p = PetMath.Clamp01(p);
            double Smooth(double a, double b,
                double t)
            {
                t = PetMath.Clamp01(t);
                t = t * t * (3 - 2 * t);
                return a + (b - a) * t;
            }
            // contact paw: dx .36 dy -.30 ->
            // endpoint (.525,.105)
            if (p <= 0.40)
            {
                var t = p / 0.40;
                return (Smooth(0.05, 0.36, t),
                    Smooth(-0.05, -0.30, t),
                    1 + 0.25 * t, p > 0.36);
            }
            if (p < 0.55)
            {
                var t = (p - 0.40) / 0.15;
                return (Smooth(0.36, 0.16, t),
                    Smooth(-0.30, -0.46, t),
                    1.25 + 0.15 * t, false);
            }
            var q = (p - 0.55) / 0.45;
            var smack = Math.Pow(Math.Max(0,
                Math.Sin(q * Math.PI * 3)), 1.5);
            return (0.16 + 0.20 * smack,
                -0.46 + 0.16 * smack,
                1.4, smack > 0.85);
        }
    }

    // window geometry cadence (oz dec 29: z
    // movement lag, glyph shuffle freezing,
    // explode position jumps): a transparent
    // layered window resized per frame reallocs
    // its surface and presents the old bitmap at
    // intermediate geometry. z/float scale ease
    // continuously, so size applies quantized --
    // resize only when the quantized size moves.
    public static class PetWindowGeometry
    {
        public const double SizeQuantumDip = 8;

        public static double QuantizeSize(
            double sizeDip) =>
            Math.Max(SizeQuantumDip,
                Math.Round(sizeDip /
                    SizeQuantumDip) *
                SizeQuantumDip);
    }

    // keycap coalescing (oz dec 20 14:28 cst:
    // keyboard form pauses whole animation,
    // orbiting things freeze; fast typing
    // batching suspected). root: every raw
    // WM_INPUT ran gates + FeedKeycap +
    // InvalidateVisual synchronously on the ui
    // thread, forcing a full glyph-field render
    // per keystroke between 33ms frame ticks;
    // a burst starved the frame timer and dt
    // clamp made orbits pause. now: events
    // coalesce latest-state per scan code,
    // drained once per frame, one render.
    // identity still frame-scoped: queue holds
    // at most one entry per physical cap and
    // empties every frame.
    public sealed class KeycapCoalescer
    {
        private readonly Dictionary<(int, bool),
            bool> _latest = new();
        private readonly List<(int, bool)> _order =
            new();

        public int Pending => _order.Count;

        public void Enqueue(int scan, bool extended,
            bool down)
        {
            var id = (scan, extended);
            if (!_latest.ContainsKey(id))
                _order.Add(id);
            _latest[id] = down;
        }

        // drain up to cap distinct caps; returns
        // how many were delivered
        public int Drain(int cap,
            Action<int, bool, bool> deliver)
        {
            var n = Math.Min(cap, _order.Count);
            for (var i = 0; i < n; i++)
            {
                var id = _order[i];
                deliver(id.Item1, id.Item2,
                    _latest[id]);
                _latest.Remove(id);
            }
            _order.RemoveRange(0, n);
            return n;
        }

        public void Clear()
        {
            _latest.Clear();
            _order.Clear();
        }
    }
}

// caps verified by PetDirectionalTests
// SpeedCapsOrdinaryVsZoomies + coalescer
// burst fixture (dec 20 14:28 cst).
