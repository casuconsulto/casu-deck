using System;
using System.Collections.Generic;
using System.Linq;

namespace CasuDeck.LaPet
{
    // slice 2 particle/toy physics, ported from web
    // pet.js pure functions (explodePlan/explodeStep,
    // emissionStep, selectPhysicsRects, toy step in
    // draw()). slice 1 spec claimed explode plan/step
    // were already ported; they were not -- only
    // EmissionRate was. corrected in docs/la-pet.md.
    // coordinates are dips in whatever space the shell
    // passes (work-area / virtual-screen); bounds are
    // explicit rects, never assumed 0,0 origins, so
    // multi-monitor offsets survive.
    public readonly struct PetRect
    {
        public readonly double X, Y, W, H;
        public PetRect(double x, double y, double w,
            double h) { X = x; Y = y; W = w; H = h; }
        public double Right => X + W;
        public double Bottom => Y + H;
        public bool Contains(double px, double py) =>
            px > X && px < Right && py > Y && py < Bottom;
    }

    // one glyph of the actual last rendered frame:
    // char + offset from pet centre + colour + size.
    // explode bursts THESE (oz dec 18: actual frame
    // glyphs, radial scatter, reassemble elsewhere,
    // no fade seam, no shrink/move/grow substitute).
    public sealed class PetFrameGlyph
    {
        public string Ch = "*";
        public double Dx, Dy;
        public double Hue, Sat, Light, Alpha = 1;
        public double FontPx = 10;
        public bool Block;
    }

    public sealed class ExplodeParticle
    {
        public string Ch = "*";
        public double Hue, Sat, Light, Alpha = 1;
        public double FontPx = 10;
        public bool Block;
        public double X, Y, Vx, Vy;
        // depth (oz dec 28 slice 5): toy tracks z
        // with the same couplings as the cat
        public double Z, Vz;
        public double SlotX, SlotY;
        public double ConvergeAt;
        public double Spin, Rot;
        public bool Landed;
    }

    public static class PetExplode
    {
        // web explodePlan: each glyph starts exactly
        // where drawn, bursts outward along its own
        // offset direction (+spread; core glyphs random
        // direction), slot = destination + same offset
        // so reassembly forms him glyph by glyph.
        public static List<ExplodeParticle> Plan(
            double fromX, double fromY,
            double toX, double toY, PetRect view,
            IReadOnlyList<PetFrameGlyph> glyphs,
            Func<double> rng,
            double scatterPct = 100,
            double spinPct = 100)
        {
            // scatter/spin params (slice 6 part 2):
            // scatter scales burst radius, spin
            // scales glyph rotation rate
            var scatterScale = PetMath.Clamp(
                scatterPct, 40, 200) / 100;
            var spinScale = PetMath.Clamp(
                spinPct, 0, 200) / 100;
            var diag = Math.Sqrt(view.W * view.W +
                view.H * view.H);
            if (diag <= 0) diag = 800;
            var parts = new List<ExplodeParticle>();
            foreach (var g in glyphs)
            {
                var dist = Math.Sqrt(g.Dx * g.Dx +
                    g.Dy * g.Dy);
                var baseAng = dist > 4
                    ? Math.Atan2(g.Dy, g.Dx)
                    : rng() * Math.PI * 2;
                var angle = baseAng + (rng() - 0.5) *
                    (dist > 4 ? 1.15 : Math.PI * 2);
                var radius = diag * (0.10 + 0.44 *
                    Math.Pow(rng(), 0.72)) *
                    scatterScale;
                var speed = radius * 1.35;
                parts.Add(new ExplodeParticle
                {
                    Ch = g.Ch, Hue = g.Hue, Sat = g.Sat,
                    Light = g.Light, Alpha = g.Alpha,
                    FontPx = g.FontPx, Block = g.Block,
                    X = fromX + g.Dx, Y = fromY + g.Dy,
                    Vx = Math.Cos(angle) * speed,
                    Vy = Math.Sin(angle) * speed,
                    SlotX = toX + g.Dx,
                    SlotY = toY + g.Dy,
                    ConvergeAt = 0.70 + rng() * 0.85,
                    Spin = (rng() - 0.5) * 9 *
                        spinScale,
                    Rot = 0, Landed = false,
                });
            }
            return parts;
        }

