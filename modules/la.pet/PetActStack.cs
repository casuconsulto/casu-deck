using System;
using System.Collections.Generic;
using System.Linq;

namespace CasuDeck.LaPet
{
    // act stacking (oz dec 19 14:02 cst: "clicking
    // seems to interrupt running animations. what if
    // animations could stack lol"). desktop divergence
    // from web single-act: concurrent acts compose --
    // transforms sum/multiply in the canvas, overlays
    // layer, each act own start/duration, expired drop
    // out. clicking never replaces a running act.
    //
    // exclusive kinds clear the stack and run alone:
    // explode (body is glyphs in flight, nothing to
    // compose with), scatter (whole-cloud fling +
    // scar), nap (sleep state; a hop during nap reads
    // as a bug), melt (whole-form reform). everything
    // else stacks. same act re-sampled refreshes its
    // start instead of duplicating (two spins at
    // different phases cancel into mush). cap eviction
    // drops the oldest act. poke flinch is an impulse
    // (poke amp in the shell), never an act slot, so
    // it layers over anything and cancels nothing.
    public sealed class PetActInstance
    {
        public PetBehavior Behavior = null!;
        public long StartMs;
        public int DurMs;
        // instance parameter values (parametric
        // slice 1): resolved at StartAct from
        // sampled/pinned/explicit layers
        public IReadOnlyDictionary<string, double>
            Params = new Dictionary<string, double>();
        public double Param(string key,
            double fallback = 0) =>
            Params.TryGetValue(key, out var v)
                ? v : fallback;
        // string instance params (slice 6):
        // choice/emoji values -- mode, fill, emoji
        // codepoint hex, morph target
        public IReadOnlyDictionary<string, string>
            StringParams =
            new Dictionary<string, string>();
        public string ParamText(string key,
            string fallback = "") =>
            StringParams.TryGetValue(key, out var v)
                ? v : fallback;
        public double Progress(long nowMs) => DurMs <= 0
            ? 1
            : Math.Min(1,
                (nowMs - StartMs) / (double)DurMs);
        public double Envelope(long nowMs) =>
            Math.Sin(Math.PI * Progress(nowMs));
    }

    public sealed class PetActStack
    {
        public static readonly string[] ExclusiveKinds =
            { "explode", "scatter", "nap", "melt",
              // sleep curl is a sleep state like nap
              // (cat acts, oz dec 19 14:46 cst)
              "cat-curl" };

        public static bool IsExclusive(PetBehavior b) =>
            ExclusiveKinds.Contains(b.Kind);

        private readonly List<PetActInstance> _acts =
            new();
        public int Cap = 5;

        public IReadOnlyList<PetActInstance> Acts =>
            _acts;
        public int Count => _acts.Count;
        public bool HasExclusive =>
            _acts.Any(a => IsExclusive(a.Behavior));
        public bool HasKind(string kind) =>
            _acts.Any(a => a.Behavior.Kind == kind);
        public PetActInstance? ByKind(string kind) =>
            _acts.LastOrDefault(
                a => a.Behavior.Kind == kind);

        // prune expired; returns true if any dropped
        public bool Prune(long nowMs) =>
            _acts.RemoveAll(
                a => a.Progress(nowMs) >= 1) > 0;

        // add an act. returns the instance, or null if
        // refused (non-exclusive while an exclusive act
        // owns the body). exclusive clears the stack.
        // same id refreshes. over cap evicts oldest.
        public PetActInstance? Add(PetBehavior act,
            long nowMs, int? durMs = null,
            IReadOnlyDictionary<string, double>?
                parms = null,
            IReadOnlyDictionary<string, string>?
                stringParms = null)
        {
            Prune(nowMs);
            if (IsExclusive(act)) _acts.Clear();
            else if (HasExclusive) return null;
            var existing = _acts.FirstOrDefault(
                a => a.Behavior.Id == act.Id);
            if (existing != null)
            {
                existing.StartMs = nowMs;
                existing.DurMs = durMs ?? act.DurMs;
                if (parms != null)
                    existing.Params = parms;
                if (stringParms != null)
                    existing.StringParams =
                        stringParms;
                return existing;
            }
            var inst = new PetActInstance
            {
                Behavior = act,
                StartMs = nowMs,
                DurMs = durMs ?? act.DurMs,
                Params = parms ??
                    new Dictionary<string, double>(),
                StringParams = stringParms ??
                    new Dictionary<string, string>(),
            };
            _acts.Add(inst);
            var cap = Math.Max(1, Cap);
            while (_acts.Count > cap)
                _acts.RemoveAt(0);
            return inst;
        }

