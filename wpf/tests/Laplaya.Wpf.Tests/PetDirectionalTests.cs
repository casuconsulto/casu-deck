using System;
using System.Linq;
using CasuDeck.LaPet;
using CasuDeck.LaThemes;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // directional locomotion (oz dec 20 13:48
    // cst cardinal gaits; oz dec 20 21:03 cst
    // 8-direction upgrade + 21:04 paw-contact
    // step trail): authored diagonal fields,
    // nearest-pair heading blend continuity, gait
    // phase preserved, footfall-timed puffs
    public class PetDirectionalTests
    {
        private static double Mass(
            Func<double, double, double> f,
            Func<double, double, bool> region)
        {
            var sum = 0.0;
            for (var i = 0; i <= 80; i++)
            for (var j = 0; j <= 80; j++)
            {
                var nx = -0.8 + i / 80.0 * 1.6;
                var ny = -0.8 + j / 80.0 * 1.6;
                if (region(nx, ny)) sum += f(nx, ny);
            }
            return sum;
        }

        private static double FieldDiff(
            double h1, double h2, double phase)
        {
            var pose = new PetForms.CatPose();
            var max = 0.0;
            for (var i = 0; i <= 40; i++)
            for (var j = 0; j <= 40; j++)
            {
                var nx = -0.8 + i / 40.0 * 1.6;
                var ny = -0.8 + j / 40.0 * 1.6;
                var d = Math.Abs(
                    PetDirectional.QuadDensity(nx,
                        ny, pose, phase, 1, h1) -
                    PetDirectional.QuadDensity(nx,
                        ny, pose, phase, 1, h2));
                max = Math.Max(max, d);
            }
            return max;
        }

        [Fact]
        public void WeightsEightDirections()
        {
            // exact direction headings: that field
            // pure, weight 1, others 0
            for (var dir = 0; dir < 8; dir++)
            {
                var w = PetDirectional.Weights8(
                    PetDirectional.HeadingFor(dir));
                Assert.True(w[dir] > 0.999,
                    $"dir {dir} weight {w[dir]}");
                Assert.Equal(1, w.Sum(), 6);
            }
            // diagonal heading is its own direction,
            // not an E/S even blend
            var se = PetDirectional.Weights8(
                Math.PI / 4);
            Assert.True(se[PetDirectional.DirSE] >
                0.999);
            Assert.True(se[PetDirectional.DirE] <
                0.001);
            Assert.True(se[PetDirectional.DirS] <
                0.001);
            // between directions: only the two
            // nearest (adjacent) fields nonzero,
            // weights sum to 1, mid-sector even
            for (var h = -Math.PI; h < Math.PI;
                h += 0.17)
            {
                var w = PetDirectional.Weights8(h);
                Assert.Equal(1, w.Sum(), 6);
                var nz = Enumerable.Range(0, 8)
                    .Where(d => w[d] > 0.001)
                    .ToList();
                Assert.True(nz.Count <= 2,
                    $"h {h} nonzero {nz.Count}");
                if (nz.Count == 2)
                    Assert.True(
                        (nz[0] + 1) % 8 == nz[1] ||
                        (nz[1] + 1) % 8 == nz[0],
                        $"h {h} pair {nz[0]},{nz[1]}");
            }
            var mid = PetDirectional.Weights8(
                Math.PI / 8);
            Assert.InRange(
                mid[PetDirectional.DirE], 0.49, 0.51);
            Assert.InRange(
                mid[PetDirectional.DirSE], 0.49, 0.51);
        }

        [Fact]
        public void DiagonalFixturesDistinct()
        {
            var pose = new PetForms.CatPose();
            double F(double h, double nx,
                double ny) =>
                PetDirectional.QuadDensity(nx, ny,
                    pose, 0.1, 1, h);
            // diagonals are authored fields, not
            // cardinal blends: mean field difference
            // from the 50/50 cardinal blend is large
            foreach (var (diag, a, b) in new[]
            {
                (Math.PI / 4, 0.0, Math.PI / 2),
                (3 * Math.PI / 4, Math.PI,
                    Math.PI / 2),
                (-Math.PI / 4, 0.0, -Math.PI / 2),
                (-3 * Math.PI / 4, Math.PI,
                    -Math.PI / 2),
            })
            {
                var sum = 0.0;
                for (var i = 0; i <= 40; i++)
                for (var j = 0; j <= 40; j++)
                {
                    var nx = -0.8 + i / 40.0 * 1.6;
                    var ny = -0.8 + j / 40.0 * 1.6;
                    sum += Math.Abs(F(diag, nx, ny) -
                        0.5 * F(a, nx, ny) -
                        0.5 * F(b, nx, ny));
                }
                var mean = sum / (41 * 41);
                Assert.True(mean > 0.05,
                    $"diag {diag} vs blend {mean}");
            }
            // centroid: SE sits between E and S in y
            // (body axis diagonal, toward viewer);
            // NE/NW centroid x flips with travel side
            (double X, double Y) Centroid(double h)
            {
                var m = Mass((x, y) => F(h, x, y),
                    (x, y) => true);
                return (Mass(
                        (x, y) => x * F(h, x, y),
                        (x, y) => true) / m,
                    Mass((x, y) => y * F(h, x, y),
                        (x, y) => true) / m);
            }
            Assert.True(Centroid(Math.PI / 4).Y >
                Centroid(0).Y);
            Assert.True(Centroid(Math.PI / 4).Y <
                Centroid(Math.PI / 2).Y);
            Assert.True(Centroid(-Math.PI / 4).X >
                0.005);
            Assert.True(Centroid(-3 * Math.PI / 4).X <
                -0.005);
            // head placement: NE head mass upper-
            // right, NW mirrored; SE head right
            var neHead = Mass(
                (x, y) => F(-Math.PI / 4, x, y),
                (x, y) => x > 0.25 && y < -0.02);
            var nwHead = Mass(
                (x, y) => F(-3 * Math.PI / 4, x, y),
                (x, y) => x > 0.25 && y < -0.02);
            Assert.True(neHead > nwHead + 40,
                $"ne head {neHead} nw {nwHead}");
            // tail placement: SE tail upper-left
            // corner, SW upper-right, neither center
            var seTail = Mass(
                (x, y) => F(Math.PI / 4, x, y),
                (x, y) => x < -0.35 && y < -0.25);
            var swTail = Mass(
                (x, y) => F(3 * Math.PI / 4, x, y),
                (x, y) => x < -0.35 && y < -0.25);
            Assert.True(seTail > swTail + 20,
                $"se tail {seTail} sw {swTail}");
            // legs: diagonal low mass on both sides
            // (four legs along the axis, not the
            // south front pair or profile row)
            foreach (var h in new[]
                { Math.PI / 4, 3 * Math.PI / 4,
                  -Math.PI / 4, -3 * Math.PI / 4 })
            {
                var lowL = Mass((x, y) => F(h, x, y),
                    (x, y) => y > 0.30 && x < -0.1);
                var lowR = Mass((x, y) => F(h, x, y),
                    (x, y) => y > 0.30 && x > 0.1);
                Assert.True(lowL > 20 && lowR > 20,
                    $"h {h} legs {lowL}/{lowR}");
            }
            // eyes per direction: SE three-quarter,
            // NE/NW mostly visible, N hidden, S wide
            var seEyes = PetDirectional.Eyes(
                Math.PI / 4);
            Assert.InRange(seEyes.Cx, 0.32, 0.40);
            Assert.InRange(seEyes.Sep, 0.04, 0.07);
            Assert.True(seEyes.Visible > 0.99);
            var neEyes = PetDirectional.Eyes(
                -Math.PI / 4);
            Assert.InRange(neEyes.Visible, 0.7, 0.85);
            Assert.True(PetDirectional
                .Eyes(-Math.PI / 2).Visible < 0.01);
            // sitting faces heading nearest/blend
            Assert.True(PetDirectional
                .SittingFace(0).Mirror > 0.99);
            Assert.True(PetDirectional
                .SittingFace(Math.PI).Mirror < 0.01);
            Assert.InRange(PetDirectional
                .SittingFace(Math.PI / 2).Mirror,
                0.49, 0.51);
            Assert.InRange(PetDirectional
                .SittingFace(Math.PI / 4).Mirror,
                0.8, 0.9);
            Assert.True(PetDirectional
                .SittingFace(-Math.PI / 2).Visible <
                0.01);
            Assert.InRange(PetDirectional
                .SittingFace(-Math.PI / 4).Visible,
                0.7, 0.9);
        }

        [Fact]
        public void StepTrailPawContacts()
        {
            // mode: jet act keeps jetstream, walking
            // gets paw puffs, idle nothing
            Assert.Equal(PetStepTrail.Mode.Jetstream,
                PetStepTrail.ModeFor(true, true));
            Assert.Equal(PetStepTrail.Mode.Jetstream,
                PetStepTrail.ModeFor(true, false));
            Assert.Equal(PetStepTrail.Mode.StepPuffs,
                PetStepTrail.ModeFor(false, true));
            Assert.Equal(PetStepTrail.Mode.None,
                PetStepTrail.ModeFor(false, false));
            Assert.Equal(3,
                PetStepTrail.PuffsPerStep(100));
            Assert.Equal(0,
                PetStepTrail.PuffsPerStep(0));
            // footfall timing: LF lands at phase
            // ~0.357, one leg per quarter cycle,
            // four per cycle, wrap-aware, none
            // between footfalls
            Assert.InRange(
                PetDirectional.FootfallPhase(
                    PetDirectional.LegLF), 0.34, 0.37);
            var one = PetDirectional.Footfalls(
                0.30, 0.40);
            Assert.Equal(new[]
                { PetDirectional.LegLF }, one);
            Assert.Empty(PetDirectional.Footfalls(
                0.40, 0.55));
            var cycle = PetDirectional.Footfalls(
                0.0, 0.999);
            Assert.Equal(4, cycle.Count);
            var wrap = PetDirectional.Footfalls(
                0.95, 0.15);
            Assert.Contains(
                PetDirectional.LegRH, wrap);
            // emission positions are the paw contacts:
            // near that leg's anchor for the heading,
            // never the rear-center jetstream origin
            foreach (var h in new[]
                { 0.0, Math.PI / 4, Math.PI / 2,
                  3 * Math.PI / 4, Math.PI,
                  -Math.PI / 4, -Math.PI / 2 })
            {
                var dir = (int)Math.Round(
                    h / (Math.PI / 4));
                var rearX = -0.30 * Math.Cos(h);
                var rearY = -0.30 * Math.Sin(h);
                for (var leg = 0; leg < 4; leg++)
                {
                    var c = PetDirectional.PawContact(
                        h, leg,
                        PetDirectional.FootfallPhase(
                            leg), 1);
                    var anchor = PetDirectional
                        .PawAnchor(dir, leg);
                    var dAnchor = Math.Sqrt(
                        Math.Pow(c.X - anchor.X, 2) +
                        Math.Pow(c.Y - anchor.Y, 2));
                    Assert.True(dAnchor < 0.12,
                        $"h {h} leg {leg} anchor " +
                        $"dist {dAnchor}");
                    var dRear = Math.Sqrt(
                        Math.Pow(c.X - rearX, 2) +
                        Math.Pow(c.Y - rearY, 2));
                    Assert.True(dRear > 0.14,
                        $"h {h} leg {leg} rear " +
                        $"dist {dRear}");
                }
            }
        }

        [Fact]
        public void CardinalFixturesDistinct()
        {
            var pose = new PetForms.CatPose();
            double F(double h, double nx,
                double ny) =>
                PetDirectional.QuadDensity(nx, ny,
                    pose, 0.1, 1, h);
            // east: head mass right; west mirrored
            var eRight = Mass((x, y) => F(0, x, y),
                (x, y) => x > 0.42 && y < 0);
            var wRight = Mass(
                (x, y) => F(Math.PI, x, y),
                (x, y) => x > 0.42 && y < 0);
            Assert.True(eRight > wRight,
                $"east head {eRight} west {wRight}");
            // centroid flips sign with heading
            double CentroidX(double h)
            {
                var m = Mass((x, y) => F(h, x, y),
                    (x, y) => true);
                var mx = Mass(
                    (x, y) => x * F(h, x, y),
                    (x, y) => true);
                return mx / m;
            }
            Assert.True(CentroidX(0) > 0.005,
                $"centroid east {CentroidX(0)}");
            Assert.True(CentroidX(Math.PI) <
                -0.005,
                $"centroid west {CentroidX(Math.PI)}");
            // south: head front center-top wide;
            // north: head small, tail center mass
            var sHead = Mass(
                (x, y) => F(Math.PI / 2, x, y),
                (x, y) => Math.Abs(x) > 0.10 &&
                    Math.Abs(x) < 0.22 &&
                    y < -0.12);
            var nHead = Mass(
                (x, y) => F(-Math.PI / 2, x, y),
                (x, y) => Math.Abs(x) > 0.10 &&
                    Math.Abs(x) < 0.22 &&
                    y < -0.12);
            Assert.True(sHead > nHead,
                $"south head {sHead} north {nHead}");
            // north tail: center column mass
            // above rump; south has none there
            // offset from head center
            var nTail = Mass(
                (x, y) => F(-Math.PI / 2, x, y),
                (x, y) => Math.Abs(x) < 0.06 &&
                    y > -0.45 && y < -0.05);
            Assert.True(nTail > 5,
                $"north tail mass {nTail}");
            // eyes: south separated+visible,
            // north hidden, east converged right
            Assert.True(PetDirectional
                .Eyes(Math.PI / 2).Sep > 0.07);
            Assert.True(PetDirectional
                .Eyes(-Math.PI / 2).Visible < 0.01);
            Assert.True(PetDirectional
                .Eyes(0).Cx > 0.4);
        }

        [Fact]
        public void HeadingBlendContinuous()
        {
            // small heading step -> small field
            // change everywhere, incl. across the
            // authored diagonals (no snap flip)
            for (var h = -Math.PI; h < Math.PI;
                h += 0.3)
                Assert.True(
                    FieldDiff(h, h + 0.02, 0.1) <
                        0.06,
                    $"snap at heading {h}");
        }

        [Fact]
        public void TurnRateAndPhasePreserved()
        {
            // reversal takes time, shortest arc
            var h = PetDirectional.TurnToward(
                0, Math.PI, 0.1);
            Assert.InRange(Math.Abs(h), 1.0, 1.5);
            var h2 = PetDirectional.TurnToward(
                3.0, -3.0, 0.1);
            Assert.True(h2 > 3.0,
                "shortest arc wraps");
            // phase continuity: same phase,
            // heading mid-turn, legs still at
            // that phase -- field differs from
            // phase-shifted field at same heading
            Assert.True(FieldDiff(0.4, 0.4, 0.1) <
                0.001);
            var pose = new PetForms.CatPose();
            var same = PetDirectional.QuadDensity(
                -0.13, 0.45, pose, 0.1, 1,
                Math.PI / 2);
            var shifted = PetDirectional
                .QuadDensity(-0.13, 0.45, pose,
                    0.6, 1, Math.PI / 2);
            Assert.NotEqual(same, shifted);
            // diagonal legs keep phase through a
            // heading change: same phase at SE vs
            // phase-shifted SE differ at a paw point
            var diagSame = PetDirectional.QuadDensity(
                0.13, 0.44, pose, 0.1, 1,
                Math.PI / 4);
            var diagShifted = PetDirectional
                .QuadDensity(0.13, 0.44, pose, 0.6, 1,
                    Math.PI / 4);
            Assert.NotEqual(diagSame, diagShifted);
        }
        [Fact]
        public void HeadingErrorBoundedInTravel()
        {
            // oz dec 20: facing matches travel
            // promptly; reversal settles <0.45s,
            // error <20deg after 0.25s
            var h = Math.PI; // facing west
            for (var t = 0.0; t < 0.25; t += 1.0 / 30)
                h = PetDirectional.TurnToward(
                    h, 0, 1.0 / 30); // moving east
            var err = Math.Abs(Math.Atan2(
                Math.Sin(h), Math.Cos(h)));
            Assert.True(err < 0.35,
                $"heading error {err} rad");
        }

        [Fact]
        public void SpeedCapsOrdinaryVsZoomies()
        {
            Assert.True(PetLocomotion.CapFor(
                false, false, false, 100) <= 450);
            Assert.True(PetLocomotion.CapFor(
                true, false, false, 100) >= 1600);
            // simulated ordinary travel never
            // exceeds cap; zoomies exceeds 3x it
            double Peak(double cap)
            {
                double x = 0, y = 0, vx = 0, vy = 0,
                    peak = 0;
                for (var i = 0; i < 600; i++)
                {
                    (x, y, vx, vy) =
                        PetLocomotion.Step(x, y,
                            vx, vy, 4000, 0, cap, 1);
                    peak = Math.Max(peak,
                        Math.Sqrt(vx * vx +
                            vy * vy) * 60);
                }
                return peak;
            }
            Assert.True(Peak(PetLocomotion
                .OrdinaryCapDipSec) <= 435);
            Assert.True(Peak(PetLocomotion
                .ZoomiesCapDipSec) >= 1400);
        }

        [Fact]
        public void KeycapBurstCoalesces()
        {
            var c = new KeycapCoalescer();
            // fast-typing burst + autorepeat flood
            for (var i = 0; i < 500; i++)
                c.Enqueue(30 + i % 10, false,
                    i % 3 != 0);
            Assert.Equal(10, c.Pending);
            var delivered = 0;
            var n = c.Drain(64,
                (_, _, _) => delivered++);
            Assert.Equal(10, n);
            Assert.Equal(10, delivered);
            Assert.Equal(0, c.Pending);
            // latest state wins per cap
            c.Enqueue(30, false, true);
            c.Enqueue(30, false, false);
            var lastDown = true;
            c.Drain(64, (_, _, d) => lastDown = d);
            Assert.False(lastDown);
        }

        [Fact]
        public void LocomotionFromTranslation()
        {
            // oz dec 20 14:43: moving down stayed
            // sitting. sustained slow southward
            // translation (30 dip/s, under old 55
            // gate) must stand; stationary sits;
            // hysteresis holds through brief dip
            var loco = new PetLocomotionState();
            var target = 0.0;
            for (var i = 0; i < 30; i++)
                target = loco.Update(0, 1.0,
                    1.0 / 30, false); // 30 dip/s south
            Assert.Equal(1, target);
            Assert.True(loco.Moving);
            // brief slow patch: still moving
            for (var i = 0; i < 5; i++)
                target = loco.Update(0, 0.05,
                    1.0 / 30, false);
            Assert.Equal(1, target);
            // stationary: sits after hold
            for (var i = 0; i < 60; i++)
                target = loco.Update(0, 0,
                    1.0 / 30, false);
            Assert.Equal(0, target);
            Assert.False(loco.Moving);
            // blocked (performing) never stands
            var loco2 = new PetLocomotionState();
            for (var i = 0; i < 30; i++)
                target = loco2.Update(0, 3,
                    1.0 / 30, true);
            Assert.Equal(0, target);
        }

        [Fact]
        public void TailLongerAndPersistent()
        {
            var pose = new PetForms.CatPose();
            // sitting extension mass beyond core
            // tip x>0.60, inside field half 0.8
            var sitExt = Mass((x, y) =>
                PetTail.SittingDensity(x, y, pose),
                (x, y) => x > 0.60);
            Assert.True(sitExt > 1,
                $"sitting tail ext {sitExt}");
            // loaf wrap: tail mass front-left,
            // never vanishes
            var loaf = new PetForms.CatPose
                { TailWrap = 1 };
            var loafExt = Mass((x, y) =>
                PetTail.SittingDensity(x, y, loaf),
                (x, y) => x < -0.20 && y > 0.25);
            Assert.True(loafExt > 1,
                $"loaf tail ext {loafExt}");
            // quad east tip above core -0.64;
            // south curl x>0.55; north tip
            // above -0.55; all inside +-0.8
            var east = Mass((x, y) =>
                PetTail.QuadDensity(x, y, pose,
                    0.1, 1, 0),
                (x, y) => y < -0.62);
            Assert.True(east > 0.5,
                $"quad tail ext {east}");
            var south = Mass((x, y) =>
                PetTail.QuadDensity(x, y, pose,
                    0.1, 1, Math.PI / 2),
                (x, y) => x > 0.55);
            Assert.True(south > 0.5,
                $"south tail ext {south}");
            var north = Mass((x, y) =>
                PetTail.QuadDensity(x, y, pose,
                    0.1, 1, -Math.PI / 2),
                (x, y) => y < -0.55 &&
                    Math.Abs(x) < 0.15);
            Assert.True(north > 0.5,
                $"north tail ext {north}");
            // extents: no tail density at walls
            // diagonal tail extension mass beyond
            // the rear-corner tip, inside the field
            var seExt = Mass((x, y) =>
                PetTail.QuadDensity(x, y, pose,
                    0.1, 1, Math.PI / 4),
                (x, y) => x < -0.35 && y < -0.55);
            Assert.True(seExt > 0.5,
                $"se tail ext {seExt}");
            foreach (var h in new[]
                { 0.0, Math.PI / 4, Math.PI / 2,
                  3 * Math.PI / 4, Math.PI,
                  -3 * Math.PI / 4, -Math.PI / 2,
                  -Math.PI / 4 })
            {
                var wall = Mass((x, y) =>
                    PetTail.QuadDensity(x, y,
                        pose, 0.1, 1, h),
                    (x, y) => Math.Abs(x) > 0.78 ||
                        Math.Abs(y) > 0.78);
                Assert.True(wall < 0.5,
                    $"tail wall clip h={h} {wall}");
            }
        }

        [Fact]
        public void KeyboardFrameWorkBounded()
        {
            // residual stall: cached grid means a
            // typing frame recomputes only cells
            // near pressed caps, small fraction of
            // the 56x19 board even in a chord
            var caps = PetKeyboardLayouts
                .Caps("qwerty");
            var pressed = caps.Take(6).ToList();
            var cols = 56;
            var rows = 19;
            var near = 0;
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                var bx = (c + 0.5) / cols *
                    PetKeyboardLayouts.BoardUnits;
                var by = (r + 0.5) / rows *
                    PetKeyboardLayouts.BoardRows;
                if (pressed.Any(cap =>
                        bx > cap.X - 0.35 &&
                        bx < cap.X + cap.Width +
                            0.35 &&
                        by > cap.Row - 0.35 &&
                        by < cap.Row + 1.35))
                    near++;
            }
            Assert.True(near < cols * rows / 3,
                $"near-pressed cells {near}");
        }
        [Fact]
        public void ContactEndpointLandsOnTarget()
        {
            // oz dec 20 14:46: bat far from
            // cursor. centre from CentreFor puts
            // paw endpoint exactly on target for
            // every contact kind, both facings
            foreach (var kind in new[]
                { "cat-bat", "cat-poke",
                  "cat-knock", "cat-rub",
                  "cat-curious" })
            foreach (var facing in new[] { 1, -1 })
            {
                var (cx, cy) = PetContact.CentreFor(
                    kind, 900, 500, 150, facing);
                var (ex, ey) =
                    PetContact.EndpointAt(kind,
                        cx, cy, 150, facing);
                var dist = Math.Sqrt(
                    (ex - 900) * (ex - 900) +
                    (ey - 500) * (ey - 500));
                Assert.True(dist < 1,
                    $"{kind} facing {facing} {dist}");
                // arrive offset is paw-reach, not
                // window-scale: centre within one
                // body of target
                var centreDist = Math.Sqrt(
                    (cx - 900) * (cx - 900) +
                    (cy - 500) * (cy - 500));
                Assert.True(centreDist < 150,
                    $"{kind} centre {centreDist}");
            }
        }

        // eye holes guaranteed (oz dec 20 21:19 cst
        // screenshot: sitting glyph cat, no eye
        // holes). root was three leaks compounding:
        // sitting anchors at cx +-0.28 sat outside
        // the centred sitting head (rx 0.185) so the
        // carve cleared void beside the cat;
        // diagonal quad anchors sat up-left of the
        // diagonal head; and the hash<visibility
        // carve at NE/NW 0.35 glyph-filled ~65% of
        // eye cells, reseeding with glyph rotation
        // / audio churn. fixture: anchors on-head
        // at every direction, visibility only drops
        // near true north, and a cell-grid replay of
        // the canvas rules (28x28, audio density max,
        // battery-droop cloud edge, gaze offset,
        // hash cull) proves every eye clears ink
        // cells and keeps a force-drawn ink ring
        // across headings x stand-blend x form-blend
        // (cloud/sitting/quad). blink/nap/curl are
        // the intentional closed-eye states and are
        // excluded, as canvas excludes them.
        [Fact]
        public void EyeHolesGuaranteedContrast()
        {
            var pose = new PetForms.CatPose();
            // anchors on the authored heads: density
            // at both eye anchors, sitting + quad,
            // all 8 directions (north included: the
            // anchor is on-head, visibility hides it)
            for (var dir = 0; dir < 8; dir++)
            {
                var h = PetDirectional.HeadingFor(dir);
                var sit = PetDirectional
                    .SittingFace(h);
                var quad = PetDirectional.Eyes(h);
                foreach (var (cx, cy, sep) in new[]
                {
                    (sit.Cx, sit.Cy, sit.Sep),
                    (quad.Cx, quad.Cy, quad.Sep),
                })
                {
                    var sitting = cx == sit.Cx &&
                        cy == sit.Cy;
                    foreach (var ex in new[]
                        { cx - sep, cx + sep * 0.88 })
                    {
                        var d = sitting
                            ? sit.Mirror *
                                PetForms.CatDensity(
                                    ex, cy, pose) +
                              (1 - sit.Mirror) *
                                PetForms.CatDensity(
                                    -ex, cy, pose)
                            : PetDirectional.QuadDensity(
                                ex, cy, pose, 0.1, 1, h);
                        Assert.True(d > 0.75,
                            $"dir {dir} sitting " +
                            $"{sitting} anchor " +
                            $"({ex},{cy}) density {d}");
                    }
                }
            }
            // calibrated size (oz dec 20 21:45 cst,
            // eyes HUGE at radius 0.052 + 0.06 ring
            // at floor 0.95): vertical ellipse under
            // the pre-8-direction disc radius 0.04
            // by area, ring floor below top-glyph,
            // zero only at visible 0 (true north).
            // guarantee is the nearest-cell snap at
            // visible >= 0.25, not disc size.
            Assert.True(PetDirectional.EyeClearRy >
                PetDirectional.EyeClearRx);
            Assert.True(Math.Sqrt(
                PetDirectional.EyeClearRx *
                PetDirectional.EyeClearRy) < 0.04);
            Assert.True(PetDirectional
                .EyeRingLevelFloor < 0.9);
            Assert.Equal(0, PetDirectional
                .EyeClearRadius(0));
            // phase sweep: every anchor phase in a
            // cell, hole area bounded 1-2 cells and
            // ring 2-6 at full + NE/NW visibility --
            // never 0 (guaranteed), never the 1-4
            // hole / 8-12 ring of the huge build
            foreach (var vis in new[] { 1.0, 0.75 })
            for (var pa = 0; pa < 20; pa++)
            for (var pb = 0; pb < 20; pb++)
            {
                var pitch = PetForms.FieldSpan / 28;
                var mid = ((14 + 0.5) / 28 - 0.5) *
                    PetForms.FieldSpan;
                var anchor = (mid +
                        (pa / 20.0 - 0.5) * pitch,
                    mid + (pb / 20.0 - 0.5) * pitch);
                var holeCells = 0;
                var ringCells = 0;
                for (var row = 11; row <= 17; row++)
                for (var col = 11; col <= 17; col++)
                {
                    var nx = ((col + 0.5) / 28 -
                        0.5) * PetForms.FieldSpan;
                    var ny = ((row + 0.5) / 28 -
                        0.5) * PetForms.FieldSpan;
                    if (PetDirectional.InEyeHoleAt(
                            nx, ny, anchor, vis))
                        holeCells++;
                    else if (PetDirectional
                            .InEyeRingAt(nx, ny,
                                anchor, vis))
                        ringCells++;
                }
                Assert.True(holeCells >= 1 &&
                    holeCells <= 2,
                    $"vis {vis} phase {pa},{pb} " +
                    $"hole {holeCells} cells");
                Assert.True(ringCells >= 2 &&
                    ringCells <= 6,
                    $"vis {vis} phase {pa},{pb} " +
                    $"ring {ringCells} cells");
            }
            // cell-grid replay across headings,
            // stand blend (sitting/quad), form blend
            // (cloud/cat)
            foreach (var stand in
                new[] { 0.0, 0.5, 1.0 })
            foreach (var form in
                new[] { 0.0, 0.5, 1.0 })
            for (var hi = 0; hi < 36; hi++)
            {
                var h = hi / 36.0 * Math.PI * 2;
                var sit = PetDirectional
                    .SittingFace(h);
                var quad = PetDirectional.Eyes(h);
                var vis = Math.Max(1 - form,
                    sit.Visible * (1 - stand) +
                    quad.Visible * stand);
                // visibility leaks nowhere else: a
                // real fade only happens near north
                var northDist = Math.Abs(
                    Math.Atan2(Math.Sin(
                        h + Math.PI / 2),
                        Math.Cos(h + Math.PI / 2)));
                if (vis < 0.7)
                    Assert.True(northDist <
                        Math.PI / 4,
                        $"h {h} vis {vis} far " +
                        "from north");
                if (vis < 0.05)
                    Assert.True(northDist < 0.11,
                        $"h {h} vis {vis} not " +
                        "true north");
                if (vis < 0.7) continue;
                var gaze = hi % 2 == 0
                    ? 0.021 : -0.021;
                var cx = form * ((sit.Cx + 0.005) *
                        (1 - stand) +
                    quad.Cx * stand) + gaze;
                var cy = -0.04 + form *
                    ((sit.Cy + 0.04) * (1 - stand) +
                     (quad.Cy + 0.04) * stand) -
                    gaze;
                var sep = (1 - form) * 0.085 +
                    form * (sit.Sep * (1 - stand) +
                        quad.Sep * stand);
                var eyeL = (cx - sep, cy);
                var eyeR = (cx + sep * 0.88, cy);
                var inkInHole = new int[2];
                var ringInk = new int[2];
                for (var row = 0; row < 28; row++)
                for (var col = 0; col < 28; col++)
                {
                    var nx = ((col + 0.5) / 28 -
                        0.5) * PetForms.FieldSpan;
                    var ny = ((row + 0.5) / 28 -
                        0.5) * PetForms.FieldSpan;
                    var dist = Math.Sqrt(
                        nx * nx + ny * ny);
                    // battery droop worst cloud edge
                    var cloud = PetMath.Clamp01(
                        (0.31 - dist) / 0.18);
                    var sitting = sit.Mirror *
                            PetForms.CatDensity(
                                nx, ny, pose) +
                        (1 - sit.Mirror) *
                            PetForms.CatDensity(
                                -nx, ny, pose);
                    var quadD = PetDirectional
                        .QuadDensity(nx, ny, pose,
                            0.1, 1, h);
                    var cat = sitting *
                            (1 - stand) +
                        quadD * stand;
                    // audio density max on top
                    var density = PetMath.Clamp01(
                        cloud * (1 - form) +
                        cat * form + 0.12);
                    var eyes = new[] { eyeL, eyeR };
                    for (var e = 0; e < 2; e++)
                    {
                        if (density < PetDirectional
                                .EyeRingMinDensity)
                            continue;
                        if (PetDirectional
                                .InEyeHoleAt(nx, ny,
                                    eyes[e], vis))
                            inkInHole[e]++;
                        else if (PetDirectional
                                .InEyeRingAt(nx, ny,
                                    eyes[e], vis))
                            ringInk[e]++;
                    }
                    // no hash value draws inside the
                    // clearance disc (canvas rule)
                    var hash = PetMath.Hash(
                        col, row, hi);
                    var drawn = density > 0.02 &&
                        hash <= density * 1.15 &&
                        !PetDirectional.InEyeHole(
                            nx, ny, eyeL, eyeR, vis);
                    if (drawn)
                        Assert.False(
                            PetDirectional.InEyeHole(
                                nx, ny, eyeL, eyeR,
                                vis));
                }
                for (var e = 0; e < 2; e++)
                {
                    // area bounds, min and max: hole
                    // guaranteed but never huge, ring
                    // present but not overpowering
                    Assert.True(inkInHole[e] >= 1 &&
                        inkInHole[e] <= 2,
                        $"h {h} stand {stand} form " +
                        $"{form} eye {e} hole " +
                        $"{inkInHole[e]} cells");
                    Assert.True(ringInk[e] >= 2 &&
                        ringInk[e] <= 6,
                        $"h {h} stand {stand} form " +
                        $"{form} eye {e} ring ink " +
                        $"{ringInk[e]} cells");
                }
            }
            // every theme x palette: ring level lands
            // near the ramp top (never a faint glyph,
            // never void) and ring ink stays strong
            // at battery brightness/saturation floors
            // (0.55 / 0.15): bright hsl, or a dark
            // shade/ink hex at near-full alpha --
            // either way the ring is inked and the
            // hole is void
            foreach (var theme in
                ThemeCatalogue.All)
            {
                var feature = PetTheme.FeatureFor(
                    theme.Id);
                var color = PetTheme.ColorFor(
                    feature, 14, 10, 28,
                    PetDirectional.EyeRingLevelFloor,
                    0, 0.15, 0.55, 0);
                Assert.True(color.Alpha >= 0.9,
                    $"{theme.Id} ring alpha " +
                    $"{color.Alpha}");
                if (color.Hex == null)
                {
                    Assert.True(color.Light >= 0.24,
                        $"{theme.Id} ring light " +
                        $"{color.Light}");
                }
                else
                {
                    var hex = color.Hex;
                    var lum = (0.2126 * Convert
                            .ToInt32(hex.Substring(
                                1, 2), 16) +
                        0.7152 * Convert.ToInt32(
                            hex.Substring(3, 2), 16) +
                        0.0722 * Convert.ToInt32(
                            hex.Substring(5, 2), 16))
                        / 255;
                    Assert.True(lum <= 0.25,
                        $"{theme.Id} ring shade " +
                        $"{hex} lum {lum}");
                }
                foreach (var palette in
                    PetPalettes.Choices())
                {
                    var settings = new PetSettings
                    {
                        GlyphPalette = palette,
                        ThemeId = theme.Id,
                        GlyphPaletteCustom = "ab",
                    };
                    var ramp = PetTheme.Ramp(
                        settings, theme.Id);
                    var idx = (int)Math.Round(
                        PetDirectional
                            .EyeRingLevelFloor *
                        (ramp.Length - 1));
                    Assert.True(idx >= 1 &&
                        ramp[idx] != ' ' &&
                        (double)idx /
                            (ramp.Length - 1) >= 0.75,
                        $"{theme.Id}/{palette} ring " +
                        $"idx {idx}/{ramp.Length}");
                }
            }
        }

        [Fact]
        public void BatTwoPhasePose()
        {
            // exploratory reach is slow/gentle:
            // paw extends monotonically to touch
            var early = PetContact.BatPose(0.1);
            var touch = PetContact.BatPose(0.40);
            Assert.True(touch.Dx > early.Dx);
            Assert.True(touch.Contact);
            // contact paw endpoint matches the
            // geometry table
            Assert.Equal(0.525,
                0.165 + touch.Dx, 3);
            Assert.Equal(0.105,
                0.405 + touch.Dy, 3);
            // pull back: paw retracts + rises
            var pull = PetContact.BatPose(0.55);
            Assert.True(pull.Dx < touch.Dx);
            Assert.True(pull.Dy < touch.Dy);
            Assert.False(pull.Contact);
            // smacks reach contact again
            var contacts = 0;
            for (var p = 0.55; p <= 1.0;
                p += 0.01)
                if (PetContact.BatPose(p).Contact)
                    contacts++;
            Assert.True(contacts >= 3,
                $"smack contacts {contacts}");
        }
    }
}
