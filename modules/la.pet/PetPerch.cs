using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Laplaya.Core.Pet;

namespace CasuDeck.LaPet
{
    // surface perching (oz dec 20 21:47/21:48 cst):
    // the cat notices screen content and prefers to
    // sit on actual surfaces -- lines of text, bubble
    // edges, screenshot edges, anything represented
    // as an edge -- tail hanging off the edge.
    // generalized model: every source produces
    // horizontal edge segments (geometry only), one
    // scorer picks a seat, one tail-drape geometry
    // renders the hang. sources, in shipped order:
    //   window/taskbar rects (existing EnumWindows
    //     panes geometry; titles never read)
    //   uia element/text-line bounds (opt-in,
    //     PetPerchProbe; bounding rects only, text
    //     and names are never requested)
    //   pixel edge detection (design + pure detector
    //     here, capture NOT shipped: docs/la-pet.md)
    // module-local on purpose, like the behaviour
    // registry: no core/contracts/shell seam is
    // needed (window rects, caret and uia are all
    // reachable from the module), so this publishes
    // on the la.pet module channel and the deck
    // snapshot does not bump. cat-perch is therefore
    // a module-declared behaviour merged into the
    // registry window; its probability persists in
    // behavior_params because core action_weights
    // parsing drops ids core does not know. ids and
    // param names are stable for a later core move.
    // channel publish: previous run failed core
    // tests before publish, repack-only follow-up
    // cannot carry the new pet version -- this
    // touch forces the module rebuild.
    public enum PetPerchMode
    {
        Off = 0,
        Window = 1,
        Uia = 2,
    }

    public sealed class PetPerchConfig
    {
        // default window, justified in docs/la-pet.md:
        // window/taskbar edges reuse the already-
        // shipped geometry-only EnumWindows probe, so
        // perching is on with zero new observation of
        // other apps. uia text lines are what oz
        // asked to prefer, but probing another
        // process's accessibility tree is a new kind
        // of observation with real perf/hang risk, so
        // it is one explicit step up (keyboard
        // transform precedent), labelled in the
        // behaviour window, with cost in diagnostics
        // so the default can be revisited on evidence.
        public PetPerchMode Mode = PetPerchMode.Window;

        public static string ModeName(PetPerchMode m) =>
            m switch
            {
                PetPerchMode.Off => "off",
                PetPerchMode.Uia => "uia",
                _ => "window",
            };

        public static PetPerchMode ParseMode(
            string? raw) =>
            (raw ?? "").Trim().ToLowerInvariant() switch
            {
                "off" or "none" or "false" =>
                    PetPerchMode.Off,
                "uia" or "text" or "accessibility" =>
                    PetPerchMode.Uia,
                // unknown values fall back to the
                // shipped default, never to uia: a
                // typo must not opt anyone into
                // probing other apps
                _ => PetPerchMode.Window,
            };

        public static PetPerchConfig Parse(
            IReadOnlyDictionary<string, string>? section)
        {
            var c = new PetPerchConfig();
            if (section != null &&
                section.TryGetValue("surface_perching",
                    out var raw))
                c.Mode = ParseMode(raw);
            return c;
        }
    }

    public enum PetEdgeKind
    {
        WindowTop,
        WindowBottom,
        TaskbarTop,
        WorkAreaBottom,
        UiaTextLine,
        UiaElementTop,
        UiaElementBottom,
        UiaImageTop,
        UiaImageBottom,
        // detector-proven only; no capture ships
        PixelEdge,
    }

    // one horizontal edge segment in desktop dips.
    // sourcekey is an opaque in-memory identity
    // (hwnd / uia runtime hash) used only to follow
    // a moving surface and exclude self-occlusion;
    // it is never logged, persisted or transmitted.
    public sealed class PetEdgeSegment
    {
        public double X1, X2, Y;
        public PetEdgeKind Kind;
        public long SourceKey;
        // z-order, lower = closer to viewer; uia
        // segments inherit their window's z
        public int Z;
        public bool Foreground;
        public double Length => Math.Max(0, X2 - X1);
    }

