using System;

namespace Laplaya.Core.Pet
{
    // mid-flight toy catch (oz dec 19 14:44 cst:
    // "maybe have it so the pet can catch the ball
    // too if thrown directly at it instead of
    // waiting for it to settle?"). before this, the
    // thrown-toy catch only landed once the toy had
    // slowed under the settle threshold near him
    // (PetWindow.StepToy: dist < 0.75 * size and
    // speed < 320) -- a ball thrown straight at him
    // at speed passed through the cloud and the
    // play beat waited for the floor. now a direct
    // throw is read ballistically: if the trajectory
    // crosses his body inside the prediction window
    // he may catch it mid-flight (probability knob,
    // battery-tilted, editor-weighted, never
    // guaranteed); a miss bonks off the cloud and
    // the ordinary chase/fetch can still follow.
    // pure math + guards; the shell owns windows,
    // movement, and the catch outcome (hop +
    // sparkle, carry chance, re-fling -- shared with
    // the settled catch, not duplicated).
    public enum PetToyCatchVerdict
    {
        None,
        Catch,
        Miss,
    }

    public static class PetToyCatch
    {
        // may a direct throw arm the catch at all?
        // user grab wins instantly (dragging), a
        // carried toy is already his, an exclusive
        // act owns the whole body, reduced motion
        // gets no catch lunge (throws do not fly
        // there anyway), and the toy-catch editor
        // weight at 0 disables the act entirely --
        // ball passes through exactly as before this
        // feature, no bonk either.
        public static bool Eligible(bool toyEnabled,
            bool dragging, bool carrying,
            bool exclusive, bool reducedMotion,
            double editorWeightPct) =>
            toyEnabled && !dragging && !carrying &&
            !exclusive && !reducedMotion &&
            editorWeightPct > 0;

        // ballistic trajectory read: step the same
        // gravity PetToy.Step integrates, segment by
        // segment, and report whether the path comes
        // within radius of the pet centre inside the
        // window. timeToHit is when the closest
        // approach inside the radius happens (the
        // intercept the lunge aims at); minDist is
        // the closest approach over the whole window
        // either way, so a near miss is measurable.
        public static bool TrajectoryHits(
            double toyX, double toyY,
            double vx, double vy,
            double petX, double petY,
            double radius, double windowSecs,
            out double timeToHit, out double minDist)
        {
            timeToHit = -1;
            minDist = double.MaxValue;
            if (radius <= 0 || windowSecs <= 0)
                return false;
            var steps = Math.Max(1,
                (int)Math.Ceiling(windowSecs * 240));
            var dt = windowSecs / steps;
            double px = toyX, py = toyY, pvx = vx,
                pvy = vy;
            for (var i = 0; i < steps; i++)
            {
                var nx = px + pvx * dt;
                var ny = py + (pvy +
                    PetToy.Gravity * dt * 0.5) * dt;
                var d = SegmentDistance(px, py, nx, ny,
                    petX, petY);
                if (d < minDist) minDist = d;
                if (d <= radius && timeToHit < 0)
                    timeToHit = (i + 1) * dt;
                px = nx; py = ny;
                pvy += PetToy.Gravity * dt;
            }
            return timeToHit >= 0;
        }

        private static double SegmentDistance(
            double ax, double ay, double bx, double by,
            double px, double py)
        {
            var dx = bx - ax;
            var dy = by - ay;
            var len2 = dx * dx + dy * dy;
            var t = len2 <= 0 ? 0 : PetMath.Clamp(
                ((px - ax) * dx + (py - ay) * dy) /
                    len2, 0, 1);
            var cx = ax + t * dx - px;
            var cy = ay + t * dy - py;
            return Math.Sqrt(cx * cx + cy * cy);
        }

        // catch chance for a direct throw: config
        // base %, scaled by the toy-catch editor
        // weight (0 = never, exactly; the shell does
        // not even arm then), battery-tilted like the
        // thrown-toy chase (energy/pace up, droop
        // down), and harder the faster the ball
        // comes in past a comfortable speed. bounded
        // 0..1 at every input extreme; base 0 still
        // arms, so he always misses and the ball
        // bonks off -- a readable setting, distinct
        // from editor 0 (act off, pass-through).
        public static double CatchChance(
            double basePct, double editorWeightPct,
            BatteryParams? batt, double speed)
        {
            if (!(editorWeightPct > 0)) return 0;
            var chance = PetMath.Clamp(basePct, 0, 100) /
                100 * PetMath.Clamp(editorWeightPct,
                    0, 300) / 100;
            if (batt != null)
                chance += 0.25 * (batt.Energy - 0.45) +
                    0.15 * batt.Pace -
                    0.30 * batt.Droop;
            // speed penalty (tacitus inference): no
            // penalty under 900 dip/s, then up to
            // -0.35 for a truly ripped throw
            if (speed > 900)
                chance -= Math.Min(0.35,
                    (speed - 900) / 4000);
            return PetMath.Clamp(chance, 0, 1);
        }

        // one roll per direct throw, decided at the
        // first trajectory read that crosses him.
        public static PetToyCatchVerdict Decide(
            double roll, double chance) =>
            roll < PetMath.Clamp(chance, 0, 1)
                ? PetToyCatchVerdict.Catch
                : PetToyCatchVerdict.Miss;

        // miss: the ball bonks off the cloud --
        // reflect velocity about the surface normal
        // (pet centre -> toy), scaled by restitution,
        // so it bounces off/near him and ordinary
        // toy physics settles it. a dead-centre hit
        // has no normal; bounce it back the way it
        // came. restitution is the shell's config-
        // free constant, same family as the toy's
        // wall/floor bounces.
        public static (double Vx, double Vy) BounceOff(
            double vx, double vy,
            double toyX, double toyY,
            double petX, double petY,
            double restitution)
        {
            var nx = toyX - petX;
            var ny = toyY - petY;
            var len = Math.Sqrt(nx * nx + ny * ny);
            if (len < 1)
            {
                var speed = Math.Sqrt(vx * vx + vy * vy);
                if (speed < 1) return (vx, vy);
                nx = -vx / speed;
                ny = -vy / speed;
            }
            else
            {
                nx /= len;
                ny /= len;
            }
            var dot = vx * nx + vy * ny;
            var r = PetMath.Clamp(restitution, 0, 1);
            // only reflect the into-the-cloud part; a
            // ball already leaving keeps its heading,
            // just damped
            if (dot >= 0) return (vx * r, vy * r);
            return ((vx - 2 * dot * nx) * r,
                (vy - 2 * dot * ny) * r);
        }
    }
}
