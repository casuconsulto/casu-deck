using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // surface perching (oz dec 20 21:47/21:48 cst):
    // generalized edge segments (window/taskbar,
    // uia text/bubble/image, pixel detector proven
    // pure), candidate scoring with cursor/caret/
    // active-input avoidance, tail drape geometry,
    // labelled surface_perching config, registry
    // probability/params, geometry-only audit.
    public class PetPerchTests
    {
        private static PetPerchContext Ctx(
            double petX = 960, double petY = 700,
            double cursorX = 100, double cursorY = 100)
            => new PetPerchContext
            {
                PetX = petX, PetY = petY,
                Body = 150,
                CursorX = cursorX, CursorY = cursorY,
                WorkArea = new PetRectD(0, 0, 1920,
                    1040),
            };

        private static PetEdgeSegment Seg(
            PetEdgeKind kind, double x1, double x2,
            double y, long source = 1, int z = 1,
            bool fg = false) => new PetEdgeSegment
            {
                Kind = kind, X1 = x1, X2 = x2, Y = y,
                SourceKey = source, Z = z,
                Foreground = fg,
            };

        [Fact]
        public void TextLineBeatsWindowTop()
        {
            var segs = new[]
            {
                Seg(PetEdgeKind.WindowTop, 400, 1400,
                    300, source: 1),
                Seg(PetEdgeKind.UiaTextLine, 500, 1300,
                    520, source: 2, fg: true),
                Seg(PetEdgeKind.TaskbarTop, 0, 1920,
                    1040, source: 3),
            };
            var scored = PetPerch.Score(segs, Ctx(),
                () => 0);
            Assert.NotEmpty(scored);
            Assert.Equal(PetEdgeKind.UiaTextLine,
                scored[0].Segment.Kind);
            // seat base sits on the line: centre is
            // seat-offset above the edge
            Assert.Equal(520 - PetPerch.SeatOffset(
                150, false), scored[0].SeatY, 3);
        }

        [Fact]
        public void WindowRectsBecomeEdges()
        {
            var windows = new List<PetWindowRect>
            {
                new PetWindowRect
                {
                    Rect = new PetRectD(200, 150, 900,
                        600),
                    SourceKey = 10, Z = 0,
                    Foreground = true,
                },
                new PetWindowRect
                {
                    Rect = new PetRectD(0, 1040, 1920,
                        48),
                    SourceKey = 11, Z = 5,
                    Taskbar = true,
                },
            };
            var segs = PetPerch.SegmentsFromWindows(
                windows, new PetRectD(0, 0, 1920, 1040));
            Assert.Contains(segs, s =>
                s.Kind == PetEdgeKind.WindowTop &&
                s.Y == 150 && s.Foreground);
            Assert.Contains(segs, s =>
                s.Kind == PetEdgeKind.WindowBottom &&
                s.Y == 750);
            Assert.Contains(segs, s =>
                s.Kind == PetEdgeKind.TaskbarTop);
            Assert.Contains(segs, s =>
                s.Kind == PetEdgeKind.WorkAreaBottom);
            // taskbar gets no bottom-edge perch
            Assert.DoesNotContain(segs, s =>
                s.SourceKey == 11 &&
                s.Kind == PetEdgeKind.WindowBottom);
        }

        [Fact]
        public void CursorAndCaretSeatsRejected()
        {
            var seg = Seg(PetEdgeKind.UiaTextLine,
                500, 1300, 520, source: 2, fg: true);
            // cursor parked on the line centre: seats
            // near it die, far-end seats survive
            var ctx = Ctx(cursorX: 900, cursorY: 470);
            var scored = PetPerch.Score(
                new[] { seg }, ctx, () => 0);
            Assert.All(scored, c => Assert.True(
                Math.Abs(c.SeatX - 900) > 100,
                "seat " + c.SeatX + " covers cursor"));
            // caret on the line: no seat may cover it
            ctx = Ctx();
            ctx.Caret = new PetRectD(880, 500, 3, 18);
            scored = PetPerch.Score(new[] { seg },
                ctx, () => 0);
            Assert.All(scored, c => Assert.False(
                c.BodyRect.Inflate(18).Intersects(
                    ctx.Caret.Value)));
            // caret covering the whole line width
            // (selection) leaves no seat at all
            ctx.Caret = new PetRectD(480, 470, 840,
                60);
            Assert.Empty(PetPerch.Score(
                new[] { seg }, ctx, () => 0));
        }

        [Fact]
        public void ActiveInputUiaSeatsRejected()
        {
            // focused edit bounds: a text line inside
            // it is where oz is typing, never a perch
            var ctx = Ctx();
            ctx.Focus = new PetRectD(450, 400, 900,
                300);
            var inside = Seg(PetEdgeKind.UiaTextLine,
                500, 1300, 520, source: 2, fg: true);
            Assert.Empty(PetPerch.Score(
                new[] { inside }, ctx, () => 0));
            // window-top seat above the same focus
            // rect still scores (body over titlebar,
            // not over the input)
            var top = Seg(PetEdgeKind.WindowTop, 400,
                1400, 360, source: 1);
            Assert.NotEmpty(PetPerch.Score(
                new[] { top }, ctx, () => 0));
        }

        [Fact]
        public void OccludedSeatRejected()
        {
            var seg = Seg(PetEdgeKind.WindowTop, 400,
                1400, 300, source: 1, z: 3);
            var ctx = Ctx();
            // a front window covering the whole ledge
            ctx.Occluders = new List<PetWindowRect>
            {
                new PetWindowRect
                {
                    Rect = new PetRectD(300, 100,
                        1200, 500),
                    SourceKey = 99, Z = 0,
                },
            };
            Assert.Empty(PetPerch.Score(
                new[] { seg }, ctx, () => 0));
            // same rect behind the segment window
            // occludes nothing
            ctx.Occluders = new List<PetWindowRect>
            {
                new PetWindowRect
                {
                    Rect = new PetRectD(300, 100,
                        1200, 500),
                    SourceKey = 99, Z = 9,
                },
            };
            Assert.NotEmpty(PetPerch.Score(
                new[] { seg }, ctx, () => 0));
        }

        [Fact]
        public void EndSeatPreferredForTailHang()
        {
            var seg = Seg(PetEdgeKind.WindowTop, 400,
                1400, 300, source: 1);
            var scored = PetPerch.Score(
                new[] { seg }, Ctx(), () => 0);
            var best = scored[0];
            var endDist = Math.Min(
                best.SeatX - seg.X1,
                seg.X2 - best.SeatX);
            Assert.True(endDist < 150,
                "best seat not near an end: " +
                best.SeatX);
            // tail side is the near end
            Assert.Equal(
                best.SeatX - seg.X1 <=
                    seg.X2 - best.SeatX ? -1 : 1,
                best.TailSide);
        }

        [Fact]
        public void FollowTracksMovingWindow()
        {
            var seg = Seg(PetEdgeKind.WindowTop, 400,
                1400, 300, source: 7);
            var current = PetPerch.Score(
                new[] { seg }, Ctx(), () => 0)[0];
            var moved = Seg(PetEdgeKind.WindowTop,
                460, 1460, 340, source: 7);
            var followed = PetPerch.Follow(current,
                new[] { moved }, 150, false);
            Assert.NotNull(followed);
            Assert.Equal(340 - PetPerch.SeatOffset(
                150, false), followed!.SeatY, 3);
            Assert.Equal(current.SeatX + 60,
                followed.SeatX, 3);
            // surface gone = null, caller leaves
            Assert.Null(PetPerch.Follow(current,
                Array.Empty<PetEdgeSegment>(), 150,
                false));
            // teleported surface = lost, not followed
            var jumped = Seg(PetEdgeKind.WindowTop,
                400, 1400, 900, source: 7);
            Assert.Null(PetPerch.Follow(current,
                new[] { jumped }, 150, false));
        }

        [Fact]
        public void TailDrapeHangsBelowEdge()
        {
            var pts = PetPerch.DrapePoints(1, 1, 0);
            // chain descends monotonically and the
            // tip is well below the edge line
            for (var i = 1; i < pts.Length; i++)
                Assert.True(pts[i].Y >= pts[i - 1].Y);
            Assert.True(pts[pts.Length - 1].Y >
                0.44 + 0.25);
            Assert.True(pts[pts.Length - 1].X > 0.4);
            // mirrored side mirrors x
            var left = PetPerch.DrapePoints(-1, 1, 0);
            Assert.Equal(-pts[pts.Length - 1].X,
                left[left.Length - 1].X, 3);
            // blend 0 = no hang yet (arrival morph)
            var zero = PetPerch.DrapePoints(1, 0, 0);
            Assert.True(zero[zero.Length - 1].Y <=
                0.46);
            // density: present at the hang, absent at
            // the body centre and the far side
            var tip = pts[pts.Length - 1];
            Assert.True(PetPerch.DrapeDensity(
                tip.X, tip.Y - 0.08, 1, 1, 0) > 0.2);
            Assert.Equal(0, PetPerch.DrapeDensity(
                0, 0, 1, 1, 0));
            Assert.Equal(0, PetPerch.DrapeDensity(
                -0.52, 0.70, 1, 1, 0));
            Assert.Equal(0, PetPerch.DrapeDensity(
                tip.X, tip.Y, 1, 0, 0));
            // sway moves the tip over time (gravity
            // pendulum, not a rigid hook)
            var swayA = PetPerch.DrapePoints(1, 1,
                0.4)[4].X;
            var swayB = PetPerch.DrapePoints(1, 1,
                2.2)[4].X;
            Assert.NotEqual(swayA, swayB);
        }

        [Fact]
        public void GroundTailMaskSparesBody()
        {
            Assert.Equal(0, PetPerch.GroundTailMask(
                0, 0.40, 1));
            Assert.Equal(0, PetPerch.GroundTailMask(
                -0.55, 0.42, 1));
            Assert.True(PetPerch.GroundTailMask(
                0.58, 0.42, 1) > 0.8);
            Assert.True(PetPerch.GroundTailMask(
                -0.58, 0.42, -1) > 0.8);
        }

        [Fact]
        public void SurfacePerchingConfigDefaults()
        {
            // default window: shipped geometry only;
            // uia is explicit opt-in, typos never
            // opt anyone in
            Assert.Equal(PetPerchMode.Window,
                PetPerchConfig.Parse(null).Mode);
            Assert.Equal(PetPerchMode.Window,
                PetPerchConfig.Parse(
                    new Dictionary<string, string>())
                    .Mode);
            Assert.Equal(PetPerchMode.Uia,
                PetPerchConfig.Parse(
                    new Dictionary<string, string>
                    {
                        ["surface_perching"] = "uia",
                    }).Mode);
            Assert.Equal(PetPerchMode.Off,
                PetPerchConfig.Parse(
                    new Dictionary<string, string>
                    {
                        ["surface_perching"] = "off",
                    }).Mode);
            Assert.Equal(PetPerchMode.Window,
                PetPerchConfig.Parse(
                    new Dictionary<string, string>
                    {
                        ["surface_perching"] = "bogus",
                    }).Mode);
        }

        [Fact]
        public void RegistryRowProbabilityAndParams()
        {
            var overrides = PetBehaviorOverrides.Parse(
                new Dictionary<string, string>
                {
                    ["behavior_params"] =
                        "cat-perch.probability=180," +
                        "cat-perch.loaf=60," +
                        "cat-perch.tail=140",
                    ["behavior_disabled"] = "cat-loaf",
                });
            Assert.Equal(180, overrides.Param(
                "cat-perch", "probability"));
            Assert.Equal(60, overrides.Param(
                "cat-perch", "loaf", 35));
            // round-trips through format/parse
            var again = PetBehaviorOverrides.Parse(
                new Dictionary<string, string>
                {
                    ["behavior_params"] =
                        overrides.FormatParams(),
                });
            Assert.Equal(180, again.Param(
                "cat-perch", "probability"));
            // registry window lists cat-perch and its
            // labelled settings; fuzzy finds the
            // surface_perching field itself
            var rows = PetBehaviorRegistry.Search(
                new Dictionary<string, double>(),
                overrides, "");
            Assert.Contains(rows, r => !r.IsSetting &&
                r.Behavior.Id == "cat-perch");
            var field = PetBehaviorRegistry.Search(
                new Dictionary<string, double>(),
                overrides, "surface_perching",
                PetPerchMode.Uia);
            var setting = field.First(r => r.IsSetting &&
                r.Setting!.Key ==
                    "surface_perching").Setting!;
            Assert.StartsWith("uia",
                setting.ValueLabel);
            Assert.Contains("geometry only",
                setting.Help);
            var settings = PetBehaviorRegistry
                .SettingsFor(PetPerch.Behavior,
                    new Dictionary<string, double>(),
                    overrides, PetPerchMode.Window);
            Assert.Equal(180, settings.First(s =>
                s.Key == "probability").Value);
            Assert.StartsWith("window",
                settings.First(s =>
                    s.Key == "surface_perching")
                    .ValueLabel);
        }

        [Fact]
        public void AuditSurfaceCarriesNoGeometry()
        {
            // distinctive geometry fed through scoring
            // must not appear in the audit/diagnostic
            // line: fixed vocabulary only (mode, state,
            // edge kind, counts, probe cost)
            var seg = Seg(PetEdgeKind.UiaTextLine,
                1234.5, 1876.5, 765.25, source: 424242,
                fg: true);
            var scored = PetPerch.Score(
                new[] { seg }, Ctx(), () => 0);
            var line = PetPerch.DescribeForAudit(
                PetPerchMode.Uia, "perched",
                scored[0].Segment.Kind, scored.Count,
                42, 317);
            Assert.DoesNotContain("1234", line);
            Assert.DoesNotContain("765", line);
            Assert.DoesNotContain("424242", line);
            Assert.Contains("mode=uia", line);
            Assert.Contains("edge=UiaTextLine", line);
            Assert.Contains("probe_nodes=317", line);
        }

        [Fact]
        public void PixelDetectorFindsBubbleEdge()
        {
            // synthetic screenshot-ish grid: bright
            // bubble on dark ground, bottom edge is a
            // long horizontal step; text-ish noise
            // rows stay under min run
            var w = 320; var h = 200;
            var lum = new float[w * h];
            for (var y = 40; y < 120; y++)
                for (var x = 60; x < 260; x++)
                    lum[y * w + x] = 0.9f;
            var segs = PetPerch.SegmentsFromLuminance(
                lum, w, h);
            Assert.Contains(segs, s =>
                Math.Abs(s.Y - 120) <= 1 &&
                s.X1 <= 64 && s.X2 >= 256);
            Assert.Contains(segs, s =>
                Math.Abs(s.Y - 40) <= 1);
            // uniform grid = no edges
            Assert.Empty(PetPerch
                .SegmentsFromLuminance(
                    new float[w * h], w, h));
        }

        [Fact]
        public void LoafSeatSitsLowerThanSit()
        {
            Assert.True(PetPerch.SeatOffset(150, true) <
                PetPerch.SeatOffset(150, false));
            var seg = Seg(PetEdgeKind.WindowTop, 400,
                1400, 300, source: 1);
            var ctx = Ctx();
            ctx.Loaf = true;
            var scored = PetPerch.Score(
                new[] { seg }, ctx, () => 0);
            Assert.Equal(300 - PetPerch.SeatOffset(
                150, true), scored[0].SeatY, 3);
        }
    }
}
