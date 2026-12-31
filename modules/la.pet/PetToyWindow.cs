using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPet
{
    // desktop toy window (slice 2): one stray glyph,
    // larger than web so it never gets lost (oz dec
    // 19). separate small overlay instead of the
    // particle window because particles are
    // click-through always while the toy body is the
    // one grabbable thing: window is exactly the toy
    // bounding box, per-pixel alpha passes clicks
    // through the corners, ring + glyph are the hit
    // area. topmost under the same named pet
    // exception; ceremony drop enumerates it like
    // every deck window. drag + throw physics live in
    // core PetToy; this window only captures the
    // pointer and reports velocity.
    public sealed class PetToyWindow : Window
    {
        private readonly PetToyCanvas _canvas = new();
        private bool _dragging;
        private Point _lastScreen;
        private DateTime _lastMove;
        private double _velX, _velY;
        private double _moved;

        // (vx, vy dip/s, moved dips) on release
        public event Action<double, double, double>?
            Thrown;
        public event Action? DragStarted;
        // right-click toy = same pet menu (oz dec 19);
        // never starts a grab/throw
        public event Action? RightClicked;

        public PetToyWindow()
        {
            Title = "la.pet toy";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            Content = _canvas;
            // alt-tab hidden (oz dec 25 2026):
            // explicit toolwindow, appwindow clear
            SourceInitialized += (_, _) =>
                ApplyToolWindowStyle();
            // outside the toy disc clicks pass
            // through, sparkle pixels included
            // (oz dec 30); mirror passes everything
            PetPassThrough.Install(this, p =>
            {
                if (ClickThroughMirror) return false;
                var dx = p.X - Width / 2;
                var dy = p.Y - Height / 2;
                var r = Width * 0.48;
                return dx * dx + dy * dy <= r * r;
            });
            MouseLeftButtonDown += OnDown;
            MouseRightButtonDown += (_, e) =>
            {
                var p = e.GetPosition(this);
                var dx = p.X - Width / 2;
                var dy = p.Y - Height / 2;
                if (dx * dx + dy * dy >
                    Math.Pow(Width * 0.48, 2)) return;
                e.Handled = true;
                RightClicked?.Invoke();
            };
            MouseMove += OnMove;
            MouseLeftButtonUp += OnUp;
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
                .ToolWindow(ClickThroughMirror
                    ? style | 0x20 | 0x08000000
                    : style);
            if (want != style)
                SetWindowLong(hwnd, -20, want);
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(
            IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(
            IntPtr hWnd, int nIndex, int dwNewLong);

        // mirror sliver: never grabbable, clicks
        // pass through at the OS level
        // (WS_EX_TRANSPARENT + NOACTIVATE, particle
        // window pattern). set before Show.
        public bool ClickThroughMirror { get; set; }

        public bool ClickThroughStyleApplied
        {
            get
            {
                var hwnd = new WindowInteropHelper(this)
                    .Handle;
                return hwnd != IntPtr.Zero &&
                    (GetWindowLong(hwnd, -20) &
                        0x20) != 0;
            }
        }

        public PetToyCanvas Canvas => _canvas;
        public bool Dragging => _dragging;

        public void Place(double cx, double cy,
            double sizePx)
        {
            Width = sizePx;
            Height = sizePx;
            Left = cx - sizePx / 2;
            Top = cy - sizePx / 2;
        }

        private void OnDown(object sender,
            MouseButtonEventArgs e)
        {
            var p = e.GetPosition(this);
            var dx = p.X - Width / 2;
            var dy = p.Y - Height / 2;
            if (dx * dx + dy * dy >
                Math.Pow(Width * 0.48, 2)) return;
            _dragging = true;
            _moved = 0;
            _velX = _velY = 0;
            _lastScreen = PointToScreen(p);
            _lastMove = DateTime.UtcNow;
            CaptureMouse();
            DragStarted?.Invoke();
            e.Handled = true;
        }

        private void OnMove(object sender,
            MouseEventArgs e)
        {
            if (!_dragging) return;
            var now = DateTime.UtcNow;
            var p = PointToScreen(e.GetPosition(this));
            var dpi = VisualTreeHelper.GetDpi(this);
            var dx = (p.X - _lastScreen.X) /
                dpi.DpiScaleX;
            var dy = (p.Y - _lastScreen.Y) /
                dpi.DpiScaleY;
            var dt = Math.Max(1,
                (now - _lastMove).TotalMilliseconds) /
                1000;
            // smoothed throw velocity, dip/s
            _velX = _velX * 0.4 + dx / dt * 0.6;
            _velY = _velY * 0.4 + dy / dt * 0.6;
            _moved += Math.Abs(dx) + Math.Abs(dy);
            Left += dx;
            Top += dy;
            _lastScreen = p;
            _lastMove = now;
            e.Handled = true;
        }

        private void OnUp(object sender,
            MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            var vx = PetMath.Clamp(_velX, -1800, 1800);
            var vy = PetMath.Clamp(_velY, -1800, 1500);
            Thrown?.Invoke(vx, vy - 120, _moved);
            e.Handled = true;
        }
    }

    // stray-glyph toy: big glyph cycling the palette,
    // ring so it reads as an object (shape cue, not
    // colour-only), subtle idle sparkle + bob so it
    // stays findable at rest on a busy desktop.
    // carried = double ring (shape cue, never
    // colour-only) + denser glyph churn in the shell;
    // shrunk = same ring/sparkle at floor size.
    public sealed class PetToyCanvas : FrameworkElement
    {
        public string Glyph = "*";
        public double Hue = 140;
        public double Time;
        public bool Settled = true;
        public bool Carried;

        protected override void OnRender(
            DrawingContext dc)
        {
            base.OnRender(dc);
            var size = Math.Min(ActualWidth,
                ActualHeight);
            if (size < 8) return;
            var cx = ActualWidth / 2;
            var cy = ActualHeight / 2 +
                (Settled ? Math.Sin(Time / 24) * 2 : 0);
            var r = size * 0.42;
            // near-invisible hit disc
            dc.DrawEllipse(new SolidColorBrush(
                Color.FromArgb(1, 0, 0, 0)), null,
                new Point(cx, cy), r, r);
            var (cr, cg, cb) =
                PetParticleCanvas.Hsl(Hue, 0.9, 0.65);
            var brush = new SolidColorBrush(
                Color.FromRgb(cr, cg, cb));
            var pen = new Pen(brush, Math.Max(2,
                size * 0.045));
            dc.DrawEllipse(null, pen, new Point(cx, cy),
                r, r);
            if (Carried)
                // in his mouth: second inner ring
                dc.DrawEllipse(null,
                    new Pen(brush, Math.Max(1.5,
                        size * 0.03)),
                    new Point(cx, cy), r * 0.76,
                    r * 0.76);
            var face = new Typeface(
                new FontFamily("Consolas"),
                FontStyles.Normal, FontWeights.Bold,
                FontStretches.Normal);
            var text = new FormattedText(Glyph,
                System.Globalization.CultureInfo
                    .InvariantCulture,
                FlowDirection.LeftToRight, face,
                size * 0.52, brush, 1.0);
            dc.DrawText(text, new Point(
                cx - text.Width / 2,
                cy - text.Height / 2));
            if (Settled)
            {
                // idle sparkle: findable, not noisy
                for (var i = 0; i < 3; i++)
                {
                    var phase = (Time / 50 + i / 3.0) % 1;
                    var ang = i * 2.1 + Time / 90;
                    var sx = cx + Math.Cos(ang) * r * 1.05;
                    var sy = cy + Math.Sin(ang) * r * 1.05 -
                        phase * 6;
                    var alpha = (byte)(180 *
                        (1 - phase));
                    var spark = new FormattedText(
                        i % 2 == 0 ? "*" : "+",
                        System.Globalization.CultureInfo
                            .InvariantCulture,
                        FlowDirection.LeftToRight, face,
                        size * 0.22,
                        new SolidColorBrush(
                            Color.FromArgb(alpha, 255,
                                240, 180)), 1.0);
                    dc.DrawText(spark, new Point(sx, sy));
                }
            }
        }
    }
}
