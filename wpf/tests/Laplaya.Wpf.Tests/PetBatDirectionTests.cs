using System;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // oz dec 29 2026: batting opposite the mouse,
    // and never seen bat-toy land. two dead stages:
    // (1) rendered paw mirrors off heading, heading
    // kept the approach direction -- arriving from
    // beyond the target swung away from it;
    // (2) contact centre clamped a window-half from
    // the floor, paw out of range of a floor-resting
    // toy -- every bat-toy whiffed. these pin aim
    // and reach, not weights.
    public class PetBatDirectionTests
    {
        private const double Body = 150;
        private const double Win = Body * 1.6;

        [Theory]
        [InlineData(200, 0)]
        [InlineData(-200, 0)]
        [InlineData(200, 200)]
        [InlineData(-200, 200)]
        [InlineData(200, -200)]
        [InlineData(-200, -200)]
        public void PawSwingsTowardTargetQuadrants(
            double dx, double dy)
        {
            // cat at origin, target at (dx,dy):
            // facing is target side, heading aims
            // at target, sitting mirror puts the
            // asymmetric paw on the target side,
            // endpoint lands on the target side
            var facing = PetContact.FacingFor(dx);
            Assert.Equal(Math.Sign(dx), facing);
            var heading = PetContact.HeadingFor(
                dx, dy);
            var mirror = PetDirectional
                .SittingFace(heading).Mirror;
            // canvas snaps paw-asym mirror whole
            var snapped = mirror >= 0.5 ? 1 : 0;
            Assert.Equal(dx > 0 ? 1 : 0, snapped);
            var (cx, cy) = PetContact.CentreFor(
                "cat-bat", dx, dy, Body, facing);
            var (ex, ey) = PetContact.EndpointAt(
                "cat-bat", cx, cy, Body, facing);
            Assert.Equal(dx, ex, 6);
            Assert.Equal(dy, ey, 6);
            // paw contact point through the swing
            // stays on the target side of centre
            var (pawX, _) = PetBatContact.PawAt(
                PetBatContact.SwingEnd, 50,
                cx, cy, Body, facing);
            Assert.Equal(Math.Sign(dx),
                Math.Sign(pawX - cx));
        }

        [Fact]
        public void FloorRestingToyIsInPawRange()
        {
            // work area 1920x1040, toy resting on
            // the floor, shrunk to its floor scale
            // (radius 56*0.4/2), cat centre clamped
            // the old window-half way vs the new
            // body-margin way
            double bottom = 1040;
            double toyR = 56 * 0.4 / 2;
            double toyX = 900, toyY = bottom - toyR;
            var facing = PetContact.FacingFor(
                toyX - 700);
            var (cx, cy) = PetContact.CentreClamped(
                "cat-knock", toyX, toyY, Body, facing,
                0, 0, 1920, bottom);
            // centre reachable: not held a
            // window-half above the floor
            Assert.True(cy > bottom - Win / 2);
            var (pawX, pawY) = PetBatContact.PawAt(
                PetBatContact.SwingEnd, 50,
                cx, cy, Body, facing);
            var quality = PetBatContact
                .ContactQuality(pawX, pawY,
                    toyX, toyY, toyR, Body);
            Assert.NotNull(quality);
            // impulse goes away from the cat,
            // toward/through the toy side
            var (vx, _) = PetBatContact.Impulse(
                50, 25, facing, quality!.Value, 1);
            Assert.True(vx > 0);
        }

        [Fact]
        public void FloorToyFromTheRightBatsLeft()
        {
            double bottom = 1040;
            double toyR = 56 * 0.4 / 2;
            double toyX = 900, toyY = bottom - toyR;
            var facing = PetContact.FacingFor(
                toyX - 1100);
            Assert.Equal(-1, facing);
            var (cx, cy) = PetContact.CentreClamped(
                "cat-knock", toyX, toyY, Body, facing,
                0, 0, 1920, bottom);
            Assert.True(cx > toyX);
            var (pawX, pawY) = PetBatContact.PawAt(
                PetBatContact.SwingEnd, 50,
                cx, cy, Body, facing);
            var quality = PetBatContact
                .ContactQuality(pawX, pawY,
                    toyX, toyY, toyR, Body);
            Assert.NotNull(quality);
            var (vx, _) = PetBatContact.Impulse(
                50, 25, facing, quality!.Value, 1);
            Assert.True(vx < 0);
        }

        [Fact]
        public void WrapNearestCopyAimsThroughWall()
        {
            // cat near left edge, cursor near right:
            // shortest toroidal delta is negative
            // (through the wall), paw swings left
            double width = 1920;
            var dx = PetWrapMath.Delta(
                60, 1880, width);
            Assert.True(dx < 0);
            Assert.Equal(-1,
                PetContact.FacingFor(dx));
            var heading = PetContact.HeadingFor(
                dx, 0);
            Assert.True(PetDirectional
                .SittingFace(heading).Mirror < 0.5);
            // and the mirror case swings right
            var dx2 = PetWrapMath.Delta(
                1880, 60, width);
            Assert.True(dx2 > 0);
            Assert.Equal(1,
                PetContact.FacingFor(dx2));
        }

        [Fact]
        public void RoomFloorToyInPawRange()
        {
            // room rect 400x300 at (100,100): toy
            // on the room floor, same reach math
            double left = 100, top = 100;
            double right = 500, bottom = 400;
            double toyR = 17;
            double toyX = 300, toyY = bottom - toyR;
            var facing = PetContact.FacingFor(1);
            var (cx, cy) = PetContact.CentreClamped(
                "cat-knock", toyX, toyY, Body, facing,
                left, top, right, bottom);
            var (pawX, pawY) = PetBatContact.PawAt(
                PetBatContact.SwingEnd, 50,
                cx, cy, Body, facing);
            Assert.NotNull(PetBatContact
                .ContactQuality(pawX, pawY,
                    toyX, toyY, toyR, Body));
        }

        [Fact]
        public void BatToyWeightsVisibilityBudget()
        {
            var bat = PetBehaviors.ById("bat-toy")!;
            Assert.Equal(3.0, bat.Weight, 6);
            Assert.Equal(45000, bat.CooldownMs);
            var rally = PetRegistryAdapter
                .ChainById("self-rally")!;
            Assert.Equal(1.8, rally.Weight, 6);
        }

        [Fact]
        public void BatDueFloorBoundsTheGap()
        {
            // dec 30: weights alone never guaranteed
            // a sighting (perch/examine/keyboard/
            // carry ate sampled bats). due-ness:
            // eligible + no contact for the window
            // => next idle roll is bat-toy; any
            // gate closed => never due.
            Assert.False(PetContact.BatDue(
                PetContact.BatDueAfterSecs - 1, true));
            Assert.True(PetContact.BatDue(
                PetContact.BatDueAfterSecs, true));
            Assert.True(PetContact.BatDue(
                PetContact.BatDueAfterSecs * 4, true));
            Assert.False(PetContact.BatDue(
                PetContact.BatDueAfterSecs * 4,
                false));
            // window is minutes, not hours: a
            // normal session sees several floors
            Assert.InRange(
                PetContact.BatDueAfterSecs, 300, 900);
        }

        [Fact]
        public void ContactKindsOwnTravel()
        {
            // the kinds StartAct ends perch/examine
            // for and MoveStep yields the keyboard/
            // viz anchor to (dec 30 eaters)
            foreach (var kind in new[]
                { "cat-knock", "cat-bat", "cat-rub",
                  "cat-poke", "cat-curious" })
                Assert.True(
                    PetContact.IsContact(kind), kind);
            foreach (var kind in new[]
                { "cat-loaf", "cat-perch", "nap",
                  "cat-zoomies", "spin" })
                Assert.False(
                    PetContact.IsContact(kind), kind);
        }

        [Fact]
        public void DockedWhimExcursionIsVisible()
        {
            // docked whim amplitude 0.55 (dec 29):
            // scale excursion at intensity 100 is
            // plainly observable, not a few percent
            Assert.True(PetDepth.Scale(0.55) > 1.3);
            Assert.True(PetDepth.Scale(-0.55) < 0.77);
            Assert.True(PetDepth.Scale(0.9) > 1.5);
        }
    }
}
