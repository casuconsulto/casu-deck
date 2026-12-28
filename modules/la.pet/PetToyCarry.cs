using System;

namespace CasuDeck.LaPet
{
    // toy carry + shrink (oz dec 19 14:26 cst: "maybe
    // the pet should be able to pick up the ball and
    // carry it around too... dropping it near the
    // mouse, etc" + "it should shrink if it isn't used
    // for a while and then expand if it is used
    // again"). pure state machines; the shell owns
    // windows, cursor, and movement targets.
    //
    // carry is state, not an act-stack slot: it rides
    // under stacked acts (hop while carrying is fine)
    // and only exclusive kinds (explode/scatter/nap/
    // melt) force a drop first. entry points: the
    // sampled toy-carry registry act (editor-weightable,
    // 0 disables) sends him to fetch the toy, and a
    // thrown-toy catch may turn into a pickup instead
    // of a re-fling (toy_carry_chance, battery-tilted,
    // editor weight scales it, editor 0 = never).
    public enum PetToyCarryPhase
    {
        None,
        Seeking,
        Carrying,
    }

    public enum PetToyDropOutcome
    {
        Mouse,
        Home,
        Wander,
    }

    public sealed class PetToyCarry
    {
        public PetToyCarryPhase Phase { get; private set; }
            = PetToyCarryPhase.None;
        public PetToyDropOutcome Outcome
            { get; private set; } =
                PetToyDropOutcome.Wander;
        public double SeekLeftSec { get; private set; }
        public double CarryLeftSec { get; private set; }
        public double CarryElapsedSec
            { get; private set; }
        public double CarryTotalSec { get; private set; }
        // wander outcome destination (work-area dips)
        public double DestX, DestY;
        // side the toy rides on; flips with travel
        public double Facing { get; private set; } = 1;
        // spring velocity of the carried toy (dip/s),
        // kept so a drop inherits a little of the swing
        public double CarryVx, CarryVy;

        public bool Active =>
            Phase != PetToyCarryPhase.None;
        public bool Carrying =>
            Phase == PetToyCarryPhase.Carrying;
        public bool Seeking =>
            Phase == PetToyCarryPhase.Seeking;

        // sampled act: head for the toy. refused while
        // already seeking/carrying (one toy, one plan).
        public bool BeginSeek(double seekSecs)
        {
            if (Active) return false;
            Phase = PetToyCarryPhase.Seeking;
            SeekLeftSec = Math.Max(0.5, seekSecs);
            return true;
        }

        // reached the toy (seek arrival or catch):
        // outcome + duration were sampled by the shell
        // from config weights/range.
        public bool Pickup(PetToyDropOutcome outcome,
            double durationSec)
        {
            if (Carrying) return false;
            Phase = PetToyCarryPhase.Carrying;
            Outcome = outcome;
            CarryTotalSec = Math.Max(0.5, durationSec);
            CarryLeftSec = CarryTotalSec;
            CarryElapsedSec = 0;
            CarryVx = CarryVy = 0;
            return true;
        }

        // any exit: planned drop, user grab (user wins,
        // immediately), poke drop, exclusive act,
        // recall, reduced-motion toggle. returns the
        // phase left so the shell knows whether a
        // physical drop (velocity/sparkle) applies --
        // cancelling a seek drops nothing.
        public PetToyCarryPhase Release()
        {
            var was = Phase;
            Phase = PetToyCarryPhase.None;
            SeekLeftSec = 0;
            CarryLeftSec = 0;
            return was;
        }

        // tick timers; returns true when the seek or
        // carry clock ran out this step (shell then
        // cancels the seek / drops the toy). arrival
        // drops are the shell's call (it owns cursor/
        // home geometry), gated by ArrivalArmed so a
        // pickup that happens to start near the mouse
        // or home still gets carried a while first.
        public bool StepTimers(double dtSec)
        {
            if (dtSec <= 0) return false;
            if (Seeking)
            {
                SeekLeftSec -= dtSec;
                return SeekLeftSec <= 0;
            }
            if (Carrying)
            {
                CarryElapsedSec += dtSec;
                CarryLeftSec -= dtSec;
                return CarryLeftSec <= 0;
            }
            return false;
        }

        public bool ArrivalArmed => Carrying &&
            CarryElapsedSec >= Math.Min(3,
                CarryTotalSec * 0.25);

        // exclusive kinds own the whole body; carrying
        // through an explode/nap/melt/scatter would
        // read as a bug, so they drop the toy first.
        public static bool ShouldDropFor(
            PetBehavior act) =>
            PetActStack.IsExclusive(act);

        // after-catch pickup chance: config base %,
        // scaled by the toy-carry editor weight (0 =
        // never, exactly), battery-tilted like the
        // thrown-toy chase (energy/pace up, droop
        // down). bounded 0..1 at every input extreme.
        public static double AfterCatchChance(
            double basePct, double editorWeightPct,
            BatteryParams? batt)
        {
            if (!(editorWeightPct > 0)) return 0;
            var chance = PetMath.Clamp(basePct, 0, 100) /
                100 * PetMath.Clamp(editorWeightPct,
                    0, 300) / 100;
            if (batt != null)
                chance += 0.20 * (batt.Energy - 0.45) +
                    0.12 * batt.Pace -
                    0.25 * batt.Droop;
            return PetMath.Clamp(chance, 0, 1);
        }

