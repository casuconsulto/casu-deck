using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace CasuDeck.LaPet
{
    // glyph-cloud renderer. radial density field, ramp
    // glyph per cell, eye holes carved toward gaze,
    // rainbow hue modulated by battery brightness /
    // saturation / droop / jitter / glitch / sparkle.
    // blocks palette = alpha rects (web perf lesson).
    // brush + formatted-text caches keep a 30fps frame
    // inside budget; cols capped so glyph count stays
    // bounded at any size.
    public sealed class PetCanvas : FrameworkElement
    {
        public PetWindow? Pet { get; set; }

        // mirror copy only: clip rendering to the
        // body extent in x, so the field-margin
        // glyphs (orbit ring / cloud edge) do not
        // render opposite as a second partial cat
        // while the body is mostly onscreen (oz
        // dec 30). the crossed body fraction is
        // what the mirror exists to show.
        public bool MirrorClip { get; set; }

        private static readonly Typeface Face = new(
            new FontFamily("Consolas"),
            FontStyles.Normal, FontWeights.Normal,
            FontStretches.Normal);
        private readonly Dictionary<int, Brush> _brushes =
            new();
        private readonly Dictionary<(string, int),
            FormattedText> _glyphs = new();
        // ramp char -> string, cached: ToString() per
        // drawn cell was hundreds of allocs per frame
        private static readonly Dictionary<char, string>
            CharStrings = new();
        private static string CharString(char c)
        {
            if (!CharStrings.TryGetValue(c, out var s))
                CharStrings[c] = s = c.ToString();
            return s;
        }
        private double _glyphFontPx = -1;
        // keyboard density grid cache (oz dec 20
        // 14:43 residual stall): unpressed board
        // density is static per layout; computing
        // it per frame was 56x19 cells x ~60 caps
        // BoxSdf+Exp on the ui thread. cache the
        // grid, recompute only cells near pressed
        // caps each frame.
        // emoji-form fill=other pool cache (slice
        // 6): category-matched renderable entries
        // for the current emoji, keyed by codepoint
        private int _emojiFillFor = -1;
        private List<PetEmojiEntry> _emojiFillPool =
            new();
        private string? _kbGridLayout;
        private double[,]? _kbGrid;
        private int _kbGridCols, _kbGridRows;

        // actual last rendered frame glyphs (slice 2
        // explode bursts THESE, oz dec 18): captured
        // during the main cloud pass, offsets from pet
        // centre including act transform.
        private List<PetFrameGlyph> _frameGlyphs = new();
        private double _snapOx, _snapOy, _snapScale = 1,
            _snapRotDeg;
        private double _audioChurn = 1;
        private double _audioDensity;
        private double _audioBright;
        // current eye anchors + visibility, set by
        // DrawCloud before its cell loop so DrawCell
        // can keep battery glitch-tear shifts from
        // painting a neighbouring glyph into a hole
        private (double X, double Y) _eyeL, _eyeR;
        private double _eyeVisible;
        public IReadOnlyList<PetFrameGlyph> FrameGlyphs =>
            _frameGlyphs;
        // last rendered act transform (offset dip,
        // scale, rotation deg): trail spawn reads
        // where the body actually rendered, act
        // hop/lean included (dec 31 z audit --
        // offset scales with the z-sized body, so
        // omitting it displaced puffs most at
        // near z)
        public (double Ox, double Oy, double Scale,
            double RotDeg) RenderTransform =>
            (_snapOx, _snapOy, _snapScale,
                _snapRotDeg);
        // last rendered hit ellipse (window coords):
        // follows act offset/scale so poke + right-click
        // test where the body actually is, not window
        // centre. zero radii = not rendered yet.
        public double HitCentreX { get; private set; }
        public double HitCentreY { get; private set; }
        public double HitRadiusX { get; private set; }
        public double HitRadiusY { get; private set; }
        private static readonly Brush HitBrush =
            CreateHitBrush();
        private static Brush CreateHitBrush()
        {
            var b = new SolidColorBrush(
                Color.FromArgb(1, 0, 0, 0));
            b.Freeze();
            return b;
        }
        // main cloud pass captures frame glyphs for
        // explode even while keyboard morph fades it
        // (alpha < 1 then); ghost pass never captures
        private bool _captureFrame;

        private Brush BrushFor(double hue, double sat,
            double light, double alpha)
        {
            var key = ((int)(hue / 6) % 60) * 100000 +
                (int)(sat * 20) * 1000 +
                (int)(light * 20) * 10 +
                (int)(alpha * 9);
            if (_brushes.TryGetValue(key, out var hit))
                return hit;
            var (r, g, b) = Hsl(hue, sat, light);
            var brush = new SolidColorBrush(Color.FromArgb(
                (byte)(PetMath.Clamp01(alpha) * 255),
                r, g, b));
            brush.Freeze();
            if (_brushes.Count > 512) _brushes.Clear();
            _brushes[key] = brush;
            return brush;
        }

        private Brush BrushForHex(string hex, double alpha)
        {
            var key = hex.GetHashCode() * 10 +
                (int)(alpha * 9);
            if (_brushes.TryGetValue(key, out var hit))
                return hit;
            var color = (Color)ColorConverter
                .ConvertFromString(hex);
            color.A = (byte)(PetMath.Clamp01(alpha) * 255);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            if (_brushes.Count > 512) _brushes.Clear();
            _brushes[key] = brush;
            return brush;
        }

        private static (byte R, byte G, byte B) Hsl(
            double h, double s, double l)
        {
            h = ((h % 360) + 360) % 360 / 60;
            var c = (1 - Math.Abs(2 * l - 1)) * s;
            var x = c * (1 - Math.Abs(h % 2 - 1));
            var m = l - c / 2;
            var (r, g, b) = h switch
            {
                < 1 => (c, x, 0.0),
                < 2 => (x, c, 0.0),
                < 3 => (0.0, c, x),
                < 4 => (0.0, x, c),
                < 5 => (x, 0.0, c),
                _ => (c, 0.0, x),
            };
            return ((byte)((r + m) * 255),
                (byte)((g + m) * 255),
                (byte)((b + m) * 255));
        }

        private FormattedText Glyph(string ch, double px,
            Brush brush)
        {
            if (Math.Abs(px - _glyphFontPx) > 0.5)
            {
                _glyphs.Clear();
                _glyphFontPx = px;
            }
            var key = (ch, brush.GetHashCode());
            if (_glyphs.TryGetValue(key, out var hit))
                return hit;
            var text = new FormattedText(ch,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, Face, px,
                brush, 1.0);
            if (_glyphs.Count > 1024) _glyphs.Clear();
            _glyphs[key] = text;
            return text;
        }

        protected override void OnRender(
            DrawingContext dc)
        {
            base.OnRender(dc);
            if (Pet == null || ActualWidth < 8) return;
            var settings = Pet.Settings;
            var batt = Pet.Batt;
            // body size; window carries FieldSpan
            // margin so nothing clips (oz dec 19)
            var size = Math.Min(ActualWidth,
                ActualHeight) / PetForms.FieldSpan;
            var cx = ActualWidth / 2;
            var mirrorClipped = false;
            if (MirrorClip)
            {
                var half = size *
                    PetWrapMath.BodyExtentHalfBody;
                dc.PushClip(new RectangleGeometry(
                    new Rect(cx - half, 0,
                        half * 2, ActualHeight)));
                mirrorClipped = true;
            }
            var cy = ActualHeight / 2;
            var time = Pet.Time;
            var acts = Pet.Acts;
            var nowMs = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            // stacked acts compose (oz dec 19): offsets
            // sum, rotation sums, scale multiplies
            var xf = PetActCompose.Compose(acts, nowMs,
                size, Pet.PokeAmp / 30, batt.Droop);
            var offsetX = xf.OffsetX;
            var offsetY = xf.OffsetY;
            var scale = xf.Scale;
            // wall flip rotation composes over act
            // transforms (oz dec 20 18:19)
            var rotate = xf.RotateDeg +
                Pet.ZoomiesRotationDeg;
            var amp = xf.Amp;
            var droop = xf.Droop;
            var ghostAlpha = xf.GhostAlpha;
            // audio reactivity (oz dec 19): bass bob
            // + beat hop compose over battery motion
            var audio = Pet.AudioActive
                ? Pet.Audio.Map(
                    settings.AudioIntensity / 100,
                    settings.ReducedMotion, size)
                : (BobPx: 0.0, HopPx: 0.0, Churn: 1.0,
                    Density: 0.0, Sparkle: 0.0,
                    Brightness: 0.0);
            _audioChurn = audio.Churn;
            _audioDensity = audio.Density;
            _audioBright = audio.Brightness;
            offsetY -= audio.BobPx *
                Math.Abs(Math.Sin(time / 6)) +
                audio.HopPx;
            // battery hop + pace sway + droop sink
            if (batt.Hop > 0)
                offsetY -= Math.Abs(Math.Sin(time / 18)) *
                    batt.Hop * size * 0.05;
            offsetX += Math.Sin(time / 22) * batt.Pace *
                size * 0.04;
            offsetY += droop * size * 0.05;
            // scale-to-fit (oz dec 20 01:35 cst):
            // stacked act offsets + form extent must
            // fit the window, no wall clipping
            scale *= PetExtents.FitScale(offsetX,
                size, scale);
            _snapOx = offsetX; _snapOy = offsetY;
            _snapScale = scale; _snapRotDeg = rotate;
            _frameGlyphs.Clear();
            // near-invisible body ellipse = hit area
            // (spec: glyphs alone too sparse; missing
            // until dec 21 2026, clicks between glyphs
            // fell through). alpha-1 like the toy disc,
            // under the glyphs, following act transform.
            var (hitRx, hitRy) =
                PetHitArea.Radii(size, scale);
            HitCentreX = cx + offsetX;
            HitCentreY = cy + offsetY;
            HitRadiusX = hitRx;
            HitRadiusY = hitRy;
            dc.DrawEllipse(HitBrush, null,
                new Point(HitCentreX, HitCentreY),
                hitRx, hitRy);

            // keyboard transform morph (oz dec 19):
            // cloud fades/shrinks as the board forms;
            // board drawn after, same act offset, so
            // stacked acts compose over both forms
            var kbEnv = Pet.Keyboard.Envelope;
            var gait = settings.ReducedMotion
                ? (ScaleX: 1.0, ScaleY: 1.0,
                    BobFrac: 0.0)
                : Pet.GaitPose;
            dc.PushTransform(new TranslateTransform(
                cx + offsetX,
                cy + offsetY - gait.BobFrac * size));
            if (rotate != 0)
                dc.PushTransform(
                    new RotateTransform(rotate));
            // z-gait blend (slice 6 part 2):
            // direction-vector weights pitch/bob
            // the body -- toward viewer pitches
            // forward and grows, away pitches back,
            // lateral bobs. reduced motion: still.
            dc.PushTransform(new ScaleTransform(
                scale * (1 - 0.18 * kbEnv) *
                    gait.ScaleX,
                scale * (1 - 0.18 * kbEnv) *
                    gait.ScaleY));
            _captureFrame = true;
            DrawCloud(dc, settings, batt, size, time,
                amp, droop, acts, nowMs,
                alpha: 1 - kbEnv * 0.88);
            _captureFrame = false;
            if (ghostAlpha > 0)
            {
                // echo count/offset params (slice 6
                // part 2): ghosts stack behind at
                // growing separation, fading
                for (var gi = 1;
                     gi <= xf.GhostCount; gi++)
                {
                    dc.PushTransform(
                        new TranslateTransform(
                            size * 0.14 *
                                xf.GhostOffset * gi,
                            -size * 0.05 *
                                xf.GhostOffset * gi));
                    DrawCloud(dc, settings, batt,
                        size, time, amp, droop, acts,
                        nowMs,
                        ghostAlpha / gi);
                    dc.Pop();
                }
            }
            dc.Pop();
            if (rotate != 0) dc.Pop();
            dc.Pop();
            if (kbEnv > 0.001)
                DrawKeyboard(dc, settings, batt, size,
                    time, kbEnv, nowMs,
                    cx + offsetX, cy + offsetY,
                    rotate);
            // emoji-form build monument (slice 6):
            // anchored beside him, drawn in window
            // coords so it stays while he moves
            var buildInst = acts.LastOrDefault(a =>
                a.Behavior.Kind == "emoji-form" &&
                a.ParamText("mode") == "build");
            if (buildInst != null)
                DrawEmojiBuild(dc, settings, batt,
                    size, time, buildInst, nowMs,
                    cx + offsetX, cy + offsetY,
                    cx, cy);
            // observer indicator lives on the app
            // bar chip, not attached to the pet
            // (oz dec 19 20:23 cst)

            // act overlays layer per stacked act
            var anySparkle = false;
            foreach (var inst in acts)
            {
                var env = inst.Envelope(nowMs);
                var progress = inst.Progress(nowMs);
                switch (inst.Behavior.Kind)
                {
                    case "sparkle":
                        anySparkle = true;
                        DrawSparkles(dc, size, time, env,
                            count: 22);
                        break;
                    case "constellation":
                        DrawConstellation(dc, size, env);
                        break;
                    case "rain":
                        DrawRain(dc, settings, size,
                            progress);
                        break;
                    case "nap":
                    case "cat-curl":
                        DrawNapZ(dc, size, progress);
                        break;
                    case "cat-rub":
                        // purr sparkle, shape/motion
                        // carry the rub itself
                        DrawSparkles(dc, size, time, env,
                            count: 8);
                        break;
                }
            }
            if (!anySparkle && batt.Sparkle > 0.15)
                DrawSparkles(dc, size, time,
                    batt.Sparkle, count: 10);
            DrawScars(dc, settings, size, time);
            if (mirrorClipped) dc.Pop();
        }

        // glyph keyboard form: caps are outlined
        // cells with layout labels; pressed cap =
        // press depth (travels down) + denser fill +
        // underline bar + label shift. shape/motion/
        // density carry it, never colour alone
        // (protanomaly). reduced motion: no travel,
        // fill + bar only. eye holes persist above
        // the board -- he is still in there.
        private void DrawKeyboard(DrawingContext dc,
            PetSettings settings, BatteryParams batt,
            double size, double time, double env,
            long nowMs, double cx, double cy,
            double rotate)
        {
            var boardW = size * 0.97;
            var unit = boardW /
                PetKeyboardLayouts.BoardUnits;
            var rowH = unit * 0.92;
            var boardH = rowH *
                PetKeyboardLayouts.BoardRows;
            var morphScale = (settings.ReducedMotion
                ? 1 : 0.82 + 0.18 * env) *
                PetExtents.FitScale(cx -
                    ActualWidth / 2, size, 1, 0.52);
            dc.PushTransform(new TranslateTransform(
                cx, cy));
            if (rotate != 0)
                dc.PushTransform(
                    new RotateTransform(rotate));
            dc.PushTransform(new ScaleTransform(
                morphScale, morphScale));
            var x0 = -boardW / 2;
            var y0 = -boardH / 2 + size * 0.07;
            var sat = PetMath.Clamp01(0.85 *
                batt.Saturation);
            var light = PetKeyboardCloud.LightFor(
                batt.Brightness,
                settings.KeyboardBrightness);
            // glyph cloud board (oz dec 19 19:58
            // cst): no slab, no outlined cells --
            // caps are density clusters hash-culled
            // into ramp glyphs like the cat/cloud
            // fields, gaps + rim dissolve included
            var ramp = PetTheme.Ramp(settings, settings.ThemeId);
            var kbCols = 56;
            var kbCell = boardW / kbCols;
            var kbRows = (int)Math.Ceiling(
                boardH / kbCell);
            if (_kbGrid == null ||
                _kbGridLayout !=
                    settings.KeyboardLayout ||
                _kbGridCols != kbCols ||
                _kbGridRows != kbRows)
            {
                _kbGridLayout =
                    settings.KeyboardLayout;
                _kbGridCols = kbCols;
                _kbGridRows = kbRows;
                _kbGrid = new double[kbRows, kbCols];
                for (var r = 0; r < kbRows; r++)
                for (var c = 0; c < kbCols; c++)
                {
                    var bx = (c + 0.5) / kbCols *
                        PetKeyboardLayouts.BoardUnits;
                    var by = (r + 0.5) * kbCell /
                        rowH;
                    _kbGrid[r, c] =
                        PetKeyboardCloud.Density(
                            bx, by,
                            settings.KeyboardLayout,
                            cap => false);
                }
            }
            var pressedCaps = PetKeyboardLayouts
                .Caps(settings.KeyboardLayout)
                .Where(cap => Pet.Keyboard
                    .IsPressed(cap.Scan,
                        cap.Extended, nowMs))
                .ToList();
            for (var r = 0; r < kbRows; r++)
                for (var c = 0; c < kbCols; c++)
                {
                    var bx = (c + 0.5) / kbCols *
                        PetKeyboardLayouts.BoardUnits;
                    var by = (r + 0.5) * kbCell /
                        rowH;
                    var nearPressed = pressedCaps.Any(
                        cap => bx > cap.X - 0.35 &&
                            bx < cap.X + cap.Width +
                                0.35 &&
                            by > cap.Row - 0.35 &&
                            by < cap.Row + 1.35);
                    var density = (nearPressed
                        ? PetKeyboardCloud.Density(
                            bx, by,
                            settings.KeyboardLayout,
                            cap => Pet.Keyboard
                                .IsPressed(cap.Scan,
                                    cap.Extended,
                                    nowMs))
                        : _kbGrid[r, c]) * env;
                    if (density <= 0.03) continue;
                    var hash = PetMath.Hash(c, r,
                        settings.GlyphRotation > 0
                            ? (int)(time / 7) : 0);
                    if (hash > density * 1.15)
                        continue;
                    var idx = (int)Math.Round(
                        PetMath.Clamp01(density *
                            (0.75 + hash * 0.45)) *
                        (ramp.Length - 1));
                    if (idx <= 0) continue;
                    var ch = CharString(ramp[idx]);
                    if (ch == " ") continue;
                    var hue = bx /
                        PetKeyboardLayouts.BoardUnits *
                        300 + time * 0.6 + by * 18;
                    var text = Glyph(ch,
                        kbCell * 1.15,
                        BrushFor(hue, sat, light,
                            env));
                    dc.DrawText(text, new Point(
                        x0 + (c + 0.5) * kbCell -
                            text.Width / 2,
                        y0 + (r + 0.5) * kbCell -
                            text.Height / 2));
                }
            // eyes above the board, gaze-tracked
            var (gazeX, gazeY) = Pet!.Gaze;
            foreach (var side in new[] { -1, 1 })
            {
                var ex = side * size * 0.13 +
                    gazeX * size * 0.02;
                var ey = y0 - size * 0.13 +
                    gazeY * size * 0.015;
                dc.DrawEllipse(
                    BrushFor(260, sat, light,
                        0.9 * env),
                    null, new Point(ex, ey),
                    size * 0.028, size * 0.038);
            }
            var gap = unit * 0.10;
            foreach (var cap in PetKeyboardLayouts
                         .Caps(settings.KeyboardLayout))
            {
                var pressed = Pet.Keyboard.IsPressed(
                    cap.Scan, cap.Extended, nowMs);
                var depth = pressed &&
                        !settings.ReducedMotion
                    ? unit * 0.16 : 0;
                var x = x0 + cap.X * unit + gap / 2;
                var y = y0 + cap.Row * rowH + gap / 2 +
                    depth;
                var w = cap.Width * unit - gap;
                var h = rowH - gap;
                var hue = cap.X /
                    PetKeyboardLayouts.BoardUnits *
                    300 + time * 0.6 + cap.Row * 18;
                // label rides the glyph cluster,
                // dark on the dense glyphs so it
                // stays legible at any palette
                var label = cap.Label;
                var px = Math.Min(unit *
                    (pressed ? 0.66 : 0.58),
                    w * 0.94 /
                        Math.Max(1, label.Length *
                            0.62));
                if (px >= 4)
                {
                    // soft dark halo behind label:
                    // contrast without a slab, cloud
                    // still dissolves around it;
                    // pressed label flips bright
                    dc.DrawEllipse(
                        BrushFor(hue, sat * 0.4, 0.06,
                            0.55 * env), null,
                        new Point(x + w / 2,
                            y + h / 2),
                        Math.Max(w * 0.34,
                            label.Length * px * 0.42),
                        h * 0.34);
                    var brush = BrushFor(hue, sat,
                        pressed ? 0.98 : 0.08,
                        0.98 * env);
                    var text = Glyph(label, px, brush);
                    dc.DrawText(text, new Point(
                        x + (w - text.Width) / 2,
                        y + (h - text.Height) / 2));
                }
                if (pressed)
                {
                    // underline bar: non-colour press
                    // cue that survives any palette
                    dc.DrawRectangle(
                        BrushFor(hue, sat, 0.95,
                            0.95 * env),
                        null, new Rect(
                            x + w * 0.18,
                            y + h - unit * 0.14,
                            w * 0.64, unit * 0.07));
                }
            }
            dc.Pop();
            if (rotate != 0) dc.Pop();
            dc.Pop();
        }

        private void DrawCloud(DrawingContext dc,
            PetSettings settings, BatteryParams batt,
            double size, double time, double amp,
            double droop,
            IReadOnlyList<PetActInstance> acts,
            long nowMs, double alpha)
        {
            var ramp = PetTheme.Ramp(settings, settings.ThemeId);
            var blocks = settings.GlyphPalette is
                "blocks" or "meat_printer";
            // depth density (slice 5): near sparser
            // glyphs, far finer -- a depth channel
            // that is not colour
            var cols = PetDepth.GlyphCols(
                Pet.DepthZ, Pet.DepthIntensity);
            // unclipped field (oz dec 19 20:18):
            // size here is body size; window is
            // FieldSpan x body, cells map over
            // +-FieldHalf so tail/ears/transforms
            // never clip at an invisible box
            var cell = size * PetForms.FieldSpan /
                cols;
            var fontPx = cell * 1.15;
            var edge = 0.36 - droop * 0.05 +
                amp * 0.05;
            var (gazeX, gazeY) = Pet!.Gaze;
            var blinkPeriod = 240 /
                Math.Max(0.2, batt.Blink);
            var loaf = acts.LastOrDefault(a =>
                a.Behavior.Kind == "cat-loaf");
            var blink = (time % blinkPeriod) <
                blinkPeriod * 0.04 ||
                acts.Any(a =>
                    a.Behavior.Kind is "nap" or
                        "cat-curl") ||
                // loaf slow blink: long closed phases
                (loaf != null &&
                    loaf.Progress(nowMs) * 3 % 1 <
                        0.22);
            // forms (oz dec 19 16:35 cst): cat
            // silhouette blends over the cloud
            // density; pose from the last cat act;
            // eye holes ride the cat head
            var formBlend = Pet.FormBlend;
            // stacked cat acts blend poses by
            // envelope (oz dec 19 20:01/20:03 cst:
            // interpolate, never snap to last act)
            var poseInputs = acts
                .Where(a => a.Behavior.Form ==
                    PetForms.Cat &&
                    a.Behavior.Kind !=
                        PetExamine.Kind)
                .Select(a => (
                    PetForms.PoseFor(a.Behavior.Kind,
                        a.Progress(nowMs),
                        (int)(a.StartMs / 1000 % 2)),
                    a.Envelope(nowMs)))
                .ToList();
            // examine-content (oz dec 21): sequence
            // phase pose (curious/poke/rub/knock)
            // from the window's phase clock; core
            // PoseFor does not know the module kind
            if (Pet.ExaminePoseKind is { } exKind)
            {
                var exInst = acts.LastOrDefault(a =>
                    a.Behavior.Kind ==
                        PetExamine.Kind);
                poseInputs.Add((
                    PetForms.PoseFor(exKind,
                        Pet.ExaminePoseProgress, 0),
                    exInst?.Envelope(nowMs) ?? 0));
            }
            var catPose = PetForms.BlendPoses(
                poseInputs);
            // locomotion (oz dec 19 19:58 cst):
            // bounding paddle while travelling,
            // breathing at rest; composes under
            // any cat act pose. time is frames.
            var gaitPose = Pet.GaitAmplitude > 0.02
                ? PetGait.PoseFor(Pet.GaitPhase,
                    Pet.GaitAmplitude)
                : PetGait.BreathingPose(time / 60,
                    settings.ReducedMotion);
            catPose = PetGait.Compose(catPose,
                gaitPose);
            // perch loaf (oz dec 20 21:47 cst):
            // loaf pose blended in while perched,
            // same shape as the cat-loaf act pose
            if (Pet.PerchLoafBlend > 0.001)
            {
                var lb = Pet.PerchLoafBlend;
                catPose.PawLScale *= 1 - lb;
                catPose.PawRScale *= 1 - lb;
                catPose.BodyScaleX *= 1 + 0.28 * lb;
                catPose.BodyScaleY *= 1 - 0.20 * lb;
                catPose.TailWrap = Math.Max(
                    catPose.TailWrap, lb);
                catPose.EarScale *= 1 - 0.25 * lb;
                catPose.HeadY += 0.03 * lb;
            }
            // gravity landing squash (slice 4):
            // impact flattens, decays in the body
            if (Pet.GravitySquash > 0.001)
            {
                var sq = Pet.GravitySquash;
                catPose.BodyScaleY *= 1 - 0.30 * sq;
                catPose.BodyScaleX *= 1 + 0.22 * sq;
            }
            // ambient ears (oz dec 20 01:32 cst):
            // continuous micro-movement in cat/quad
            // forms, damped under act ear poses;
            // orient leans toward gaze direction
            if (settings.AmbientEars &&
                formBlend > 0.02)
                catPose = PetAmbientEars
                    .ComposeAmbient(catPose,
                        PetAmbientEars.PoseFor(
                            time / 60,
                            settings
                                .AmbientEarIntensity,
                            settings.ReducedMotion,
                            gazeX));
            // two-phase bat (oz dec 20 14:46):
            // exploratory touch, pull back,
            // playful smacks; paw endpoint lands
            // on the cursor at contact frames
            // bat-toy windup (slice 1): paw
            // pull-back scales with strength, so
            // the pose telegraphs the impulse
            var knockInst = acts.LastOrDefault(a =>
                a.Behavior.Kind == "cat-knock");
            if (knockInst != null)
            {
                var wind = PetBatToy.Windup(
                    knockInst.Param("strength", 50));
                catPose.PawRDx *= wind;
                catPose.PawRDy *= wind;
                catPose.PawRScale *=
                    0.8 + 0.45 * wind;
                catPose.Arch = Math.Max(
                    catPose.Arch, 0.5 * wind);
            }
            var batInst = acts.LastOrDefault(a =>
                a.Behavior.Kind == "cat-bat");
            if (batInst != null)
            {
                var bp = PetContact.BatPose(
                    batInst.Progress(nowMs));
                catPose.PawRDx = bp.Dx;
                catPose.PawRDy = bp.Dy;
                catPose.PawRScale = bp.Scale;
                catPose.Arch = Math.Max(
                    catPose.Arch, 0.35);
                catPose.EarScale = Math.Max(
                    catPose.EarScale, 1.2);
            }
            // eyes ride the avatar head (centre
            // -0.235): cloud -0.04 -> cat -0.25
            var stand = Pet.StandBlend;
            // directional eyes (oz dec 20 13:48;
            // 8-direction oz dec 20 21:03; eye-hole
            // fix 21:19): anchors per direction on
            // the authored heads, nearest-pair blended
            // like the field, sitting and standing
            // alike; only true north hides them, and
            // visibility scales clearance radius
            // (PetDirectional.InEyeHole) instead of
            // hash-gating cells back into the hole
            var dirEyes = PetDirectional.Eyes(
                Pet.Heading);
            var sitFace = PetDirectional.SittingFace(
                Pet.Heading);
            // asymmetric paw pose (bat/contact acts)
            // takes the nearest mirror whole -- blending
            // would ghost the paw to both sides
            var pawAsym = Math.Abs(catPose.PawLDx) +
                Math.Abs(catPose.PawLDy) +
                Math.Abs(catPose.PawRDx) +
                Math.Abs(catPose.PawRDy) > 0.02;
            var sitMirror = pawAsym
                ? (sitFace.Mirror >= 0.5 ? 1 : 0)
                : sitFace.Mirror;
            var eyeCx = formBlend * (
                (sitFace.Cx + catPose.HeadX *
                    (sitMirror * 2 - 1) + 0.005) *
                    (1 - stand) +
                (dirEyes.Cx + catPose.HeadX *
                    PetDirectional.EyeHeadXFactor(
                        Pet.Heading)) * stand);
            var eyeCy = formBlend * (
                (sitFace.Cy + 0.04 +
                    catPose.HeadY) * (1 - stand) +
                (dirEyes.Cy + 0.04 +
                    catPose.HeadY) * stand);
            // cloud sep is the wide pair; heading
            // must not narrow/merge cloud eyes (north
            // sep leaked into cloud form pre-fix)
            var eyeSep = (1 - formBlend) * 0.085 +
                formBlend * (sitFace.Sep *
                    (1 - stand) +
                    dirEyes.Sep * stand);
            // cloud form keeps its eye holes; only
            // the cat form hides them at true north
            var eyeVisible = Math.Max(1 - formBlend,
                sitFace.Visible * (1 - stand) +
                dirEyes.Visible * stand);
            var eyeL = (-eyeSep +
                gazeX * 0.03 + eyeCx,
                -0.04 + gazeY * 0.03 + eyeCy);
            var eyeR = (eyeSep * 0.88 +
                gazeX * 0.03 + eyeCx,
                -0.04 + gazeY * 0.03 + eyeCy);
            _eyeL = eyeL; _eyeR = eyeR;
            _eyeVisible = blink ? 0 : eyeVisible;
            // last shape/glyph act in the stack wins
            // the morph; transforms still compose
            var shapeInst = acts.LastOrDefault(a =>
                a.Behavior.Kind == "shape");
            // morph target param (slice 6): pinned/
            // dispatched target retargets the morph;
            // default is the act's own shape
            var shape = shapeInst == null
                ? null
                : shapeInst.ParamText("target",
                    shapeInst.Behavior.Shape);
            var env = shapeInst?.Envelope(nowMs) ?? 0;
            // visualizer form (oz dec 19 16:17):
            // last viz act morphs the field; eye
            // holes persist (flair), palette/battery
            // still apply below
            var vizInst = acts.LastOrDefault(a =>
                a.Behavior.Kind.StartsWith("viz-"));
            var vizMode = vizInst?.Behavior.Kind
                .Substring(4);
            var vizEnv = vizInst?.Envelope(nowMs) ?? 0;
            var glyphInst = acts.LastOrDefault(a =>
                a.Behavior.Kind == "glyph");
            var glyphAct = glyphInst == null
                ? null
                : glyphInst.ParamText("target",
                    glyphInst.Behavior.Glyph);
            // emoji-form become/mosaic (slice 6):
            // density field re-targets to the
            // alpha-sampled emoji silhouette; build
            // mode leaves the cat field alone and
            // draws beside him (DrawEmojiBuild)
            var emojiInst = acts.LastOrDefault(a =>
                a.Behavior.Kind == "emoji-form" &&
                a.ParamText("mode") != "build");
            PetEmojiRender? emojiRender = null;
            var emojiW = 0.0;
            var emojiHalf = 0.40;
            var emojiFill = "glyphs";
            var emojiMosaic = false;
            if (emojiInst != null)
            {
                var entry = PetEmojiRegistry
                    .ResolvePinned(
                        PetRegistryAdapter
                            .EmojiEntries,
                        emojiInst.ParamText("emoji"));
                if (entry != null)
                {
                    emojiRender =
                        PetEmojiBitmap.Get(entry);
                    if (!emojiRender.Renderable)
                        emojiRender = null;
                }
                if (emojiRender != null)
                {
                    emojiW = PetEmojiPhase
                        .MorphWeight(
                            emojiInst.Progress(nowMs),
                            (int)emojiInst.Param(
                                "hold", 2600),
                            emojiInst.DurMs,
                            settings.ReducedMotion);
                    emojiHalf = 0.40 *
                        emojiInst.Param("scale",
                            100) / 100;
                    emojiFill = emojiInst.ParamText(
                        "fill", "glyphs");
                    emojiMosaic = emojiInst
                        .ParamText("mode") ==
                        "mosaic";
                    // he is the emoji now: his eye
                    // holes yield to the silhouette
                    eyeVisible *= 1 - emojiW;
                    _eyeVisible = blink
                        ? 0 : eyeVisible;
                }
            }
            if (glyphInst != null)
                env = Math.Max(env,
                    glyphInst.Envelope(nowMs));

            for (var row = 0; row < cols; row++)
            {
                for (var col = 0; col < cols; col++)
                {
                    var nx = ((col + 0.5) / cols -
                        0.5) * PetForms.FieldSpan;
                    var ny = ((row + 0.5) / cols -
                        0.5) * PetForms.FieldSpan;
                    var dist = Math.Sqrt(nx * nx +
                        ny * ny);
                    var wobble = Math.Sin(time / 9 +
                        Math.Atan2(ny, nx) * 3) * 0.012 *
                        (1 + batt.Jitter * 3);
                    // stacked form-changing acts
                    // interpolate density fields by
                    // envelope (oz dec 19 20:03 cst):
                    // base form (cat home by default,
                    // cloud contextual) + shape morph
                    // (star departs from the cat
                    // silhouette) + viz morph, weighted
                    // blend, no snap/cut between forms
                    double density;
                    var vizField = -1.0;
                    var cloud = PetMath.Clamp01(
                        (edge + wobble - dist) / 0.18);
                    var baseField = cloud;
                    if (formBlend > 0)
                    {
                        // sitting faces heading (oz dec
                        // 20 21:03): nearest-pair mirror
                        // blend, south/north symmetric
                        var standB = Pet.StandBlend;
                        var sitting = standB >= 0.999
                            ? 0
                            : sitMirror > 0.98
                            ? PetForms.CatDensity(
                                nx, ny, catPose)
                            : sitMirror < 0.02
                            ? PetForms.CatDensity(
                                -nx, ny, catPose)
                            : sitMirror *
                                PetForms.CatDensity(
                                    nx, ny, catPose) +
                              (1 - sitMirror) *
                                PetForms.CatDensity(
                                    -nx, ny, catPose);
                        // quadruped while travelling
                        // (oz dec 19 20:19): stand
                        // blend sitting<->walking
                        var quad = standB <= 0.001
                            ? sitting
                            : PetDirectional
                                .QuadDensity(
                                nx, ny,
                                catPose, Pet.GaitPhase,
                                Pet.GaitAmplitude,
                                Pet.Heading);
                        // longer tail extension
                        // (oz dec 20 14:43): module
                        // density continues core tip
                        // sitting + quad cardinals
                        var sitTail = standB >= 0.999
                            ? 0
                            : sitMirror > 0.98
                            ? PetTail.SittingDensity(
                                nx, ny, catPose)
                            : sitMirror < 0.02
                            ? PetTail.SittingDensity(
                                -nx, ny, catPose)
                            : sitMirror *
                                PetTail.SittingDensity(
                                    nx, ny, catPose) +
                              (1 - sitMirror) *
                                PetTail.SittingDensity(
                                    -nx, ny, catPose);
                        var tailExt = Math.Max(
                            sitTail * (1 - standB),
                            standB <= 0.001 ? 0
                            : PetTail.QuadDensity(
                                nx, ny, catPose,
                                Pet.GaitPhase,
                                Pet.GaitAmplitude,
                                Pet.Heading) * standB);
                        var cat = Math.Max(sitting *
                            (1 - standB) +
                            quad * standB,
                            tailExt);
                        // tail drape over the perch
                        // edge (oz dec 20 21:47 cst):
                        // gravity hang below the edge
                        // line on the tail side, ground
                        // curl faded out under it so he
                        // never grows a second tail
                        if (Pet.PerchTailBlend > 0.001)
                        {
                            var drape = PetPerch
                                .DrapeDensity(nx, ny,
                                    Pet.PerchTailSide,
                                    Pet.PerchTailBlend,
                                    time / 60,
                                    Pet.PerchEdgeNy,
                                    0.34 * Pet
                                        .PerchHangScale);
                            var mask = PetPerch
                                .GroundTailMask(nx, ny,
                                    Pet.PerchTailSide) *
                                Pet.PerchTailBlend;
                            cat = Math.Max(
                                cat * (1 - mask * 0.92),
                                drape);
                        }
                        baseField = cloud *
                            (1 - formBlend) +
                            cat * formBlend;
                    }
                    var shapeW = shape != null
                        ? env : 0;
                    var vizW = 0.0;
                    if (vizMode != null &&
                        Pet.AudioActive)
                    {
                        // body-sized viewport, no
                        // clamp slabs (oz dec 21
                        // waveform blocks; PetViz.cs)
                        vizField = PetVizViewport
                            .Density(vizMode, nx, ny,
                                Pet.Audio.Current,
                                Pet.Audio.Gram);
                        vizW = vizEnv;
                    }
                    var baseW = Math.Max(0,
                        1 - shapeW - vizW);
                    var wSum = baseW + shapeW + vizW;
                    density = baseField * baseW;
                    if (shapeW > 0)
                        density += PetBehaviors
                            .ShapeDensity(shape,
                                nx / 0.42, ny / 0.42) *
                            shapeW;
                    if (vizW > 0)
                        density += vizField * vizW;
                    if (wSum > 0) density /= wSum;
                    var emojiD = 0.0;
                    if (emojiRender != null &&
                        emojiW > 0)
                    {
                        emojiD = emojiRender.Alpha
                            .DensityAt(nx / emojiHalf,
                                ny / emojiHalf);
                        density = density *
                                (1 - emojiW) +
                            emojiD * emojiW;
                    }
                    // viz forms past morph midpoint
                    // render deterministically: hash
                    // cull + rotation noise scrambled
                    // magnitude (oz dec 19 spectrogram
                    // read odd); shape/intensity must
                    // read monochrome, colour second.
                    var vizSolid = vizField >= 0 &&
                        vizEnv > 0.5;
                    if (!vizSolid)
                        density = PetMath.Clamp01(
                            density + _audioDensity);
                    if (density <= 0.02) continue;
                    var hash = PetMath.Hash(col, row,
                        settings.GlyphRotation > 0
                            ? (int)(time / 7 *
                                _audioChurn) : 0);
                    // eye holes (oz dec 20 21:19
                    // guarantee, 21:45 size
                    // calibration): clearance ellipse
                    // + nearest-cell snap is
                    // unconditional -- no hash/
                    // density/audio/battery value
                    // fills it; visibility only
                    // scales it toward true north.
                    // ring cells around it are
                    // force-drawn at a level floor so
                    // the void reads against dense
                    // ink, any palette/theme, without
                    // the ring overpowering the face.
                    var eyeRing = !blink &&
                        density >= PetDirectional
                            .EyeRingMinDensity &&
                        PetDirectional.InEyeRing(nx, ny,
                            eyeL, eyeR, eyeVisible);
                    var mosaicSolid = emojiMosaic &&
                        emojiW > 0.5 && emojiD > 0.30;
                    if (!vizSolid && !eyeRing &&
                        !mosaicSolid &&
                        hash > density * 1.15) continue;
                    if (!blink &&
                        PetDirectional.InEyeHole(nx, ny,
                            eyeL, eyeR, eyeVisible))
                        continue;
                    var level = density *
                        (0.75 + hash * 0.45) +
                        amp * hash * 0.4;
                    if (eyeRing)
                        level = Math.Max(level,
                            PetDirectional
                                .EyeRingLevelFloor);
                    if (!eyeRing &&
                        emojiRender != null &&
                        emojiFill != "glyphs" &&
                        emojiW > 0.35 &&
                        emojiD > 0.30 &&
                        density > 0.30 &&
                        (!emojiMosaic ||
                         (col % 2 == 0 &&
                          row % 2 == 0)))
                    {
                        // self/other fill: tiny emoji,
                        // full color bitmap, clipped
                        // to the silhouette by the
                        // alpha threshold; mosaic is
                        // one layer on a coarse grid,
                        // become rides the density
                        // hash cull like glyphs
                        var fillEntry =
                            EmojiFillEntry(
                                emojiRender.Entry,
                                emojiFill, hash);
                        var img = fillEntry == null
                            ? null
                            : PetEmojiBitmap
                                .Get(fillEntry).Image;
                        if (img != null)
                        {
                            var ex = (col + 0.5) *
                                    cell - size *
                                    PetForms
                                        .FieldSpan / 2;
                            var ey = (row + 0.5) *
                                    cell - size *
                                    PetForms
                                        .FieldSpan / 2;
                            var es = cell *
                                (emojiMosaic
                                    ? 4.6 : 2.3);
                            dc.PushOpacity(
                                alpha * emojiW);
                            dc.DrawImage(img,
                                new Rect(ex - es / 2,
                                    ey - es / 2,
                                    es, es));
                            dc.Pop();
                            continue;
                        }
                    }
                    if (!eyeRing && glyphAct != null &&
                        density > 0.45 && env > 0.3)
                    {
                        DrawCell(dc, glyphAct, col, row,
                            cell, fontPx, nx, ny, size,
                            time, batt, alpha, blocks:
                            false);
                        continue;
                    }
                    if (!eyeRing && vizSolid &&
                        vizMode == "waveform")
                    {
                        // contour/area/zero-line read
                        // as glyph weight, never
                        // palette blocks (oz dec 21:
                        // "bunch of blocks not
                        // waveform")
                        var g = PetVizField
                            .IntensityGlyph(vizField);
                        if (g == ' ') continue;
                        DrawCell(dc, CharString(g),
                            col, row, cell, fontPx,
                            nx, ny, size, time, batt,
                            alpha, blocks: false,
                            intensity: PetVizField
                                .IntensityClass(
                                    vizField) / 6.0);
                        continue;
                    }
                    if (!eyeRing && vizSolid &&
                        vizMode == "spectrogram")
                    {
                        // canonical intensity ramp:
                        // glyph weight IS magnitude,
                        // palette-independent so short
                        // ramps can't collapse classes
                        var g = PetVizField
                            .IntensityGlyph(vizField);
                        if (g == ' ') continue;
                        DrawCell(dc, CharString(g),
                            col, row, cell, fontPx,
                            nx, ny, size, time, batt,
                            alpha, blocks: false,
                            intensity: PetVizField
                                .IntensityClass(
                                    vizField) / 6.0);
                        continue;
                    }
                    var baseLevel = vizSolid && !eyeRing
                        ? (int)Math.Round(
                            PetMath.Clamp01(vizField) *
                            (ramp.Length - 1))
                        : (int)Math.Round(
                            PetMath.Clamp01(level) *
                            (ramp.Length - 1));
                    // ring cells skip glyph rotation:
                    // rotation can drop a cell a whole
                    // density band, which is exactly
                    // the contrast the ring guarantees
                    var idx = vizSolid || eyeRing
                        ? baseLevel
                        : PetPalettes.RotatedLevel(
                            ramp, baseLevel, col, row,
                            time,
                            settings.GlyphRotation);
                    if (idx <= 0) continue;
                    var ch = CharString(ramp[idx]);
                    if (ch == " ") continue;
                    DrawCell(dc, ch, col, row, cell,
                        fontPx, nx, ny, size, time, batt,
                        alpha, blocks, -1,
                        // ring ink at full theme
                        // density: light/shade/alpha
                        // floor rides cellDensity
                        eyeRing
                            ? PetDirectional
                                .EyeRingLevelFloor
                            : ramp.Length > 1
                            ? (double)idx /
                                (ramp.Length - 1)
                            : 0.5);
                }
            }
        }

        // fill element for one cell: self = same
        // emoji; other = hash-picked from the
        // category-matched renderable pool (empty
        // pool falls back to self, never faked)
        private PetEmojiEntry? EmojiFillEntry(
            PetEmojiEntry self, string fill,
            double hash)
        {
            if (fill != "other") return self;
            if (_emojiFillFor != self.Codepoint)
            {
                _emojiFillFor = self.Codepoint;
                _emojiFillPool = PetEmojiRegistry
                    .FillPool(
                        PetEmojiBitmap.RenderablePool(
                            PetRegistryAdapter
                                .EmojiEntries),
                        self);
            }
            if (_emojiFillPool.Count == 0)
                return self;
            return _emojiFillPool[
                Math.Min(_emojiFillPool.Count - 1,
                    (int)(hash *
                        _emojiFillPool.Count))];
        }

        // emoji-form build (slice 6): cat stays
        // cat, sheds elements that assemble into
        // the emoji beside him at the monument
        // anchor, hold, dissolve. fills compose:
        // self/other tiny emoji full color, glyphs
        // his ramp in palette.
        private void DrawEmojiBuild(
            DrawingContext dc, PetSettings settings,
            BatteryParams batt, double size,
            double time, PetActInstance inst,
            long nowMs, double catX, double catY,
            double winCx, double winCy)
        {
            var entry = PetEmojiRegistry.ResolvePinned(
                PetRegistryAdapter.EmojiEntries,
                inst.ParamText("emoji"));
            if (entry == null) return;
            var render = PetEmojiBitmap.Get(entry);
            if (!render.Renderable) return;
            var (assemble, dissolve) =
                PetEmojiPhase.Build(
                    inst.Progress(nowMs),
                    settings.ReducedMotion);
            var fill = inst.ParamText("fill",
                "glyphs");
            var extent = size * 0.80 *
                inst.Param("scale", 100) / 100;
            var anchor = Pet!.EmojiBuildOffset;
            var mx = winCx + anchor.X;
            var my = winCy + anchor.Y;
            const int grid = 13;
            var cell = extent / grid;
            var ramp = PetTheme.Ramp(settings,
                settings.ThemeId);
            for (var r = 0; r < grid; r++)
            for (var c = 0; c < grid; c++)
            {
                var nx = (c + 0.5) / grid * 2 - 1;
                var ny = (r + 0.5) / grid * 2 - 1;
                var d = render.Alpha.DensityAt(
                    nx, ny);
                if (d <= 0.32) continue;
                var hash = PetMath.Hash(c, r, 41);
                // per-element shed delay inside the
                // assembly window
                var local = PetMath.Clamp01(
                    (assemble - hash * 0.45) /
                    0.55);
                var ease = local * local *
                    (3 - 2 * local);
                var tx = mx + nx * extent / 2;
                var ty = my + ny * extent / 2;
                var sx = catX +
                    (hash - 0.5) * size * 0.5;
                var sy = catY +
                    (PetMath.Hash(r, c, 43) - 0.5) *
                    size * 0.5;
                var x = sx + (tx - sx) * ease;
                var y = sy + (ty - sy) * ease +
                    dissolve * dissolve * size * 0.30;
                var opacity = (0.25 + 0.75 * ease) *
                    (1 - dissolve);
                if (opacity <= 0.01) continue;
                if (fill == "glyphs")
                {
                    var idx = (int)Math.Round(
                        PetMath.Clamp01(d) *
                        (ramp.Length - 1));
                    if (idx <= 0) continue;
                    var ch = CharString(ramp[idx]);
                    if (ch == " ") continue;
                    var hue = (nx + 1) * 150 +
                        time * 0.6;
                    var text = Glyph(ch,
                        cell * 1.5,
                        BrushFor(hue,
                            PetMath.Clamp01(0.85 *
                                batt.Saturation),
                            0.62, opacity));
                    dc.DrawText(text, new Point(
                        x - text.Width / 2,
                        y - text.Height / 2));
                }
                else
                {
                    var fillEntry = EmojiFillEntry(
                        entry, fill, hash);
                    var img = fillEntry == null
                        ? null
                        : PetEmojiBitmap
                            .Get(fillEntry).Image;
                    if (img == null) continue;
                    var es = cell * 2.0;
                    dc.PushOpacity(opacity);
                    dc.DrawImage(img, new Rect(
                        x - es / 2, y - es / 2,
                        es, es));
                    dc.Pop();
                }
            }
        }

        private void DrawCell(DrawingContext dc,
            string ch, int col, int row, double cell,
            double fontPx, double nx, double ny,
            double size, double time,
            BatteryParams batt, double alpha,
            bool blocks, double intensity = -1,
            double cellDensity = 0.5)
        {
            var x = (col + 0.5) * cell -
                size * PetForms.FieldSpan / 2;
            var y = (row + 0.5) * cell -
                size * PetForms.FieldSpan / 2;
            // glitch tear: rows jump sideways, but
            // never within tear reach of an eye hole
            // (max shift 0.06 field units): a torn
            // glyph landing in the clearance disc
            // fills the hole the carve just made
            var tearReach = PetDirectional
                .EyeClearRadius(_eyeVisible) + 0.07;
            var nearEye = _eyeVisible > 0 &&
                (Math.Pow(nx - _eyeL.X, 2) +
                    Math.Pow(ny - _eyeL.Y, 2) <
                    tearReach * tearReach ||
                 Math.Pow(nx - _eyeR.X, 2) +
                    Math.Pow(ny - _eyeR.Y, 2) <
                    tearReach * tearReach);
            if (!nearEye && batt.Glitch > 0.3 &&
                PetMath.Hash(row, (int)(time / 5), 7) <
                    batt.Glitch * 0.2)
                x += (PetMath.Hash(row, 3, 9) - 0.5) *
                    size * 0.12 * batt.Glitch;
            // intensity >= 0: hue/light reinforce
            // glyph-weight class (cool->hot), never
            // carry the read alone
            // theme colour mode (web colorFor): manual
            // glyph palette wins the ramp only, colour
            // always follows the active theme. intensity
            // cells (viz) keep their cool->hot read.
            var feature = PetTheme.FeatureFor(
                Pet?.Settings.ThemeId);
            var themeColor = PetTheme.ColorFor(feature,
                (nx + 0.5) * 28, (ny + 0.5) * 28, 28,
                cellDensity, time, batt.Saturation,
                batt.Brightness, 0);
            var hue = intensity >= 0
                ? 250 - 250 * intensity
                : themeColor.Hue;
            var sat = PetMath.Clamp01(intensity >= 0
                ? 0.85 * batt.Saturation
                : themeColor.Sat);
            var light = PetMath.Clamp(
                (intensity >= 0
                    ? 0.62 * batt.Brightness +
                        (intensity - 0.5) * 0.3
                    : themeColor.Light) + _audioBright,
                0.15, 0.92);
            var brush = intensity < 0 &&
                    themeColor.Hex != null
                ? BrushForHex(themeColor.Hex,
                    alpha * themeColor.Alpha)
                : BrushFor(hue, sat, light, alpha);
            if (_captureFrame)
            {
                // frame snapshot for explode: apply the
                // same act transform the cloud is under
                var rad = _snapRotDeg * Math.PI / 180;
                var sx = x * _snapScale;
                var sy = y * _snapScale;
                _frameGlyphs.Add(new PetFrameGlyph
                {
                    Ch = ch,
                    Dx = _snapOx + sx * Math.Cos(rad) -
                        sy * Math.Sin(rad),
                    Dy = _snapOy + sx * Math.Sin(rad) +
                        sy * Math.Cos(rad),
                    Hue = hue, Sat = sat, Light = light,
                    Alpha = 1,
                    FontPx = fontPx * _snapScale,
                    Block = blocks,
                });
            }
            if (blocks && ch.Length == 1 &&
                PetPalettes.BlockDensity(ch[0]) is
                    { } density)
            {
                var a = BrushFor(hue, sat, light,
                    alpha * density);
                dc.DrawRectangle(a, null, new Rect(
                    x - cell / 2, y - cell / 2,
                    cell, cell));
                return;
            }
            var text = Glyph(ch, fontPx, brush);
            dc.DrawText(text, new Point(
                x - text.Width / 2,
                y - text.Height / 2));
        }

        private void DrawSparkles(DrawingContext dc,
            double size, double time, double strength,
            int count)
        {
            for (var i = 0; i < count; i++)
            {
                var h1 = PetMath.Hash(i, 11, 3);
                var h2 = PetMath.Hash(i, 17, 5);
                var rise = ((time / 40 + h2) % 1);
                var x = ActualWidth / 2 +
                    (h1 - 0.5) * size * 1.1;
                var y = ActualHeight / 2 +
                    (0.4 - rise) * size;
                var brush = BrushFor(50 + h1 * 40, 0.9,
                    0.75, strength * (1 - rise));
                var text = Glyph(i % 2 == 0 ? "*" : "+",
                    size * 0.09, brush);
                dc.DrawText(text, new Point(x, y));
            }
        }

        private void DrawConstellation(
            DrawingContext dc, double size, double env)
        {
            var points = new List<Point>();
            for (var i = 0; i < 9; i++)
            {
                var h1 = PetMath.Hash(i, 23, 7);
                var h2 = PetMath.Hash(i, 29, 13);
                points.Add(new Point(
                    ActualWidth / 2 +
                        (h1 - 0.5) * size * 1.2,
                    ActualHeight / 2 +
                        (h2 - 0.5) * size * 1.2));
            }
            var pen = new Pen(BrushFor(210, 0.7, 0.8,
                0.7 * env), 1);
            for (var i = 1; i < points.Count; i++)
                dc.DrawLine(pen, points[i - 1],
                    points[i]);
            foreach (var p in points)
            {
                var text = Glyph("*", size * 0.1,
                    BrushFor(210, 0.7, 0.85, env));
                dc.DrawText(text, p);
            }
        }

        private void DrawRain(DrawingContext dc,
            PetSettings settings, double size,
            double progress)
        {
            var ramp = PetTheme.Ramp(settings, settings.ThemeId);
            for (var i = 0; i < 40; i++)
            {
                var h1 = PetMath.Hash(i, 31, 7);
                var h2 = PetMath.Hash(i, 37, 11);
                var fall = (progress * 1.4 + h2) % 1;
                var x = ActualWidth / 2 +
                    (h1 - 0.5) * size * 1.3;
                var y = fall * ActualHeight;
                var idx = 1 + (int)(h1 *
                    (ramp.Length - 1));
                var ch = ramp[Math.Min(idx,
                    ramp.Length - 1)].ToString();
                if (ch == " ") continue;
                var text = Glyph(ch, size * 0.08,
                    BrushFor(h1 * 360, 0.8, 0.7,
                        0.9 * (1 - fall)));
                dc.DrawText(text, new Point(x, y));
            }
        }

        private void DrawNapZ(DrawingContext dc,
            double size, double progress)
        {
            for (var i = 0; i < 3; i++)
            {
                var rise = (progress + i * 0.3) % 1;
                var text = Glyph(i % 2 == 0 ? "z" : "Z",
                    size * (0.08 + rise * 0.06),
                    BrushFor(240, 0.6, 0.8,
                        0.9 * (1 - rise)));
                dc.DrawText(text, new Point(
                    ActualWidth / 2 + size * 0.3 +
                        rise * size * 0.15,
                    ActualHeight / 2 - size * 0.3 -
                        rise * size * 0.3));
            }
        }

        private void DrawScars(DrawingContext dc,
            PetSettings settings, double size,
            double time)
        {
            var scars = Math.Min(12, settings.Scars);
            if (scars <= 0) return;
            var ramp = PetTheme.Ramp(settings, settings.ThemeId);
            var glyphs = PetOrbitGlyphs.Glyphs(
                scars, ramp,
                PetOrbitGlyphs.EpochFor(time,
                    Pet?.OrbitEpoch ?? 0));
            // formation variety (oz dec 29): epoch
            // pick, blend across the boundary, acts
            // override the read (zoomies scatter,
            // loaf halo, bat ellipse, poke burst)
            var timeSec = time / 60;
            var epoch = PetOrbitFormation
                .EpochFor(timeSec);
            var phase = timeSec -
                epoch * PetOrbitFormation.EpochSec;
            var blend = PetMath.Clamp01(
                phase / 1.5);
            blend = blend * blend *
                (3 - 2 * blend);
            var kinds = Pet?.Acts.Select(a =>
                a.Behavior.Kind) ??
                Enumerable.Empty<string>();
            var (formation, radius) =
                PetOrbitFormation.ForActs(
                    PetOrbitFormation.ForEpoch(epoch),
                    kinds, Pet?.PokeAmp ?? 0);
            var prev = PetOrbitFormation
                .ForEpoch(epoch - 1);
            var heading = Pet?.Heading ?? 0;
            for (var i = 0; i < scars; i++)
            {
                var cur = PetOrbitFormation.Position(
                    formation, i, scars, timeSec,
                    heading);
                var old = PetOrbitFormation.Position(
                    prev, i, scars, timeSec, heading);
                var px = (old.X + (cur.X - old.X) *
                    blend) * radius;
                var py = (old.Y + (cur.Y - old.Y) *
                    blend) * radius;
                var alpha = old.Alpha +
                    (cur.Alpha - old.Alpha) * blend;
                if (alpha <= 0.01) continue;
                var x = ActualWidth / 2 + px * size;
                var y = ActualHeight / 2 + py * size;
                var text = Glyph(glyphs[i],
                    size * 0.07,
                    BrushFor(i * 47 % 360, 0.8, 0.7,
                        alpha));
                dc.DrawText(text, new Point(x, y));
            }
        }
    }
}

// rebuild after failed publishes (ambient ears)

// rebuild after failed publishes (nkro)
