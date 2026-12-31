using System;
using System.Collections.Generic;
using System.Linq;

namespace CasuDeck.LaPet
{
    // behaviour chains (oz dec 27-28 2026, specs
    // la-pet-parametric-modalities slice 2): a chain
    // is a list of steps (act, params, wait-condition)
    // sampled and dispatched like an act. cooldowns
    // gate sampling entry only (oz dec 28): chain
    // steps never check or consume individual act
    // cooldowns -- the chain's own cooldown applies
    // after completion, so a rally's second bat fires
    // inside bat-toy's individual cooldown window.
    // explicit dispatch/preview likewise bypasses.
    //
    // whim law: step params sample within declared
    // ranges; preferences bias, never zero.
    //
    // travel steps: a step may declare travel=
    // "intercept" -- the window moves the pet to the
    // predicted toy intercept while the step act
    // plays. this is the named seam slice 3 (wrap
    // modality) substitutes: wrap changes how travel
    // crosses edges, the chain does not change.
    public sealed class PetChainParamRange
    {
        public double Min;
        public double Max;
    }

    public sealed class PetChainStep
    {
        public string ActId = "";
        // wait-condition id (dispatch table below)
        public string Wait = "act-complete";
        public int WaitMs;
        // hard cap for waits that may never hold
        // (ambush cursor-near: peek, then pounce
        // anyway -- slice 6 part 2); 0 = 30s cap
        public int TimeoutMs;
        // "" | "intercept"
        public string Travel = "";
        public Dictionary<string, PetChainParamRange>
            Params = new();
        // fixed choice-param values per step
        // (morph-spell target letters, ambush
        // pounce target=cursor; slice 6 part 2)
        public Dictionary<string, string>
            StringParams = new();
    }

    public sealed class PetChainDef
    {
        public string Id = "";
        public double Weight;
        public int CooldownMs;
        public string[] Triggers = { "idle" };
        public Dictionary<string, double> Affinity =
            new();
        public string Form = PetForms.Cat;
        // chain-level declared params (exchanges...)
        public PetParamSpec[] Params =
            Array.Empty<PetParamSpec>();
        public List<PetChainStep> Steps = new();
        // loop: after last step, jump to LoopFrom
        // while loop iterations remain. iteration
        // count comes from the named chain param
        // (total passes through the loop segment
        // beyond the first run of steps before it;
        // rally: exchanges = total bats).
        public int LoopFrom = -1;
        public string LoopCountParam = "";
        // added to the param before counting loop
        // segment passes (rally: exchanges counts
        // total bats, segment runs exchanges-1)
        public int LoopCountOffset;

        // editor/preview row shape: a chain reads as
        // a behaviour with kind "chain" so the
        // registry window, palette preview and
        // overrides treat it uniformly.
        public PetBehavior AsBehavior() => new()
        {
            Id = Id,
            Kind = "chain",
            Triggers = Triggers,
            Weight = Weight,
            CooldownMs = CooldownMs,
            DurMs = 0,
            Affinity = Affinity,
            Form = Form,
            Movement = PetMovement.Stay,
            Params = Params,
        };
    }

    // snapshot the window hands the runner each tick
    public sealed class PetChainContext
    {
        public long NowMs;
        // current step act still in the stack
        public bool StepActRunning;
        public double ToyX, ToyY, ToyVx, ToyVy;
        public bool ToyVisible;
        public bool ToySettled;
        public double PetX, PetY;
        // predicted intercept point (window computes
        // via PetToyTrajectory when travel=intercept)
        public double InterceptX, InterceptY;
        public bool HasIntercept;
        public double CursorDistDip;
        public double PetSizeDip = 160;
        // toroidal domain width (slice 3); 0 = no
        // wrap, plain euclidean distances
        public double WrapWidth;
    }

    public enum PetChainTick
    {
        None,
        StartStep,
        Done,
        Cancelled,
    }

    public sealed class PetChainRunner
    {
        public PetChainDef Def { get; }
        public IReadOnlyDictionary<string, double>
            ChainParams { get; }
        public int StepIndex { get; private set; } = -1;
        public long StepStartedMs { get; private set; }
        public bool Running { get; private set; }
        public bool CancelAtBoundary { get; private set; }
        public string CancelReason { get; private set; } = "";
        // outcome of the last bat step: contact or
        // whiff (oz dec 28 contact batting); rally
        // reads it to re-approach instead of assuming
        // the toy moved
        public bool? LastBatContact { get; set; }
        private int _loopsLeft;