        // drop outcome from config weights; all-zero
        // (or negative) weights fall back to wander --
        // a drop always happens somewhere.
        public static PetToyDropOutcome PickOutcome(
            double roll, double mouseWeight,
            double homeWeight, double wanderWeight)
        {
            var m = Math.Max(0, mouseWeight);
            var h = Math.Max(0, homeWeight);
            var w = Math.Max(0, wanderWeight);
            var total = m + h + w;
            if (total <= 0)
                return PetToyDropOutcome.Wander;
            var r = PetMath.Clamp(roll, 0, 0.999999) *
                total;
            if (r < m) return PetToyDropOutcome.Mouse;
            if (r < m + h) return PetToyDropOutcome.Home;
            return PetToyDropOutcome.Wander;
        }

        // carry duration sampled inside the config
        // range; swapped bounds still sample sanely.
        public static double CarryDuration(double roll,
            double minSecs, double maxSecs)
        {
            var lo = Math.Max(0.5,
                Math.Min(minSecs, maxSecs));
            var hi = Math.Max(lo,
                Math.Max(minSecs, maxSecs));
            return lo + PetMath.Clamp(roll, 0, 1) *
                (hi - lo);
        }

        // poke-while-carrying drop chance (config %).
        public static double PokeDropChance(
            double basePct) =>
            PetMath.Clamp(basePct, 0, 100) / 100;

        // mouth/edge anchor: lower-front of the cloud,
        // on the facing side.
        public (double X, double Y) Anchor(double petX,
            double petY, double petSize) =>
            (petX + Facing * petSize * 0.40,
             petY + petSize * 0.30);

        // carried toy physics: damped spring toward the
        // anchor, so it lags and swings a little while
        // he moves/wanders/chases instead of being
        // glued rigid. facing follows travel direction
        // (petVx dip/s). clamped inside bounds; the
        // toy's own velocity mirrors the spring so a
        // drop or gaze check sees real motion.
        public void StepCarried(PetToy toy, double petX,
            double petY, double petSize,
            double petVxDipPerSec, double dtSec,
            PetRect bounds, bool wrap = false)
        {
            if (!Carrying || dtSec <= 0) return;
            if (petVxDipPerSec > 25) Facing = 1;
            else if (petVxDipPerSec < -25) Facing = -1;
            var (ax, ay) = Anchor(petX, petY, petSize);
            // carried through the wall (slice 3):
            // anchor unwrapped nearest the toy, so
            // the spring crosses the edge instead
            // of dragging the toy across the screen
            if (wrap && bounds.W > 0)
                ax = PetWrapMath.UnwrapNear(ax,
                    toy.X, bounds.W);
            const double stiff = 55, damp = 9;
            CarryVx += ((ax - toy.X) * stiff -
                CarryVx * damp) * dtSec;
            CarryVy += ((ay - toy.Y) * stiff -
                CarryVy * damp) * dtSec;
            toy.X += CarryVx * dtSec;
            toy.Y += CarryVy * dtSec;
            var r = toy.Radius;
            if (wrap && bounds.W > 0)
                toy.X = PetWrapMath.Canonical(toy.X,
                    bounds.X, bounds.W);
            else if (toy.X < bounds.X + r)
            { toy.X = bounds.X + r; CarryVx = Math.Max(0, CarryVx); }
            else if (toy.X > bounds.Right - r)
            { toy.X = bounds.Right - r; CarryVx = Math.Min(0, CarryVx); }
            if (toy.Y < bounds.Y + r)
            { toy.Y = bounds.Y + r; CarryVy = Math.Max(0, CarryVy); }
            else if (toy.Y > bounds.Bottom - r)
            { toy.Y = bounds.Bottom - r; CarryVy = Math.Min(0, CarryVy); }
            toy.Vx = CarryVx;
            toy.Vy = CarryVy;
        }
    }

    // unused-toy shrink / used-toy expand (oz dec 19
    // 14:26 cst). progress 0 = full size, 1 = floor;
    // scale eases through smoothstep so neither end
    // pops. idle past the grace shrinks over the
    // shrink window to the config floor (ring +
    // sparkle stay, so it never gets lost); any use
    // (grab/throw/chase/carry/pet attention/recall)
    // resets the idle clock and expands back over the
    // expand window. reduced motion: instant both
    // ways, no pulse. timers only tick while the toy
    // is shown -- fullscreen hide pauses, not shrinks.
    public sealed class PetToyScale
    {
        public double Progress { get; private set; }
        public double IdleSec { get; private set; }

        public double Scale(double floorPct)
        {
            var floor = PetMath.Clamp(floorPct, 5, 100) /
                100;
            var eased = Progress * Progress *
                (3 - 2 * Progress);
            return 1 - (1 - floor) * eased;
        }

        // a use happened (or is happening): idle clock
        // resets, expansion target is full size.
        public void Use() => IdleSec = 0;

        public void Step(double dtSec, double floorPct,
            double shrinkAfterSecs, double shrinkSecs,
            double expandSecs, bool reducedMotion,
            bool inUse)
        {
            if (dtSec <= 0) return;
            if (inUse) Use();
            else IdleSec += dtSec;
            var after = Math.Max(0, shrinkAfterSecs);
            var shrink = Math.Max(1, shrinkSecs);
            var target = IdleSec <= after ? 0
                : PetMath.Clamp(
                    (IdleSec - after) / shrink, 0, 1);
            if (reducedMotion || expandSecs <= 0 &&
                target < Progress)
            {
                Progress = target;
                return;
            }
            // shrink follows the (slowly moving) target
            // with headroom to catch up after a live
            // config change; expand runs on its own
            // faster clock.
            var rate = target > Progress
                ? 2 / shrink
                : 1 / Math.Max(0.05, expandSecs);
            var delta = PetMath.Clamp(
                target - Progress,
                -rate * dtSec, rate * dtSec);
            Progress = PetMath.Clamp(
                Progress + delta, 0, 1);
        }
    }
}
