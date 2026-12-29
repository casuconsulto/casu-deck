using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPet
{
    // shared glyph-particle window (slice 2):
    // explode glyphs + jet trail + impact sparkle
    // draw here, batched in one OnRender, no
    // per-particle layout. sized to the bounding
    // box of live particles (core
    // PetParticleBounds) -- NEVER the virtual
    // screen: a monitor-covering topmost window
    // tripped windows automatic dnd's fullscreen
    // rule while trail/sparkles lived (oz dec 21
    // 2026: playing = dnd rapid toggle, chase =
    // steady on, pet stops = off). transparent,
    // topmost
    // (same named pet exception as the body; passkey
    // ceremony drop enumerates Application.Current
    // .Windows, so a shown particle window is dropped
    // + restored with every deck window), and
    // click-through ALWAYS: WS_EX_TRANSPARENT +
    // WS_EX_NOACTIVATE + IsHitTestVisible=false, so
    // particles never eat a click. shown only while
    // particles live; hidden = zero idle cost.
    public sealed class PetParticleWindow : Window
    {
        private readonly PetParticleCanvas _canvas =
            new();

        public PetParticleWindow()
        {
            Title = "la.pet particles";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            IsHitTestVisible = false;
            Content = _canvas;
            // start tiny + offscreen; first
            // PlaceOver(bounds) sizes it to content
            Left = -10000;
            Top = -10000;
            Width = 48;
            Height = 48;
            SourceInitialized += (_, _) =>
                ApplyClickThrough();
        }

        public PetParticleCanvas Canvas => _canvas;

        // place over the live-particle bounds
        // (global dips, may be negative on
        // multi-monitor). no-op when unchanged,
        // so per-frame syncs don't churn
        // SetWindowPos.
        public void PlaceOver(PetRect bounds)
        {
            if (Left == bounds.X && Top == bounds.Y &&
                Width == bounds.W &&
                Height == bounds.H)
                return;
            // origin first, then ONE SetWindowPos:
            // four WPF property sets present
            // intermediate geometry (old bitmap at
            // new origin/size) = explode jitter +
            // freeze ticks (oz dec 29)
            _canvas.OriginX = bounds.X;
            _canvas.OriginY = bounds.Y;
            var hwnd = new WindowInteropHelper(this)
                .Handle;
            if (hwnd != IntPtr.Zero)
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                SetWindowPos(hwnd, IntPtr.Zero,
                    (int)Math.Round(bounds.X *
                        dpi.DpiScaleX),
                    (int)Math.Round(bounds.Y *
                        dpi.DpiScaleY),
                    (int)Math.Round(bounds.W *
                        dpi.DpiScaleX),
                    (int)Math.Round(bounds.H *
                        dpi.DpiScaleY),
                    SwpNoZOrder | SwpNoActivate);
                // keep WPF props in sync without
                // re-presenting: values already set
                Left = bounds.X;
                Top = bounds.Y;
                Width = bounds.W;
                Height = bounds.H;
            }
            else
            {
                Left = bounds.X;
                Top = bounds.Y;
                Width = bounds.W;
                Height = bounds.H;
            }
        }

        // ex-style bits actually on the hwnd (wpf test
        // pins click-through; 0 before source init)
        public int ExStyle
        {
            get
            {
                var hwnd = new WindowInteropHelper(this)
                    .Handle;
                return hwnd == IntPtr.Zero ? 0 :
                    GetWindowLong(hwnd, GwlExStyle);
            }
        }

        public const int WsExTransparent = 0x20;
        public const int WsExNoActivate = 0x08000000;
        // tool window: no taskbar/alt-tab entry,
        // one less shell surface for explorer's
        // fullscreen/notification heuristics
        public const int WsExToolWindow = 0x00000080;
        private const int GwlExStyle = -20;

        private void ApplyClickThrough()
        {
            var hwnd = new WindowInteropHelper(this)
                .Handle;
            if (hwnd == IntPtr.Zero) return;
            var style = GetWindowLong(hwnd, GwlExStyle);
            SetWindowLong(hwnd, GwlExStyle,
                WindowChromeStyle.ToolWindow(style |
                    WsExTransparent | WsExNoActivate));
        }

        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int cx, int cy,
            uint uFlags);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(
            IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(
            IntPtr hWnd, int nIndex, int dwNewLong);
    }

    // batched particle renderer. coordinates are
    // global dips; canvas subtracts the window origin
    // (virtual-screen left/top, may be negative).
    // blocks palette = alpha rects, never text (web
    // perf lesson). brush/text caches quantized.
    public sealed class PetParticleCanvas :
        FrameworkElement
    {
        public List<ExplodeParticle> Explode = new();
        public List<EmissionParticle> Trail = new();
        public List<EmissionParticle> Sparkles = new();
        public double OriginX, OriginY;

        private static readonly Typeface Face = new(
            new FontFamily("Consolas"),
            FontStyles.Normal, FontWeights.Bold,
            FontStretches.Normal);
        private readonly Dictionary<int, Brush> _brushes =
            new();
        private readonly Dictionary<string, FormattedText>
            _glyphs = new();

        internal static (byte R, byte G, byte B) Hsl(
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

        internal Brush BrushFor(double hue, double sat,
            double light, double alpha)
        {
            var key = ((int)(hue / 6) % 60) * 100000 +
                (int)(sat * 20) * 1000 +
                (int)(light * 20) * 10 +
                (int)(PetMath.Clamp01(alpha) * 9);
            if (_brushes.TryGetValue(key, out var hit))
                return hit;
            var (r, g, b) = Hsl(hue, sat, light);
            var brush = new SolidColorBrush(
                Color.FromArgb(
                    (byte)(PetMath.Clamp01(alpha) * 255),
                    r, g, b));
            brush.Freeze();
            if (_brushes.Count > 512) _brushes.Clear();
            _brushes[key] = brush;
            return brush;
        }

        internal FormattedText Glyph(string ch, double px,
            Brush brush)
        {
            px = Math.Max(6, Math.Round(px));
            var key = ch + "|" + px + "|" +
                brush.GetHashCode().ToString(
                    CultureInfo.InvariantCulture);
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

        // no per-glyph allocation: block brushes
        // come from the quantized cache (a fresh
        // SolidColorBrush per block glyph per frame
        // was GC churn through the whole burst),
        // and sub-visible rotation skips the
        // transform entirely (dec 28 2026 explode
        // rebuild lag)
        private void DrawGlyph(DrawingContext dc,
            string ch, double x, double y, double rot,
            double fontPx, bool block, double hue,
            double sat, double light, double alpha)
        {
            var lx = x - OriginX;
            var ly = y - OriginY;
            var rotate = Math.Abs(rot) > 0.005;
            if (rotate)
            {
                dc.PushTransform(new RotateTransform(
                    rot * 180 / Math.PI, lx, ly));
            }
            if (block && ch.Length == 1 &&
                PetPalettes.BlockDensity(ch[0]) is
                    { } density)
            {
                var w = fontPx * 0.94;
                dc.DrawRectangle(
                    BrushFor(hue, sat, light,
                        alpha * density),
                    null, new Rect(
                        lx - w / 2, ly - w / 2, w, w));
            }
            else
            {
                var text = Glyph(ch, fontPx,
                    BrushFor(hue, sat, light, alpha));
                dc.DrawText(text, new Point(
                    lx - text.Width / 2,
                    ly - text.Height / 2));
            }
            if (rotate) dc.Pop();
        }

        protected override void OnRender(
            DrawingContext dc)
        {
            base.OnRender(dc);
            foreach (var p in Trail)
            {
                var alpha = Math.Min(0.95, p.Life * 1.5);
                DrawGlyph(dc, p.Ch, p.X, p.Y, p.Rot,
                    p.FontPx, p.Block, p.Hue, p.Sat,
                    p.Light, alpha);
            }
            foreach (var p in Sparkles)
            {
                var alpha = Math.Min(1, p.Life * 2.5);
                DrawGlyph(dc, p.Ch, p.X, p.Y, p.Rot,
                    p.FontPx, false, p.Hue, p.Sat,
                    p.Light, alpha);
            }
            // explode last (he is the foreground); alpha
            // is the frame glyph's own, never faded
            foreach (var p in Explode)
                DrawGlyph(dc, p.Ch, p.X, p.Y, p.Rot,
                    p.FontPx, p.Block, p.Hue, p.Sat,
                    p.Light, p.Alpha);
        }
    }
}
