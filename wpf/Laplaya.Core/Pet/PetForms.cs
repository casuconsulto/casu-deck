using System;

namespace Laplaya.Core.Pet
{
    // pet forms + movement components (oz dec 19
    // 16:35 cst: "maybe we can add the notion of
    // giving the pet a more catlike body. or maybe
    // it can have different forms it can take, and
    // different forms prefer different types of
    // animations. some animations can be universal,
    // etc. but cat-ish form would be the first one
    // so the cat behaviors can visibly register";
    // "having movement, either absolute or relative,
    // being as component parts of behaviors might
    // make them more expressive").
    //
    // form = glyph density silhouette on the same
    // 28x28 field; eye holes persist across forms.
    // cloud = universal base. cat = first real form
    // (ears/tail/paws/body mass). viz-*/keyboard are
    // transform forms: same affinity slot, their own
    // field generators (PetVizField), not body forms.
    // acts declare Form affinity: "cat" acts prefer
    // (and morph into) cat form, "any" is universal,
    // "viz" is the audio transform. sampling boosts
    // form-matching acts; a cat act sampled in cloud
    // form morphs him first, so readability never
    // depends on luck.
    //
    // movement = declared component per act, one
    // evaluator: absolute targets (cursor/toy/home),
    // relative (arc/dart/stay), approach-retreat,
    // pounce. the shell feeds live points; core owns
    // the geometry. shared ids mirror web (parity:
    // form ids cloud/cat, movement ids below).
    public static class PetForms
    {
        public const string Cloud = "cloud";
        public const string Cat = "cat";
        public const string Any = "any";
        public const string Viz = "viz";
        public const string Keyboard = "keyboard";

        // sampling weight factor for form affinity:
        // matching form boosts, mismatched cat act in
        // cloud still happens (morph covers it) at a
        // discount so cat form reads cat-heavy.
        public static double AffinityFactor(
            string actForm, string currentForm)
        {
            if (actForm == Cat)
                return currentForm == Cat ? 1.6 : 0.7;
            return 1.0;
        }

        // pose parameters a cat act drives; density
        // reads only these, so silhouettes are pure
        // functions tests can fixture.
        public sealed class CatPose
        {
            public double BodyScaleX = 1;
            public double BodyScaleY = 1;
            public double HeadX;
            public double HeadY;
            public double EarScale = 1;
            public double PawLDx, PawLDy, PawLScale = 1;
            public double PawRDx, PawRDy, PawRScale = 1;
            public double TailFlick;
            public double TailWrap;
            public double Curl;
            public double Arch;
            public double SpeedLines;
        }

        public static CatPose PoseFor(string kind,
            double p)
        {
            var pose = new CatPose();
            var env = Math.Sin(Math.PI *
                PetMath.Clamp01(p));
            switch (kind)
            {
                case "cat-knead":
                {
                    // alternating paw press: left and
                    // right paws trade places, body
                    // squashes on each press
                    var s = Math.Sin(p * Math.PI * 4);
                    pose.PawLDy = -0.035 *
                        Math.Max(0, s) * env;
                    pose.PawRDy = -0.035 *
                        Math.Max(0, -s) * env;
                    pose.PawLScale = 1 + 0.25 *
                        Math.Max(0, -s) * env;
                    pose.PawRScale = 1 + 0.25 *
                        Math.Max(0, s) * env;
                    pose.BodyScaleY = 1 - 0.07 *
                        Math.Abs(s) * env;
                    pose.HeadY = 0.02 * env;
                    break;
                }
                case "cat-loaf":
                    // paws tucked away, body settles
                    // wide + flat, tail wraps the
                    // front, ears soften
                    pose.PawLScale = 1 - env;
                    pose.PawRScale = 1 - env;
                    pose.BodyScaleX = 1 + 0.28 * env;
                    pose.BodyScaleY = 1 - 0.20 * env;
                    pose.TailWrap = env;
                    pose.EarScale = 1 - 0.25 * env;
                    pose.HeadY = 0.03 * env;
                    break;
                case "cat-stretch":
                    // long body, head reaches, one paw
                    // extends way out front, tail up
                    pose.BodyScaleX = 1 + 0.38 * env;
                    pose.BodyScaleY = 1 - 0.12 * env;
                    pose.HeadX = 0.09 * env;
                    pose.PawRDx = 0.16 * env;
                    pose.PawRDy = 0.02 * env;
                    pose.PawRScale = 1 + 0.35 * env;
                    pose.TailFlick = 0.05 * env;
                    break;
                case "cat-rub":
                    // arched back, head side pressed
                    // out, sway handled by transform
                    pose.Arch = env;
                    pose.HeadX = 0.05 * env;
                    pose.EarScale = 1 - 0.15 * env;
                    pose.TailFlick = 0.04 *
                        Math.Sin(p * Math.PI * 2) * env;
                    break;
                case "cat-curious":
                    // ears forward/up, head tilt
                    pose.EarScale = 1 + 0.45 * env;
                    pose.HeadX = 0.045 *
                        Math.Sin(p * Math.PI * 2) * env;
                    pose.HeadY = -0.02 * env;
                    break;
                case "cat-flick":
                    pose.TailFlick = 0.10 *
                        Math.Sin(p * Math.PI * 6) * env;
                    pose.EarScale = 1 - 0.2 * env;
                    break;
                case "cat-zoomies":
                    // stretched sprint body, ears back,
                    // speed-line streaks behind
                    pose.BodyScaleX = 1 + 0.22 * env;
                    pose.EarScale = 1 - 0.45 * env;
                    pose.SpeedLines = env;
                    pose.TailFlick = -0.06 * env;
                    break;
                case "cat-stare":
                    pose.EarScale = 1 + 0.25 * env;
                    pose.HeadY = -0.015 * env;
                    break;
                case "cat-poke":
                {
                    // one paw raised, batting down in
                    // three taps
                    var bat = Math.Pow(Math.Max(0,
                        Math.Sin(p * Math.PI * 3)), 2);
                    pose.PawRDx = 0.10 * env;
                    pose.PawRDy = (-0.20 + 0.13 * bat)
                        * env;
                    pose.PawRScale = 1 + 0.2 * env;
                    break;
                }
                case "cat-knock":
                {
                    // one big paw swing across
                    var swing = Math.Sin(Math.PI * p);
                    pose.PawRDx = 0.20 * swing * env;
                    pose.PawRDy = -0.16 * swing * env;
                    pose.PawRScale = 1 + 0.3 * env;
                    pose.Arch = 0.5 * env;
                    break;
                }
                case "cat-curl":
                    pose.Curl = env;
                    pose.EarScale = 1 - 0.3 * env;
                    pose.TailWrap = 0.6 * env;
                    break;
            }
            return pose;
        }

