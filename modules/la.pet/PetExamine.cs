using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Laplaya.Core.Pet;

namespace CasuDeck.LaPet
{
    // examine-content (oz dec 21 00:45 cst idea):
    // the cat finds a block/chunk of content on
    // screen and examines it like a mouse --
    // approach the block edge, stare/curious, paw
    // tap/bat the edge, rub against it, knock
    // attempt. module-declared behaviour merged
    // into the registry window, cat-perch shape:
    // probability persists in behavior_params
    // (core action_weights drops unknown ids),
    // no core/contracts/shell seam, publishes on
    // the la.pet module channel.
    //
    // geometry only, local only: targets come
    // from the same edge segments surface
    // perching uses (window rects by default,
    // uia bounds only under surface_perching=uia;
    // PetPerchProbe privacy lines -- bounding
    // rects + control types, never names/text).
    // segments live in memory for the act and are
    // dropped; nothing content-shaped is read,
    // logged, persisted or transmitted. the knock
    // is a paw swing at the edge, visual only --
    // it never clicks, drags or moves anything
    // on screen.
    public enum PetExaminePhase
    {
        Approach,
        Stare,
        Tap,
        Rub,
        Knock,
        Settle,
    }

    public sealed class PetExamineTarget
    {
        public PetEdgeSegment Segment =
            new PetEdgeSegment();
        // paw contact point on the block edge
        public double EdgeX, EdgeY;
        // pet centre where the paw lands on the
        // edge point (PetContact geometry)
        public double CentreX, CentreY;
        // +1 block is to his right, -1 to his left
        public int Facing = 1;
        public double Score;
        public PetRectD BodyRect;
    }

    public static class PetExamine
    {
        public const string BehaviorId =
            "examine-content";
        public const string Kind = "examine-content";

        // defaults tacitus inference, labelled in
        // the registry window: rarer than perch
        // (it travels + performs at content),
        // 10-20s covers approach + sequence.
        public static readonly PetBehavior Behavior =
            new PetBehavior
            {
                Id = BehaviorId,
                Kind = Kind,
                Triggers = new[] { "idle" },
                MinClicks = 0,
                Weight = 0.9,
                CooldownMs = 150000,
                DurMs = 14000,
                DurMinMs = 10000,
                DurMaxMs = 20000,
                Affinity = new Dictionary<string,
                    double>
                {
                    ["calm"] = 1,
                    ["sparkle"] = 2,
                },
                Invented = true,
                Form = PetForms.Cat,
                Movement = PetMovement.Stay,
            };

        // content preference: text lines and
        // element/image edges are blocks; window
        // furniture is a chunk only when nothing
        // better exists; taskbar / work-area are
        // not content and never target.
        private static double KindBase(
            PetEdgeKind k) => k switch
            {
                PetEdgeKind.UiaTextLine => 1.00,
                PetEdgeKind.UiaElementBottom => 0.94,
                PetEdgeKind.UiaImageBottom => 0.90,
                PetEdgeKind.UiaImageTop => 0.86,
                PetEdgeKind.UiaElementTop => 0.80,
                PetEdgeKind.PixelEdge => 0.72,
                PetEdgeKind.WindowBottom => 0.55,
                PetEdgeKind.WindowTop => 0.48,
                _ => -1,
            };

        // contact points tried per segment: near
        // each end (cat beside the block, paw on
        // its corner/edge) and thirds. facing
        // points into the block from the contact.
        private static IEnumerable<(double X,
            int Facing)> ContactXs(
            PetEdgeSegment s, double body)
        {
            var inset = Math.Min(body * 0.22,
                s.Length * 0.3);
            yield return (s.X1 + inset, 1);
            yield return (s.X2 - inset, -1);
            yield return (s.X1 + s.Length / 3, 1);
            yield return (s.X2 - s.Length / 3, -1);
        }