    public readonly struct PetRectD
    {
        public readonly double X, Y, W, H;
        public PetRectD(double x, double y, double w,
            double h)
        {
            X = x; Y = y; W = w; H = h;
        }
        public double Right => X + W;
        public double Bottom => Y + H;
        public bool IsEmpty => W <= 0 || H <= 0;
        public PetRectD Inflate(double d) => new(
            X - d, Y - d, W + 2 * d, H + 2 * d);
        public bool Intersects(PetRectD o) =>
            !IsEmpty && !o.IsEmpty &&
            X < o.Right && o.X < Right &&
            Y < o.Bottom && o.Y < Bottom;
        public double OverlapArea(PetRectD o)
        {
            var w = Math.Min(Right, o.Right) -
                Math.Max(X, o.X);
            var h = Math.Min(Bottom, o.Bottom) -
                Math.Max(Y, o.Y);
            return w > 0 && h > 0 ? w * h : 0;
        }
        public bool Contains(double x, double y) =>
            x >= X && x <= Right && y >= Y &&
            y <= Bottom;
    }

    // a window rect as probed (geometry only)
    public sealed class PetWindowRect
    {
        public PetRectD Rect;
        public long SourceKey;
        public int Z;
        public bool Foreground;
        public bool Taskbar;
    }

    public sealed class PetPerchContext
    {
        public double PetX, PetY;
        // body size in dips (size_px * float scale);
        // field unit == body, seat offset derives
        public double Body = 150;
        public bool Loaf;
        public double CursorX, CursorY;
        public PetRectD? Caret;
        // focused-element bounds (active input)
        public PetRectD? Focus;
        public PetRectD WorkArea;
        // rects in front of / behind candidates for
        // occlusion; z lower = closer to viewer
        public IReadOnlyList<PetWindowRect> Occluders =
            Array.Empty<PetWindowRect>();
    }

    public sealed class PetPerchCandidate
    {
        public PetEdgeSegment Segment =
            new PetEdgeSegment();
        // pet centre when seated
        public double SeatX, SeatY;
        // -1 tail hangs off the left end, +1 right
        public int TailSide = 1;
        public double Score;
        public PetRectD BodyRect;
    }

    public static class PetPerch
    {
        public const string BehaviorId = "cat-perch";
        public const string Kind = "cat-perch";

        // module-declared registry entry (see header).
        // weight/cooldown/duration are the registry
        // defaults the behaviour window shows; the
        // idle sampler in PetWindow rolls against
        // weight * probability% like core sampling.
        public static readonly PetBehavior Behavior =
            new PetBehavior
            {
                Id = BehaviorId,
                Kind = Kind,
                Triggers = new[] { "idle" },
                MinClicks = 0,
                Weight = 1.1,
                CooldownMs = 120000,
                DurMs = 30000,
                DurMinMs = 18000,
                DurMaxMs = 60000,
                Affinity = new Dictionary<string,
                    double>
                {
                    ["calm"] = 2,
                    ["droop"] = 1,
                },
                Invented = true,
                Form = PetForms.Cat,
                Movement = PetMovement.Stay,
            };

        // sitting base: haunch ellipse bottom 0.44,
        // paws 0.453 (core CatDensity); loaf body
        // scaleY 0.8 settles the base to ~0.40.
        // field units == body dips.
        public static double SeatOffset(double body,
            bool loaf) => body * (loaf ? 0.40 : 0.44);

        public static PetRectD BodyRectFor(
            double seatX, double seatY, double body) =>
            new(seatX - body * 0.31,
                seatY - body * 0.52,
                body * 0.62, body * 0.96);

