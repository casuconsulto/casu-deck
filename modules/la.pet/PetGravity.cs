using System;
using System.Collections.Generic;
using System.Linq;

namespace CasuDeck.LaPet
{
    // gravity modality + surface anchoring (oz dec 27-28
    // 2026, specs la-pet-parametric-modalities slice 4).
    // gravity is a movement modality, not an act: acts
    // keep declaring where they want to be (desired
    // centre), and this body reinterprets the trip --
    // ground is a surface, ascent only by jump / climb /
    // pounce arc, descent by walking off and falling.
    // proven in room mode (own rect, own platforms)
    // before the desktop, where the furniture is real
    // windows: window tops are platforms, sides are
    // climbable, a window moving under him carries him
    // (anchor, delta for delta) and a window closing
    // under him drops him.
    //
    // surface rule (spec): platforms/window sides are
    // climbable; the bare domain edge is topology
    // (wrap/parkour/cling), climbable only reluctantly
    // when it is the only way up -- the planner prices
    // reluctant edges last and names them in the plan.
    //
    // anchoring is to the surface, not the screen
    // coordinates where it happened to be: grounded or
    // resting bodies ride their platform's movement
    // delta exactly; if the surface vanishes the anchor
    // breaks and gravity decides the fall. window /
    // platform level only this slice; content-level
    // (message/element) anchoring is named, not built.
    //
    // units: dips and dip/s throughout (the window's
    // spring units are dip/frame; conversion lives at
    // the PetWindow seam). pure logic, no WPF: the
    // terrarium and the desktop feed the same body
    // different platform lists.
    public enum PetPlatformKind
    {
        Floor,
        Shelf,
        WindowTop,
        Perch,
        // bare domain edge: reluctant climb only
        Edge,
    }

    public sealed class PetPlatform
    {
        public long Id;
        public double Left, Top, Right, Bottom;
        public PetPlatformKind Kind;
        // sides climbable (shelves, window sides).
        // floor has no sides worth climbing; the bare
        // edge is reluctant, never a first choice.
        public bool ClimbableSides = true;
        public bool Reluctant;
        // surface depth (slice 5): resting bodies
        // keep their surface's z; shelves sit at
        // depths, window tops neutral unless known
        public double Z;

        public double Width => Right - Left;
        public double CentreX => (Left + Right) / 2;

        public PetPlatform Clone() => new()
        {
            Id = Id, Left = Left, Top = Top,
            Right = Right, Bottom = Bottom,
            Kind = Kind,
            ClimbableSides = ClimbableSides,
            Reluctant = Reluctant,
            Z = Z,
        };

        public static PetPlatform FloorAt(
            double left, double right, double top) =>
            new()
            {
                Id = 0, Left = left, Right = right,
                Top = top, Bottom = top + 400,
                Kind = PetPlatformKind.Floor,
                ClimbableSides = false,
            };
    }

    // one hop of an ascent/descent plan. kind names
    // how the hop is travelled so tests (and the debug
    // log) can read the route, not just the endpoints.
    public enum PetHopKind
    {
        Walk,
        Jump,
        Climb,
        Drop,
        ReluctantClimb,
    }

    public sealed class PetHop
    {
        public PetHopKind Kind;
        public long FromId, ToId;
        // where the hop lands (centre x, feet y)
        public double LandX, LandFeetY;
        // climb hops: side x to cling to (-1/+1 side)
        public double ClimbX;
        public int ClimbSide;
    }

    public static class PetGravityMath
    {
        public const double Gravity = 1500; // dip/s^2
        public const double TerminalFall = 1650;
        public const double ClimbSpeed = 270;
        // highest rise a plain jump clears; above it
        // he climbs a side or hops via a stepping
        // platform. sized against room shelf spacing.
        public const double JumpMaxRise = 300;
        public const double JumpMaxGap = 240;
        // soft gravity (gravity off, oz dec 28): the
        // toy floats but tends to settle -- slow drift
        // down to a resting surface, never a drop.
        public const double SoftGravity = 170;
        public const double SoftTerminal = 115;
        // above this speed a batted toy is ballistic
        // even with gravity off: batted, it travels;
        // left alone, it comes to rest.
        public const double ToyBallisticSpeed = 300;

        // launch speed to rise `rise` dips and arrive
        // with a little to spare for the landing step
        public static double JumpSpeed(double rise) =>
            Math.Sqrt(2 * Gravity *
                Math.Max(10, rise + 26));