        // web explodeStep: ballistic drag + wall bounce
        // until convergeAt, then damped spring to the
        // glyph's own slot, spin easing upright, landed
        // pinned exactly. alpha is never touched: no
        // fade anywhere in the act.
        public static void Step(ExplodeParticle p,
            double t, double dt, PetRect view)
        {
            if (p.Landed)
            {
                p.X = p.SlotX; p.Y = p.SlotY; p.Rot = 0;
                return;
            }
            if (t < p.ConvergeAt)
            {
                var drag = Math.Exp(-1.35 * dt);
                p.Vx *= drag; p.Vy *= drag;
                p.X += p.Vx * dt; p.Y += p.Vy * dt;
                if (p.X < view.X + 6)
                { p.X = view.X + 6; p.Vx = Math.Abs(p.Vx) * 0.55; }
                if (p.X > view.Right - 6)
                { p.X = view.Right - 6; p.Vx = -Math.Abs(p.Vx) * 0.55; }
                if (p.Y < view.Y + 6)
                { p.Y = view.Y + 6; p.Vy = Math.Abs(p.Vy) * 0.55; }
                if (p.Y > view.Bottom - 6)
                { p.Y = view.Bottom - 6; p.Vy = -Math.Abs(p.Vy) * 0.55; }
                p.Rot += p.Spin * dt;
            }
            else
            {
                const double stiff = 42, damp = 11.5;
                p.Vx += ((p.SlotX - p.X) * stiff -
                    p.Vx * damp) * dt;
                p.Vy += ((p.SlotY - p.Y) * stiff -
                    p.Vy * damp) * dt;
                p.X += p.Vx * dt; p.Y += p.Vy * dt;
                p.Spin *= Math.Exp(-3.2 * dt);
                p.Rot += p.Spin * dt;
                p.Rot *= Math.Exp(-2.6 * dt);
                var d = Math.Sqrt(
                    Math.Pow(p.SlotX - p.X, 2) +
                    Math.Pow(p.SlotY - p.Y, 2));
                var sp = Math.Sqrt(p.Vx * p.Vx +
                    p.Vy * p.Vy);
                // snap radius tight: at 60fps a 1.6dip
                // teleport-to-slot reads as a shake
                // tick across hundreds of glyphs
                if (d < 0.75 && sp < 40)
                {
                    p.Landed = true;
                    p.X = p.SlotX; p.Y = p.SlotY;
                    p.Vx = 0; p.Vy = 0; p.Rot = 0;
                }
            }
        }

        // one frame of the whole burst, substepped
        // at <=1/240s with per-substep time so the
        // converge switch and spring trajectory are
        // frame-rate independent: 30fps, 60fps, and
        // hitchy frames land glyphs on the same path
        // (oz dec 28 2026: rebuild shake + lag; the
        // spring itself is near-critically damped,
        // zeta ~0.89, no visible overshoot -- the
        // shake was window geometry, see
        // PetParticleBounds.GrowOnly).
        public static void StepFrame(
            IReadOnlyList<ExplodeParticle> parts,
            double tStart, double dt, PetRect view)
        {
            if (dt <= 0) return;
            var steps = Math.Max(1,
                (int)Math.Ceiling(dt / (1.0 / 240)));
            var h = dt / steps;
            for (var i = 0; i < steps; i++)
            {
                var t = tStart + h * (i + 1);
                foreach (var p in parts)
                    Step(p, t, h, view);
            }
        }

