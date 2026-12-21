using System;
using Laplaya.Core.Pet;

namespace CasuDeck.LaPet
{
    // hit area + float-size easing (oz dec 21 2026:
    // "grows moving, returns normal stops" + click /
    // right-click sometimes nothing).
    //
    // hit: docs/la-pet.md always said a near-invisible
    // body ellipse is the hit area because glyphs alone
    // are too sparse a target, but PetCanvas never drew
    // it (the toy canvas did). on a per-pixel-alpha
    // layered window that meant clicks between glyphs
    // fell through to the app below -- worse while
    // moving, when the quad form is mostly legs/gaps.
    // left and right also disagreed on radius (window
    // x0.46 vs body x0.46), so right-click died on
    // body the left button accepted. one ellipse now:
    // canvas paints it alpha-1 under the glyphs,
    // following the act transform, and both buttons
    // test the same shape. corners outside the ellipse
    // stay click-through.
    public static class PetHitArea
    {
        // radii in body units (body = window /
        // FieldSpan). dec 21 2026 retune (oz: pet
        // eating mouse clicks is annoying): the first
        // ellipse (0.64x0.54, tail-tip to ear-tip)
        // covered most of the window and swallowed
        // clicks meant for the app below. body-core
        // now (0.50x0.44, ~36% less area): head/body/
        // paws poke + menu, tail tip / ear fringe /
        // quad extremes pass through. full pass-
        // through is [pet] click_through.
        public const double RadiusXBody = 0.50;
        public const double RadiusYBody = 0.44;
        // shrink act scales the body to 0.28x; the hit
        // ellipse floors here so a shrunk pet is still
        // pokeable/menuable instead of a 20px target.
        public const double MinRadiusXBody = 0.32;
        public const double MinRadiusYBody = 0.29;

        public static (double Rx, double Ry) Radii(
            double bodyPx, double actScale)
        {
            var s = Math.Max(0, actScale);
            return (
                Math.Max(MinRadiusXBody,
                    RadiusXBody * s) * bodyPx,
                Math.Max(MinRadiusYBody,
                    RadiusYBody * s) * bodyPx);
        }

        public static bool Contains(double x, double y,
            double centreX, double centreY,
            double rx, double ry)
        {
            if (rx <= 0 || ry <= 0) return false;
            var dx = (x - centreX) / rx;
            var dy = (y - centreY) / ry;
            return dx * dx + dy * dy <= 1;
        }

        // fallback before first render: centred ellipse
        // for a window of this width.
        public static bool ContainsWindowPoint(
            double x, double y, double windowWidth,
            double windowHeight)
        {
            var body = windowWidth / PetForms.FieldSpan;
            var (rx, ry) = Radii(body, 1);
            return Contains(x, y, windowWidth / 2,
                windowHeight / 2, rx, ry);
        }
    }

    // float size is intentional (web parity: float_size
    // % while out of cage, 50-150), but desktop snapped
    // it: ApplySize jumped the whole window the frame a
    // behaviour set _floating, and popped back to normal
    // only at dock (<7px from home). web eases scale
    // toward target every frame and eases back to 1 on
    // the return leg (pet.js floatFrame:
    // scale += (want-scale) * (1 - 0.90^dt)). same
    // easing here; target drops to 1 as soon as nothing
    // wants float, so he shrinks on the way home, not
    // on arrival.
    public static class PetFloatScale
    {
        public static double Target(bool floating,
            bool wantFloat, double floatSizePct) =>
            floating && wantFloat
                ? Math.Max(0.1, floatSizePct / 100)
                : 1.0;

        // dtFrames = elapsed in 16.7ms units (web dt).
        // returns the new scale; snaps inside 0.001 so
        // the window stops resizing at rest.
        public static double Step(double current,
            double target, double dtFrames,
            bool reducedMotion)
        {
            if (reducedMotion) return target;
            var dt = PetMath.Clamp(dtFrames, 0, 3);
            var next = current + (target - current) *
                (1 - Math.Pow(0.90, dt));
            return Math.Abs(target - next) < 0.001
                ? target
                : next;
        }
    }
}
