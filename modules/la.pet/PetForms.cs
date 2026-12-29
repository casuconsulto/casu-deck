using System;
using System.Collections.Generic;

namespace CasuDeck.LaPet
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

        // unclipped field (oz dec 19 20:18 cst:
        // "the pet is kind of constrained to a
        // container even without one... the full
        // tail should basically be visible"):
        // density field spans +-0.8 (span 1.6),
        // window grows by the same factor, body
        // px size unchanged. root bounds before:
        // ear tip -0.525, tail tip ~0.60, hop
        // offset -0.22 of size -- all clipped by
        // the old +-0.5 field/window.
        public const double FieldSpan = 1.6;
        public const double FieldHalf = 0.8;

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
            // per-ear idle movement (oz dec 19
            // 20:17 cst): tilt = tip lean in field
            // units, scale multiplies EarScale;
            // independent so one ear can swivel
            // while the other stays put
            public double EarLTilt, EarRTilt;
            public double EarLScale = 1;
            public double EarRScale = 1;
            public double PawLDx, PawLDy, PawLScale = 1;
            public double PawRDx, PawRDy, PawRScale = 1;
            public double TailFlick;
            public double TailWrap;
            public double Curl;
            public double Arch;
            public double SpeedLines;
        }

        public static CatPose PoseFor(string kind,
            double p) => PoseFor(kind, p, 0);

        // variant picks the primary ear for
        // cat-ear (0 left, 1 right) so repeated
        // twitches are not always the same ear;
        // canvas derives it from act start time
        public static CatPose PoseFor(string kind,
            double p, int variant)
        {
            var pose = new CatPose();
            // eased envelope (oz dec 19 20:01 cst
            // smooth living animation): smoothstep
            // of the sine = anticipation + settle,
            // not a linear geometric ramp; envLag
            // trails ~6% for secondary motion
            // (ears/tail follow the body)
            var raw = Math.Sin(Math.PI *
                PetMath.Clamp01(p));
            var env = raw * raw * (3 - 2 * raw);
            var rawLag = Math.Sin(Math.PI *
                PetMath.Clamp01(p - 0.06));
            var envLag = rawLag * rawLag *
                (3 - 2 * rawLag);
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
                    pose.TailWrap = envLag;
                    pose.EarScale = 1 - 0.25 * envLag;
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
                    pose.EarScale = 1 + 0.45 * envLag;
                    pose.HeadX = 0.045 *
                        Math.Sin(p * Math.PI * 2) * env;
                    pose.HeadY = -0.02 * env;
                    break;
                case "cat-flick":
                    pose.TailFlick = 0.10 *
                        Math.Sin((p - 0.04) *
                            Math.PI * 6) * env;
                    pose.EarScale = 1 - 0.2 * envLag;
                    break;
                case "cat-zoomies":
                    // stretched sprint body, ears back,
                    // speed-line streaks behind
                    pose.BodyScaleX = 1 + 0.22 * env;
                    pose.EarScale = 1 - 0.45 * env;
                    pose.SpeedLines = env;
                    pose.TailFlick = -0.06 * env;
                    break;
                case "cat-wrap":
                    // stretched sprint through the
                    // wall, ears back, speed lines
                    pose.BodyScaleX = 1 + 0.26 * env;
                    pose.EarScale = 1 - 0.5 * env;
                    pose.SpeedLines = env;
                    pose.TailFlick = -0.06 * env;
                    break;
                case "cat-fall":
                    // legs splayed, ears flat: dignity
                    // optional, gravity not
                    pose.BodyScaleY = 1 + 0.10 * env;
                    pose.EarScale = 1 - 0.45 * env;
                    pose.PawLDx = -0.08 * env;
                    pose.PawRDx = 0.08 * env;
                    pose.PawLDy = 0.10 * env;
                    pose.PawRDy = 0.10 * env;
                    pose.TailFlick = 0.12 * env;
                    break;
                case "cat-climb":
                    // stretched vertical, paws reaching
                    // up the side in alternation
                    pose.BodyScaleY = 1 + 0.20 * env;
                    pose.BodyScaleX = 1 - 0.08 * env;
                    pose.PawLDy = (-0.16 -
                        0.08 * Math.Sin(p * Math.PI * 6)) * env;
                    pose.PawRDy = (-0.16 +
                        0.08 * Math.Sin(p * Math.PI * 6)) * env;
                    pose.EarScale = 1 - 0.2 * env;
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
                case "cat-bat":
                {
                    // bat at the cursor (oz dec 19
                    // 20:19 cst): one paw raised high,
                    // two batting swats, ears alert,
                    // slight arch. visual only; the
                    // optional cursor wobble is a
                    // separate opt-in (PetCursorWobble)
                    var bat = Math.Pow(Math.Max(0,
                        Math.Sin(p * Math.PI * 2)), 1.5);
                    pose.PawRDx = 0.24 * env;
                    pose.PawRDy = (-0.44 + 0.22 * bat)
                        * env;
                    pose.PawRScale = 1 + 0.4 * env;
                    pose.Arch = 0.35 * env;
                    pose.EarScale = 1 + 0.2 * envLag;
                    pose.HeadX = 0.04 * env;
                    pose.TailFlick = 0.05 *
                        Math.Sin(p * Math.PI * 4) * env;
                    break;
                }
                case "cat-ear":
                {
                    // idle ear movement (oz dec 19
                    // 20:17 cst: "ears having general
                    // movement would be cool, just
                    // idle movement every now and
                    // then, like how a cat might"):
                    // primary ear swivels out, holds,
                    // flicks back with a small second
                    // twitch; other ear answers late
                    // and smaller. asymmetric, bounded,
                    // settles to rest at both ends
                    var swivel = Math.Sin(Math.PI *
                        PetMath.Clamp01(p * 1.15)) +
                        0.35 * Math.Sin(Math.PI * 2 *
                            PetMath.Clamp01(
                                (p - 0.55) / 0.45));
                    var answer = 0.3 * Math.Sin(
                        Math.PI * PetMath.Clamp01(
                            (p - 0.35) / 0.65));
                    var primary = 0.055 * swivel * env;
                    var secondary = -0.055 * answer *
                        env;
                    if (variant % 2 == 0)
                    {
                        pose.EarLTilt = -primary;
                        pose.EarRTilt = -secondary;
                        pose.EarLScale = 1 - 0.18 *
                            Math.Abs(swivel) * env;
                        pose.EarRScale = 1 - 0.06 *
                            Math.Abs(answer) * env;
                    }
                    else
                    {
                        pose.EarRTilt = primary;
                        pose.EarLTilt = secondary;
                        pose.EarRScale = 1 - 0.18 *
                            Math.Abs(swivel) * env;
                        pose.EarLScale = 1 - 0.06 *
                            Math.Abs(answer) * env;
                    }
                    break;
                }
                case "cat-curl":
                    pose.Curl = env;
                    pose.EarScale = 1 - 0.3 * envLag;
                    pose.TailWrap = 0.6 * envLag;
                    break;
            }
            return pose;
        }

        // stacked cat acts blend poses by envelope
        // weight (oz dec 19 20:01/20:03 cst:
        // transitions interpolate, never snap to
        // the last act); rest fills leftover weight
        public static CatPose BlendPoses(
            IReadOnlyList<(CatPose Pose, double W)>
                parts)
        {
            var total = 0.0;
            foreach (var (_, w) in parts)
                total += Math.Max(0, w);
            var restW = Math.Max(0, 1 - total);
            var norm = total + restW;
            if (norm <= 0) return new CatPose();
            double Mix(Func<CatPose, double> get,
                double rest)
            {
                var sum = rest * restW;
                foreach (var (pose, w) in parts)
                    sum += get(pose) *
                        Math.Max(0, w);
                return sum / norm;
            }
            return new CatPose
            {
                BodyScaleX = Mix(p => p.BodyScaleX, 1),
                BodyScaleY = Mix(p => p.BodyScaleY, 1),
                HeadX = Mix(p => p.HeadX, 0),
                HeadY = Mix(p => p.HeadY, 0),
                EarScale = Mix(p => p.EarScale, 1),
                EarLTilt = Mix(p => p.EarLTilt, 0),
                EarRTilt = Mix(p => p.EarRTilt, 0),
                EarLScale = Mix(p => p.EarLScale, 1),
                EarRScale = Mix(p => p.EarRScale, 1),
                PawLDx = Mix(p => p.PawLDx, 0),
                PawLDy = Mix(p => p.PawLDy, 0),
                PawLScale = Mix(p => p.PawLScale, 1),
                PawRDx = Mix(p => p.PawRDx, 0),
                PawRDy = Mix(p => p.PawRDy, 0),
                PawRScale = Mix(p => p.PawRScale, 1),
                TailFlick = Mix(p => p.TailFlick, 0),
                TailWrap = Mix(p => p.TailWrap, 0),
                Curl = Mix(p => p.Curl, 0),
                Arch = Mix(p => p.Arch, 0),
                SpeedLines = Mix(p => p.SpeedLines, 0),
            };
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
            double cx, double baseY, double height,
            double halfWidth = 0.075, double tilt = 0)
        {
            // triangle: base half-width at baseY,
            // tip at baseY - height; tilt leans the
            // tip sideways (ear swivel), base fixed
            if (ny > baseY || ny < baseY - height)
                return Math.Abs(ny - baseY) + 0.05;
            var t = (baseY - ny) / height;
            var half = halfWidth * (1 - t) + 0.008;
            return Math.Abs(nx - cx - tilt * t) -
                half;
        }

        // cat silhouette density 0..1, nx/ny in
        // -0.5..0.5, y down. smooth union of body,
        // head, ears, tail, paws via min SDF.
        public static double CatDensity(double nx,
            double ny, CatPose pose)
        {
            double d;
            if (pose.Curl > 0.001 &&
                pose.Curl < 0.999)
            {
                // curl morphs, never snaps
                var sitting = new CatPose
                {
                    BodyScaleX = pose.BodyScaleX,
                    BodyScaleY = pose.BodyScaleY,
                    HeadX = pose.HeadX,
                    HeadY = pose.HeadY,
                    EarScale = pose.EarScale,
                    EarLTilt = pose.EarLTilt,
                    EarRTilt = pose.EarRTilt,
                    EarLScale = pose.EarLScale,
                    EarRScale = pose.EarRScale,
                    PawLDx = pose.PawLDx,
                    PawLDy = pose.PawLDy,
                    PawLScale = pose.PawLScale,
                    PawRDx = pose.PawRDx,
                    PawRDy = pose.PawRDy,
                    PawRScale = pose.PawRScale,
                    TailFlick = pose.TailFlick,
                    TailWrap = pose.TailWrap,
                    Arch = pose.Arch,
                    SpeedLines = pose.SpeedLines,
                };
                var curled = new CatPose
                {
                    EarScale = pose.EarScale,
                    EarLTilt = pose.EarLTilt,
                    EarRTilt = pose.EarRTilt,
                    EarLScale = pose.EarLScale,
                    EarRScale = pose.EarRScale,
                    TailWrap = pose.TailWrap,
                    Curl = 1,
                };
                return CatDensity(nx, ny, sitting) *
                    (1 - pose.Curl) +
                    CatDensity(nx, ny, curled) *
                    pose.Curl;
            }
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
                    0.02, 0.10 * pose.EarScale *
                        pose.EarLScale, 0.075,
                    pose.EarLTilt));
                d = Math.Min(d, Ear(nx, ny, -0.02,
                    0.00, 0.10 * pose.EarScale *
                        pose.EarRScale, 0.075,
                    pose.EarRTilt));
            }
            else
            {
                // avatar shape (oz dec 19 19:58 cst:
                // "more like the cat shape in your
                // avatar"): sitting upright felid --
                // tall ears (left taller, right ear
                // shorter/folded like the avatar),
                // round head, tapered chest, wide
                // haunch base, straight front legs
                // to paws at the bottom, tail curled
                // along the ground off the right
                // side scattering into glyphs.
                // silhouette emergent from density:
                // soft SDF edge (below) + extremity
                // fade, never a hard filled outline.
                var hx = pose.HeadX;
                var hy = -0.235 + pose.HeadY;
                var archLift = pose.Arch * 0.05 *
                    Math.Max(0, 1 - Math.Pow(nx / 0.30,
                        2));
                // haunch base
                d = Ellipse(nx, ny + archLift, 0, 0.235,
                    0.295 * pose.BodyScaleX,
                    0.205 * pose.BodyScaleY);
                // chest taper head -> base
                d = Math.Min(d, Ellipse(nx, ny,
                    hx * 0.4, -0.015,
                    0.165 * pose.BodyScaleX,
                    0.215 * pose.BodyScaleY));
                // head
                d = Math.Min(d, Ellipse(nx, ny, hx, hy,
                    0.185, 0.165));
                // ears: avatar asymmetry
                d = Math.Min(d, Ear(nx, ny, hx - 0.115,
                    hy - 0.115,
                    0.175 * pose.EarScale *
                        pose.EarLScale, 0.070,
                    pose.EarLTilt));
                d = Math.Min(d, Ear(nx, ny, hx + 0.120,
                    hy - 0.110,
                    0.135 * pose.EarScale *
                        pose.EarRScale, 0.065,
                    pose.EarRTilt));
                // tail persistence (oz dec 19 20:01
                // cst: loaf tail "sorta randomly
                // disappears"): wrap is a continuous
                // morph of the same tail mass along
                // ground-curl -> front-wrap, endpoints
                // interpolated, never a 0.5 switch
                var wrap = PetMath.Clamp01(
                    pose.TailWrap);
                double Lerp(double a, double b) =>
                    a + (b - a) * wrap;
                var tipX = Lerp(0.58 +
                    pose.TailFlick, -0.20);
                var tipY = Lerp(0.40 -
                    Math.Abs(pose.TailFlick) * 0.6,
                    0.43);
                d = Math.Min(d, Capsule(nx, ny,
                    Lerp(0.24, 0.30), 0.34,
                    Lerp(0.44, 0.16), Lerp(0.40, 0.42),
                    0.042));
                d = Math.Min(d, Capsule(nx, ny,
                    Lerp(0.44, 0.16), Lerp(0.40, 0.42),
                    tipX, tipY, 0.036));
                // front legs: straight columns to
                // paws; paw pose offsets move the
                // paw end (knead/poke/gait paddle),
                // scale 0 tucks leg+paw (loaf)
                if (pose.PawLScale > 0.05)
                {
                    d = Math.Min(d, Capsule(nx, ny,
                        -0.10, 0.10,
                        -0.155 + pose.PawLDx,
                        0.42 + pose.PawLDy,
                        0.034 * Math.Max(0.15,
                            pose.PawLScale)));
                    // paw protrudes below the haunch
                    // silhouette (web cat read, oz
                    // dec 29: web paws better
                    // defined -- web paw ellipse sits
                    // past the body bottom, desktop
                    // was merged inside it)
                    d = Math.Min(d, Ellipse(nx, ny,
                        -0.170 + pose.PawLDx,
                        0.460 + pose.PawLDy,
                        0.095 * pose.PawLScale,
                        0.055 * pose.PawLScale));
                }
                if (pose.PawRScale > 0.05)
                {
                    d = Math.Min(d, Capsule(nx, ny,
                        0.10, 0.10,
                        0.155 + pose.PawRDx,
                        0.42 + pose.PawRDy,
                        0.034 * Math.Max(0.15,
                            pose.PawRScale)));
                    d = Math.Min(d, Ellipse(nx, ny,
                        0.170 + pose.PawRDx,
                        0.460 + pose.PawRDy,
                        0.095 * pose.PawRScale,
                        0.055 * pose.PawRScale));
                }
            }
            // soft edge: density gradient over a
            // wide band so the hash cull scatters
            // glyphs past the silhouette like the
            // avatar, denser core, sparse rim
            var density = PetMath.Clamp01(
                0.5 - d / 0.13);
            // extremity fade: ear tips + tail tip
            // dissolve first (avatar scatter)
            if (ny < -0.36)
                density *= PetMath.Clamp01(
                    1 - (-ny - 0.36) / 0.16);
            if (nx > 0.38 && ny > 0.30)
                density *= PetMath.Clamp01(
                    1 - (nx - 0.38) / 0.22);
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

        // quadruped locomotion (oz dec 19 20:19
        // cst: "a sitting cat that flies around in
        // sitting position... wouldn't mind actual
        // realistic locomotion"): standing/walking
        // silhouette, horizontal body, head front
        // (+x local, facing mirrors), four legs,
        // tail up balancing. gait: walk = four-beat
        // sequence, trot = diagonal pairs, blended
        // by amplitude (speed band). spine flex +
        // head bob + tail sway compose. canvas
        // blends sitting<->quad by standBlend
        // (travel = stand, idle = sit).
        public static double QuadDensity(double nx,
            double ny, CatPose pose, double phase,
            double amplitude)
        {
            var a = PetMath.Clamp01(amplitude);
            var trot = PetMath.Clamp01(
                (a - 0.45) / 0.35);
            var flex = 0.02 * Math.Sin(
                phase * Math.PI * 2) * a;
            // body: horizontal barrel, chest + hips
            var d = Ellipse(nx, ny + flex, -0.02,
                -0.02, 0.34, 0.155);
            d = Math.Min(d, Ellipse(nx, ny, 0.24,
                -0.04, 0.16, 0.15));
            d = Math.Min(d, Ellipse(nx, ny, -0.28,
                -0.03, 0.17, 0.16));
            // neck + head front, bobbing
            var bob = 0.018 * Math.Sin(
                phase * Math.PI * 4 + 0.6) * a;
            var hx = 0.42 + pose.HeadX;
            var hy = -0.16 + pose.HeadY + bob;
            d = Math.Min(d, Capsule(nx, ny, 0.28,
                -0.08, hx, hy + 0.05, 0.085));
            d = Math.Min(d, Ellipse(nx, ny, hx, hy,
                0.125, 0.115));
            // muzzle
            d = Math.Min(d, Ellipse(nx, ny,
                hx + 0.10, hy + 0.045, 0.07, 0.055));
            // ears on head, per-ear pose applies
            d = Math.Min(d, Ear(nx, ny, hx - 0.055,
                hy - 0.085, 0.13 * pose.EarScale *
                    pose.EarLScale, 0.052,
                pose.EarLTilt));
            d = Math.Min(d, Ear(nx, ny, hx + 0.045,
                hy - 0.080, 0.105 * pose.EarScale *
                    pose.EarRScale, 0.048,
                pose.EarRTilt));
            // tail: up off the hips, balance sway,
            // separated from body mass by the gap
            // under the curve
            var sway = 0.05 * Math.Sin(
                phase * Math.PI * 2 + 1.2) * a +
                pose.TailFlick;
            d = Math.Min(d, Capsule(nx, ny, -0.40,
                -0.10, -0.52 + sway * 0.5, -0.30,
                0.034));
            d = Math.Min(d, Capsule(nx, ny,
                -0.52 + sway * 0.5, -0.30,
                -0.60 + sway, -0.52, 0.028));
            d = Math.Min(d, Capsule(nx, ny,
                -0.60 + sway, -0.52,
                -0.56 + sway * 1.2, -0.64, 0.022));
            // four legs: far pair (density-scaled
            // via thinner radius) + near pair.
            // walk offsets LF 0, RH .25, RF .5,
            // LH .75; trot diagonal LF+RH, RF+LH.
            double Leg(double hipX, double walkOff,
                double trotOff, double r)
            {
                var off = walkOff * (1 - trot) +
                    trotOff * trot;
                var t = (phase + off) % 1;
                var swing = Math.Sin(t * Math.PI * 2);
                var lift = Math.Max(0,
                    Math.Sin(t * Math.PI * 2 + 0.9));
                var footX = hipX + 0.11 * swing * a;
                var footY = 0.34 - 0.09 * lift * a;
                var kneeX = hipX + 0.05 * swing * a;
                var leg = Capsule(nx, ny, hipX, 0.06,
                    kneeX, 0.20, r);
                leg = Math.Min(leg, Capsule(nx, ny,
                    kneeX, 0.20, footX, footY,
                    r * 0.85));
                // paw blob, separated read
                leg = Math.Min(leg, Ellipse(nx, ny,
                    footX + 0.025, footY + 0.03,
                    0.068, 0.040));
                return leg;
            }
            d = Math.Min(d, Leg(-0.24, 0.75, 0.5,
                0.030));
            d = Math.Min(d, Leg(0.20, 0.5, 0.5,
                0.030));
            d = Math.Min(d, Leg(-0.32, 0.25, 0,
                0.038));
            d = Math.Min(d, Leg(0.28, 0, 0, 0.038));
            var density = PetMath.Clamp01(
                0.5 - d / 0.11);
            if (ny < -0.44)
                density *= PetMath.Clamp01(
                    1 - (-ny - 0.44) / 0.18);
            return density;
        }

        // max density extent scan for bounds tests:
        // returns (minX,maxX,minY,maxY) of cells
        // above threshold over the field
        public static (double, double, double,
            double) Extents(
            Func<double, double, double> field,
            double threshold = 0.25)
        {
            double minX = 9, maxX = -9, minY = 9,
                maxY = -9;
            for (var i = 0; i <= 160; i++)
            for (var j = 0; j <= 160; j++)
            {
                var nx = -FieldHalf +
                    i / 160.0 * FieldSpan;
                var ny = -FieldHalf +
                    j / 160.0 * FieldSpan;
                if (field(nx, ny) < threshold)
                    continue;
                minX = Math.Min(minX, nx);
                maxX = Math.Max(maxX, nx);
                minY = Math.Min(minY, ny);
                maxY = Math.Max(maxY, ny);
            }
            return (minX, maxX, minY, maxY);
        }

    }

    // cat locomotion (oz dec 19 19:58 cst: "flying
    // around as the cat looks normal-ish, but it
    // seems like it should have a moving animation
    // in cat form too"). he flies, so the gait is a
    // bounding paddle: front legs alternate
    // paddling, body bobs + pitches with the bound,
    // tail sways counter-phase, ears settle on the
    // downbeat. phase advances by distance travelled
    // (stride length scales with pet size), amplitude
    // by speed; idle = breathing only. pure math,
    // shell feeds velocity, canvas composes the pose
    // additively under any cat act pose.
    public static class PetGait
    {
        // stride length as a multiple of pet size:
        // one full bound cycle per ~0.9 body lengths
        public const double StrideSizes = 0.9;
        // speed (dip/sec) at full amplitude
        public const double FullSpeedDipSec = 240;

        public static double AdvancePhase(
            double phase, double speedDipSec,
            double sizeDip, double dtSec)
        {
            if (dtSec <= 0) return phase;
            return AdvancePhaseByDistance(phase,
                speedDipSec * dtSec, sizeDip);
        }

        // phase from actual ground distance (oz
        // dec 28 2026 footfall desync): advancing by
        // smoothed speed lets phase drift from
        // translation whenever speed changes --
        // paws cycle faster/slower than the ground
        // passing under them and puffs land off-step.
        // distance is exact by construction.
        public static double AdvancePhaseByDistance(
            double phase, double distanceDip,
            double sizeDip)
        {
            if (sizeDip <= 0 || distanceDip <= 0)
                return phase;
            var cycles = distanceDip /
                (StrideSizes * sizeDip);
            var p = phase + cycles;
            return p - Math.Floor(p);
        }

        public static double AmplitudeFor(
            double speedDipSec, bool reducedMotion)
        {
            if (reducedMotion) return 0;
            return PetMath.Clamp01(
                speedDipSec / FullSpeedDipSec);
        }

        // gait pose at a phase; amplitude 0 = rest.
        // paw dy alternates (paddle), head/body bob
        // twice per cycle (bound), tail sway once,
        // ears dip on each downbeat.
        public static PetForms.CatPose PoseFor(
            double phase, double amplitude)
        {
            var pose = new PetForms.CatPose();
            if (amplitude <= 0.001) return pose;
            var a = PetMath.Clamp01(amplitude);
            var s = Math.Sin(phase * Math.PI * 2);
            var c = Math.Cos(phase * Math.PI * 2);
            pose.PawLDy = -0.055 * Math.Max(0, s) * a;
            pose.PawRDy = -0.055 * Math.Max(0, -s) * a;
            pose.PawLDx = 0.030 * c * a;
            pose.PawRDx = -0.030 * c * a;
            // bound: squash at paddle catch, stretch
            // at push-off, head rides the bob
            pose.BodyScaleY = 1 + 0.05 * s * a;
            pose.BodyScaleX = 1 - 0.03 * s * a;
            pose.HeadY = -0.018 * c * a;
            pose.TailFlick = 0.045 * c * a;
            pose.EarScale = 1 - 0.10 *
                Math.Abs(s) * a;
            return pose;
        }

        // idle breathing: slow chest rise, ear
        // micro-settle; time in seconds. reduced
        // motion = still.
        public static PetForms.CatPose BreathingPose(
            double timeSec, bool reducedMotion)
        {
            var pose = new PetForms.CatPose();
            if (reducedMotion) return pose;
            var b = Math.Sin(timeSec * Math.PI * 2 /
                3.6);
            pose.BodyScaleY = 1 + 0.018 * b;
            pose.BodyScaleX = 1 + 0.010 * b;
            pose.HeadY = 0.006 * b;
            pose.EarScale = 1 + 0.02 * b;
            return pose;
        }

        // compose gait/breathing under an act pose:
        // offsets add, scales multiply around 1.
        public static PetForms.CatPose Compose(
            PetForms.CatPose act,
            PetForms.CatPose gait)
        {
            return new PetForms.CatPose
            {
                BodyScaleX = act.BodyScaleX *
                    gait.BodyScaleX,
                BodyScaleY = act.BodyScaleY *
                    gait.BodyScaleY,
                HeadX = act.HeadX + gait.HeadX,
                HeadY = act.HeadY + gait.HeadY,
                EarScale = act.EarScale *
                    gait.EarScale,
                EarLTilt = act.EarLTilt +
                    gait.EarLTilt,
                EarRTilt = act.EarRTilt +
                    gait.EarRTilt,
                EarLScale = act.EarLScale *
                    gait.EarLScale,
                EarRScale = act.EarRScale *
                    gait.EarRScale,
                PawLDx = act.PawLDx + gait.PawLDx,
                PawLDy = act.PawLDy + gait.PawLDy,
                PawLScale = act.PawLScale *
                    gait.PawLScale,
                PawRDx = act.PawRDx + gait.PawRDx,
                PawRDy = act.PawRDy + gait.PawRDy,
                PawRScale = act.PawRScale *
                    gait.PawRScale,
                TailFlick = act.TailFlick +
                    gait.TailFlick,
                TailWrap = act.TailWrap,
                Curl = act.Curl,
                Arch = act.Arch,
                SpeedLines = act.SpeedLines,
            };
        }
    }


    // transition table (oz dec 20 01:45 cst:
    // "transition table describing transitions
    // into/out of any animation for any other
    // animation"). data-driven, not hand 60x60:
    // each act declares entry/exit state classes
    // (form, pose, locomotion) derived from its
    // registry form/movement/kind; resolver picks
    // blend path between any two declarations.
    // table is generated from declarations.
    public sealed class PetTransitionState
    {
        public string Form = PetForms.Any;
        public string Pose = "rest";
        public string Locomotion = "still";
    }
    public static class PetTransitions
    {
        public static PetTransitionState Declare(
            PetBehavior b) => new()
        {
            Form = b.Form,
            Pose = b.Kind.StartsWith("cat-")
                ? b.Kind : b.Kind,
            Locomotion =
                PetArbitration.IsArriveKind(b.Kind)
                    ? "arrive"
                : b.Movement == PetMovement.Stay
                    ? "still" : "travel",
        };
        // path steps between states, e.g.
        // travel->arrive->sit->cat-bat
        public static string[] Resolve(
            PetTransitionState from,
            PetTransitionState to)
        {
            var steps = new List<string>();
            if (from.Locomotion == "travel" &&
                to.Locomotion != "travel")
                steps.Add("arrive");
            if (to.Locomotion == "arrive")
                steps.Add("sit");
            if (from.Form != to.Form &&
                to.Form == PetForms.Cat)
                steps.Add("morph-cat");
            if (from.Form != to.Form &&
                to.Form == PetForms.Viz)
                steps.Add("morph-viz");
            steps.Add(to.Pose);
            return steps.ToArray();
        }
        public static string Describe(
            PetBehavior from, PetBehavior to) =>
            string.Join(" -> ", Resolve(
                Declare(from), Declare(to)));
        // interrupt policy: exclusive finish-first
        // is stack law; arrive acts interrupt
        // locomotion; others blend/stack
        public static string Policy(PetBehavior to) =>
            PetActStack.IsExclusive(to)
                ? "interrupt"
            : PetArbitration.IsArriveKind(to.Kind)
                ? "interrupt-locomotion" : "blend";
    }

    // act/locomotion arbitration (oz dec 20
    // 01:45 cst: cat-bat-cursor never triggers
    // because cat stays in locomotion). cursor/
    // toy acts travel, then arrive: locomotion
    // yields, gait/stand blend settle to sitting,
    // pose performs readable. arrival = near
    // target or act past 35% (never stuck
    // travelling for the whole act).
    public static class PetArbitration
    {
        public static bool IsArriveKind(string kind) =>
            kind is "cat-bat" or "cat-poke" or
                "cat-rub" or "cat-knock" or
                "cat-curious";
        // true = perform now, locomotion yields
        public static bool ShouldPerform(
            string kind, double progress,
            double distDip, double sizeDip)
        {
            if (!IsArriveKind(kind)) return false;
            return progress >= 0.35 ||
                distDip <= Math.Max(60, sizeDip * 0.9);
        }
    }

    // idle loaf escalation (oz dec 20 01:42 cst:
    // left alone long enough he loafs and sits
    // in it, loaf as sleeping). thresholds secs.
    public static class PetIdleLoaf
    {
        public static string Decide(double idleSecs,
            double loafAfterSecs, double sleepAfterSecs,
            bool alreadyLoaf, bool alreadySleep)
        {
            if (idleSecs >= sleepAfterSecs &&
                !alreadySleep) return "cat-sleep-curl";
            if (idleSecs >= loafAfterSecs &&
                !alreadyLoaf && !alreadySleep)
                return "cat-loaf";
            return "";
        }
        public static bool ShouldWake(
            bool cursorNear, bool poked,
            bool typing, bool music) =>
            cursorNear || poked || typing || music;
    }

    // horizontal extents / no wall clipping (oz
    // dec 20 01:35 cst: "some animations still cut
    // off slightly by left/right walls"). audit:
    // form extent ~0.60 (tail tip) to ~0.68 with
    // stretch/head poses; act offsets barrel-roll
    // +0.45, loop +-0.30, echo ghost +0.14 (size
    // units) -- barrel peak needs half-width 1.13,
    // loop 0.98, stacked barrel+loop 1.43, all past
    // FieldHalf 0.8, so walls clipped. fix is
    // scale-to-fit at render: body shrinks just
    // enough that offset+extent fits the window,
    // travel preserved. jet/sparkle particles are
    // excluded by design (own fullscreen window).
    public static class PetExtents
    {
        // worst form half-extent, size units
        public const double FormExtentX = 0.68;

        public static double RequiredHalf(
            double offsetX, double size, double scale,
            double extentX = FormExtentX)
        {
            if (size <= 0) return 0;
            return Math.Abs(offsetX) / size +
                extentX * Math.Abs(scale);
        }

        // multiplier <=1 so offset + scaled extent
        // fits FieldHalf; 1 when already inside
        public static double FitScale(
            double offsetX, double size, double scale,
            double extentX = FormExtentX)
        {
            if (size <= 0 || scale <= 0) return 1;
            var room = PetForms.FieldHalf -
                Math.Abs(offsetX) / size;
            if (room <= 0) return 0.25;
            return Math.Min(1, room /
                (extentX * scale));
        }
    }

    // ambient ear layer (oz dec 20 01:32 cst:
    // "i wanted the cats ears to also be a thing
    // that animates in an ambient manner too, not
    // just one that is a behavior"). continuous
    // micro-movement under everything: each ear
    // drifts on its own slow period (incommensurate
    // so they never sync into a metronome), a brief
    // flick pulse rides one ear every ~9s, and both
    // lean slightly toward orientX (gaze/cursor
    // direction, -1..1) so he looks like he is
    // listening toward it. pure function of time;
    // act poses damp it (ComposeAmbient) so the
    // cat-ear-twitch behaviour still reads stronger
    // on top. reduced motion / intensity 0 = rest.
    public static class PetAmbientEars
    {
        // max ambient tilt in field units; act
        // twitch peaks ~0.055, ambient stays under
        // half of that so behaviour wins visually
        public const double MaxTilt = 0.024;

        public static PetForms.CatPose PoseFor(
            double timeSec, double intensityPct,
            bool reducedMotion, double orientX)
        {
            var pose = new PetForms.CatPose();
            if (reducedMotion || intensityPct <= 0)
                return pose;
            var k = Math.Min(2, intensityPct / 100);
            var orient = Math.Max(-1, Math.Min(1,
                orientX));
            // slow independent drift: ~14s left,
            // ~19s right, different phases
            var driftL = Math.Sin(timeSec * Math.PI *
                2 / 14 + 0.7);
            var driftR = Math.Sin(timeSec * Math.PI *
                2 / 19 + 2.9);
            // occasional flick: narrow pulse every
            // ~9s alternating ears, eased in/out
            var cycle = timeSec / 9;
            var frac = cycle - Math.Floor(cycle);
            var flick = Math.Pow(Math.Max(0,
                Math.Sin(frac * Math.PI)), 24);
            var flickL = ((long)Math.Floor(cycle) % 2
                == 0) ? flick : 0;
            var flickR = ((long)Math.Floor(cycle) % 2
                == 0) ? 0 : flick;
            var cap = MaxTilt * k;
            pose.EarLTilt = Math.Max(-cap, Math.Min(
                cap, k * (-0.013 * driftL
                    - 0.016 * flickL
                    + 0.007 * orient)));
            pose.EarRTilt = Math.Max(-cap, Math.Min(
                cap, k * (0.013 * driftR
                    + 0.016 * flickR
                    + 0.007 * orient)));
            pose.EarLScale = 1 - k * 0.05 *
                Math.Abs(driftL) - k * 0.06 * flickL;
            pose.EarRScale = 1 - k * 0.05 *
                Math.Abs(driftR) - k * 0.06 * flickR;
            return pose;
        }

        // compose ambient under an act+gait pose:
        // the stronger the act's own ear tilt, the
        // more ambient damps toward zero, so a
        // behaviour twitch is never muddied; scales
        // multiply around 1 like PetGait.Compose.
        public static PetForms.CatPose ComposeAmbient(
            PetForms.CatPose act,
            PetForms.CatPose ambient)
        {
            var actMag = Math.Max(
                Math.Abs(act.EarLTilt),
                Math.Abs(act.EarRTilt));
            var w = 1 - PetMath.Clamp01(actMag / 0.05);
            act.EarLTilt += ambient.EarLTilt * w;
            act.EarRTilt += ambient.EarRTilt * w;
            act.EarLScale *= 1 + (ambient.EarLScale
                - 1) * w;
            act.EarRScale *= 1 + (ambient.EarRScale
                - 1) * w;
            return act;
        }
    }

    // cursor wobble (oz dec 19 20:20 cst: bat
    // makes cursor "stagger back for a second
    // then bounce back"). OPT-IN, default off:
    // input interference. hard lines: never
    // during mouse button down/drag, typing
    // burst, passkey ceremony, fullscreen;
    // user mouse movement cancels instantly and
    // wins; spring returns to the EXACT origin.
    // pure state machine, shell owns SetCursorPos.
    public sealed class PetCursorWobble
    {
        public bool Active { get; private set; }
        private double _ox, _oy, _dx, _dy, _amp;
        private long _startMs;
        public const int DurationMs = 650;

        public bool TryStart(double originX,
            double originY, double dirX, double dirY,
            double amplitudePx, long nowMs,
            bool blocked)
        {
            if (blocked || Active ||
                amplitudePx <= 0) return false;
            var len = Math.Sqrt(dirX * dirX +
                dirY * dirY);
            if (len < 0.001) return false;
            _ox = originX; _oy = originY;
            _dx = dirX / len; _dy = dirY / len;
            _amp = Math.Min(amplitudePx, 24);
            _startMs = nowMs;
            Active = true;
            return true;
        }

        // returns cursor position to set, or null
        // when idle/cancelled-by-user (user wins,
        // cursor left exactly where user put it).
        // blocked mid-flight = snap back to origin.
        public (double X, double Y)? Tick(
            long nowMs, bool userMoved, bool blocked)
        {
            if (!Active) return null;
            if (userMoved)
            {
                Active = false;
                return null;
            }
            var p = (nowMs - _startMs) /
                (double)DurationMs;
            if (blocked || p >= 1)
            {
                Active = false;
                return (_ox, _oy);
            }
            // stagger out fast, spring back with a
            // small overshoot wobble, exact at p=1
            var env = Math.Sin(Math.PI *
                PetMath.Clamp01(p)) *
                (1 - 0.35 * p) +
                0.18 * Math.Sin(p * Math.PI * 4) *
                (1 - p);
            return (_ox + _dx * _amp * env,
                _oy + _dy * _amp * env);
        }

        public void Cancel() => Active = false;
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
        // wrap-step: explicit cat-wrap travel;
        // geometry owned by the window (nearest
        // edge, beyond it), anchor here
        public const string Wrap = "wrap";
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