        public void Clear() => _acts.Clear();
        public void Remove(string id) =>
            _acts.RemoveAll(a => a.Behavior.Id == id);
    }

    // composition math, pure so tests pin it: offsets
    // sum, rotation sums, scale multiplies, droop/amp
    // take max. canvas applies exactly this.
    public readonly struct PetActTransform
    {
        public readonly double OffsetX, OffsetY;
        public readonly double RotateDeg, Scale;
        public readonly double Droop, Amp, GhostAlpha;
        // echo params (slice 6 part 2): ghost
        // count / offset scale / delay phase
        public readonly int GhostCount;
        public readonly double GhostOffset;
        public readonly double GhostDelay;
        public PetActTransform(double ox, double oy,
            double rot, double scale, double droop,
            double amp, double ghost,
            int ghostCount = 1,
            double ghostOffset = 1,
            double ghostDelay = 0)
        {
            OffsetX = ox; OffsetY = oy; RotateDeg = rot;
            Scale = scale; Droop = droop; Amp = amp;
            GhostAlpha = ghost;
            GhostCount = ghostCount;
            GhostOffset = ghostOffset;
            GhostDelay = ghostDelay;
        }
    }

    public static class PetActCompose
    {
        // size = pet window size in dips; progress per
        // act from its own clock.
        public static PetActTransform Compose(
            IReadOnlyList<PetActInstance> acts,
            long nowMs, double size, double baseAmp,
            double baseDroop)
        {
            double ox = 0, oy = 0, rot = 0, scale = 1;
            var droop = baseDroop;
            var amp = baseAmp;
            var ghost = 0.0;
            var ghostCount = 1;
            var ghostOffset = 1.0;
            var ghostDelay = 0.0;
            foreach (var inst in acts)
            {
                var p = inst.Progress(nowMs);
                var env = Math.Sin(Math.PI * p);
                switch (inst.Behavior.Kind)
                {
                    case "hop":
                        oy += -Math.Sin(Math.PI * p) *
                            size * 0.22;
                        break;
                    case "wave":
                        ox += Math.Sin(p * Math.PI * 4) *
                            size * 0.06 * env;
                        break;
                    case "spin":
                        // full turn in place over the
                        // act, not forth-and-back
                        // (slice 1 read as sitting
                        // still). spin stays put;
                        // barrel-roll travels.
                        rot += p * 360;
                        break;
                    case "barrel-roll":
                        // direction/revolutions/travel
                        // params (slice 6 part 2)
                        var bDir = inst.ParamText(
                            "direction", "right")
                            == "left" ? -1 : 1;
                        var bRev = inst.Param(
                            "revolutions", 1);
                        var bTravel = inst.Param(
                            "travel", 100) / 100;
                        // oz dec 19 16:35 cst: barrel
                        // roll and spin were the same
                        // motion (kind spin). now spin
                        // = in-place rotation, barrel
                        // roll = rotation + lateral
                        // travel arc (arc-relative
                        // movement component), landing
                        // back at the anchor.
                        rot += bDir * p * 360 * bRev;
                        ox += bDir *
                            Math.Sin(Math.PI * p) *
                            size * 0.45 * bTravel;
                        oy += -Math.Sin(Math.PI * p) *
                            size * 0.18 * bTravel;
                        break;
                    case "nap":
                    case "yawn":
                        droop = Math.Max(droop, env);
                        break;
                    case "hiccup":
                        if (p is > 0.45 and < 0.6)
                            oy += -size * 0.09;
                        break;
                    case "scatter":
                        amp = Math.Max(amp, env);
                        break;
                    case "echo":
                        // delay/count/offset params
                        // (slice 6 part 2): delay
                        // shifts the ghost envelope
                        // phase, count stacks ghosts,
                        // offset scales separation
                        var eDelay = inst.Param(
                            "delay", 300) / 1000;
                        var eP = PetMath.Clamp01(
                            p - eDelay * 0.25);
                        ghost = Math.Max(ghost,
                            0.35 * Math.Sin(
                                Math.PI * eP));
                        ghostCount = Math.Max(
                            ghostCount, (int)Math.Round(
                                inst.Param("count", 2)));
                        ghostOffset = inst.Param(
                            "offset", 100) / 100;
                        ghostDelay = eDelay;
                        break;
                    case "melt":
                        oy += env * size * 0.08;
                        scale *= 1 + env * 0.12;
                        break;
                    case "shrink":
                        scale *= 1 - 0.72 * env;
                        break;
                    case "loop":
                        // radius/revolutions params
                        // (slice 6 part 2); center
                        // param is the window's
                        // movement target
                        var oRev = inst.Param(
                            "revolutions", 1);
                        var oRad = inst.Param(
                            "radius", 100) / 100;
                        ox += Math.Cos(
                                p * Math.PI * 2 * oRev) *
                            size * 0.3 * oRad;
                        oy += Math.Sin(
                                p * Math.PI * 2 * oRev) *
                            size * 0.22 * oRad;
                        break;
                    case "dive":
                        oy += Math.Sin(Math.PI * p) *
                            size * 0.5;
                        break;
                    case "flinch":
                        amp = Math.Max(amp, env * 0.8);
                        break;
                    case "toy":
                    case "toy-carry":
                    case "toy-catch":
                        oy += -Math.Sin(Math.PI * p) *
                            size * 0.10;
                        break;
                    // cat acts (oz dec 19 14:46 cst):
                    // shape/motion only, never colour.
                    // movement (run up to cursor/toy)
                    // is the shell's; these compose
                    // over it like every act.
                    case "cat-rub":
                        // cheek-rub sway + purr shiver;
                        // arc-cursor movement carries
                        // the travel, transform is the
                        // lean only (oz dec 19 20:01:
                        // geometric-transform feel)
                        ox += Math.Sin(p * Math.PI * 4) *
                            size * 0.03 * env;
                        rot += Math.Sin(p * Math.PI * 4) *
                            4 * env;
                        amp = Math.Max(amp, 0.18 * env);
                        break;
                    case "cat-poke":
                        // bat taps: three quick dips
                        oy += Math.Pow(Math.Max(0,
                            Math.Sin(p * Math.PI * 3)),
                            3) * size * 0.04 * env;
                        break;
                    case "cat-curious":
                        // head tilt + sniff bob
                        rot += Math.Sin(p * Math.PI * 2) *
                            6 * env;
                        oy += Math.Sin(p * Math.PI * 6) *
                            size * 0.02 * env;
                        break;
                    case "cat-knead":
                        // biscuit paws: alternating
                        // press squash
                        var press = Math.Abs(
                            Math.Sin(p * Math.PI * 4));
                        oy += press * size * 0.025 * env;
                        scale *= 1 - 0.025 * press * env;
                        break;
                    case "cat-loaf":
                        // density pose carries the loaf
                        // (tucked paws, tail wrap, wide
                        // flat body -- oz dec 19: "the
                        // loaf is just shrinking");
                        // transform only settles him
                        scale *= 1 - 0.05 * env;
                        oy += env * size * 0.04;
                        droop = Math.Max(droop,
                            0.5 * env);
                        break;
                    case "cat-stretch":
                        scale *= 1 + 0.08 * env;
                        oy += -env * size * 0.04;
                        rot += Math.Sin(Math.PI * p) * 3;
                        break;
                    case "cat-flick":
                        // tail moves, body does not
                        // (oz dec 19 20:01: "the whole
                        // body shakes too for some
                        // reason"): density tail flicks,
                        // transform is a barely-there
                        // counter-lean only
                        ox += Math.Sin(p * Math.PI * 6) *
                            size * 0.006 * env;
                        rot += Math.Sin(p * Math.PI * 6) *
                            1.5 * env;
                        break;
                    case "cat-zoomies":
                        amp = Math.Max(amp, 0.6 * env);
                        oy += -Math.Abs(Math.Sin(
                            p * Math.PI * 4)) *
                            size * 0.07 * env;
                        break;
                    case "cat-stare":
                        // stillness is the act; slight
                        // swell so it reads deliberate
                        scale *= 1 + 0.03 * env;
                        break;
                    case "cat-knock":
                        // bat-toy swing mid-act,
                        // scaled by strength param
                        // windup (slice 1): barely-
                        // touch barely leans, full
                        // send throws the shoulder
                        var wind = PetBatToy.Windup(
                            inst.Param("strength",
                                50));
                        ox += Math.Sin(p * Math.PI) *
                            size * 0.05 * env * wind;
                        rot += Math.Sin(p * Math.PI) *
                            4 * env * wind;
                        break;
                    case "cat-curl":
                        scale *= 1 - 0.12 * env;
                        oy += env * size * 0.04;
                        rot += 6 * env;
                        droop = Math.Max(droop, env);
                        break;
                    case "cat-pounce":
                        // stalk low, crouch squash +
                        // butt-wiggle, launch stretch
                        // + arc lift, land squash
                        // (slice 6 part 2)
                        var ph = PetPounce.Phase(p);
                        if (ph == "stalk")
                        {
                            oy += size * 0.05 * env;
                            scale *= 1 - 0.06 * env;
                        }
                        else if (ph == "crouch")
                        {
                            oy += size * 0.08;
                            scale *= 0.92;
                            ox += Math.Sin(
                                    p * Math.PI * 18) *
                                size * 0.035;
                            rot += Math.Sin(
                                    p * Math.PI * 18) * 3;
                        }
                        else if (ph == "launch")
                        {
                            oy -= PetPounce.ArcLift(p,
                                    inst.Param("arc",
                                        80)) *
                                size * 0.55;
                            scale *= 1.08;
                            rot += Math.Sin(
                                Math.PI * (p - 0.55) /
                                0.25) * -8;
                        }
                        else
                        {
                            var land = Math.Sin(
                                Math.PI *
                                PetMath.Clamp01(
                                    (p - 0.8) / 0.2));
                            oy += land * size * 0.06;
                            scale *= 1 - 0.10 * land;
                            amp = Math.Max(amp,
                                0.25 * land);
                        }
                        break;
                    case "cat-hide-peek":
                        // tuck toward the hiding edge,
                        // only peek fraction shows;
                        // ears/eyes read over it
                        var (hx, hy) =
                            PetHidePeek.Offset(
                                inst.ParamText("edge",
                                    "nearest"),
                                inst.Param("peek", 35),
                                p);
                        ox += hx * size;
                        oy += hy * size;
                        scale *= 1 - 0.08 * env;
                        droop = Math.Max(droop,
                            0.3 * env);
                        break;
                    case "cat-mirror":
                        // lean into the copied motion;
                        // travel is the window's
                        rot += Math.Sin(p * Math.PI * 4) *
                            3 * env;
                        amp = Math.Max(amp, 0.12 * env);
                        break;
                    case "cat-chase-tail":
                        // spin with the circle, faster
                        // than the travel; catch lands
                        // a hop at the end (window
                        // rolls catch, transform hops
                        // on the catch param share)
                        rot += p * 360 * inst.Param(
                            "speed", 110) / 55;
                        oy += -Math.Abs(Math.Sin(
                                p * Math.PI * 6)) *
                            size * 0.05 * env;
                        amp = Math.Max(amp, 0.35 * env);
                        break;
                    case "cat-bonk":
                        // head dip forward + squash at
                        // contact beat
                        var dip = Math.Sin(Math.PI *
                            PetMath.Clamp01(
                                (p - PetBonk.DipStart) /
                                (PetBonk.DipEnd -
                                 PetBonk.DipStart)));
                        ox += dip * size * 0.10 *
                            (0.4 + 0.6 * inst.Param(
                                "strength", 55) / 100);
                        oy += dip * size * 0.05;
                        scale *= 1 - 0.06 * dip;
                        rot += dip * 7;
                        break;
                    case "cat-fall":
                        // dignity param (slice 6 part
                        // 2): dignified = upright
                        // descent, flail = rotation +
                        // amp. gravity owns travel.
                        if (inst.ParamText("dignity",
                                "dignified") == "flail")
                        {
                            rot += Math.Sin(
                                    p * Math.PI * 4) *
                                16 * env;
                            amp = Math.Max(amp,
                                0.5 * env);
                        }
                        else
                            rot += Math.Sin(
                                    p * Math.PI * 2) *
                                3 * env;
                        break;
                }
            }
            return new PetActTransform(ox, oy, rot,
                scale, droop, amp, ghost, ghostCount,
                ghostOffset, ghostDelay);
        }
    }
}