        public PetChainStep? Current =>
            Running && StepIndex >= 0 &&
            StepIndex < Def.Steps.Count
                ? Def.Steps[StepIndex]
                : null;

        public PetChainRunner(PetChainDef def,
            IReadOnlyDictionary<string, double>?
                chainParams = null)
        {
            Def = def;
            ChainParams = chainParams ??
                new Dictionary<string, double>();
        }

        // entry offset (wind-down: battery picks how
        // deep into the sequence he starts)
        public void Start(long nowMs, int entryStep = 0)
        {
            Running = true;
            CancelAtBoundary = false;
            StepIndex = Math.Max(0, Math.Min(
                entryStep, Def.Steps.Count - 1));
            StepStartedMs = nowMs;
            _loopsLeft = LoopIterations();
        }

        private int LoopIterations()
        {
            if (Def.LoopFrom < 0) return 0;
            var n = ChainParams.TryGetValue(
                Def.LoopCountParam, out var v)
                ? (int)Math.Round(v)
                : 1;
            // param + offset counts total loop-
            // segment passes including the first;
            // runner loops the remainder
            return Math.Max(0,
                n + Def.LoopCountOffset - 1);
        }

        // user wins: toy grab cancels immediately,
        // poke/drag at the next step boundary
        public void Cancel(string reason,
            bool immediate)
        {
            if (!Running) return;
            CancelReason = reason;
            if (immediate) Running = false;
            else CancelAtBoundary = true;
        }

        // resolve step params: sample each declared
        // range (whim), explicit chain dispatch
        // values for matching keys win
        public Dictionary<string, double> StepParams(
            PetChainStep step, Func<double> rng)
        {
            var values = new Dictionary<string,
                double>();
            foreach (var kv in step.Params)
            {
                var r = kv.Value;
                values[kv.Key] = r.Min +
                    PetMath.Clamp01(rng()) *
                    (r.Max - r.Min);
            }
            return values;
        }

        // advance when the current step's wait
        // condition holds. returns StartStep when
        // the caller should start Current's act
        // (also right after Start, via first Tick
        // with StepActRunning=false and elapsed 0 --
        // caller starts step 0 explicitly instead;
        // see PetWindow.StartChain).
        public PetChainTick Tick(PetChainContext ctx)
        {
            if (!Running) return PetChainTick.None;
            var step = Current;
            if (step == null)
            {
                Running = false;
                return PetChainTick.Done;
            }
            if (!PetChainWaits.Holds(step, this, ctx))
                return PetChainTick.None;
            if (CancelAtBoundary)
            {
                Running = false;
                return PetChainTick.Cancelled;
            }
            var next = StepIndex + 1;
            if (next >= Def.Steps.Count)
            {
                if (_loopsLeft > 0 && Def.LoopFrom >= 0)
                {
                    _loopsLeft--;
                    next = Def.LoopFrom;
                }
                else
                {
                    Running = false;
                    return PetChainTick.Done;
                }
            }
            StepIndex = next;
            StepStartedMs = ctx.NowMs;
            return PetChainTick.StartStep;
        }
    }

    // wait-conditions: open set, dispatch table.
    // unknown id refuses loudly at validation.
    public static class PetChainWaits
    {
        private static readonly Dictionary<string,
            Func<PetChainStep, PetChainRunner,
                PetChainContext, bool>> Table = new()
        {
            ["act-complete"] = (step, run, ctx) =>
                !ctx.StepActRunning &&
                ctx.NowMs > run.StepStartedMs,
            ["timer"] = (step, run, ctx) =>
                ctx.NowMs - run.StepStartedMs >=
                    step.WaitMs,
            // toy arrives where the cat is waiting:
            // near the intercept point, or settled
            // (landed short -- go get it), or the
            // step act ended (timeout by act clock)
            ["toy-at-intercept"] = (step, run, ctx) =>
            {
                if (!ctx.ToyVisible) return true;
                if (ctx.ToySettled) return true;
                var tx = ctx.HasIntercept
                    ? ctx.InterceptX : ctx.PetX;
                var ty = ctx.HasIntercept
                    ? ctx.InterceptY : ctx.PetY;
                var d = PetWrapMath.Distance(
                    tx, ty, ctx.ToyX, ctx.ToyY,
                    ctx.WrapWidth);
                return d < ctx.PetSizeDip * 0.55 &&
                    ctx.NowMs > run.StepStartedMs;
            },
            // min hold so the peek reads before
            // the ambush springs (slice 6 part 2)
            ["cursor-near"] = (step, run, ctx) =>
                ctx.NowMs - run.StepStartedMs >= 600 &&
                ctx.CursorDistDip <
                    ctx.PetSizeDip * 1.2,
            ["landed"] = (step, run, ctx) =>
                ctx.ToySettled || !ctx.ToyVisible,
        };