        // platform whose top supports feet at (x, feetY)
        // within tolerance; highest such top wins when
        // surfaces overlap. margin lets him stand with
        // his centre a little past the edge (paws on).
        public static PetPlatform? SupportAt(
            IReadOnlyList<PetPlatform> platforms,
            double x, double feetY, double margin)
        {
            PetPlatform? best = null;
            foreach (var p in platforms)
            {
                if (x < p.Left - margin ||
                    x > p.Right + margin) continue;
                if (Math.Abs(p.Top - feetY) > 3) continue;
                if (best == null || p.Top < best.Top)
                    best = p;
            }
            return best;
        }

        // nearest resting surface at or below a point
        // (toy settle / landing target): the highest
        // platform top under x that is not above y.
        public static PetPlatform? SurfaceBelow(
            IReadOnlyList<PetPlatform> platforms,
            double x, double y, double margin = 0)
        {
            PetPlatform? best = null;
            foreach (var p in platforms)
            {
                if (x < p.Left - margin ||
                    x > p.Right + margin) continue;
                if (p.Top < y - 1) continue;
                if (best == null || p.Top < best.Top)
                    best = p;
            }
            return best;
        }

        // can he get from platform a to platform b in
        // one hop, and how? null = no direct hop.
        // dispatch by geometry, reluctant edges priced
        // as their own kind so the planner can refuse
        // them while any honest route exists.
        public static PetHop? HopBetween(
            PetPlatform a, PetPlatform b,
            double bodyMargin,
            bool preferClimb = false)
        {
            if (a.Id == b.Id)
                return new PetHop
                {
                    Kind = PetHopKind.Walk,
                    FromId = a.Id, ToId = b.Id,
                    LandX = PetMath.Clamp(
                        a.CentreX, b.Left, b.Right),
                    LandFeetY = b.Top,
                };
            var rise = a.Top - b.Top; // + = b is higher
            var gap = Math.Max(0, Math.Max(
                b.Left - a.Right, a.Left - b.Right));
            var landX = PetMath.Clamp(
                a.CentreX, b.Left + bodyMargin,
                Math.Max(b.Left + bodyMargin,
                    b.Right - bodyMargin));
            if (rise <= 4)
            {
                // down to a platform spanning under a:
                // he cannot walk through his own shelf,
                // he walks off its edge and drops
                if (rise < -40 && gap == 0)
                    return Hop(PetHopKind.Drop, a, b,
                        landX);
                // level or down: walk/drop across. a
                // wide gap at height is a jump, not a
                // walk off into the void.
                if (gap <= bodyMargin * 2)
                    return Hop(PetHopKind.Walk, a, b,
                        landX);
                if (gap <= JumpMaxGap && rise > -40)
                    return Hop(PetHopKind.Jump, a, b,
                        landX);
                if (rise < -40)
                    return Hop(PetHopKind.Drop, a, b,
                        landX);
                return null;
            }
            // up: jump if it clears, else climb a side.
            // preferClimb (cat-climb act): a climbable
            // side wins over a jump so the ascent
            // reads as climbing, not hopping
            if (preferClimb && rise > 90 &&
                b.ClimbableSides && !b.Reluctant)
            {
                var side = a.CentreX <= b.CentreX
                    ? -1 : 1;
                return new PetHop
                {
                    Kind = PetHopKind.Climb,
                    FromId = a.Id, ToId = b.Id,
                    LandX = side < 0
                        ? b.Left + bodyMargin + 6
                        : b.Right - bodyMargin - 6,
                    LandFeetY = b.Top,
                    ClimbX = side < 0 ? b.Left : b.Right,
                    ClimbSide = side,
                };
            }
            if (rise <= JumpMaxRise && gap <= JumpMaxGap)
                return Hop(PetHopKind.Jump, a, b, landX);
            if (b.ClimbableSides || b.Reluctant)
            {
                // climb the nearer side; the side must
                // reach down toward a's level (a shelf
                // floating far above a's head with no
                // side reaching him is not climbable
                // from a, it is a stepping-stone problem)
                var side = a.CentreX <= b.CentreX
                    ? -1 : 1;
                var climbX = side < 0 ? b.Left : b.Right;
                if (b.Bottom < a.Top - JumpMaxRise &&
                    gap > JumpMaxGap)
                    return null;
                return new PetHop
                {
                    Kind = b.Reluctant
                        ? PetHopKind.ReluctantClimb
                        : PetHopKind.Climb,
                    FromId = a.Id, ToId = b.Id,
                    LandX = side < 0
                        ? b.Left + bodyMargin + 6
                        : b.Right - bodyMargin - 6,
                    LandFeetY = b.Top,
                    ClimbX = climbX,
                    ClimbSide = side,
                };
            }
            return null;
        }

