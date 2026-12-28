using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.pet slice 4 (oz dec 28): room mode terrarium
    // + gravity modality -- integration/landing/
    // platform collision, climb path (sides climbable,
    // bare edge reluctant), surface anchoring delta
    // riding + break, toy soft gravity settle-to-
    // outline, room wrap, knockables session state.
    public class PetGravityTests
    {
        private const double Feet = 66;   // body 150*.44
        private const double Margin = 45; // body 150*.30

        private static List<PetPlatform> Room() =>
            PetRoomLayout.Build(880, 620)
                .PlatformsAt(0, 0);

        private static PetGravityBody BodyAt(
            double x, double y)
        {
            var body = new PetGravityBody();
            body.Engage(x, y, 0, 0);
            return body;
        }

        private static void Run(PetGravityBody body,
            IReadOnlyList<PetPlatform> platforms,
            double desiredX, double desiredFeetY,
            double seconds, bool wrap = true,
            double cap = 640)
        {
            var steps = (int)(seconds * 60);
            for (var i = 0; i < steps; i++)
                body.Step(1.0 / 60, platforms,
                    desiredX, desiredFeetY, cap,
                    Feet, Margin, 0, 880, 0, wrap);
        }

        [Fact]
        public void GravityPullsAndLandingSquashes()
        {
            var platforms = Room();
            var floor = platforms.First(p =>
                p.Kind == PetPlatformKind.Floor);
            // flipping gravity on mid-air drops him
            var body = BodyAt(440, 120);
            var sawFallSpeed = 0.0;
            for (var i = 0; i < 180 &&
                     !body.Grounded; i++)
            {
                body.Step(1.0 / 60, platforms,
                    440, floor.Top, 640, Feet, Margin,
                    0, 880, 0, wrapX: true);
                sawFallSpeed = Math.Max(
                    sawFallSpeed, body.Vy);
            }
            Assert.True(body.Grounded);
            Assert.Equal(floor.Id, body.SupportId);
            Assert.Equal(floor.Top - Feet, body.Y, 1);
            Assert.True(sawFallSpeed > 500);
            Assert.True(body.LastLandImpact > 500);
            Assert.True(body.Squash > 0.2);
            // squash decays, he stays grounded
            Run(body, platforms, 440, floor.Top, 1);
            Assert.True(body.Grounded);
            Assert.Equal(0, body.Squash, 2);
        }

        [Fact]
        public void LandsOnShelfNotThroughIt()
        {
            var platforms = Room();
            var shelf = platforms.First(p =>
                p.Id == PetRoomLayout.ShelfRightId);
            var body = BodyAt(shelf.CentreX,
                shelf.Top - Feet - 160);
            Run(body, platforms, shelf.CentreX,
                shelf.Top, 2);
            Assert.True(body.Grounded);
            Assert.Equal(shelf.Id, body.SupportId);
            Assert.Equal(shelf.Top - Feet, body.Y, 1);
        }

        [Fact]
        public void WalksOffEdgeAndFalls()
        {
            var platforms = Room();
            var shelf = platforms.First(p =>
                p.Id == PetRoomLayout.ShelfRightId);
            var floor = platforms.First(p =>
                p.Kind == PetPlatformKind.Floor);
            var body = BodyAt(shelf.CentreX,
                shelf.Top - Feet - 40);
            Run(body, platforms, shelf.CentreX,
                shelf.Top, 1);
            Assert.Equal(shelf.Id, body.SupportId);
            // desire the floor far left: walk off, fall
            Run(body, platforms, 120, floor.Top, 4);
            Assert.True(body.Grounded);
            Assert.Equal(floor.Id, body.SupportId);
        }

        [Fact]
        public void JumpClearsLowShelf()
        {
            var platforms = Room();
            var step = platforms.First(p =>
                p.Id == PetRoomLayout.StepId);
            var floor = platforms.First(p =>
                p.Kind == PetPlatformKind.Floor);
            var body = BodyAt(440, floor.Top - Feet);
            Run(body, platforms, 440, floor.Top, 0.5);
            Assert.True(body.Grounded);
            Run(body, platforms, step.CentreX,
                step.Top, 5);
            Assert.True(body.Grounded);
            Assert.Equal(step.Id, body.SupportId);
        }

        [Fact]
        public void ClimbPathUsesShelvesNotBareEdge()
        {
            var platforms = Room();
            var perch = platforms.First(p =>
                p.Id == PetRoomLayout.PerchId);
            var path = PetGravityMath.PlanPath(
                platforms, 0, perch.Id, Margin);
            Assert.NotNull(path);
            Assert.All(path!, hop => Assert.NotEqual(
                PetHopKind.ReluctantClimb, hop.Kind));
            // and he actually gets up there
            var floor = platforms.First(p =>
                p.Kind == PetPlatformKind.Floor);
            var body = BodyAt(440, floor.Top - Feet);
            Run(body, platforms, 440, floor.Top, 0.5);
            Run(body, platforms, perch.CentreX,
                perch.Top, 12);
            Assert.True(body.Grounded);
            Assert.Equal(perch.Id, body.SupportId);
        }

        [Fact]
        public void ClimbActPrefersSideClimb()
        {
            // high shelf: jump cannot clear 420, side
            // climb is the route and he executes it
            var floor = PetPlatform.FloorAt(0, 880, 594);
            var high = new PetPlatform
            {
                Id = 7, Left = 300, Right = 580,
                Top = 174, Bottom = 188,
                Kind = PetPlatformKind.Shelf,
            };
            var platforms = new List<PetPlatform>
                { floor, high };
            var path = PetGravityMath.PlanPath(
                platforms, 0, 7, Margin,
                preferClimb: true);
            Assert.NotNull(path);
            Assert.Contains(path!, hop => hop.Kind ==
                PetHopKind.Climb);
            var body = BodyAt(440, floor.Top - Feet);
            body.PreferClimb = true;
            Run(body, platforms, 440, floor.Top, 0.5);
            var sawClimbing = false;
            for (var i = 0; i < 720; i++)
            {
                body.Step(1.0 / 60, platforms,
                    high.CentreX, high.Top, 640,
                    Feet, Margin, 0, 880, 0,
                    wrapX: true);
                if (body.Mode ==
                        PetGravityMode.Climbing)
                    sawClimbing = true;
            }
            Assert.True(sawClimbing);
            Assert.True(body.Grounded);
            Assert.Equal(7, body.SupportId);
        }

        [Fact]
        public void BareEdgeReluctantOnlyWhenOnlyWay()
        {
            // a high platform with unclimbable sides
            // and no stepping stones: the bare edge is
            // the only route, planner names it reluctant
            var floor = PetPlatform.FloorAt(0, 880, 594);
            var high = new PetPlatform
            {
                Id = 7, Left = 300, Right = 580,
                Top = 90, Bottom = 104,
                Kind = PetPlatformKind.Shelf,
                ClimbableSides = false,
            };
            var edge = new PetPlatform
            {
                Id = 8, Left = -30, Right = 0,
                Top = 30, Bottom = 594,
                Kind = PetPlatformKind.Edge,
                ClimbableSides = false,
                Reluctant = true,
            };
            var platforms = new List<PetPlatform>
                { floor, high, edge };
            var path = PetGravityMath.PlanPath(
                platforms, 0, 7, Margin);
            Assert.NotNull(path);
            Assert.Contains(path!, hop => hop.Kind ==
                PetHopKind.ReluctantClimb);
            // with a climbable side available the edge
            // is never chosen
            high.ClimbableSides = true;
            path = PetGravityMath.PlanPath(
                platforms, 0, 7, Margin);
            Assert.NotNull(path);
            Assert.All(path!, hop => Assert.NotEqual(
                PetHopKind.ReluctantClimb, hop.Kind));
        }

        [Fact]
        public void AnchorRidesSurfaceDelta()
        {
            var platforms = Room();
            var shelf = platforms.First(p =>
                p.Id == PetRoomLayout.ShelfRightId);
            var body = BodyAt(shelf.CentreX,
                shelf.Top - Feet - 40);
            Run(body, platforms, shelf.CentreX,
                shelf.Top, 1);
            Assert.Equal(shelf.Id, body.SupportId);
            var x0 = body.X;
            var y0 = body.Y;
            // window/shelf dragged: +120 x, -60 y
            foreach (var p in platforms)
                if (p.Id == shelf.Id)
                {
                    p.Left += 120; p.Right += 120;
                    p.Top -= 60; p.Bottom -= 60;
                }
            // desired rides with the surface too
            body.Step(1.0 / 60, platforms,
                body.X, shelf.Top + 60, 640,
                Feet, Margin, 0, 880, 0, wrapX: true);
            Assert.Equal(x0 + 120, body.X, 1);
            Assert.Equal(y0 - 60, body.Y, 1);
            Assert.True(body.Grounded);
        }

        [Fact]
        public void AnchorBreakDropsHim()
        {
            var platforms = Room();
            var shelf = platforms.First(p =>
                p.Id == PetRoomLayout.ShelfRightId);
            var body = BodyAt(shelf.CentreX,
                shelf.Top - Feet - 40);
            Run(body, platforms, shelf.CentreX,
                shelf.Top, 1);
            Assert.True(body.Grounded);
            // surface vanishes (window closed)
            platforms.RemoveAll(p => p.Id == shelf.Id);
            body.Step(1.0 / 60, platforms,
                body.X, 594, 640, Feet, Margin,
                0, 880, 0, wrapX: true);
            Assert.True(body.AnchorBroke);
            Assert.True(body.Airborne);
            Run(body, platforms, body.X, 594, 3);
            Assert.True(body.Grounded);
            Assert.Equal(0, body.SupportId); // floor
        }

        [Fact]
        public void RoomWrapKeepsMomentum()
        {
            var platforms = Room();
            var floor = platforms.First(p =>
                p.Kind == PetPlatformKind.Floor);
            var body = BodyAt(840, floor.Top - Feet);
            Run(body, platforms, 840, floor.Top, 0.5);
            Assert.True(body.Grounded);
            body.Vx = 900;
            // desired unwrapped beyond the right wall:
            // crosses, re-enters left, still grounded
            var crossed = false;
            for (var i = 0; i < 90; i++)
            {
                body.Step(1.0 / 60, platforms,
                    940, floor.Top, 1200,
                    Feet, Margin, 0, 880, 0,
                    wrapX: true);
                if (body.X < 200) crossed = true;
            }
            Assert.True(crossed);
            Assert.True(body.Grounded);
        }

        [Fact]
        public void FallActBounces()
        {
            var platforms = Room();
            var floor = platforms.First(p =>
                p.Kind == PetPlatformKind.Floor);
            var body = BodyAt(440, floor.Top - Feet);
            Run(body, platforms, 440, floor.Top, 0.5);
            body.BouncesLeft = 2;
            body.JumpToward(560, floor.Top, Feet,
                arcRise: 220);
            var bounces = 0;
            var wasAir = true;
            for (var i = 0; i < 360; i++)
            {
                body.Step(1.0 / 60, platforms,
                    560, floor.Top, 640, Feet,
                    Margin, 0, 880, 0, wrapX: true);
                if (body.JustLanded && wasAir &&
                    body.Airborne)
                    bounces++;
                wasAir = body.Airborne;
                if (body.Grounded && i > 30) break;
            }
            Assert.True(body.Grounded);
            Assert.True(bounces >= 1);
            Assert.Equal(0, body.BouncesLeft);
        }

        [Fact]
        public void ToySoftGravitySettlesOnShelf()
        {
            var platforms = Room();
            var shelf = platforms.First(p =>
                p.Id == PetRoomLayout.ShelfLeftId);
            var toy = new PetToy
            {
                X = shelf.CentreX,
                Y = shelf.Top - 140,
                Vx = 0, Vy = 0,
                Visible = true, Radius = 28,
            };
            var anchor = new PetToyAnchor();
            var bounds = new PetRect(0, 0, 880, 594);
            var maxVy = 0.0;
            for (var i = 0; i < 600 &&
                     !anchor.Anchored; i++)
            {
                PetToyGravity.Step(toy, 1.0 / 60,
                    bounds, platforms,
                    gravityOn: false, wrap: true,
                    anchor);
                maxVy = Math.Max(maxVy, toy.Vy);
            }
            // drifted, did not drop: terminal soft speed
            Assert.True(maxVy <=
                PetGravityMath.SoftTerminal + 1);
            Assert.True(anchor.Anchored);
            Assert.Equal(shelf.Id, anchor.SurfaceId);
            Assert.Equal(shelf.Top - 28, toy.Y, 1);
            Assert.Equal(0, toy.Speed);
        }

        [Fact]
        public void ToyAnchorRidesAndBreaks()
        {
            var platforms = Room();
            var shelf = platforms.First(p =>
                p.Id == PetRoomLayout.ShelfLeftId);
            var toy = new PetToy
            {
                X = shelf.CentreX,
                Y = shelf.Top - 28,
                Visible = true, Radius = 28,
            };
            var anchor = new PetToyAnchor();
            anchor.Set(shelf);
            var bounds = new PetRect(0, 0, 880, 594);
            // surface dragged: toy rides delta-for-delta
            shelf.Left += 90; shelf.Right += 90;
            shelf.Top += 40; shelf.Bottom += 40;
            PetToyGravity.Step(toy, 1.0 / 60, bounds,
                platforms, gravityOn: false,
                wrap: true, anchor);
            Assert.Equal(shelf.CentreX, toy.X, 1);
            Assert.Equal(shelf.Top - 28, toy.Y, 1);
            Assert.True(anchor.Anchored);
            // surface vanishes: anchor breaks, toy
            // soft-settles to the next surface/floor
            platforms.RemoveAll(p => p.Id == shelf.Id);
            for (var i = 0; i < 900; i++)
                PetToyGravity.Step(toy, 1.0 / 60,
                    bounds, platforms,
                    gravityOn: false, wrap: true,
                    anchor);
            Assert.True(anchor.Anchored);
            Assert.Equal(0, anchor.SurfaceId);
        }

        [Fact]
        public void ToyGravityOnBouncesAndRests()
        {
            var platforms = Room();
            var floor = platforms.First(p =>
                p.Kind == PetPlatformKind.Floor);
            var toy = new PetToy
            {
                X = 440, Y = 120, Vx = 300, Vy = 0,
                Visible = true, Radius = 28,
            };
            var anchor = new PetToyAnchor();
            var bounds = new PetRect(0, 0, 880,
                floor.Top);
            var bounced = false;
            var prevVy = 0.0;
            for (var i = 0; i < 1200; i++)
            {
                PetToyGravity.Step(toy, 1.0 / 60,
                    bounds, platforms,
                    gravityOn: true, wrap: true,
                    anchor);
                if (prevVy > 200 && toy.Vy < 0)
                    bounced = true;
                prevVy = toy.Vy;
                if (toy.Speed == 0) break;
            }
            Assert.True(bounced);
            Assert.Equal(0, toy.Speed);
            Assert.True(toy.Y + 28 <= floor.Top + 1);
        }

        [Fact]
        public void BattedToyTravelsThenSettles()
        {
            // gravity off: a hard bat is ballistic, the
            // settle only owns the slow tail
            var platforms = Room();
            var toy = new PetToy
            {
                X = 200, Y = 300, Vx = 700, Vy = -650,
                Visible = true, Radius = 28,
            };
            var anchor = new PetToyAnchor();
            var bounds = new PetRect(0, 0, 880, 594);
            var minY = toy.Y;
            for (var i = 0; i < 1800 &&
                     !anchor.Anchored; i++)
            {
                PetToyGravity.Step(toy, 1.0 / 60,
                    bounds, platforms,
                    gravityOn: false, wrap: true,
                    anchor);
                minY = Math.Min(minY, toy.Y);
            }
            Assert.True(minY < 180); // it travelled up
            Assert.True(anchor.Anchored);
            Assert.Equal(0, toy.Speed);
        }

        [Fact]
        public void KnockablesFallStayAndReset()
        {
            var layout = PetRoomLayout.Build(880, 620);
            var mug = layout.Knockables.First(k =>
                k.Id == "mug");
            Assert.True(mug.OnShelf);
            // standing still beside it: innocent
            layout.StepKnockables(1.0 / 60,
                mug.X + 30, mug.Y, 0, false,
                -500, -500, 0);
            Assert.True(mug.OnShelf);
            // moving through it: off it goes
            var knocked = layout.StepKnockables(
                1.0 / 60, mug.X + 30, mug.Y, 300,
                false, -500, -500, 0);
            Assert.Single(knocked);
            Assert.False(mug.OnShelf);
            for (var i = 0; i < 300 && mug.Falling;
                 i++)
                layout.StepKnockables(1.0 / 60,
                    -500, -500, 0, false,
                    -500, -500, 0);
            Assert.False(mug.Falling);
            Assert.Equal(layout.FloorY - mug.Radius,
                mug.Y, 1);
            // stays knocked off for the session...
            layout.StepKnockables(1.0 / 60,
                mug.X, mug.Y, 0, false,
                -500, -500, 0);
            Assert.False(mug.OnShelf);
            // ...reset on reopen
            layout.ResetKnockables();
            Assert.True(mug.OnShelf);
            Assert.Equal(mug.HomeY, mug.Y);
        }

        [Fact]
        public void RoomLayoutScalesAndKeepsIds()
        {
            var layout = PetRoomLayout.Build(880, 620);
            var ids = layout.Platforms
                .Select(p => p.Id).ToList();
            layout.Resize(1200, 800);
            Assert.Equal(ids, layout.Platforms
                .Select(p => p.Id).ToList());
            var perch = layout.Platforms.First(p =>
                p.Id == PetRoomLayout.PerchId);
            Assert.True(perch.Top < 200);
            // every shelf reachable from the floor by
            // an honest (non-reluctant) route
            foreach (var p in layout.Platforms.Where(
                         p => p.Kind is
                             PetPlatformKind.Shelf or
                             PetPlatformKind.Perch))
            {
                var path = PetGravityMath.PlanPath(
                    layout.Platforms, 0, p.Id, Margin);
                Assert.NotNull(path);
                Assert.All(path!, hop =>
                    Assert.NotEqual(
                        PetHopKind.ReluctantClimb,
                        hop.Kind));
            }
        }

        [Fact]
        public void SettingsAndCommands()
        {
            var defaults = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            Assert.True(defaults.GravityRoom);
            Assert.False(defaults.GravityDesktop);
            var set = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["gravity_room"] = "false",
                    ["gravity_desktop"] = "true",
                });
            Assert.False(set.GravityRoom);
            Assert.True(set.GravityDesktop);
            var ids = PetCommands.All
                .Select(c => c.Id).ToList();
            Assert.Contains("pet.room", ids);
            Assert.Contains("pet.gravity", ids);
            Assert.Contains("pet.preview.cat-fall",
                ids);
            Assert.Contains("pet.preview.cat-climb",
                ids);
            var menu = PetContextMenu.Build(
                "sometimes", roomOpen: true,
                gravityOn: true);
            Assert.Contains(menu, m =>
                m.Action == "pet-room" && m.Checked);
            Assert.Contains(menu, m =>
                m.Action == "pet-gravity" && m.Checked);
        }

        [Fact]
        public void GravityActsVisibilityBudget()
        {
            // rarity by weight, cooldowns anti-repeat
            // only (visibility budget, slice 2 law)
            var fall = PetBehaviors.ById("cat-fall")!;
            var climb = PetBehaviors.ById("cat-climb")!;
            Assert.Equal("cat-fall", fall.Kind);
            Assert.Equal("cat-climb", climb.Kind);
            Assert.True(fall.Weight >= 1.0);
            Assert.True(climb.Weight >= 1.0);
            Assert.True(fall.CooldownMs <= 45000);
            Assert.True(climb.CooldownMs <= 45000);
            Assert.Contains(fall.Params,
                p => p.Key == "bounces");
            // registry carries both, desktop-only
            Assert.NotNull(PetRegistryAdapter
                .ById("cat-fall"));
            Assert.NotNull(PetRegistryAdapter
                .ById("cat-climb"));
        }
    }
}