        public static bool Known(string id) =>
            Table.ContainsKey(id);

        public static bool Holds(PetChainStep step,
            PetChainRunner run, PetChainContext ctx)
        {
            if (!Table.TryGetValue(step.Wait,
                    out var fn))
                throw new InvalidOperationException(
                    "pet chain step wait '" +
                    step.Wait + "' unknown");
            // hard cap: no step waits forever;
            // step timeoutMs tightens it (ambush)
            var cap = step.TimeoutMs > 0
                ? step.TimeoutMs : 30000;
            if (ctx.NowMs - run.StepStartedMs > cap)
                return true;
            return fn(step, run, ctx);
        }
    }

    public static class PetChains
    {
        // validate a chain def against known acts;
        // throws naming chain + step + reason
        public static void Validate(PetChainDef def,
            Func<string, PetBehavior?> resolveAct)
        {
            string Fail(string why) =>
                "pet chain " + def.Id + ": " + why;
            if (def.Id == "")
                throw new InvalidOperationException(
                    Fail("empty id"));
            if (def.Steps.Count == 0)
                throw new InvalidOperationException(
                    Fail("no steps"));
            if (def.Weight < 0 || def.CooldownMs < 0)
                throw new InvalidOperationException(
                    Fail("negative weight/cooldown"));
            PetActParams.ValidateSpecs(
                def.AsBehavior());
            for (var i = 0; i < def.Steps.Count; i++)
            {
                var s = def.Steps[i];
                var act = resolveAct(s.ActId) ??
                    throw new InvalidOperationException(
                        Fail("step " + i +
                            " unknown act '" +
                            s.ActId + "'"));
                if (!PetChainWaits.Known(s.Wait))
                    throw new InvalidOperationException(
                        Fail("step " + i +
                            " unknown wait '" +
                            s.Wait + "'"));
                if (s.Travel is not ("" or
                        "intercept"))
                    throw new InvalidOperationException(
                        Fail("step " + i +
                            " unknown travel '" +
                            s.Travel + "'"));
                if (s.TimeoutMs < 0)
                    throw new InvalidOperationException(
                        Fail("step " + i +
                            " negative timeoutMs"));
                foreach (var kv in s.StringParams)
                {
                    var spec = act.Params
                        .FirstOrDefault(p =>
                            p.Key == kv.Key) ??
                        throw new InvalidOperationException(
                            Fail("step " + i +
                                " string param '" +
                                kv.Key +
                                "' not declared by " +
                                s.ActId));
                    if (spec.Kind != "choice" ||
                        spec.Options.All(o =>
                            o.Value != kv.Value))
                        throw new InvalidOperationException(
                            Fail("step " + i +
                                " string param '" +
                                kv.Key + "' value '" +
                                kv.Value +
                                "' is not a declared " +
                                "choice of " + s.ActId));
                }
                foreach (var kv in s.Params)
                {
                    var spec = act.Params
                        .FirstOrDefault(p =>
                            p.Key == kv.Key) ??
                        throw new InvalidOperationException(
                            Fail("step " + i +
                                " param '" + kv.Key +
                                "' not declared by " +
                                s.ActId));
                    if (spec.IsString)
                        throw new InvalidOperationException(
                            Fail("step " + i +
                                " param '" + kv.Key +
                                "' is a choice; use " +
                                "strings"));
                    if (kv.Value.Min < spec.Min ||
                        kv.Value.Max > spec.Max ||
                        kv.Value.Max < kv.Value.Min)
                        throw new InvalidOperationException(
                            Fail("step " + i +
                                " param '" + kv.Key +
                                "' range outside " +
                                "declared " + spec.Min +
                                ".." + spec.Max));
                }
            }
            if (def.LoopFrom >= def.Steps.Count)
                throw new InvalidOperationException(
                    Fail("loopFrom past steps"));
        }