        // destination genuinely elsewhere (web
        // startOutAct): resample, keep farthest, stop
        // once far enough; inside bounds with margin.
        public static (double X, double Y) Destination(
            double fromX, double fromY, PetRect view,
            double size, Func<double> rng)
        {
            var minDist = Math.Min(Math.Sqrt(
                view.W * view.W + view.H * view.H) *
                0.38, 420);
            double bestX = fromX, bestY = fromY;
            var bestDist = -1.0;
            for (var tries = 0; tries < 24; tries++)
            {
                var cx = view.X + size / 2 + 16 + rng() *
                    Math.Max(40, view.W - size - 32);
                var cy = view.Y + size / 2 + 16 + rng() *
                    Math.Max(40, view.H - size - 32);
                var d = Math.Sqrt(
                    Math.Pow(cx - fromX, 2) +
                    Math.Pow(cy - fromY, 2));
                if (d > bestDist)
                { bestDist = d; bestX = cx; bestY = cy; }
                if (bestDist >= minDist) break;
            }
            return (bestX, bestY);
        }
    }

    // a physical pane: window rect only. titles are
    // never read anywhere in this path (privacy).
    public sealed class PhysicsRect
    {
        public long Id;
        public double X, Y, W, H;
        public double Right => X + W;
        public double Bottom => Y + H;
    }

    public sealed class EmissionParticle
    {
        public string Ch = "*";
        public double Hue, Sat = 0.85, Light = 0.65;
        public double FontPx = 12;
        public bool Block;
        public double X, Y, Vx, Vy;
        // depth (oz dec 28 slice 5): toy tracks z
        // with the same couplings as the cat
        public double Z, Vz;
        public double Rot, Spin;
        public double Life = 1;
        // settle gravity dip/s^2; trail scales it
        // by spawn depth plane (dec 31 z audit:
        // fixed gravity fell ~0.66 body lengths at
        // z=-1, ~0.24 at z=+1), sparkle keeps base.
        // Z records the spawn plane; horizon is
        // baked into spawn y and the puff keeps
        // its plane's size for its life.
        public double Gravity =
            PetStepTrail.BaseGravity;
        // pane spawned over (pet above it): passed
        // through until the glyph exits it (web passId)
        public long? PassId;
        // set by Step on a pane hit; shell turns hard
        // hits into impact sparkle in full mode
        public (long Id, double Impact, double X,
            double Y)? Hit;
    }

    public static class PetEmission
    {
        // web selectPhysicsRects: innermost wins. a
        // wrapper containing a smaller candidate (>=90%
        // inside, <92% of wrapper area) is dropped, so
        // each window/pane collides on its own. smallest
        // first so the cap keeps panes, not wrappers.
        public static List<PhysicsRect> SelectRects(
            IReadOnlyList<PhysicsRect> candidates,
            int cap = 64)
        {
            var list = candidates
                .Where(b => b.W > 0 && b.H > 0).ToList();
            var kept = list.Where(b => !list.Any(o =>
            {
                if (ReferenceEquals(o, b) ||
                    o.W * o.H >= b.W * b.H * 0.92)
                    return false;
                var ix = Math.Max(0,
                    Math.Min(b.Right, o.Right) -
                    Math.Max(b.X, o.X));
                var iy = Math.Max(0,
                    Math.Min(b.Bottom, o.Bottom) -
                    Math.Max(b.Y, o.Y));
                return ix * iy >= o.W * o.H * 0.9;
            })).ToList();
            kept.Sort((a, b) =>
                (a.W * a.H).CompareTo(b.W * b.H));
            return kept.Take(cap).ToList();
        }

        // smallest pane containing a point = the pane
        // the pet is over; spawned glyphs pass through
        // it until they exit (web emissionFrame).
        public static long? PassPaneAt(
            IReadOnlyList<PhysicsRect> rects,
            double x, double y)
        {
            long? pass = null;
            var bestArea = double.PositiveInfinity;
            foreach (var b in rects)
                if (x > b.X && x < b.Right &&
                    y > b.Y && y < b.Bottom &&
                    b.W * b.H < bestArea)
                { bestArea = b.W * b.H; pass = b.Id; }
            return pass;
        }