        // window rects -> edge segments. top edge is
        // the titlebar perch (body above the window,
        // tail drapes down the titlebar face or off
        // the end); bottom edge is the bubble/card
        // shape at window scale (body over the lower
        // window, tail hangs below it) and scores
        // lower for covering content. taskbar top is
        // its own kind; work-area bottom is the
        // always-there fallback ledge.
        public static List<PetEdgeSegment>
            SegmentsFromWindows(
                IReadOnlyList<PetWindowRect> windows,
                PetRectD workArea)
        {
            var segs = new List<PetEdgeSegment>();
            foreach (var w in windows)
            {
                if (w.Rect.W < 72 || w.Rect.H < 30)
                    continue;
                segs.Add(new PetEdgeSegment
                {
                    X1 = w.Rect.X, X2 = w.Rect.Right,
                    Y = w.Rect.Y,
                    Kind = w.Taskbar
                        ? PetEdgeKind.TaskbarTop
                        : PetEdgeKind.WindowTop,
                    SourceKey = w.SourceKey,
                    Z = w.Z,
                    Foreground = w.Foreground,
                });
                if (!w.Taskbar)
                    segs.Add(new PetEdgeSegment
                    {
                        X1 = w.Rect.X,
                        X2 = w.Rect.Right,
                        Y = w.Rect.Bottom,
                        Kind =
                            PetEdgeKind.WindowBottom,
                        SourceKey = w.SourceKey,
                        Z = w.Z,
                        Foreground = w.Foreground,
                    });
            }
            if (!workArea.IsEmpty)
                segs.Add(new PetEdgeSegment
                {
                    X1 = workArea.X,
                    X2 = workArea.Right,
                    Y = workArea.Bottom,
                    Kind = PetEdgeKind.WorkAreaBottom,
                    SourceKey = -1,
                    Z = int.MaxValue,
                });
            return segs;
        }

        private static double KindBase(PetEdgeKind k) =>
            k switch
            {
                // oz's stated preference order: text
                // lines first, then bubble/card and
                // image edges, then window furniture
                PetEdgeKind.UiaTextLine => 1.00,
                PetEdgeKind.UiaElementBottom => 0.92,
                PetEdgeKind.UiaImageBottom => 0.88,
                PetEdgeKind.UiaImageTop => 0.84,
                PetEdgeKind.WindowTop => 0.80,
                PetEdgeKind.TaskbarTop => 0.76,
                PetEdgeKind.UiaElementTop => 0.72,
                PetEdgeKind.PixelEdge => 0.66,
                PetEdgeKind.WindowBottom => 0.46,
                _ => 0.36,
            };

        // seat positions tried per segment: near each
        // end (tail hangs off the end into open
        // space), thirds, centre. deduped by scorer.
        private static IEnumerable<double> SeatXs(
            PetEdgeSegment s, double body)
        {
            var inset = body * 0.20;
            var lo = s.X1 + inset;
            var hi = s.X2 - inset;
            if (hi < lo)
            {
                yield return (s.X1 + s.X2) / 2;
                yield break;
            }
            yield return lo;
            yield return hi;
            yield return lo + (hi - lo) / 3;
            yield return lo + (hi - lo) * 2 / 3;
            yield return (lo + hi) / 2;
        }