        private static double Ellipse(double nx,
            double ny, double cx, double cy,
            double rx, double ry)
        {
            var dx = (nx - cx) / rx;
            var dy = (ny - cy) / ry;
            var q = Math.Sqrt(dx * dx + dy * dy);
            return (q - 1) * Math.Min(rx, ry);
        }

        private static double Capsule(double nx,
            double ny, double ax, double ay,
            double bx, double by, double r)
        {
            var abx = bx - ax;
            var aby = by - ay;
            var t = PetMath.Clamp01(
                ((nx - ax) * abx + (ny - ay) * aby) /
                Math.Max(1e-9, abx * abx + aby * aby));
            var dx = nx - (ax + abx * t);
            var dy = ny - (ay + aby * t);
            return Math.Sqrt(dx * dx + dy * dy) - r;
        }

        private static double Ear(double nx, double ny,
            double cx, double baseY, double height)
        {
            // triangle: base half-width 0.075 at
            // baseY, tip at baseY - height
            if (ny > baseY || ny < baseY - height)
                return Math.Abs(ny - baseY) + 0.05;
            var t = (baseY - ny) / height;
            var half = 0.075 * (1 - t) + 0.008;
            return Math.Abs(nx - cx) - half;
        }

        // cat silhouette density 0..1, nx/ny in
        // -0.5..0.5, y down. smooth union of body,
        // head, ears, tail, paws via min SDF.
        public static double CatDensity(double nx,
            double ny, CatPose pose)
        {
            double d;
            if (pose.Curl > 0.5)
            {
                // curled ring: annulus body, head
                // tucked into the ring, tail over
                // the nose line
                var r = Math.Sqrt(nx * nx +
                    (ny - 0.04) * (ny - 0.04));
                d = Math.Abs(r - 0.24) - 0.115;
                d = Math.Min(d, Ellipse(nx, ny,
                    -0.16, 0.13, 0.13, 0.11));
                d = Math.Min(d, Capsule(nx, ny,
                    -0.24, 0.16, 0.10, 0.02, 0.040));
                d = Math.Min(d, Ear(nx, ny, -0.20,
                    0.02, 0.10 * pose.EarScale));
                d = Math.Min(d, Ear(nx, ny, -0.02,
                    0.00, 0.10 * pose.EarScale));
            }
            else
            {
                var archLift = pose.Arch * 0.07 *
                    Math.Max(0, 1 - Math.Pow(nx / 0.34,
                        2));
                d = Ellipse(nx, ny + archLift, 0, 0.12,
                    0.34 * pose.BodyScaleX,
                    0.235 * pose.BodyScaleY);
                var hx = pose.HeadX;
                var hy = -0.15 + pose.HeadY;
                d = Math.Min(d, Ellipse(nx, ny, hx, hy,
                    0.205, 0.185));
                var earH = 0.13 * pose.EarScale;
                d = Math.Min(d, Ear(nx, ny, hx - 0.125,
                    hy - 0.13, earH));
                d = Math.Min(d, Ear(nx, ny, hx + 0.125,
                    hy - 0.13, earH));
                // tail: rises off the right hip,
                // tip flicks; wrap pose curls it
                // across the front instead
                if (pose.TailWrap > 0.5)
                {
                    d = Math.Min(d, Capsule(nx, ny,
                        0.34, 0.24, 0.18, 0.35, 0.042));
                    d = Math.Min(d, Capsule(nx, ny,
                        0.18, 0.35, -0.20, 0.36,
                        0.042));
                }
                else
                {
                    var tipX = 0.44 + pose.TailFlick;
                    d = Math.Min(d, Capsule(nx, ny,
                        0.30, 0.24, 0.42, 0.08, 0.045));
                    d = Math.Min(d, Capsule(nx, ny,
                        0.42, 0.08, tipX, -0.10, 0.038));
                }
                if (pose.PawLScale > 0.05)
                    d = Math.Min(d, Ellipse(nx, ny,
                        -0.15 + pose.PawLDx,
                        0.33 + pose.PawLDy,
                        0.095 * pose.PawLScale,
                        0.055 * pose.PawLScale));
                if (pose.PawRScale > 0.05)
                    d = Math.Min(d, Ellipse(nx, ny,
                        0.15 + pose.PawRDx,
                        0.33 + pose.PawRDy,
                        0.095 * pose.PawRScale,
                        0.055 * pose.PawRScale));
            }
            var density = PetMath.Clamp01(
                0.5 - d / 0.085);
            if (pose.SpeedLines > 0)
            {
                // horizontal streaks trailing left
                var band = Math.Abs(((ny + 0.5) * 9)
                    % 1 - 0.5);
                if (nx < -0.30 && band < 0.16)
                    density = Math.Max(density,
                        pose.SpeedLines * 0.75 *
                        PetMath.Clamp01(
                            (-nx - 0.30) / 0.18));
            }
            return density;
        }
    }