        // web emissionStep: gravity, life tick. off:
        // culled leaving bounds. bounce/full: bounds +
        // pane rects physical, reflect with restitution
        // + tangential damping, push out along smallest
        // penetration axis, Hit recorded.
        public static bool Step(EmissionParticle p,
            double dt, PetRect view,
            IReadOnlyList<PhysicsRect>? rects,
            string mode)
        {
            p.Vy += p.Gravity * dt;
            p.X += p.Vx * dt; p.Y += p.Vy * dt;
            p.Rot += p.Spin * dt;
            p.Life -= dt;
            p.Hit = null;
            if (p.Life <= 0) return false;
            if (mode != "bounce" && mode != "full")
                return p.X > view.X - 40 &&
                    p.X < view.Right + 40 &&
                    p.Y > view.Y - 40 &&
                    p.Y < view.Bottom + 40;
            var r = Math.Max(3, p.FontPx * 0.35);
            if (p.X < view.X + r)
            { p.X = view.X + r; p.Vx = Math.Abs(p.Vx) * 0.55; p.Spin *= -0.6; }
            else if (p.X > view.Right - r)
            { p.X = view.Right - r; p.Vx = -Math.Abs(p.Vx) * 0.55; p.Spin *= -0.6; }
            if (p.Y < view.Y + r)
            { p.Y = view.Y + r; p.Vy = Math.Abs(p.Vy) * 0.5; }
            else if (p.Y > view.Bottom - r)
            { p.Y = view.Bottom - r; p.Vy = -Math.Abs(p.Vy) * 0.5; p.Vx *= 0.92; }
            if (rects != null)
                foreach (var b in rects)
                {
                    var inside = p.X > b.X - r &&
                        p.X < b.Right + r &&
                        p.Y > b.Y - r &&
                        p.Y < b.Bottom + r;
                    if (!inside)
                    {
                        if (p.PassId == b.Id)
                            p.PassId = null;
                        continue;
                    }
                    if (p.PassId == b.Id) continue;
                    var left = p.X - (b.X - r);
                    var right = (b.Right + r) - p.X;
                    var top = p.Y - (b.Y - r);
                    var bottom = (b.Bottom + r) - p.Y;
                    var m = Math.Min(Math.Min(left,
                        right), Math.Min(top, bottom));
                    double impact;
                    if (m == top)
                    { p.Y = b.Y - r; impact = Math.Abs(p.Vy); p.Vy = -Math.Abs(p.Vy) * 0.52; p.Vx *= 0.92; }
                    else if (m == bottom)
                    { p.Y = b.Bottom + r; impact = Math.Abs(p.Vy); p.Vy = Math.Abs(p.Vy) * 0.52; p.Vx *= 0.92; }
                    else if (m == left)
                    { p.X = b.X - r; impact = Math.Abs(p.Vx); p.Vx = -Math.Abs(p.Vx) * 0.55; p.Vy *= 0.94; }
                    else
                    { p.X = b.Right + r; impact = Math.Abs(p.Vx); p.Vx = Math.Abs(p.Vx) * 0.55; p.Vy *= 0.94; }
                    p.Spin *= -0.6;
                    p.Hit = (b.Id, impact, p.X, p.Y);
                    break;
                }
            return true;
        }
    }

    // desktop toy: one stray glyph, larger than web
    // (oz dec 19: make it larger so it never gets
    // lost). drag/throw physics adapted from web toy
    // step (gravity, bounce 0.72 sides / 0.45 floor,
    // floor friction 0.92, settle thresholds) to
    // dip/second units inside the work area.
    public sealed class PetToy
    {
        // shared with the mid-flight catch trajectory
        // read (PetToyCatch) so prediction and physics
        // can never drift apart
        public const double Gravity = 1400;