        // score every seat; hard rejects first
        // (cursor/caret/active-input coverage,
        // occlusion, off-work-area), then preference.
        // rng jitter keeps repeat perches from always
        // landing on the identical pixel.
        public static List<PetPerchCandidate> Score(
            IReadOnlyList<PetEdgeSegment> segments,
            PetPerchContext ctx, Func<double> rng)
        {
            var body = Math.Max(40, ctx.Body);
            var outv = new List<PetPerchCandidate>();
            foreach (var s in segments)
            {
                if (s.Length < body * 0.45) continue;
                foreach (var seatX in SeatXs(s, body))
                {
                    var seatY = s.Y -
                        SeatOffset(body, ctx.Loaf);
                    var rect = BodyRectFor(seatX,
                        seatY, body);
                    if (!ctx.WorkArea.IsEmpty &&
                        (rect.Y < ctx.WorkArea.Y - 6 ||
                         rect.X < ctx.WorkArea.X - 24 ||
                         rect.Right >
                             ctx.WorkArea.Right + 24 ||
                         rect.Bottom >
                             ctx.WorkArea.Bottom +
                                 body * 0.30))
                        continue;
                    // never cover the cursor: body
                    // inflated, plus a centre radius
                    // so he does not land on the hand
                    if (rect.Inflate(28).Contains(
                            ctx.CursorX, ctx.CursorY))
                        continue;
                    var cdx = ctx.CursorX - seatX;
                    var cdy = ctx.CursorY - seatY;
                    var cursorDist = Math.Sqrt(
                        cdx * cdx + cdy * cdy);
                    if (cursorDist < body * 0.80)
                        continue;
                    // never cover the typing caret
                    if (ctx.Caret is { } caret &&
                        rect.Inflate(18)
                            .Intersects(caret))
                        continue;
                    // active input: uia seats inside
                    // the focused element are refused
                    // outright (that is where oz is
                    // typing); window-furniture seats
                    // only lose score for overlap
                    var focusFrac = 0.0;
                    if (ctx.Focus is { } focus &&
                        !focus.IsEmpty)
                    {
                        focusFrac = rect.OverlapArea(
                            focus) /
                            Math.Max(1, rect.W * rect.H);
                        var uia = s.Kind is
                            PetEdgeKind.UiaTextLine or
                            PetEdgeKind.UiaElementTop or
                            PetEdgeKind
                                .UiaElementBottom or
                            PetEdgeKind.UiaImageTop or
                            PetEdgeKind.UiaImageBottom;
                        if (uia && focusFrac > 0.04)
                            continue;
                    }
                    // occlusion: a window in front of
                    // the segment's window covering
                    // the seat means the edge is not
                    // actually visible there
                    var occluded = 0.0;
                    foreach (var o in ctx.Occluders)
                    {
                        if (o.Z >= s.Z) continue;
                        if (o.SourceKey == s.SourceKey)
                            continue;
                        occluded += rect.OverlapArea(
                            o.Rect);
                    }
                    var occFrac = occluded /
                        Math.Max(1, rect.W * rect.H);
                    if (occFrac > 0.12) continue;

                    var score = KindBase(s.Kind);
                    if (s.Foreground) score += 0.10;
                    // length fit: a ledge a bit wider
                    // than the cat reads best; very
                    // long edges are fine, stubby
                    // ones are not
                    score += 0.12 * PetMath.Clamp01(
                        s.Length / (body * 1.6));
                    // tail off the end: seat near an
                    // end lets the tail hang into open
                    // space instead of down a face
                    var endDist = Math.Min(
                        seatX - s.X1, s.X2 - seatX);
                    var endBonus = 0.22 *
                        PetMath.Clamp01(1 - endDist /
                            (body * 0.85));
                    score += endBonus;
                    // travel cost, capped so a great
                    // far edge can still win
                    var dx = seatX - ctx.PetX;
                    var dy = seatY - ctx.PetY;
                    var dist = Math.Sqrt(dx * dx +
                        dy * dy);
                    score -= 0.30 * PetMath.Clamp01(
                        dist / 1400);
                    // cursor comfort beyond the hard
                    // reject, capped
                    score += 0.08 * PetMath.Clamp01(
                        (cursorDist - body) /
                        (body * 2));
                    score -= focusFrac * 0.8;
                    score -= occFrac * 0.8;
                    // mid-screen edges over extreme
                    // top/bottom furniture, mild
                    if (!ctx.WorkArea.IsEmpty)
                    {
                        var relY = (s.Y -
                            ctx.WorkArea.Y) /
                            Math.Max(1,
                                ctx.WorkArea.H);
                        score -= 0.10 * Math.Abs(
                            relY - 0.45);
                    }
                    score += rng() * 0.05;
                    outv.Add(new PetPerchCandidate
                    {
                        Segment = s,
                        SeatX = seatX,
                        SeatY = seatY,
                        TailSide = seatX - s.X1 <=
                            s.X2 - seatX ? -1 : 1,
                        Score = score,
                        BodyRect = rect,
                    });
                }
            }
            outv.Sort((a, b) =>
                b.Score.CompareTo(a.Score));
            // collapse near-identical seats on the
            // same segment so the top list is choice,
            // not five copies of one ledge
            var kept = new List<PetPerchCandidate>();
            foreach (var c in outv)
            {
                if (kept.Any(k =>
                        k.Segment.SourceKey ==
                            c.Segment.SourceKey &&
                        k.Segment.Kind ==
                            c.Segment.Kind &&
                        Math.Abs(k.SeatX - c.SeatX) <
                            body * 0.5 &&
                        Math.Abs(k.Segment.Y -
                            c.Segment.Y) < 4))
                    continue;
                kept.Add(c);
                if (kept.Count >= 24) break;
            }
            return kept;
        }

