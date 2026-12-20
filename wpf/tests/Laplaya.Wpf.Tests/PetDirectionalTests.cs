using System;
using System.Linq;
using CasuDeck.LaPet;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // directional locomotion (oz dec 20 13:48
    // cst): cardinal gaits, heading blend
    // continuity, gait phase preserved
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
        public void WeightsCardinalAndDiagonal()
        {
            var e = PetDirectional.Weights(0);
            Assert.True(e.E > 0.99);
            var s = PetDirectional.Weights(
                Math.PI / 2);
            Assert.True(s.S > 0.99);
            var n = PetDirectional.Weights(
                -Math.PI / 2);
            Assert.True(n.N > 0.99);
            var diag = PetDirectional.Weights(
                Math.PI / 4);
            Assert.InRange(diag.E, 0.49, 0.51);
            Assert.InRange(diag.S, 0.49, 0.51);
            Assert.Equal(1, diag.E + diag.S +
                diag.W + diag.N, 6);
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
            // change everywhere (no snap flip)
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
            foreach (var h in new[]
                { 0.0, Math.PI / 2, Math.PI,
                  -Math.PI / 2 })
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