        public double X, Y, Vx, Vy;
        // depth (oz dec 28 slice 5): toy tracks z
        // with the same couplings as the cat
        public double Z, Vz;
        public bool Dragging;
        public bool Visible;
        public double Radius = 28;
        public DateTime SettledAt = DateTime.MinValue;

        public double Speed => Math.Sqrt(Vx * Vx + Vy * Vy);
        // web gaze rule: toy wins while drag or speed
        // over threshold (0.0035 normalized/frame ~=
        // 200 dip/s at desktop scale; drag always)
        public bool Moving => Dragging || Speed > 60;

        // wrap (oz dec 28 slice 3, toy_wrap
        // default on): crossing a side edge
        // re-enters opposite with velocity kept
        // exactly -- rally through the wall.
        // centre canonicalizes by one bounds
        // width; split rendering is the window's
        // mirror copy. wrap off / reduced motion:
        // side bounce as before.
        public void Step(double dt, PetRect bounds,
            bool wrap = false)
        {
            if (Dragging || !Visible) return;
            (Z, Vz) = PetDepth.StepToy(Z, Vz, dt);
            Vy += Gravity * dt;
            X += Vx * dt; Y += Vy * dt;
            var r = Radius;
            if (wrap && bounds.W > 0)
            {
                X = PetWrapMath.Canonical(X,
                    bounds.X, bounds.W);
            }
            else if (X < bounds.X + r)
            { X = bounds.X + r; Vx = Math.Abs(Vx) * 0.72; }
            else if (X > bounds.Right - r)
            { X = bounds.Right - r; Vx = -Math.Abs(Vx) * 0.72; }
            if (Y > bounds.Bottom - r)
            {
                Y = bounds.Bottom - r;
                Vy = -Math.Abs(Vy) * 0.45;
                Vx *= 0.92;
                if (Math.Abs(Vy) < 60) Vy = 0;
                if (Math.Abs(Vx) < 25) Vx = 0;
            }
            if (Y < bounds.Y + r)
            { Y = bounds.Y + r; Vy = Math.Abs(Vy) * 0.6; }
            if (Vx == 0 && Vy == 0 &&
                SettledAt == DateTime.MinValue)
                SettledAt = DateTime.UtcNow;
            if (Vx != 0 || Vy != 0)
                SettledAt = DateTime.MinValue;
        }

        // thrown-toy chase choice (oz dec 19): pet may
        // choose to chase, not always. base probability
        // is the [pet] toy_chase_probability knob,
        // battery-tilted: energy/pace up, droop down.
        public static double ChaseChance(
            double basePct, BatteryParams? batt)
        {
            var chance = PetMath.Clamp(basePct, 0, 100) /
                100;
            if (batt != null)
                chance += 0.25 * (batt.Energy - 0.45) +
                    0.15 * batt.Pace - 0.30 * batt.Droop;
            return PetMath.Clamp(chance, 0, 1);
        }
    }

    // particle window bounds (oz dec 21 2026 dnd
    // bursts): the particle window used to cover
    // the whole virtual screen, topmost, for as
    // long as any trail/sparkle lived -- footfall
    // puffs while chasing, audio sparkles while
    // music played. a monitor-covering topmost
    // window is exactly what windows automatic
    // dnd's fullscreen-app rule looks for:
    // playing = rapid toggle as particles came
    // and went, chase = steady on, pet stops =
    // trail expires = off. fix: the window is
    // the bounding box of live particles, never
    // the screen; empty = hidden immediately.
    // bounds quantize to a coarse grid so the
    // window doesn't resize every frame, pad
    // absorbs glyph radius + motion between
    // quanta.
    public static class PetParticleBounds
    {
        public const double Pad = 72;
        public const double Quantum = 48;