        // revalidate a live perch against fresh
        // segments: same source+kind near the old
        // edge follows window movement; gone or
        // jumped far = surface lost, caller leaves.
        public static PetPerchCandidate? Follow(
            PetPerchCandidate current,
            IReadOnlyList<PetEdgeSegment> fresh,
            double body, bool loaf)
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
            var seatX = PetMath.Clamp(current.SeatX +
                (best.X1 - current.Segment.X1),
                best.X1 + body * 0.12,
                Math.Max(best.X1 + body * 0.12,
                    best.X2 - body * 0.12));
            var seatY = best.Y - SeatOffset(body, loaf);
            return new PetPerchCandidate
            {
                Segment = best,
                SeatX = seatX,
                SeatY = seatY,
                TailSide = current.TailSide,
                Score = current.Score,
                BodyRect = BodyRectFor(seatX, seatY,
                    body),
            };
        }

        // ---- tail drape geometry (field units) ----
        // chain from the sitting tail root, out to
        // the edge side, then hanging below the edge
        // line (edgeNy = seat offset in field units)
        // under gravity: x settles toward the hang
        // line, sway grows toward the tip, tip curls
        // slightly inward. blend 0..1 grows the hang
        // so arriving/leaving morphs, never snaps.
        public static (double X, double Y)[]
            DrapePoints(int side, double blend,
                double timeSec, double edgeNy = 0.44,
                double hang = 0.34)
        {
            var b = PetMath.Clamp01(blend);
            var sway = Math.Sin(timeSec * 1.7) * 0.028;
            var flick = Math.Sin(timeSec * 4.3) *
                0.006;
            double S(double x) => side * x;
            var root = (S(0.22), 0.33);
            var out1 = (S(0.40 + 0.04 * b),
                0.40 + (edgeNy - 0.40) * b * 0.5);
            var lip = (S(0.50), edgeNy + 0.015 * b);
            var mid = (S(0.535) + sway * 0.5 * b,
                edgeNy + hang * 0.52 * b);
            var tip = (S(0.515) + (sway + flick) * b,
                edgeNy + hang * b);
            return new[] { root, out1, lip, mid, tip };
        }

        private static double Capsule(double nx,
            double ny, double ax, double ay, double bx,
            double by, double r)
        {
            var px = nx - ax; var py = ny - ay;
            var ex = bx - ax; var ey = by - ay;
            var t = PetMath.Clamp01(
                (px * ex + py * ey) /
                Math.Max(1e-9, ex * ex + ey * ey));
            var dx = px - ex * t;
            var dy = py - ey * t;
            return Math.Sqrt(dx * dx + dy * dy) - r;
        }

        public static double DrapeDensity(double nx,
            double ny, int side, double blend,
            double timeSec, double edgeNy = 0.44,
            double hang = 0.34)
        {
            var b = PetMath.Clamp01(blend);
            if (b <= 0.001) return 0;
            var pts = DrapePoints(side, b, timeSec,
                edgeNy, hang);
            var radii = new[]
                { 0.040, 0.034, 0.028, 0.021 };
            var d = double.MaxValue;
            for (var i = 0; i < pts.Length - 1; i++)
                d = Math.Min(d, Capsule(nx, ny,
                    pts[i].X, pts[i].Y,
                    pts[i + 1].X, pts[i + 1].Y,
                    radii[i]));
            var density = PetMath.Clamp01(
                0.5 - d / 0.11) * b;
            // tip dissolves into glyphs like every
            // other extremity
            var tip = pts[pts.Length - 1];
            var tipDist = Math.Sqrt(
                (nx - tip.X) * (nx - tip.X) +
                (ny - tip.Y) * (ny - tip.Y));
            if (ny > edgeNy + hang * 0.6)
                density *= PetMath.Clamp01(
                    1 - (ny - edgeNy - hang * 0.6) /
                    Math.Max(0.05, hang * 0.65));
            if (tipDist < 0.05)
                density *= 0.55 + tipDist / 0.05 *
                    0.45;
            return density;
        }