        private static PetHop Hop(PetHopKind kind,
            PetPlatform a, PetPlatform b, double landX) =>
            new()
            {
                Kind = kind, FromId = a.Id, ToId = b.Id,
                LandX = landX, LandFeetY = b.Top,
            };

        // route from one platform to another (BFS over
        // hops). reluctant climbs are only used when
        // no route without them exists: two passes,
        // honest first. empty = already there; null =
        // unreachable (caller falls back to floor /
        // nearest reachable, never teleports).
        public static List<PetHop>? PlanPath(
            IReadOnlyList<PetPlatform> platforms,
            long fromId, long toId, double bodyMargin,
            bool preferClimb = false)
        {
            if (fromId == toId) return new List<PetHop>();
            return Plan(platforms, fromId, toId,
                    bodyMargin, allowReluctant: false,
                    preferClimb)
                ?? Plan(platforms, fromId, toId,
                    bodyMargin, allowReluctant: true,
                    preferClimb);
        }

        private static List<PetHop>? Plan(
            IReadOnlyList<PetPlatform> platforms,
            long fromId, long toId, double bodyMargin,
            bool allowReluctant,
            bool preferClimb = false)
        {
            var byId = platforms.ToDictionary(p => p.Id);
            if (!byId.ContainsKey(fromId) ||
                !byId.ContainsKey(toId))
                return null;
            var prev = new Dictionary<long, PetHop>();
            var seen = new HashSet<long> { fromId };
            var queue = new Queue<long>();
            queue.Enqueue(fromId);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                foreach (var next in platforms)
                {
                    if (seen.Contains(next.Id)) continue;
                    var hop = HopBetween(
                        byId[cur], next, bodyMargin,
                        preferClimb);
                    if (hop == null) continue;
                    if (!allowReluctant &&
                        hop.Kind ==
                            PetHopKind.ReluctantClimb)
                        continue;
                    seen.Add(next.Id);
                    prev[next.Id] = hop;
                    if (next.Id == toId)
                    {
                        var path = new List<PetHop>();
                        var at = toId;
                        while (at != fromId)
                        {
                            path.Add(prev[at]);
                            at = prev[at].FromId;
                        }
                        path.Reverse();
                        return path;
                    }
                    queue.Enqueue(next.Id);
                }
            }
            return null;
        }