        // null when no particles: caller hides
        public static PetRect? Compute(
            IEnumerable<(double X, double Y,
                double FontPx)> points)
        {
            double minX = double.MaxValue,
                minY = double.MaxValue,
                maxX = double.MinValue,
                maxY = double.MinValue;
            var any = false;
            foreach (var (x, y, fontPx) in points)
            {
                any = true;
                var r = Math.Max(6, fontPx);
                minX = Math.Min(minX, x - r);
                minY = Math.Min(minY, y - r);
                maxX = Math.Max(maxX, x + r);
                maxY = Math.Max(maxY, y + r);
            }
            if (!any) return null;
            var left = Math.Floor((minX - Pad) /
                Quantum) * Quantum;
            var top = Math.Floor((minY - Pad) /
                Quantum) * Quantum;
            var right = Math.Ceiling((maxX + Pad) /
                Quantum) * Quantum;
            var bottom = Math.Ceiling((maxY + Pad) /
                Quantum) * Quantum;
            return new PetRect(left, top,
                Math.Max(Quantum, right - left),
                Math.Max(Quantum, bottom - top));
        }

        // grow-only union for the explode act (oz
        // dec 28 2026 rebuild shake/lag): during
        // converge the live bounds shrink a 48dip
        // quantum roughly every frame, so the
        // transparent layered window resized and
        // origin-shifted per frame -- surface
        // realloc = lag, old bitmap presented at
        // the new origin = glyphs jumping a
        // quantum = shake. while exploding the
        // window only ever grows to the extent the
        // glyphs actually reached, then shrinks/
        // hides when the act ends. never beyond
        // live-particle extent + pad, so the dec
        // 21 dnd rule still holds.
        public static PetRect GrowOnly(
            PetRect? previous, PetRect next)
        {
            if (previous == null) return next;
            var p = previous.Value;
            var left = Math.Min(p.X, next.X);
            var top = Math.Min(p.Y, next.Y);
            var right = Math.Max(p.Right, next.Right);
            var bottom = Math.Max(p.Bottom,
                next.Bottom);
            return new PetRect(left, top,
                right - left, bottom - top);
        }

        // hysteresis bounds for trail/sparkles (oz
        // dec 28 2026: footfall puffs desynced from
        // the steps): live bounds translate/resize
        // most frames while walking, and the layered
        // window following them per frame presents
        // glyphs at a shifting origin -- same family
        // as the explode converge shake. hold the
        // previous bounds while live particles stay
        // inside them; grow by union when they leave;
        // snap back to live only when the held rect
        // is mostly empty (live inset by >2 quanta
        // on every side, or under half the held
        // area) so a long walk cannot accumulate a
        // monitor-covering window (dec 21 dnd rule).
        public static PetRect Hold(PetRect? previous,
            PetRect live)
        {
            if (previous == null) return live;
            var p = previous.Value;
            var inside = live.X >= p.X && live.Y >= p.Y &&
                live.Right <= p.Right &&
                live.Bottom <= p.Bottom;
            if (inside)
            {
                var inset = Quantum * 2;
                var mostlyEmpty =
                    live.X - p.X > inset &&
                    live.Y - p.Y > inset &&
                    p.Right - live.Right > inset &&
                    p.Bottom - live.Bottom > inset;
                var areaRatio = p.W * p.H <= 0 ? 1
                    : live.W * live.H / (p.W * p.H);
                return mostlyEmpty || areaRatio < 0.25
                    ? live : p;
            }
            // live left the held rect: re-centre on
            // live with a margin, so the next stretch
            // of walking stays inside and resize-free.
            // union-forever would accumulate a window
            // as wide as the whole walk.
            var margin = Quantum * 2;
            return new PetRect(live.X - margin,
                live.Y - margin,
                live.W + margin * 2,
                live.H + margin * 2);
        }

        // chase/moving trail bounds stay local:
        // a footfall puff cloud around the pet
        // is nowhere near monitor-covering
        public static bool CoversMonitor(
            PetRect bounds, PetRect monitor) =>
            bounds.X <= monitor.X &&
            bounds.Y <= monitor.Y &&
            bounds.Right >= monitor.Right &&
            bounds.Bottom >= monitor.Bottom;
    }
}