        // score every contact; hard rejects first
        // (cursor/caret/active-input coverage,
        // occlusion, off-work-area), then
        // preference. stricter than perch on
        // active input: any target whose body or
        // paw point overlaps the focused element
        // is refused -- he examines content, he
        // does not paw at where oz is typing.
        public static List<PetExamineTarget> Score(
            IReadOnlyList<PetEdgeSegment> segments,
            PetPerchContext ctx, Func<double> rng)
        {
            var body = Math.Max(40, ctx.Body);
            var outv = new List<PetExamineTarget>();
            foreach (var s in segments)
            {
                var kindBase = KindBase(s.Kind);
                if (kindBase < 0) continue;
                // a chunk worth examining is at
                // least paw-scale wide; stubby
                // segments read as noise
                if (s.Length < body * 0.55) continue;
                foreach (var (edgeX, facing) in
                    ContactXs(s, body))
                {
                    var (cx, cy) = PetContact
                        .CentreFor("cat-poke", edgeX,
                            s.Y, body, facing);
                    var rect = PetPerch.BodyRectFor(
                        cx, cy, body);
                    if (!ctx.WorkArea.IsEmpty &&
                        (rect.Y < ctx.WorkArea.Y - 6 ||
                         rect.X < ctx.WorkArea.X - 24 ||
                         rect.Right >
                             ctx.WorkArea.Right + 24 ||
                         rect.Bottom >
                             ctx.WorkArea.Bottom + 24))
                        continue;
                    // never cover or paw at the
                    // cursor: inflated body, centre
                    // radius, and paw-point radius
                    if (rect.Inflate(28).Contains(
                            ctx.CursorX, ctx.CursorY))
                        continue;
                    var cdx = ctx.CursorX - cx;
                    var cdy = ctx.CursorY - cy;
                    var cursorDist = Math.Sqrt(
                        cdx * cdx + cdy * cdy);
                    if (cursorDist < body * 0.95)
                        continue;
                    var pdx = ctx.CursorX - edgeX;
                    var pdy = ctx.CursorY - s.Y;
                    if (Math.Sqrt(pdx * pdx +
                            pdy * pdy) < body * 0.55)
                        continue;
                    // never cover the typing caret,
                    // body or paw point
                    if (ctx.Caret is { } caret &&
                        (rect.Inflate(18)
                            .Intersects(caret) ||
                         caret.Inflate(body * 0.3)
                            .Contains(edgeX, s.Y)))
                        continue;
                    // active input: focused element
                    // overlap refuses outright
                    var focusFrac = 0.0;
                    if (ctx.Focus is { } focus &&
                        !focus.IsEmpty)
                    {
                        focusFrac = rect.OverlapArea(
                            focus) /
                            Math.Max(1,
                                rect.W * rect.H);
                        if (focusFrac > 0.04 ||
                            focus.Inflate(12).Contains(
                                edgeX, s.Y))
                            continue;
                    }
                    // occlusion: a front window over
                    // the body means the edge is not
                    // visible there
                    var occluded = 0.0;
                    foreach (var o in ctx.Occluders)
                    {
                        if (o.Z >= s.Z) continue;
                        if (o.SourceKey ==
                            s.SourceKey) continue;
                        occluded += rect.OverlapArea(
                            o.Rect);
                    }
                    var occFrac = occluded /
                        Math.Max(1, rect.W * rect.H);
                    if (occFrac > 0.12) continue;

                    var score = kindBase;
                    if (s.Foreground) score += 0.10;
                    // chunk fit: block a bit wider
                    // than the cat reads best
                    score += 0.12 * PetMath.Clamp01(
                        s.Length / (body * 1.8));
                    // corner contacts read as
                    // examining a chunk, mid-edge
                    // as sitting on a line
                    var endDist = Math.Min(
                        edgeX - s.X1, s.X2 - edgeX);
                    score += 0.16 * PetMath.Clamp01(
                        1 - endDist / (body * 0.9));
                    var dx = cx - ctx.PetX;
                    var dy = cy - ctx.PetY;
                    var dist = Math.Sqrt(dx * dx +
                        dy * dy);
                    score -= 0.30 * PetMath.Clamp01(
                        dist / 1400);
                    score += 0.08 * PetMath.Clamp01(
                        (cursorDist - body) /
                        (body * 2));
                    score -= occFrac * 0.8;
                    score += rng() * 0.05;
                    outv.Add(new PetExamineTarget
                    {
                        Segment = s,
                        EdgeX = edgeX,
                        EdgeY = s.Y,
                        CentreX = cx,
                        CentreY = cy,
                        Facing = facing,
                        Score = score,
                        BodyRect = rect,
                    });
                }
            }
            outv.Sort((a, b) =>
                b.Score.CompareTo(a.Score));
            var kept = new List<PetExamineTarget>();
            foreach (var c in outv)
            {
                if (kept.Any(k =>
                        k.Segment.SourceKey ==
                            c.Segment.SourceKey &&
                        k.Segment.Kind ==
                            c.Segment.Kind &&
                        Math.Abs(k.EdgeX - c.EdgeX) <
                            body * 0.5 &&
                        Math.Abs(k.EdgeY - c.EdgeY) <
                            4))
                    continue;
                kept.Add(c);
                if (kept.Count >= 24) break;
            }
            return kept;
        }

        // follow a live target against fresh
        // segments (window movement); gone or
        // jumped far = block lost, caller leaves.
        public static PetExamineTarget? Follow(
            PetExamineTarget current,
            IReadOnlyList<PetEdgeSegment> fresh,
            double body)
        {
            PetEdgeSegment? best = null;
            var bestDelta = double.MaxValue;
            foreach (var s in fresh)
            {
                if (s.SourceKey !=
                        current.Segment.SourceKey ||
                    s.Kind != current.Segment.Kind)
                    continue;
                var delta = Math.Abs(s.Y -
                    current.Segment.Y) +
                    Math.Abs(s.X1 -
                        current.Segment.X1) * 0.5;
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = s;
                }
            }
            if (best == null || bestDelta > 240)
                return null;
            var edgeX = PetMath.Clamp(
                current.EdgeX +
                    (best.X1 - current.Segment.X1),
                best.X1 + body * 0.08,
                Math.Max(best.X1 + body * 0.08,
                    best.X2 - body * 0.08));
            var (cx, cy) = PetContact.CentreFor(
                "cat-poke", edgeX, best.Y, body,
                current.Facing);
            return new PetExamineTarget
            {
                Segment = best,
                EdgeX = edgeX,
                EdgeY = best.Y,
                CentreX = cx,
                CentreY = cy,
                Facing = current.Facing,
                Score = current.Score,
                BodyRect = PetPerch.BodyRectFor(
                    cx, cy, body),
            };
        }