        // weighted chain sample for a trigger pool,
        // same affinity/form math as acts; cooldown
        // + disabled + editor weight gate entry only
        public static PetChainDef? Sample(
            IReadOnlyList<PetChainDef> chains,
            string trigger, BatteryParams? batt,
            string form,
            IReadOnlyDictionary<string, long> lastRun,
            long nowMs,
            IReadOnlyCollection<string> disabled,
            IReadOnlyDictionary<string, double>
                editorWeights,
            Func<double> rng)
        {
            var pool = chains.Where(c =>
                c.Triggers.Contains(trigger) &&
                c.Weight > 0 &&
                !disabled.Contains(c.Id) &&
                !(editorWeights.TryGetValue(c.Id,
                    out var m) && !(m > 0)) &&
                !(lastRun.TryGetValue(c.Id,
                    out var last) &&
                  nowMs - last < c.CooldownMs))
                .ToList();
            if (pool.Count == 0) return null;
            var weights = pool.Select(c =>
            {
                var w = c.Weight *
                    PetForms.AffinityFactor(c.Form,
                        form);
                if (editorWeights.TryGetValue(
                        c.Id, out var m))
                    w *= Math.Max(0, m) / 100;
                if (batt != null)
                    foreach (var pair in c.Affinity)
                        w *= 1 + pair.Value *
                            batt.Get(pair.Key);
                return w;
            }).ToList();
            var roll = rng() * weights.Sum();
            for (var i = 0; i < pool.Count; i++)
            {
                roll -= weights[i];
                if (roll <= 0) return pool[i];
            }
            return pool[pool.Count - 1];
        }

        // wind-down entry: battery picks how deep
        // (droop high = start at loaf/sleep)
        public static int WindDownEntry(
            BatteryParams? batt)
        {
            var droop = batt?.Droop ?? 0;
            if (droop > 0.75) return 2;
            if (droop > 0.45) return 1;
            return 0;
        }
    }

    // toy trajectory prediction: simulate the exact
    // PetToy.Step physics on a clone, substepped, so
    // prediction and physics cannot drift apart.
    public static class PetToyTrajectory
    {
        public sealed class Point
        {
            public double T, X, Y, Vx, Vy;
            public bool Settled;
        }

        public static List<Point> Predict(
            double x, double y, double vx, double vy,
            double radius, PetRect bounds,
            double horizonSec = 3.0,
            bool wrap = false)
        {
            var toy = new PetToy
            {
                X = x, Y = y, Vx = vx, Vy = vy,
                Radius = radius, Visible = true,
            };
            var points = new List<Point>();
            const double dt = 1.0 / 240;
            var steps = (int)(horizonSec / dt);
            for (var i = 0; i <= steps; i++)
            {
                points.Add(new Point
                {
                    T = i * dt,
                    X = toy.X, Y = toy.Y,
                    Vx = toy.Vx, Vy = toy.Vy,
                    Settled = toy.Vx == 0 &&
                        toy.Vy == 0,
                });
                if (toy.Vx == 0 && toy.Vy == 0 &&
                    i > 0)
                    break;
                toy.Step(dt, bounds, wrap);
            }
            return points;
        }