    // movement components: declared per act in the
    // registry, evaluated here. absolute = target
    // point in the world; relative = geometry around
    // the pet/cursor. shell clamps to work area and
    // runs the spring; components own the shape.
    public static class PetMovement
    {
        public const string Stay = "stay";
        public const string ArcCursor = "arc-cursor";
        public const string PounceCursor =
            "pounce-cursor";
        public const string ApproachRetreatCursor =
            "approach-retreat-cursor";
        public const string ApproachCursor =
            "approach-cursor";
        public const string ApproachToy = "approach-toy";
        public const string ApproachHome =
            "approach-home";
        public const string Dart = "dart";
        public const string ArcRelative =
            "arc-relative";

        public sealed class Context
        {
            public double PetX, PetY;
            public double CursorX, CursorY;
            public double ToyX, ToyY;
            public double HomeX, HomeY;
            public double DartX, DartY;
            public double Size;
        }

        public readonly struct Result
        {
            public readonly double X, Y, MinSpeed;
            public Result(double x, double y,
                double minSpeed)
            { X = x; Y = y; MinSpeed = minSpeed; }
        }

        private static (double X, double Y) ShortOf(
            Context c, double tx, double ty,
            double dist)
        {
            var dx = c.PetX - tx;
            var dy = c.PetY - ty;
            var len = Math.Max(1,
                Math.Sqrt(dx * dx + dy * dy));
            return (tx + dx / len * dist,
                ty + dy / len * dist);
        }

        public static Result Evaluate(string component,
            double progress, Context c)
        {
            var p = PetMath.Clamp01(progress);
            switch (component)
            {
                case ArcCursor:
                {
                    var a = p * Math.PI * 2;
                    return new Result(
                        c.CursorX + Math.Cos(a) *
                            c.Size * 0.55,
                        c.CursorY + Math.Sin(a) *
                            c.Size * 0.38, 125);
                }
                case PounceCursor:
                {
                    // stalk at paw's length, lunge in
                    // on the tap beats, fall back
                    var lunge = Math.Pow(Math.Max(0,
                        Math.Sin(p * Math.PI * 3)), 2);
                    var dist = c.Size *
                        (0.72 - 0.30 * lunge);
                    var (x, y) = ShortOf(c, c.CursorX,
                        c.CursorY, dist);
                    return new Result(x, y, 135);
                }
                case ApproachRetreatCursor:
                {
                    if (p >= 0.75)
                        return new Result(c.HomeX,
                            c.HomeY, 110);
                    var (x, y) = ShortOf(c, c.CursorX,
                        c.CursorY, c.Size * 1.05);
                    return new Result(x, y, 110);
                }
                case ApproachCursor:
                {
                    var (x, y) = ShortOf(c, c.CursorX,
                        c.CursorY, c.Size * 0.62);
                    return new Result(x, y, 120);
                }
                case ApproachToy:
                    return new Result(c.ToyX,
                        c.ToyY - c.Size * 0.2, 140);
                case ApproachHome:
                    return new Result(c.HomeX,
                        c.HomeY, 110);
                case Dart:
                    return new Result(c.DartX, c.DartY,
                        230);
                case ArcRelative:
                case Stay:
                default:
                    // arc-relative travel is composed
                    // as a transform offset (barrel
                    // roll); the anchor stays put
                    return new Result(c.PetX, c.PetY, 30);
            }
        }
    }
}
