using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Laplaya.Core.Hub;

namespace CasuDeck.LaThemes
{
    // theme material rendering (moved from the
    // shell ThemeService, dec 20 2026 extraction):
    // texture tile brush built from the definition
    // with the site recipes (themes generate.py:
    // ink mixes + intensity as layer opacity),
    // attached above each window's ground and
    // below its content; theme-enter settle +
    // ambient texture drift from the animation
    // slots, both gated by [ui] motion / system
    // reduced-motion. living renders its resting
    // texture; living effects stay the honest
    // partial label in the picker. the brush is
    // framework types only -- it slots into the
    // shell dictionary (contract v13) and keeps
    // rendering after this generation drains,
    // with the drift stopped at drain so a dead
    // generation never keeps acting.
    internal sealed class ThemeMaterialRenderer
    {
        private TranslateTransform? _textureShift;

        public bool MotionAllowed { get; private set; }
            = true;

        // build + slot the texture brush, start
        // ambient drift when the theme declares
        // it and motion allows.
        public void ApplyTexture(ThemeDef theme,
            string? motion,
            Action<object> setTextureBrush)
        {
            MotionAllowed =
                ThemeMaterial.MotionAllowed(motion,
                    SystemParameters
                        .ClientAreaAnimation);
            var tile = ThemeMaterial.Tile(theme);
            _textureShift?.BeginAnimation(
                TranslateTransform.YProperty, null);
            var brush = BuildTileBrush(theme, tile);
            setTextureBrush(brush);
            var ambient = ThemeMaterial.Slot(theme,
                "ambient");
            if (!MotionAllowed || ambient == null ||
                tile.Shape == TextureShape.None ||
                ambient.DurationMs <= 0 ||
                _textureShift == null)
                return;
            // ambient drift: tile crawls one period
            // per slot duration (tracking-roll/
            // scanline-drift/grid-scroll/flicker
            // family; intensity scales travel,
            // never invents a slot)
            var travel = tile.TilePx *
                Math.Max(0.2, Math.Min(1,
                    ambient.Intensity));
            var drift = new DoubleAnimation(0, travel,
                new Duration(TimeSpan.FromMilliseconds(
                    ambient.DurationMs)))
            {
                RepeatBehavior = RepeatBehavior.Forever,
            };
            _textureShift.BeginAnimation(
                TranslateTransform.YProperty, drift);
        }

        public void StopDrift()
        {
            _textureShift?.BeginAnimation(
                TranslateTransform.YProperty, null);
            _textureShift = null;
        }

