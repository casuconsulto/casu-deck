using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPet
{
    // wrap / wall modality (oz dec 27-28 2026,
    // specs la-pet-parametric-modalities slice 3:
    // "pac-man"). wrap is a movement modality, not
    // an act: x coordinates are toroidal over the
    // wrap domain, so any travel (locomotion,
    // zoomies/dart, follow/chase, chain intercept)
    // crosses the edge and re-enters opposite with
    // momentum/velocity/heading preserved. the
    // explicit cat-wrap act is the performed bit on
    // top of it, invocable away from edges.
    //
    // defaults (tacitus inference, oz can flip;
    // docs/la-pet.md): horizontal axis only; wrap
    // domain = union of every monitor's work area
    // (DesktopWorkBounds -- the same field zoomies
    // legs already cross monitors in; per-monitor
    // WorkArea would wrap at the seam between
    // monitors, which reads as a wall in the middle
    // of the desktop, and would fight the zoomies
    // plan bounds). single monitor: identical to
    // the work area. settings wrap_enabled default
    // on, toy_wrap default on; reduced motion = no
    // wrap, clamp/bounce as before.
    //
    // canonical form: the centre lives in
    // [domain.Left, domain.Right); crossing
    // canonicalizes by exactly one domain width and
    // touches nothing else (velocity, heading,
    // gait phase all ride through). targets are
    // unwrapped to the copy nearest the pet, so
    // the spring always pulls along the shortest
    // toroidal path. split-body rendering is the
    // scoped no-clipping exception: while the body
    // straddles an edge the primary window sits
    // partially offscreen and a mirror window
    // draws the same glyphs offset by exactly one
    // domain width on the opposite edge.
    public static class PetWrapMath
    {
        // centre into [left, left+width)
        public static double Canonical(double x,
            double left, double width)
        {
            if (width <= 0) return x;
            var r = (x - left) % width;
            if (r < 0) r += width;
            return left + r;
        }

        // signed shortest toroidal delta from->to,
        // in (-width/2, width/2]
        public static double Delta(double from,
            double to, double width)
        {
            if (width <= 0) return to - from;
            var d = (to - from) % width;
            if (d > width / 2) d -= width;
            else if (d <= -width / 2) d += width;
            return d;
        }

        // the copy of target nearest reference
        // (may sit outside the domain: that is the
        // point -- the spring pulls through the
        // wall toward it)
        public static double UnwrapNear(double target,
            double reference, double width) =>
            width <= 0 ? target
                : reference +
                  Delta(reference, target, width);

        public static double Distance(double ax,
            double ay, double bx, double by,
            double wrapWidth)
        {
            var dx = wrapWidth > 0
                ? Delta(ax, bx, wrapWidth)
                : bx - ax;
            var dy = by - ay;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        // split-body: mirror centre when the body
        // (half-width half) straddles a domain
        // edge, else null. offset is exactly one
        // domain width; same y, one continuous
        // step. corner composition: horizontal
        // straddle owns the mirror, vertical stays
        // clamped as everywhere else.
        public static double? MirrorCentreX(
            double cx, double half, double left,
            double width)
        {
            if (width <= 0 || half <= 0) return null;
            var c = Canonical(cx, left, width);
            if (c - half < left) return c + width;
            if (c + half > left + width)
                return c - width;
            return null;
        }

        // body extent half-width in body units
        // (ear tip -0.525, tail tip ~0.60, PetForms
        // field note). the mirror keys on THIS, not
        // the window half: the window carries a 1.6x
        // field margin of orbit/cloud glyphs, and
        // mirroring on the window half showed that
        // margin as a second partial cat opposite
        // while the body was still ~100% onscreen
        // (oz dec 30 2026: "100% of the cat on the
        // left and 75% on the right").
        public const double BodyExtentHalfBody = 0.62;

        // mirror centre only while the BODY (not
        // the field margin) straddles an edge.
        // bodyOffsetX = rendered body centre minus
        // window centre (act transform). offset
        // from the primary centre is still exactly
        // one domain width, so visible body
        // fractions across both copies sum to 1.
        public static double? BodyStraddleMirrorCentre(
            double cx, double bodyOffsetX,
            double bodyHalf, double left, double width)
        {
            if (width <= 0 || bodyHalf <= 0)
                return null;
            var c = Canonical(cx, left, width);
            var e = c + bodyOffsetX;
            if (e - bodyHalf < left) return c + width;
            if (e + bodyHalf > left + width)
                return c - width;
            return null;
        }

        // visible fraction of the body extent on
        // the primary copy and on the mirror copy
        // at a straddle position; the two sum to
        // exactly 1 whenever the mirror is alive
        // (regression pin, oz dec 30).
        public static (double Primary, double Mirror)
            VisibleBodyFractions(double cx,
                double bodyOffsetX, double bodyHalf,
                double left, double width)
        {
            var c = Canonical(cx, left, width);
            var e = c + bodyOffsetX;
            var lo = e - bodyHalf;
            var hi = e + bodyHalf;
            var span = 2 * bodyHalf;
            var primary = Math.Max(0,
                Math.Min(hi, left + width) -
                Math.Max(lo, left)) / span;
            var mirror = BodyStraddleMirrorCentre(
                cx, bodyOffsetX, bodyHalf, left,
                width) == null ? 0 : 1 - primary;
            return (primary, mirror);
        }

        // which edge the body touches: -1 left,
        // +1 right, 0 fully inside (2dip slack so
        // contact resolves just before clipping)
        public static int EdgeSide(double cx,
            double half, double left, double width)
        {
            if (width <= 0) return 0;
            var c = Canonical(cx, left, width);
            if (c - half <= left + 2) return -1;
            if (c + half >= left + width - 2)
                return 1;
            return 0;
        }
    }

    public enum PetEdgeOutcome
    {
        Wrap,
        Parkour,
        WallRun,
        WallCling,
    }

    // edge resolution (oz dec 27: walls are mostly
    // suggestions depending on what the behaviour
    // wants; whim is always a weight). each edge
    // contact rolls wrap / wall-bounce-parkour /
    // wall-run / wall-cling; the travelling act
    // declares a preference (registry
    // edgePreference, or the travel context:
    // follow/chase/intercept lean wrap, zoomies/
    // dart lean parkour, default balanced). the
    // preference biases the table and never zeroes
    // an outcome: every weight sits at or above
    // the whim floor. forced wrap exists only for
    // explicit preview/dispatch of cat-wrap.
    // open set (preferences, outcomes) -> dispatch
    // table, unknown preference refuses loudly.
    public static class PetEdgeRoll
    {
        public const string Balanced = "balanced";
        public const string WrapLean = "wrap";
        public const string ParkourLean = "parkour";
        // explicit cat-wrap act: performed bit,
        // wrap-heavy but whim still nonzero
        public const string WrapAct = "wrap-act";

        public const double WhimFloor = 0.5;

        private static readonly Dictionary<string,
            IReadOnlyDictionary<PetEdgeOutcome,
                double>> Table = new()
        {
            [Balanced] = new Dictionary<
                PetEdgeOutcome, double>
            {
                [PetEdgeOutcome.Wrap] = 4,
                [PetEdgeOutcome.Parkour] = 2,
                [PetEdgeOutcome.WallRun] = 1.5,
                [PetEdgeOutcome.WallCling] = 1,
            },
            [WrapLean] = new Dictionary<
                PetEdgeOutcome, double>
            {
                [PetEdgeOutcome.Wrap] = 8,
                [PetEdgeOutcome.Parkour] = 1,
                [PetEdgeOutcome.WallRun] = 0.75,
                [PetEdgeOutcome.WallCling] =
                    WhimFloor,
            },
            [ParkourLean] = new Dictionary<
                PetEdgeOutcome, double>
            {
                [PetEdgeOutcome.Wrap] = 1.5,
                [PetEdgeOutcome.Parkour] = 7,
                [PetEdgeOutcome.WallRun] = 1.5,
                [PetEdgeOutcome.WallCling] = 0.75,
            },
            [WrapAct] = new Dictionary<
                PetEdgeOutcome, double>
            {
                [PetEdgeOutcome.Wrap] = 24,
                [PetEdgeOutcome.Parkour] =
                    WhimFloor,
                [PetEdgeOutcome.WallRun] =
                    WhimFloor,
                [PetEdgeOutcome.WallCling] =
                    WhimFloor,
            },
        };

        public static bool Known(string preference) =>
            Table.ContainsKey(preference);

        public static IReadOnlyDictionary<
            PetEdgeOutcome, double> Weights(
            string preference) =>
            Table.TryGetValue(preference, out var w)
                ? w
                : throw new InvalidOperationException(
                    "pet edge preference '" +
                    preference + "' unknown");

        public static PetEdgeOutcome Roll(
            string preference, double rng01,
            bool forcedWrap = false)
        {
            if (forcedWrap)
                return PetEdgeOutcome.Wrap;
            var weights = Weights(preference);
            var total = 0.0;
            foreach (var kv in weights)
                total += Math.Max(WhimFloor, kv.Value);
            var roll = PetMath.Clamp01(rng01) * total;
            foreach (var outcome in new[]
            {
                PetEdgeOutcome.Wrap,
                PetEdgeOutcome.Parkour,
                PetEdgeOutcome.WallRun,
                PetEdgeOutcome.WallCling,
            })
            {
                roll -= Math.Max(WhimFloor,
                    weights[outcome]);
                if (roll <= 0) return outcome;
            }
            return PetEdgeOutcome.Wrap;
        }

        // resolve one contact into velocity +
        // override desired + hold. velocities are
        // dip/frame at 60fps (window units).
        // parkour: rebound at an angle (vx reflected
        // with restitution, vy kicked up/down by
        // jitter; roll omitted -- optional in the
        // spec, the rebound + speed pose reads).
        // wall-run: turn 90deg, travel along the
        // edge (desired rides the edge inset, run
        // direction away from the nearer corner so
        // a corner contact runs back into the
        // field, never into the corner).
        // wall-cling: stick a beat (velocity zero,
        // hold), then the window launches him
        // inward. wrap: nothing changes.
        public static (double Vx, double Vy,
            double DesiredX, double DesiredY,
            double HoldSecs, int RunDir) Resolve(
            PetEdgeOutcome outcome, int side,
            double cx, double cy, double vx,
            double vy, double edgeX, double size,
            double top, double bottom,
            double jitter01)
        {
            var half = size / 2;
            switch (outcome)
            {
                case PetEdgeOutcome.Parkour:
                {
                    var speed = Math.Max(6,
                        Math.Sqrt(vx * vx + vy * vy));
                    var nvx = -side * speed * 0.82;
                    var nvy = vy * 0.4 +
                        (jitter01 - 0.5) * speed * 0.9;
                    return (nvx, nvy,
                        cx - side * size * 2.2,
                        cy + nvy * 22, 0.5, 0);
                }
                case PetEdgeOutcome.WallRun:
                {
                    var speed = Math.Max(7,
                        Math.Sqrt(vx * vx + vy * vy));
                    // away from the nearer corner;
                    // mid-field, keep vertical drift
                    var nearTop = cy - top < size;
                    var nearBottom =
                        bottom - cy < size;
                    var dir = nearTop ? 1
                        : nearBottom ? -1
                        : vy < -0.5 ? -1 : 1;
                    return (0, dir * speed * 0.9,
                        edgeX - side * (half + 2),
                        cy + dir * size * 1.6,
                        0.9, dir);
                }
                case PetEdgeOutcome.WallCling:
                    return (0, 0,
                        edgeX - side * (half + 2),
                        cy, 0.55, 0);
                default:
                    return (vx, vy, cx, cy, 0, 0);
            }
        }
    }

    // split-body mirror window: same PetCanvas
    // (same pet state, same glyphs), fixed size =
    // primary window size, positioned exactly one
    // domain width from the primary centre while
    // crossing, hidden otherwise. particle-window
    // pattern: transparent, toolwindow (no
    // taskbar/alt-tab), topmost under the named
    // pet exception, registered with the host so
    // ceremony drop / fullscreen / overlay hide
    // cover it like every deck window. no
    // per-frame resize: size/position set only on
    // change (grow-only/hysteresis lesson -- a
    // layered window resizing per frame presents
    // glyphs at a shifting origin). hit: poke +
    // menu on the mirror copy too (ellipse test in
    // the window, same shape as primary);
    // click-through mode passes clicks and the
    // pass-click hook tests both copies. press
    // routes into the primary's drag state
    // machine, so carry works from the mirror
    // copy too (oz jan 1 2027: primary-only
    // carry meant most of him at the wrap edge
    // could not be dragged).
    public sealed class PetMirrorWindow : Window
    {
        public PetCanvas Canvas { get; } = new();

        public event Action? Poked;
        public event Action? RightClicked;
        // screen point + scruff-band press
        public event Action<Point, bool>? PressDown;
        // screen point; true = forwarded as
        // drag-select, release capture
        public event Func<Point, bool>? PressMove;
        public event Action? PressUp;

        private bool _pressPending;

        public PetMirrorWindow()
        {
            Title = "la.pet mirror";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            Content = Canvas;
            Left = -10000;
            Top = -10000;
            Width = 48;
            Height = 48;
            Canvas.MirrorClip = true;
            SourceInitialized += (_, _) =>
                ApplyToolWindowStyle();
            // clicks outside the hit ellipse pass
            // through to the app below, glyph pixels
            // notwithstanding (oz dec 30)
            PetPassThrough.Install(this, p =>
                Canvas.Pet == null ||
                Canvas.Pet.Settings.ClickThrough
                    ? false
                    : Canvas.HitRadiusX > 0
                        ? PetHitArea.Contains(p.X, p.Y,
                            Canvas.HitCentreX,
                            Canvas.HitCentreY,
                            Canvas.HitRadiusX,
                            Canvas.HitRadiusY)
                        : PetHitArea
                            .ContainsWindowPoint(
                                p.X, p.Y, Width,
                                Height));
            // same gesture as the primary body:
            // click pokes, quick drag forwards as
            // drag-select, hold/scruff/alt carries
            MouseLeftButtonDown += (_, e) =>
            {
                var p = e.GetPosition(this);
                _pressPending = true;
                CaptureMouse();
                e.Handled = true;
                var ny = Canvas.HitRadiusY > 0
                    ? (p.Y - Canvas.HitCentreY) /
                        Canvas.HitRadiusY
                    : Height > 0
                        ? (p.Y - Height / 2) /
                            (Height / 2)
                        : 0;
                PressDown?.Invoke(PointToScreen(p),
                    PetDragGesture.IsScruff(ny));
            };
            MouseMove += (_, e) =>
            {
                if (!_pressPending) return;
                e.Handled = true;
                var forwarded = PressMove?.Invoke(
                    PointToScreen(
                        e.GetPosition(this)))
                    ?? false;
                if (forwarded)
                {
                    _pressPending = false;
                    ReleaseMouseCapture();
                }
            };
            MouseLeftButtonUp += (_, e) =>
            {
                if (!_pressPending) return;
                _pressPending = false;
                ReleaseMouseCapture();
                e.Handled = true;
                if (PressUp != null)
                    PressUp.Invoke();
                else
                    Poked?.Invoke();
            };
            MouseRightButtonDown += (_, e) =>
            {
                RightClicked?.Invoke();
                e.Handled = true;
            };
        }

        // place at mirror centre; no-op when
        // unchanged so per-frame syncs don't churn
        // SetWindowPos or resize the surface
        public void Place(double cx, double cy,
            double width, double height)
        {
            var left = cx - width / 2;
            var top = cy - height / 2;
            if (Left == left && Top == top &&
                Width == width && Height == height)
                return;
            Left = left;
            Top = top;
            Width = width;
            Height = height;
        }

        public bool ToolWindowStyleApplied
        {
            get
            {
                var hwnd = new WindowInteropHelper(this)
                    .Handle;
                return hwnd != IntPtr.Zero &&
                    WindowChromeStyle.IsToolWindow(
                        GetWindowLong(hwnd, -20));
            }
        }

        private void ApplyToolWindowStyle()
        {
            var hwnd = new WindowInteropHelper(this)
                .Handle;
            if (hwnd == IntPtr.Zero) return;
            var style = GetWindowLong(hwnd, -20);
            var want = WindowChromeStyle
                .ToolWindow(style);
            if (want != style)
                SetWindowLong(hwnd, -20, want);
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(
            IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(
            IntPtr hWnd, int nIndex, int dwNewLong);
    }
}