        // intercept: earliest trajectory point the
        // pet can reach by the time the toy is there
        // (travel time at petSpeed, small grace),
        // preferring points where the toy is slow or
        // descending into paw range. falls back to
        // the settle point (go get it where it lands).
        // wrapWidth > 0: travel distance is
        // toroidal, so the intercept routes
        // through the wall when that is shorter
        // (slice 3; chain definition unchanged).
        // the returned point stays canonical; the
        // movement layer unwraps it nearest the
        // pet.
        public static (double X, double Y, double T)
            Intercept(double petX, double petY,
                double petSpeedDipSec,
                IReadOnlyList<Point> points,
                double wrapWidth = 0)
        {
            if (points.Count == 0)
                return (petX, petY, 0);
            var speed = Math.Max(120, petSpeedDipSec);
            Point? best = null;
            var bestScore = double.MaxValue;
            foreach (var p in points)
            {
                if (p.T < 0.15) continue;
                var dist = PetWrapMath.Distance(
                    petX, petY, p.X, p.Y, wrapWidth);
                var travel = dist / speed;
                if (travel > p.T + 0.35) continue;
                // score: arrival slack mismatch +
                // toy speed penalty (bat a slow ball)
                var toySpeed = Math.Sqrt(
                    p.Vx * p.Vx + p.Vy * p.Vy);
                var score =
                    Math.Abs(p.T - travel) * 2 +
                    toySpeed / 900.0 +
                    (p.Settled ? -0.5 : 0);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = p;
                }
            }
            var pick = best ?? points[points.Count - 1];
            return (pick.X, pick.Y, pick.T);
        }
    }

    // contact batting (oz dec 28): the impulse
    // lands when the paw actually collides with the
    // toy, never on a timer. paw is a moving contact
    // point through windup -> swing -> follow;
    // contact quality (centre vs glancing edge)
    // scales and deflects the impulse; no contact
    // by swing end = whiff, toy untouched.
    public static class PetBatContact
    {
        // swing window in act progress
        public const double SwingStart = 0.42;
        public const double SwingEnd = 0.78;

        // paw centre in body units (facing +1;
        // mirror x for facing -1), strength scales
        // windup pull-back like the pose does
        public static (double X, double Y) PawOffset(
            double progress, double strength)
        {
            var wind = PetBatToy.Windup(strength);
            var p = PetMath.Clamp01(progress);
            // rest paw -> pulled back/up (windup)
            // -> swing arc down/forward to the
            // cat-knock endpoint -> retract
            var rest = (X: 0.18, Y: 0.28);
            var back = (X: 0.18 - 0.22 * wind,
                Y: 0.28 - 0.42 * wind);
            var hit = (X: 0.365, Y: 0.245);
            double Smooth(double t) =>
                t * t * (3 - 2 * PetMath.Clamp01(t));
            if (p < SwingStart)
            {
                var t = Smooth(p / SwingStart);
                return (rest.X + (back.X - rest.X) * t,
                    rest.Y + (back.Y - rest.Y) * t);
            }
            if (p < SwingEnd)
            {
                var t = (p - SwingStart) /
                    (SwingEnd - SwingStart);
                // ease-in: paw accelerates into contact
                var e = t * t;
                return (back.X + (hit.X - back.X) * e,
                    back.Y + (hit.Y - back.Y) * e -
                    Math.Sin(t * Math.PI) * 0.06);
            }
            var u = Smooth((p - SwingEnd) /
                (1 - SwingEnd));
            return (hit.X + (rest.X - hit.X) * u,
                hit.Y + (rest.Y - hit.Y) * u);
        }

        public static (double X, double Y) PawAt(
            double progress, double strength,
            double petX, double petY, double bodyDip,
            double facing)
        {
            var o = PawOffset(progress, strength);
            return (petX + facing * o.X * bodyDip,
                petY + o.Y * bodyDip);
        }

        // collision test + quality 0..1 (1 = centre
        // hit). paw radius scales with body.
        public static double? ContactQuality(
            double pawX, double pawY, double toyX,
            double toyY, double toyRadius,
            double bodyDip)
        {
            var pawR = Math.Max(10, bodyDip * 0.16);
            var reach = toyRadius + pawR;
            var d = Math.Sqrt(
                Math.Pow(pawX - toyX, 2) +
                Math.Pow(pawY - toyY, 2));
            if (d > reach) return null;
            return PetMath.Clamp01(1 - d / reach);
        }

        // impulse from params scaled by contact
        // quality; glancing contact deflects the
        // launch angle away from the offset side
        public static (double Vx, double Vy) Impulse(
            double strength, double angleDeg,
            double dirSign, double quality,
            double offsetSign)
        {
            var q = PetMath.Clamp01(quality);
            var scale = 0.30 + 0.70 * q;
            var deflect = (1 - q) * 28 *
                (offsetSign < 0 ? -1 : 1);
            var (vx, vy) = PetBatToy.Impulse(
                strength, angleDeg + deflect,
                dirSign);
            return (vx * scale, vy * scale);
        }
    }
}