        // fixed-vocabulary audit line, perch shape:
        // mode/state/edge/phase/counts/cost only.
        // no coordinates, source keys, titles, text.
        public static string DescribeForAudit(
            PetPerchMode mode, string state,
            PetEdgeKind? kind,
            PetExaminePhase? phase, int candidates,
            double probeMs, int probeNodes) =>
            "examine mode=" +
            PetPerchConfig.ModeName(mode) +
            " state=" + state +
            " edge=" + (kind?.ToString() ?? "none") +
            " phase=" +
            (phase?.ToString().ToLowerInvariant() ??
                "none") +
            " candidates=" + candidates +
            " probe_ms=" + probeMs.ToString("0",
                CultureInfo.InvariantCulture) +
            " probe_nodes=" + probeNodes;
    }

    // sequence timeline over act progress 0..1:
    // approach -> stare/curious -> paw taps ->
    // rub (optional) -> knock attempt (optional)
    // -> settle. rub/knock shares are params
    // (0 = phase skipped, its time goes to
    // stare/tap); taps param cycles the poke pose
    // inside the tap phase.
    public static class PetExamineSequence
    {
        public static (PetExaminePhase Phase,
            double PhaseProgress) PhaseAt(
            double progress, bool rub, bool knock)
        {
            var p = PetMath.Clamp01(progress);
            // boundaries; skipped phases collapse
            var approachEnd = 0.24;
            var stareEnd = approachEnd +
                (rub && knock ? 0.16
                    : rub || knock ? 0.20 : 0.26);
            var tapEnd = stareEnd +
                (rub && knock ? 0.24
                    : rub || knock ? 0.28 : 0.34);
            var rubEnd = rub
                ? tapEnd + (knock ? 0.16 : 0.20)
                : tapEnd;
            var knockEnd = knock
                ? rubEnd + 0.12 : rubEnd;
            (PetExaminePhase, double, double)[] spans =
            {
                (PetExaminePhase.Approach, 0,
                    approachEnd),
                (PetExaminePhase.Stare, approachEnd,
                    stareEnd),
                (PetExaminePhase.Tap, stareEnd,
                    tapEnd),
                (PetExaminePhase.Rub, tapEnd, rubEnd),
                (PetExaminePhase.Knock, rubEnd,
                    knockEnd),
                (PetExaminePhase.Settle, knockEnd, 1),
            };
            foreach (var (phase, lo, hi) in spans)
            {
                if (hi <= lo) continue;
                if (p < hi || phase ==
                    PetExaminePhase.Settle)
                    return (phase,
                        PetMath.Clamp01(
                            (p - lo) /
                            Math.Max(0.001, hi - lo)));
            }
            return (PetExaminePhase.Settle, 1);
        }

        // core cat pose kind per phase (canvas
        // blends it over the sitting form); tap
        // cycles once per tap, knock is one swing
        public static string PoseKind(
            PetExaminePhase phase) => phase switch
            {
                PetExaminePhase.Stare =>
                    "cat-curious",
                PetExaminePhase.Tap => "cat-poke",
                PetExaminePhase.Rub => "cat-rub",
                PetExaminePhase.Knock => "cat-knock",
                _ => "cat-curious",
            };

        public static double PoseProgress(
            PetExaminePhase phase,
            double phaseProgress, int taps)
        {
            if (phase == PetExaminePhase.Tap)
            {
                var cycles = Math.Max(1, taps);
                var x = phaseProgress * cycles;
                return x - Math.Floor(x);
            }
            return phaseProgress;
        }

        // desired centre per phase: approach
        // stages off the block (facing side,
        // raised), stare closes half the gap,
        // tap/rub/knock/settle hold the contact
        // centre so the paw lands on the edge.
        public static (double X, double Y)
            DesiredCentre(PetExamineTarget target,
                PetExaminePhase phase,
                double phaseProgress, double body)
        {
            var stage = body * 0.42;
            return phase switch
            {
                PetExaminePhase.Approach => (
                    target.CentreX -
                        target.Facing * stage *
                        (1 - phaseProgress * 0.55),
                    target.CentreY -
                        body * 0.10 *
                        (1 - phaseProgress)),
                PetExaminePhase.Stare => (
                    target.CentreX -
                        target.Facing * stage * 0.45 *
                        (1 - phaseProgress),
                    target.CentreY),
                _ => (target.CentreX,
                    target.CentreY),
            };
        }
    }
}