        // ground-curl tail suppression while draped:
        // mask over the sitting tail's ground region
        // on the drape side, so canvas can fade the
        // curled tail out instead of growing a
        // second one. body centre is never masked.
        public static double GroundTailMask(double nx,
            double ny, int side)
        {
            var x = side * nx;
            if (x < 0.26 || ny < 0.26) return 0;
            var mx = PetMath.Clamp01((x - 0.26) / 0.16);
            var my = PetMath.Clamp01((ny - 0.26) / 0.14);
            return mx * my;
        }

        // ---- pixel edge detector (evaluation) ----
        // horizontal luminance steps with run length,
        // over a caller-supplied grid. pure: no
        // capture exists in the shipped module (see
        // docs/la-pet.md cost/privacy evaluation);
        // this proves the segment extraction and its
        // cost on synthetic grids so an opt-in
        // capture slice starts from measured ground.
        public static List<PetEdgeSegment>
            SegmentsFromLuminance(float[] lum, int w,
                int h, double threshold = 0.18,
                int minRun = 48)
        {
            var segs = new List<PetEdgeSegment>();
            if (lum == null || w <= 0 || h <= 1 ||
                lum.Length < w * h)
                return segs;
            for (var y = 1; y < h; y++)
            {
                var runStart = -1;
                var row = y * w;
                var prev = row - w;
                for (var x = 0; x <= w; x++)
                {
                    var diff = x < w
                        ? lum[row + x] - lum[prev + x]
                        : 0;
                    var edge = diff >= threshold ||
                        diff <= -threshold;
                    if (edge && runStart < 0)
                        runStart = x;
                    if (!edge && runStart >= 0)
                    {
                        if (x - runStart >= minRun)
                            segs.Add(
                                new PetEdgeSegment
                            {
                                X1 = runStart, X2 = x,
                                Y = y,
                                Kind = PetEdgeKind
                                    .PixelEdge,
                                SourceKey = -2,
                                Z = 0,
                            });
                        runStart = -1;
                    }
                }
            }
            // merge vertically adjacent near-identical
            // spans (thick borders report once)
            var merged = new List<PetEdgeSegment>();
            foreach (var s in segs.OrderBy(s => s.Y)
                         .ThenBy(s => s.X1))
            {
                var prev = merged.LastOrDefault(m =>
                    Math.Abs(m.Y - s.Y) <= 2 &&
                    Math.Abs(m.X1 - s.X1) <= 4 &&
                    Math.Abs(m.X2 - s.X2) <= 4);
                if (prev == null) merged.Add(s);
            }
            return merged;
        }

        // audit/diagnostics surface: fixed vocabulary
        // (mode, state, edge kind, counts, probe
        // cost). no coordinates, no source keys, no
        // titles, no text -- there is nothing here
        // for a log/snapshot scan to find, and tests
        // feed distinctive geometry and assert it
        // does not appear.
        public static string DescribeForAudit(
            PetPerchMode mode, string state,
            PetEdgeKind? kind, int candidates,
            double probeMs, int probeNodes) =>
            "perch mode=" +
            PetPerchConfig.ModeName(mode) +
            " state=" + state +
            " edge=" + (kind?.ToString() ?? "none") +
            " candidates=" + candidates +
            " probe_ms=" + probeMs.ToString("0",
                CultureInfo.InvariantCulture) +
            " probe_nodes=" + probeNodes;
    }
}
