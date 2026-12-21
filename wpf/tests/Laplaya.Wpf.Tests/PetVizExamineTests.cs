using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.LaPet;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // viz durations + waveform readability (oz
    // dec 21 00:44 cst) and examine-content (oz
    // dec 21 00:45 cst): long sampled viz ranges
    // with registry params, waveform contour/
    // area/zero-line correlated with the input
    // envelope, examine target selection with
    // cursor/caret/active-input avoidance and
    // sequence phases. geometry only throughout.
    public class PetVizExamineTests
    {
        private static Dictionary<string, double>
            NoWeights() =>
            new Dictionary<string, double>();

        // ---- viz durations ----

        [Fact]
        public void VizDefaultRangesAreLong()
        {
            var o = new PetBehaviorOverrides();
            foreach (var id in new[]
                {
                    "viz-spectrum", "viz-scope",
                    "viz-waveform",
                })
                Assert.Equal((25.0, 60.0),
                    PetVizDurations.Range(id, o));
            Assert.Equal((35.0, 90.0),
                PetVizDurations.Range(
                    "viz-spectrogram", o));
            // sampled stays inside the range and
            // far past the old 5.6-12.6s registry
            // range at both ends
            Assert.Equal(25000, PetVizDurations
                .SampleMs("viz-waveform", o, () => 0));
            Assert.Equal(60000, PetVizDurations
                .SampleMs("viz-waveform", o, () => 1));
            Assert.Equal("25-60s", PetVizDurations
                .RangeLabel("viz-scope", o));
        }

        [Fact]
        public void VizDurationParamsExposedAndPersist()
        {
            var act = PetBehaviors.ById(
                "viz-waveform")!;
            var settings = PetBehaviorRegistry
                .SettingsFor(act, NoWeights(),
                    new PetBehaviorOverrides());
            var lo = settings.First(s =>
                s.Key == "duration_min");
            var hi = settings.First(s =>
                s.Key == "duration_max");
            Assert.Equal(25, lo.Default);
            Assert.Equal(60, hi.Default);
            Assert.Equal("s", lo.Unit);
            Assert.Contains("tacitus inference",
                lo.Help);
            // generic duration help shows the range
            Assert.Contains("25-60s", settings
                .First(s => s.Key == "duration")
                .Help);
            // fuzzy search surfaces the fields
            var rows = PetBehaviorRegistry.Search(
                NoWeights(),
                new PetBehaviorOverrides(),
                "viz-waveform.duration_min");
            Assert.Contains(rows, r => r.IsSetting &&
                r.Setting!.Id ==
                    "viz-waveform.duration_min");
            // params round-trip ini-shaped, clamped
            var o = PetBehaviorOverrides.Parse(
                new Dictionary<string, string>
                {
                    ["behavior_params"] =
                        "viz-scope.duration_min=40," +
                        "viz-scope.duration_max=999," +
                        "viz-scope.duration=100",
                });
            Assert.Equal((40.0, 180.0),
                PetVizDurations.Range("viz-scope",
                    o));
            Assert.DoesNotContain(
                "viz-scope.duration=",
                o.FormatParams());
            // inverted range is ordered, never
            // sampled backwards
            var inv = new PetBehaviorOverrides();
            inv.SetParam("viz-scope",
                "duration_min", 90, 25);
            inv.SetParam("viz-scope",
                "duration_max", 30, 60);
            Assert.Equal((30.0, 90.0),
                PetVizDurations.Range("viz-scope",
                    inv));
        }

        // ---- waveform readability ----

        private static double Correlation(
            double[] a, double[] b)
        {
            var ma = a.Average();
            var mb = b.Average();
            var num = 0.0;
            var da = 0.0;
            var db = 0.0;
            for (var i = 0; i < a.Length; i++)
            {
                num += (a[i] - ma) * (b[i] - mb);
                da += (a[i] - ma) * (a[i] - ma);
                db += (b[i] - mb) * (b[i] - mb);
            }
            return num / Math.Sqrt(da * db);
        }

        [Fact]
        public void WaveformHeightsTrackEnvelope()
        {
            // fixture envelope: quiet, swell, peak,
            // dip, second peak, quiet
            var wave = new double[56];
            for (var i = 0; i < wave.Length; i++)
            {
                var u = i / (double)(wave.Length - 1);
                wave[i] = Math.Min(1,
                    0.08 + 0.9 * Math.Exp(
                        -Math.Pow((u - 0.3) / 0.13, 2)) +
                    0.65 * Math.Exp(
                        -Math.Pow((u - 0.75) / 0.09, 2)));
            }
            var heights = PetWaveform.ColumnHeights(
                wave, 28);
            var cols = new double[28];
            for (var c = 0; c < 28; c++)
                cols[c] = wave[(int)Math.Round(
                    (c + 0.5) / 28 *
                    (wave.Length - 1))];
            Assert.True(Correlation(heights, cols) >
                0.95,
                "rendered column heights must " +
                "follow the input envelope");
            // peak column much taller than quiet
            Assert.True(heights.Max() >
                heights.Min() * 3);
        }

        [Fact]
        public void WaveformContourAreaZeroLine()
        {
            var wave = Enumerable.Repeat(0.8, 32)
                .ToArray();
            var half = PetWaveform.HalfHeight(
                wave, 0.5);
            // contour at +-height is brightest
            var contour = PetWaveform.Density(
                wave, 0.5, 0.5 + half);
            var contourLow = PetWaveform.Density(
                wave, 0.5, 0.5 - half);
            var fill = PetWaveform.Density(
                wave, 0.5, 0.5 + half * 0.5);
            var outside = PetWaveform.Density(
                wave, 0.5, 0.5 + half + 0.15);
            Assert.True(contour > fill);
            Assert.True(contourLow > fill);
            Assert.True(fill > 0);
            Assert.Equal(0, outside);
            // zero line present even in silence,
            // and silence has no tall columns
            var silent = new double[32];
            Assert.True(PetWaveform.Density(
                silent, 0.5, 0.5) > 0.8);
            Assert.True(PetWaveform.Density(
                silent, 0.1, 0.5) > 0.8);
            Assert.Equal(PetWaveform.MinHalf,
                PetWaveform.HalfHeight(silent, 0.5),
                6);
            Assert.Equal(0, PetWaveform.Density(
                silent, 0.5, 0.9));
        }

        [Fact]
        public void VizViewportNoClampSlabs()
        {
            var p = new PetAudioParams
            {
                Wave = Enumerable.Repeat(1.0, 28)
                    .ToArray(),
                Spectrum = Enumerable.Repeat(1.0, 28)
                    .ToArray(),
                Scope = new double[28],
            };
            var gram = new List<double[]>();
            // outside the body-sized viewport:
            // void, not repeated edge amplitude
            Assert.Equal(0, PetVizViewport.Density(
                "waveform", 0.79, 0, p, gram));
            Assert.Equal(0, PetVizViewport.Density(
                "waveform", -0.79, 0, p, gram));
            Assert.Equal(0, PetVizViewport.Density(
                "spectrum", 0.79, 0, p, gram));
            // inside: waveform contour near the
            // top of the viewport at full amplitude
            Assert.True(PetVizViewport.Density(
                "waveform", 0,
                -PetVizViewport.HalfExtent *
                    (2 * PetWaveform.MaxHalf),
                p, gram) > 0.8);
        }

        // screenshot-like render (oz dec 21:
        // block rows 1/B K, contour unreadable):
        // render the density field to the same
        // 28-col glyph grid the canvas draws,
        // assert the envelope is a connected
        // bright line tracking the fixture, fill
        // stays faint, and eye-hole cells carve
        // out of it (canvas carve is
        // unconditional; pin the geometry here).
        [Fact]
        public void WaveformRenderIsConnectedLine()
        {
            var wave = new double[56];
            for (var i = 0; i < wave.Length; i++)
            {
                var u = i / (double)(wave.Length - 1);
                wave[i] = Math.Min(1,
                    0.08 + 0.9 * Math.Exp(
                        -Math.Pow((u - 0.3) / 0.13, 2)) +
                    0.65 * Math.Exp(
                        -Math.Pow((u - 0.75) / 0.09, 2)));
            }
            const int cols = 28, rows = 28;
            var grid = new double[cols, rows];
            var art = new System.Text.StringBuilder();
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var u = (c + 0.5) / cols;
                    var v = 1 - (r + 0.5) / rows;
                    grid[c, r] = PetWaveform
                        .Density(wave, u, v);
                    art.Append(PetVizField
                        .IntensityGlyph(grid[c, r]));
                }
                art.Append('\n');
            }
            // bright line cells exist and form a
            // connected path: every column has a
            // bright cell in the top half, and
            // adjacent columns' brightest rows
            // differ by at most 3 (no block steps)
            var brightRow = new int[cols];
            for (var c = 0; c < cols; c++)
            {
                var best = -1;
                var bestD = 0.0;
                for (var r = 0; r < rows / 2; r++)
                    if (grid[c, r] > bestD)
                    {
                        bestD = grid[c, r];
                        best = r;
                    }
                Assert.True(bestD > 0.75,
                    "column " + c +
                    " has envelope line ink\n" +
                    art);
                brightRow[c] = best;
                if (c > 0)
                    Assert.True(Math.Abs(
                        brightRow[c] -
                        brightRow[c - 1]) <= 3,
                        "line connected at col " +
                        c + "\n" + art);
            }
            // line height tracks fixture envelope
            var lineH = brightRow.Select(r =>
                (double)(rows / 2 - r)).ToArray();
            var fixture = new double[cols];
            for (var c = 0; c < cols; c++)
                fixture[c] = wave[(int)Math.Round(
                    (c + 0.5) / cols *
                    (wave.Length - 1))];
            Assert.True(Correlation(lineH,
                fixture) > 0.9,
                "rendered line follows envelope\n" +
                art);
            // fill is faint: interior cells well
            // under the line stay low density
            // (no block rows)
            var interior = PetWaveform.Density(
                wave, 0.3, 0.62);
            Assert.True(interior < 0.35,
                "fill faint, got " + interior);
            // eyes preserved: eye anchors carve
            // regardless of waveform density
            var eyes = PetDirectional
                .SittingFace(0);
            Assert.True(PetDirectional.InEyeHole(
                eyes.Cx - eyes.Sep, eyes.Cy,
                (eyes.Cx - eyes.Sep, eyes.Cy),
                (eyes.Cx + eyes.Sep, eyes.Cy),
                eyes.Visible));
        }

        // ---- examine-content ----

        private static PetPerchContext Ctx(
            double cursorX = 100,
            double cursorY = 100) =>
            new PetPerchContext
            {
                PetX = 960, PetY = 700,
                Body = 150,
                CursorX = cursorX,
                CursorY = cursorY,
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
        public void ExaminePrefersContentBlocks()
        {
            var segs = new[]
            {
                Seg(PetEdgeKind.WindowTop, 400,
                    1400, 300, source: 1),
                Seg(PetEdgeKind.UiaTextLine, 500,
                    1300, 520, source: 2, fg: true),
                Seg(PetEdgeKind.TaskbarTop, 0, 1920,
                    1040, source: 3),
                Seg(PetEdgeKind.WorkAreaBottom, 0,
                    1920, 1040, source: -1),
            };
            var scored = PetExamine.Score(segs,
                Ctx(), () => 0);
            Assert.NotEmpty(scored);
            Assert.Equal(PetEdgeKind.UiaTextLine,
                scored[0].Segment.Kind);
            // furniture is never content
            Assert.DoesNotContain(scored, t =>
                t.Segment.Kind is
                    PetEdgeKind.TaskbarTop or
                    PetEdgeKind.WorkAreaBottom);
            // paw endpoint lands on the edge point
            var top = scored[0];
            var paw = PetContact.EndpointAt(
                "cat-poke", top.CentreX, top.CentreY,
                150, top.Facing);
            Assert.Equal(top.EdgeX, paw.X, 3);
            Assert.Equal(top.EdgeY, paw.Y, 3);
            Assert.InRange(top.EdgeX,
                top.Segment.X1, top.Segment.X2);
        }

        [Fact]
        public void ExamineAvoidsCursorCaretFocus()
        {
            var block = Seg(PetEdgeKind.UiaTextLine,
                500, 1300, 520, source: 2, fg: true);
            // cursor on a short block: every
            // contact is too close to the hand
            var shortBlock = Seg(
                PetEdgeKind.UiaTextLine, 850, 950,
                520, source: 3, fg: true);
            var cursorCtx = Ctx(cursorX: 900,
                cursorY: 520);
            Assert.Empty(PetExamine.Score(
                new[] { shortBlock }, cursorCtx,
                () => 0));
            // cursor on a long block: only far
            // contacts survive, none near the hand
            var farScored = PetExamine.Score(
                new[] { block }, cursorCtx, () => 0);
            Assert.All(farScored, t =>
            {
                var pdx = 900 - t.EdgeX;
                var pdy = 520 - t.EdgeY;
                Assert.True(Math.Sqrt(pdx * pdx +
                    pdy * pdy) >= 150 * 0.55);
                Assert.False(t.BodyRect.Inflate(28)
                    .Contains(900, 520));
            });
            // caret under the block refuses it
            var caretCtx = Ctx();
            caretCtx.Caret = new PetRectD(880, 500,
                4, 24);
            var caretScored = PetExamine.Score(
                new[] { block }, caretCtx, () => 0);
            Assert.All(caretScored, t =>
                Assert.False(t.BodyRect.Inflate(18)
                    .Intersects(caretCtx.Caret.Value)));
            // active input: paw point inside the
            // focused element refuses outright
            var focusCtx = Ctx();
            focusCtx.Focus = new PetRectD(450, 460,
                900, 160);
            Assert.Empty(PetExamine.Score(
                new[] { block }, focusCtx, () => 0));
            // occluded by a front window: refused
            var occCtx = Ctx();
            occCtx.Occluders = new[]
            {
                new PetWindowRect
                {
                    Rect = new PetRectD(400, 300,
                        1100, 500),
                    SourceKey = 99, Z = 0,
                },
            };
            Assert.Empty(PetExamine.Score(
                new[] { block }, occCtx, () => 0));
        }

        [Fact]
        public void ExamineSequencePhases()
        {
            // full sequence in order
            var seen = new List<PetExaminePhase>();
            for (var p = 0.0; p <= 1.0; p += 0.02)
            {
                var (phase, _) =
                    PetExamineSequence.PhaseAt(
                        p, rub: true, knock: true);
                if (seen.Count == 0 ||
                    seen[^1] != phase)
                    seen.Add(phase);
            }
            Assert.Equal(new[]
                {
                    PetExaminePhase.Approach,
                    PetExaminePhase.Stare,
                    PetExaminePhase.Tap,
                    PetExaminePhase.Rub,
                    PetExaminePhase.Knock,
                    PetExaminePhase.Settle,
                }, seen);
            // rub/knock off: phases skipped, tap
            // still happens
            var seen2 = new HashSet<PetExaminePhase>();
            for (var p = 0.0; p <= 1.0; p += 0.02)
                seen2.Add(PetExamineSequence
                    .PhaseAt(p, false, false).Phase);
            Assert.Contains(PetExaminePhase.Tap,
                seen2);
            Assert.DoesNotContain(
                PetExaminePhase.Rub, seen2);
            Assert.DoesNotContain(
                PetExaminePhase.Knock, seen2);
            // tap pose cycles per tap
            Assert.Equal(0.5,
                PetExamineSequence.PoseProgress(
                    PetExaminePhase.Tap, 0.5, 3),
                6);
            Assert.Equal("cat-poke",
                PetExamineSequence.PoseKind(
                    PetExaminePhase.Tap));
            Assert.Equal("cat-knock",
                PetExamineSequence.PoseKind(
                    PetExaminePhase.Knock));
            // approach stages off the block, tap
            // holds the contact centre
            var target = new PetExamineTarget
            {
                EdgeX = 600, EdgeY = 520,
                CentreX = 560, CentreY = 470,
                Facing = 1,
            };
            var approach = PetExamineSequence
                .DesiredCentre(target,
                    PetExaminePhase.Approach, 0, 150);
            Assert.True(approach.X <
                target.CentreX);
            var tap = PetExamineSequence
                .DesiredCentre(target,
                    PetExaminePhase.Tap, 0.5, 150);
            Assert.Equal(target.CentreX, tap.X);
            Assert.Equal(target.CentreY, tap.Y);
        }

        [Fact]
        public void ExamineRegistryAndAudit()
        {
            // merged into the registry window with
            // probability/enable/params
            Assert.Contains(
                PetBehaviorOverrides.AllBehaviors,
                b => b.Id == "examine-content");
            var settings = PetBehaviorRegistry
                .SettingsFor(PetExamine.Behavior,
                    NoWeights(),
                    new PetBehaviorOverrides());
            Assert.Contains(settings, s =>
                s.Key == "enabled");
            Assert.Contains(settings, s =>
                s.Key == "probability" &&
                s.Value == 100);
            Assert.Contains(settings, s =>
                s.Key == "taps" && s.Default == 3);
            Assert.Contains(settings, s =>
                s.Key == "rub" && s.Default == 60);
            Assert.Contains(settings, s =>
                s.Key == "knock" &&
                s.Default == 35);
            Assert.Contains(settings, s =>
                s.Key == "surface_perching" &&
                s.Help.Contains("geometry only"));
            var rows = PetBehaviorRegistry.Search(
                NoWeights(),
                new PetBehaviorOverrides(),
                "examine-content.taps");
            Assert.Contains(rows, r => r.IsSetting &&
                r.Setting!.Id ==
                    "examine-content.taps");
            // params persist ini-shaped
            var o = PetBehaviorOverrides.Parse(
                new Dictionary<string, string>
                {
                    ["behavior_params"] =
                        "examine-content." +
                        "probability=150," +
                        "examine-content.taps=5," +
                        "examine-content.rub=0",
                    ["behavior_disabled"] =
                        "examine-content",
                });
            Assert.False(o.IsEnabled(
                "examine-content"));
            Assert.Equal(150, o.Param(
                "examine-content", "probability"));
            Assert.Equal(5, o.Param(
                "examine-content", "taps", 3));
            // audit line: fixed vocabulary, no
            // geometry leaks
            var audit = PetExamine.DescribeForAudit(
                PetPerchMode.Uia, "examining",
                PetEdgeKind.UiaTextLine,
                PetExaminePhase.Tap, 7, 42, 300);
            Assert.Contains("examine mode=uia",
                audit);
            Assert.Contains("phase=tap", audit);
            Assert.DoesNotContain("520", audit);
            Assert.DoesNotContain("1300", audit);
        }

        [Fact]
        public void ExamineFollowTracksBlock()
        {
            var target = new PetExamineTarget
            {
                Segment = Seg(
                    PetEdgeKind.WindowBottom,
                    400, 1400, 750, source: 5),
                EdgeX = 433, EdgeY = 750,
                Facing = 1,
            };
            var moved = new[]
            {
                Seg(PetEdgeKind.WindowBottom,
                    460, 1460, 770, source: 5),
            };
            var followed = PetExamine.Follow(
                target, moved, 150);
            Assert.NotNull(followed);
            Assert.Equal(493, followed!.EdgeX, 3);
            Assert.Equal(770, followed.EdgeY, 3);
            Assert.Null(PetExamine.Follow(target,
                Array.Empty<PetEdgeSegment>(), 150));
        }
    }
}