        // the platform an act's desired centre means
        // under gravity: nearest top to the desired
        // feet, preferring one under the desired x.
        // idle acts desire where he already is, so this
        // resolves to his current support and he stays.
        public static PetPlatform? TargetPlatform(
            IReadOnlyList<PetPlatform> platforms,
            double desiredX, double desiredFeetY)
        {
            PetPlatform? best = null;
            var bestScore = double.MaxValue;
            foreach (var p in platforms)
            {
                var dx = desiredX < p.Left
                    ? p.Left - desiredX
                    : desiredX > p.Right
                        ? desiredX - p.Right : 0;
                var score = Math.Abs(p.Top -
                        desiredFeetY) * 1.6 + dx;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = p;
                }
            }
            return best;
        }
    }

    public enum PetGravityMode
    {
        Grounded,
        Airborne,
        Climbing,
    }

    // the gravity body: owns centre/velocity while the
    // modality is on. PetWindow feeds desired + the
    // live platform list each frame and reads the
    // result back into its own centre/velocity, so
    // gait/heading/trail keep reading real translation.
    public sealed class PetGravityBody
    {
        public double X, Y;       // centre, dips
        public double Vx, Vy;     // dip/s
        public PetGravityMode Mode =
            PetGravityMode.Airborne;
        public long SupportId = -1;
        // landing squash 0..1, decays; canvas reads it
        // as a scaleY dip (dignity optional)
        public double Squash;
        public double LastLandImpact;
        public bool JustLanded;
        public bool AnchorBroke;
        // fall act: bounces left after landing
        public int BouncesLeft;
        // cat-climb act: planner prefers side climbs
        public bool PreferClimb;

        private PetPlatform? _supportSnapshot;
        private long _climbId = -1;
        private int _climbSide;
        private double _climbTopY;
        private List<PetHop>? _plan;
        private long _planTargetId = -1;

        public bool Grounded =>
            Mode == PetGravityMode.Grounded;
        public bool Airborne =>
            Mode == PetGravityMode.Airborne;

        // flipping gravity on mid-air drops him from
        // wherever he is: that is a feature. the body
        // starts airborne with the spring velocity it
        // already had, converted at the seam.
        public void Engage(double x, double y,
            double vxDipSec, double vyDipSec)
        {
            X = x; Y = y;
            Vx = vxDipSec; Vy = vyDipSec;
            Mode = PetGravityMode.Airborne;
            SupportId = -1;
            _supportSnapshot = null;
            _plan = null;
            _planTargetId = -1;
            Squash = 0;
        }

        // pounce / performed fall: real parabola.
        // aim at a landing point with a chosen arc
        // height; gravity does the rest.
        // whole-domain shift (room window dragged):
        // body and its anchor snapshot move together
        // so the next anchor-ride does not double it
        public void ShiftBy(double dx, double dy)
        {
            X += dx; Y += dy;
            if (_supportSnapshot != null)
            {
                _supportSnapshot.Left += dx;
                _supportSnapshot.Right += dx;
                _supportSnapshot.Top += dy;
                _supportSnapshot.Bottom += dy;
            }
        }

        public void JumpToward(double landX,
            double landFeetY, double feetOffset,
            double arcRise)
        {
            var rise = Math.Max(30, arcRise);
            Vy = -PetGravityMath.JumpSpeed(rise);
            var feetY = Y + feetOffset;
            // time up + time down to the landing feet
            var tUp = -Vy / PetGravityMath.Gravity;
            var drop = Math.Max(0,
                (feetY - rise) - landFeetY);
            var tDown = Math.Sqrt(2 * drop /
                PetGravityMath.Gravity);
            var t = Math.Max(0.18, tUp + tDown);
            Vx = PetMath.Clamp((landX - X) / t,
                -1100, 1100);
            Mode = PetGravityMode.Airborne;
            SupportId = -1;
            _supportSnapshot = null;
            _plan = null;
            _planTargetId = -1;
        }

        public void Step(double dt,
            IReadOnlyList<PetPlatform> platforms,
            double desiredX, double desiredFeetY,
            double capDipSec, double feetOffset,
            double bodyMargin,
            double domainLeft, double domainRight,
            double domainTop, bool wrapX)
        {
            JustLanded = false;
            AnchorBroke = false;
            if (dt <= 0) return;
            dt = Math.Min(dt, 1.0 / 20);
            Squash = Math.Max(0, Squash - dt * 3.2);

            // anchor ride: the surface moved, he rides
            // delta for delta; it vanished, he falls.
            if ((Grounded ||
                    Mode == PetGravityMode.Climbing) &&
                _supportSnapshot != null)
            {
                var now = platforms.FirstOrDefault(
                    p => p.Id == _supportSnapshot.Id);
                if (now == null)
                {
                    Mode = PetGravityMode.Airborne;
                    SupportId = -1;
                    _supportSnapshot = null;
                    _plan = null;
                    AnchorBroke = true;
                    Vy = Math.Max(Vy, 0);
                }
                else
                {
                    var dx = now.Left -
                        _supportSnapshot.Left;
                    var dy = now.Top -
                        _supportSnapshot.Top;
                    if (dx != 0 || dy != 0)
                    {
                        X += dx; Y += dy;
                        desiredX += dx;
                        desiredFeetY += dy;
                    }
                    _supportSnapshot = now.Clone();
                    if (Mode == PetGravityMode.Climbing)
                        _climbTopY = now.Top;
                }
            }

            switch (Mode)
            {
                case PetGravityMode.Climbing:
                    StepClimb(dt, platforms,
                        desiredFeetY, feetOffset,
                        bodyMargin);
                    break;
                case PetGravityMode.Grounded:
                    StepGrounded(dt, platforms,
                        desiredX, desiredFeetY,
                        capDipSec, feetOffset,
                        bodyMargin);
                    break;
                default:
                    StepAirborne(dt, platforms,
                        desiredX, capDipSec,
                        feetOffset, bodyMargin);
                    break;
            }

            // domain: ceiling is a clamp (no flying
            // out of the room), sides wrap or clamp
            if (Y < domainTop + 20)
            {
                Y = domainTop + 20;
                if (Vy < 0) Vy = 0;
            }
            if (wrapX && domainRight > domainLeft)
            {
                var w = domainRight - domainLeft;
                var cx = PetWrapMath.Canonical(
                    X, domainLeft, w);
                if (Math.Abs(cx - X) > w / 2)
                {
                    // crossing: momentum kept, support
                    // re-read next frame on the far copy
                    X = cx;
                    if (Grounded)
                    {
                        var s = PetGravityMath.SupportAt(
                            platforms, X, Y + feetOffset,
                            bodyMargin);
                        if (s == null)
                        {
                            Mode =
                                PetGravityMode.Airborne;
                            SupportId = -1;
                            _supportSnapshot = null;
                        }
                        else
                        {
                            SupportId = s.Id;
                            _supportSnapshot = s.Clone();
                        }
                    }
                }
            }
            else
            {
                var lo = domainLeft + bodyMargin;
                var hi = domainRight - bodyMargin;
                if (X < lo) { X = lo; Vx = Math.Max(Vx, 0); }
                if (X > hi) { X = hi; Vx = Math.Min(Vx, 0); }
            }
        }

        private void StepGrounded(double dt,
            IReadOnlyList<PetPlatform> platforms,
            double desiredX, double desiredFeetY,
            double capDipSec, double feetOffset,
            double bodyMargin)
        {
            var support = platforms.FirstOrDefault(
                p => p.Id == SupportId);
            if (support == null)
            {
                Mode = PetGravityMode.Airborne;
                return;
            }
            var feetY = support.Top;
            Y = feetY - feetOffset;
            Vy = 0;

            var target = PetGravityMath.TargetPlatform(
                platforms, desiredX, desiredFeetY);
            var wantTravel = target != null &&
                (target.Id != support.Id ||
                 Math.Abs(desiredX - X) > 6);

            if (target != null &&
                target.Id != support.Id)
            {
                // route to the target platform; replan
                // when the target changes or the plan
                // ran out (surface moved under us)
                if (_planTargetId != target.Id ||
                    _plan == null || _plan.Count == 0)
                {
                    _plan = PetGravityMath.PlanPath(
                        platforms, support.Id, target.Id,
                        bodyMargin, PreferClimb);
                    _planTargetId = target.Id;
                }
                if (_plan != null && _plan.Count > 0)
                {
                    var hop = _plan[0];
                    if (ExecuteHop(dt, hop, platforms,
                            desiredX, capDipSec,
                            feetOffset, bodyMargin))
                        return;
                    // hop said walk: fall through to
                    // ordinary grounded travel. final
                    // hop keeps the act's desired x;
                    // intermediate hops aim at their
                    // landing so the route progresses
                    if (hop.ToId != target.Id)
                        desiredX = hop.LandX;
                }
                else if (target.Top > feetY + 24)
                {
                    // unreachable below: walk to the
                    // nearer edge and drop toward it
                    desiredX = Math.Abs(X - support.Left)
                        < Math.Abs(X - support.Right)
                        ? support.Left - bodyMargin - 8
                        : support.Right + bodyMargin + 8;
                }
                // unreachable above: stay put on this
                // surface (acts reinterpret, he does
                // not teleport or fly)
                else desiredX = X;
            }
            else
            {
                _plan = null;
                _planTargetId = -1;
            }

            if (!wantTravel &&
                Math.Abs(desiredX - X) <= 6)
            {
                Vx *= Math.Pow(0.001, dt);
                if (Math.Abs(Vx) < 4) Vx = 0;
                return;
            }
            // grounded travel: velocity toward desired,
            // capped; zoomies sprint the floor because
            // their cap is the dart cap
            var want = PetMath.Clamp(
                (desiredX - X) * 6, -capDipSec,
                capDipSec);
            var accel = 2600 * dt;
            Vx += PetMath.Clamp(want - Vx,
                -accel, accel);
            X += Vx * dt;

            // walked off the support: fall
            if (X < support.Left - bodyMargin ||
                X > support.Right + bodyMargin)
            {
                // maybe another surface at same height
                // catches the step (adjacent shelves)
                var next = PetGravityMath.SupportAt(
                    platforms, X, feetY, bodyMargin);
                if (next != null)
                {
                    SupportId = next.Id;
                    _supportSnapshot = next.Clone();
                    if (_plan != null &&
                        _plan.Count > 0 &&
                        _plan[0].ToId == next.Id)
                        _plan.RemoveAt(0);
                }
                else
                {
                    Mode = PetGravityMode.Airborne;
                    SupportId = -1;
                    _supportSnapshot = null;
                    Vy = 0;
                }
            }
        }

        // returns true when the hop took over the
        // frame (jump launched / climb begun / walking
        // to the climb side)
        private bool ExecuteHop(double dt, PetHop hop,
            IReadOnlyList<PetPlatform> platforms,
            double desiredX, double capDipSec,
            double feetOffset, double bodyMargin)
        {
            switch (hop.Kind)
            {
                case PetHopKind.Jump:
                {
                    var dest = platforms.FirstOrDefault(
                        p => p.Id == hop.ToId);
                    if (dest == null) return false;
                    // get within jump range first
                    var gapX = X < dest.Left
                        ? dest.Left - X
                        : X > dest.Right
                            ? X - dest.Right : 0;
                    if (gapX > PetGravityMath.JumpMaxGap)
                        return false; // walk closer
                    var rise = (Y + feetOffset) -
                        dest.Top;
                    Vy = -PetGravityMath.JumpSpeed(
                        Math.Max(24, rise));
                    var tUp = -Vy /
                        PetGravityMath.Gravity;
                    var t = Math.Max(0.22, tUp * 2);
                    Vx = PetMath.Clamp(
                        (hop.LandX - X) / t,
                        -capDipSec, capDipSec);
                    Mode = PetGravityMode.Airborne;
                    SupportId = -1;
                    _supportSnapshot = null;
                    if (_plan != null &&
                        _plan.Count > 0)
                        _plan.RemoveAt(0);
                    return true;
                }
                case PetHopKind.Climb:
                case PetHopKind.ReluctantClimb:
                {
                    var dest = platforms.FirstOrDefault(
                        p => p.Id == hop.ToId);
                    if (dest == null) return false;
                    var sideX = hop.ClimbSide < 0
                        ? dest.Left - bodyMargin * 0.55
                        : dest.Right + bodyMargin * 0.55;
                    if (Math.Abs(X - sideX) > 10)
                    {
                        // walk to the foot of the side
                        var want = PetMath.Clamp(
                            (sideX - X) * 6,
                            -capDipSec, capDipSec);
                        Vx += PetMath.Clamp(want - Vx,
                            -2600 * dt, 2600 * dt);
                        X += Vx * dt;
                        var support = platforms
                            .FirstOrDefault(p =>
                                p.Id == SupportId);
                        if (support != null &&
                            (X < support.Left -
                                 bodyMargin ||
                             X > support.Right +
                                 bodyMargin))
                        {
                            // side foot is past his own
                            // edge: drop and replan from
                            // wherever he lands
                            Mode =
                                PetGravityMode.Airborne;
                            SupportId = -1;
                            _supportSnapshot = null;
                            _plan = null;
                            _planTargetId = -1;
                            Vy = 0;
                        }
                        return true;
                    }
                    // cling and climb
                    X = sideX;
                    Vx = 0; Vy = 0;
                    Mode = PetGravityMode.Climbing;
                    _climbId = dest.Id;
                    _climbSide = hop.ClimbSide;
                    _climbTopY = dest.Top;
                    SupportId = dest.Id;
                    _supportSnapshot = dest.Clone();
                    if (_plan != null &&
                        _plan.Count > 0)
                        _plan.RemoveAt(0);
                    return true;
                }
                case PetHopKind.Drop:
                {
                    // walk off toward where the act
                    // wants to end up
                    var dir = desiredX >= X ? 1 : -1;
                    var support = platforms
                        .FirstOrDefault(p =>
                            p.Id == SupportId);
                    if (support == null) return false;
                    var edgeX = dir > 0
                        ? support.Right + bodyMargin + 8
                        : support.Left - bodyMargin - 8;
                    var want = PetMath.Clamp(
                        (edgeX - X) * 6,
                        -capDipSec, capDipSec);
                    Vx += PetMath.Clamp(want - Vx,
                        -2600 * dt, 2600 * dt);
                    X += Vx * dt;
                    if (X < support.Left - bodyMargin ||
                        X > support.Right + bodyMargin)
                    {
                        Mode = PetGravityMode.Airborne;
                        SupportId = -1;
                        _supportSnapshot = null;
                        Vy = 0;
                        if (_plan != null &&
                            _plan.Count > 0)
                            _plan.RemoveAt(0);
                    }
                    return true;
                }
                default:
                    return false; // walk: grounded travel
            }
        }

        private void StepClimb(double dt,
            IReadOnlyList<PetPlatform> platforms,
            double desiredFeetY, double feetOffset,
            double bodyMargin)
        {
            var dest = platforms.FirstOrDefault(
                p => p.Id == _climbId);
            if (dest == null)
            {
                Mode = PetGravityMode.Airborne;
                SupportId = -1;
                _supportSnapshot = null;
                AnchorBroke = true;
                return;
            }
            // want back down? climb down to the surface
            // below the side, then let go
            var feetY = Y + feetOffset;
            if (desiredFeetY > dest.Top + 90 &&
                feetY > dest.Top + 40)
            {
                Y += PetGravityMath.ClimbSpeed * dt;
                var below = PetGravityMath.SurfaceBelow(
                    platforms, X, feetY + 2, bodyMargin);
                if (below != null &&
                    feetY >= below.Top - 2)
                {
                    Land(below, feetOffset, 120);
                }
                return;
            }
            X = _climbSide < 0
                ? dest.Left - bodyMargin * 0.55
                : dest.Right + bodyMargin * 0.55;
            Vx = 0;
            Vy = -PetGravityMath.ClimbSpeed;
            Y += Vy * dt;
            if (Y + feetOffset <= dest.Top + 2)
            {
                // top out: step onto the platform
                Y = dest.Top - feetOffset;
                X = _climbSide < 0
                    ? dest.Left + bodyMargin + 6
                    : dest.Right - bodyMargin - 6;
                Vy = 0;
                Land(dest, feetOffset, 90);
            }
        }

        private void StepAirborne(double dt,
            IReadOnlyList<PetPlatform> platforms,
            double desiredX, double capDipSec,
            double feetOffset, double bodyMargin)
        {
            var prevFeet = Y + feetOffset;
            Vy = Math.Min(
                PetGravityMath.TerminalFall,
                Vy + PetGravityMath.Gravity * dt);
            // air control: steer toward desired, capped
            // -- pounce arcs keep their launch velocity
            // unless the act keeps asking elsewhere
            var want = PetMath.Clamp(
                (desiredX - X) * 2.2, -capDipSec,
                capDipSec);
            Vx += PetMath.Clamp(want - Vx,
                -1400 * dt, 1400 * dt);
            X += Vx * dt;
            Y += Vy * dt;
            var feetY = Y + feetOffset;
            if (Vy <= 0) return;
            // landing: crossed a platform top this
            // frame while falling, x over its span.
            // highest crossed top wins.
            PetPlatform? land = null;
            foreach (var p in platforms)
            {
                if (X < p.Left - bodyMargin ||
                    X > p.Right + bodyMargin) continue;
                if (prevFeet <= p.Top + 2 &&
                    feetY >= p.Top)
                    if (land == null ||
                        p.Top < land.Top)
                        land = p;
            }
            if (land != null)
            {
                Y = land.Top - feetOffset;
                Land(land, feetOffset, Vy);
            }
        }

        private void Land(PetPlatform platform,
            double feetOffset, double impact)
        {
            LastLandImpact = impact;
            JustLanded = true;
            Squash = PetMath.Clamp(
                impact / 1500, 0.12, 0.85);
            if (BouncesLeft > 0 && impact > 260)
            {
                BouncesLeft--;
                Vy = -impact * 0.42;
                Mode = PetGravityMode.Airborne;
                SupportId = -1;
                _supportSnapshot = null;
                return;
            }
            Vy = 0;
            Vx *= 0.55;
            Mode = PetGravityMode.Grounded;
            SupportId = platform.Id;
            _supportSnapshot = platform.Clone();
            _climbId = -1;
        }
    }

    // toy rest anchor (surface anchoring v1): the toy
    // at rest on an outline rides that surface delta
    // for delta; the surface vanishing breaks the
    // anchor and the toy settles/falls to the next.
    public sealed class PetToyAnchor
    {
        public long SurfaceId = -1;
        private PetPlatform? _snapshot;
        public bool Anchored => SurfaceId >= 0;

        public void Set(PetPlatform platform)
        {
            SurfaceId = platform.Id;
            _snapshot = platform.Clone();
        }

        public void Clear()
        {
            SurfaceId = -1;
            _snapshot = null;
        }

        public void ShiftBy(double dx, double dy)
        {
            if (_snapshot == null) return;
            _snapshot.Left += dx;
            _snapshot.Right += dx;
            _snapshot.Top += dy;
            _snapshot.Bottom += dy;
        }

        // ride: returns false when the anchor broke
        // (surface gone); toy position shifted by the
        // surface delta when it merely moved
        public bool Ride(PetToy toy,
            IReadOnlyList<PetPlatform> platforms)
        {
            if (!Anchored || _snapshot == null)
                return true;
            var now = platforms.FirstOrDefault(
                p => p.Id == SurfaceId);
            if (now == null)
            {
                Clear();
                return false;
            }
            toy.X += now.Left - _snapshot.Left;
            toy.Y += now.Top - _snapshot.Top;
            // anchored body keeps surface depth
            toy.Z = now.Z; toy.Vz = 0;
            _snapshot = now.Clone();
            return true;
        }
    }

    // toy physics under the modality (oz dec 28):
    // gravity on = normal toy physics, platform tops
    // bounce/rest like the floor always did. gravity
    // off = soft gravity: batted it travels
    // ballistically, left alone it drifts down and
    // comes to rest on an outline -- window edge,
    // perch surface, room shelf -- anchored there.
    public static class PetToyGravity
    {
        public static void Step(PetToy toy, double dt,
            PetRect bounds,
            IReadOnlyList<PetPlatform> platforms,
            bool gravityOn, bool wrap,
            PetToyAnchor anchor)
        {
            if (toy.Dragging || !toy.Visible) return;
            if (dt <= 0) return;
            (toy.Z, toy.Vz) = PetDepth.StepToy(
                toy.Z, toy.Vz, dt);
            // anchored rest: ride the surface; a break
            // drops it into settle/fall below
            if (anchor.Anchored && toy.Speed < 1)
            {
                if (anchor.Ride(toy, platforms))
                {
                    toy.Vx = 0; toy.Vy = 0;
                    MarkSettled(toy);
                    return;
                }
                // broke: fall from rest
                toy.Vy = Math.Max(toy.Vy, 0);
            }
            else if (anchor.Anchored)
                anchor.Clear();

            var r = toy.Radius;
            var prevBottom = toy.Y + r;
            var ballistic = gravityOn ||
                toy.Speed > PetGravityMath
                    .ToyBallisticSpeed;
            if (ballistic)
            {
                toy.Vy += PetToy.Gravity * dt;
            }
            else
            {
                // soft: gentle pull, terminal drift,
                // horizontal bleed so it settles over
                // the surface it is above
                toy.Vy = Math.Min(
                    PetGravityMath.SoftTerminal,
                    toy.Vy + PetGravityMath
                        .SoftGravity * dt);
                toy.Vx *= Math.Pow(0.25, dt);
                if (Math.Abs(toy.Vx) < 6) toy.Vx = 0;
            }
            toy.X += toy.Vx * dt;
            toy.Y += toy.Vy * dt;

            if (wrap && bounds.W > 0)
                toy.X = PetWrapMath.Canonical(
                    toy.X, bounds.X, bounds.W);
            else if (toy.X < bounds.X + r)
            {
                toy.X = bounds.X + r;
                toy.Vx = Math.Abs(toy.Vx) * 0.72;
            }
            else if (toy.X > bounds.Right - r)
            {
                toy.X = bounds.Right - r;
                toy.Vx = -Math.Abs(toy.Vx) * 0.72;
            }
            if (toy.Y < bounds.Y + r)
            {
                toy.Y = bounds.Y + r;
                toy.Vy = Math.Abs(toy.Vy) * 0.6;
            }

            // platform tops + floor: land/bounce/rest.
            // crossing test so a fast toy does not
            // tunnel through a shelf; soft drift rests
            // on the first outline under it.
            PetPlatform? hit = null;
            foreach (var p in platforms)
            {
                if (toy.X < p.Left - r * 0.4 ||
                    toy.X > p.Right + r * 0.4) continue;
                if (prevBottom <= p.Top + 2 &&
                    toy.Y + r >= p.Top && toy.Vy >= 0)
                    if (hit == null || p.Top < hit.Top)
                        hit = p;
            }
            var floorTop = bounds.Bottom;
            if (hit == null && toy.Y + r >= floorTop &&
                toy.Vy >= 0)
                hit = PetPlatform.FloorAt(
                    bounds.X, bounds.Right, floorTop);
            if (hit != null)
            {
                toy.Y = hit.Top - r;
                if (ballistic && gravityOn)
                {
                    toy.Vy = -Math.Abs(toy.Vy) * 0.45;
                    toy.Vx *= 0.92;
                    if (Math.Abs(toy.Vy) < 60)
                        toy.Vy = 0;
                    if (Math.Abs(toy.Vx) < 25)
                        toy.Vx = 0;
                }
                else
                {
                    // soft landing / gravity-off bounce
                    // dying out: come to rest on the
                    // outline and anchor to it
                    toy.Vy = 0;
                    toy.Vx *= 0.6;
                    if (Math.Abs(toy.Vx) < 18)
                    {
                        toy.Vx = 0;
                        toy.Z = hit.Z; toy.Vz = 0;
                        anchor.Set(hit);
                    }
                }
            }
            MarkSettled(toy);
        }

        private static void MarkSettled(PetToy toy)
        {
            if (toy.Vx == 0 && toy.Vy == 0 &&
                toy.SettledAt == DateTime.MinValue)
                toy.SettledAt = DateTime.UtcNow;
            if (toy.Vx != 0 || toy.Vy != 0)
                toy.SettledAt = DateTime.MinValue;
        }
    }
}