        private DrawingBrush BuildTileBrush(
            ThemeDef theme, TextureTile tile)
        {
            var group = new DrawingGroup();
            var c = theme.Colors;
            string Tok(string k, string fb) =>
                c.TryGetValue(k, out var v) ? v : fb;
            SolidColorBrush Ink(string hex, double mix) =>
                new SolidColorBrush(Color.FromArgb(
                    (byte)(255 * tile.Alpha * mix),
                    Parse(hex).R, Parse(hex).G,
                    Parse(hex).B));
            void Rect(Brush brush, double x, double y,
                double w, double h) =>
                group.Children.Add(new GeometryDrawing(
                    brush, null,
                    new RectangleGeometry(
                        new Rect(x, y, w, h))));
            var s = tile.TilePx;
            var height = s;
            switch (tile.Shape)
            {
                case TextureShape.Dots:
                    group.Children.Add(new GeometryDrawing(
                        Ink(Tok("text", "#eceade"), 0.60),
                        null, new EllipseGeometry(
                            new Point(s / 2, s / 2),
                            1, 1)));
                    break;
                case TextureShape.Scanlines:
                    Rect(Ink(Tok("text", "#eceade"), 0.65),
                        0, 0, s, 1);
                    break;
                case TextureShape.Grid:
                    Rect(Ink(Tok("text", "#eceade"), 0.45),
                        0, 0, s, 1);
                    Rect(Ink(Tok("text", "#eceade"), 0.45),
                        0, 0, 1, s);
                    break;
                case TextureShape.Ruled:
                    Rect(Ink(Tok("info", "#00e5d0"), 0.55),
                        0, s - 1, s, 1);
                    break;
                case TextureShape.Paper:
                    // fibrous cross-hatch 3px/4px (site
                    // recipe), tile = lcm cell
                    height = 12;
                    for (var y = 0; y < 12; y += 3)
                        Rect(Ink(Tok("text", "#eceade"),
                            0.20), 0, y, 12, 1);
                    for (var x = 0; x < 12; x += 4)
                        Rect(Ink(Tok("text", "#eceade"),
                            0.14), x, 0, 1, 12);
                    s = 12;
                    break;
                case TextureShape.Tracking:
                    height = s * 14;
                    Rect(Ink(Tok("info", "#00e5d0"), 0.45),
                        0, 0, s, 1);
                    for (var y = (int)s; y < height;
                         y += (int)s)
                        Rect(Ink(Tok("info", "#00e5d0"),
                            0.45), 0, y, s, 1);
                    Rect(Ink(Tok("highlight", "#ff2fb3"),
                        0.50), 0, 0, s, 2);
                    break;
            }
            _textureShift = new TranslateTransform();
            return new DrawingBrush(group)
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, s, height),
                ViewportUnits = BrushMappingMode.Absolute,
                Transform = _textureShift,
            };
        }

        // inject the texture overlay above a
        // window's ground, below its content,
        // once per window. root Border (bar/
        // palette/options/irc shape): wrap its
        // child; anything else: wrap content.
        // ansi art windows never attach (art
        // keeps its black ground, themes spec).
        // the overlay references the texture
        // brush by resource key, so it survives
        // generation swaps and module-down.
        public static void AttachTexture(Window window)
        {
            if (window.Tag as string == "theme-texture")
                return;
            var overlay = new Border
            {
                IsHitTestVisible = false,
                CornerRadius = new CornerRadius(10),
            };
            overlay.SetResourceReference(
                Border.BackgroundProperty,
                "ThemeTextureBrush");
            if (window.Content is Border root &&
                root.Child is UIElement child)
            {
                root.Child = null;
                var grid = new Grid();
                grid.Children.Add(overlay);
                grid.Children.Add(child);
                root.Child = grid;
            }
            else if (window.Content is UIElement content)
            {
                window.Content = null;
                var grid = new Grid();
                grid.Children.Add(overlay);
                grid.Children.Add(content);
                window.Content = grid;
            }
            else return;
            window.Tag = "theme-texture";
        }

        // theme-enter slot: opacity settle over
        // the declared duration; steps() easing
        // renders as discrete keyframes (glyph-
        // settle family). reduced-motion /
        // motion=off = stillness.
        public void PlayEnter(Window window,
            ThemeDef theme)
        {
            if (!MotionAllowed) return;
            var enter = ThemeMaterial.Slot(theme,
                "theme-enter");
            if (enter == null || enter.DurationMs <= 0 ||
                window.Content is not UIElement content)
                return;
            var from = 1 - 0.65 * Math.Max(0,
                Math.Min(1, enter.Intensity));
            var duration = new Duration(
                TimeSpan.FromMilliseconds(
                    enter.DurationMs));
            var steps = ThemeMaterial.EasingSteps(
                enter.Easing);
            if (steps > 0)
            {
                var frames =
                    new DoubleAnimationUsingKeyFrames
                    {
                        Duration = duration,
                    };
                for (var i = 0; i <= steps; i++)
                    frames.KeyFrames.Add(
                        new DiscreteDoubleKeyFrame(
                            from + (1 - from) * i / steps,
                            KeyTime.FromPercent(
                                (double)i / steps)));
                content.BeginAnimation(
                    UIElement.OpacityProperty, frames);
            }
            else
            {
                content.BeginAnimation(
                    UIElement.OpacityProperty,
                    new DoubleAnimation(from, 1, duration)
                    {
                        EasingFunction =
                            new QuadraticEase
                            {
                                EasingMode =
                                    EasingMode.EaseOut,
                            },
                    });
            }
        }

        public static Color Parse(string hex) =>
            (Color)ColorConverter
                .ConvertFromString(hex);
    }
}
