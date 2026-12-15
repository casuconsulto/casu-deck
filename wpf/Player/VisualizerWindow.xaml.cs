using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Laplaya.Core.Player;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // desktop visualizers (oz dec 15 2026): each mode its own
    // window, or a panel of them, any of it fullscreen. all fed
    // by the daemon analysis tap -- post-eq actual output, with
    // pre-eq available for comparison in spectrum mode.
    // modes: spectrum / scope / spectrogram / waveform /
    // mixer / panel / 343 (embed placeholder, see hub.md).
    public partial class VisualizerWindow : Window
    {
        public static readonly string[] Modes =
        {
            "spectrum", "scope", "spectrogram", "waveform",
            "mixer", "panel", "343",
        };

        private readonly AppServices _services;
        private readonly VizSurface _surface = new VizSurface();
        private AnalysisPoller? _poller;
        private bool _fullscreen;
        private WindowState _savedState;
        private double _savedLeft, _savedTop, _savedWidth, _savedHeight;
        private bool _savedTopmost;

        public string Mode { get; private set; }

        public VisualizerWindow(AppServices services, string mode)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            _services = services;
            Mode = Array.IndexOf(Modes, mode) >= 0 ? mode : "panel";
            SurfaceHost.Content = _surface;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed &&
                    !_fullscreen)
                    DragMove();
            };
            foreach (var m in Modes)
            {
                var btn = new Button
                {
                    Content = m,
                    Tag = m,
                    Margin = new Thickness(4, 0, 0, 0),
                    Style = (Style)FindResource("ChipButton"),
                    ToolTip = "visualizer: " + m,
                };
                btn.Click += (_, _) => SetMode(m);
                ModePanel.Children.Add(btn);
            }
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.F11)
                {
                    ToggleFullscreen();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    if (_fullscreen) ToggleFullscreen();
                    else Close();
                    e.Handled = true;
                }
            };
            MouseDoubleClick += (_, e) =>
            {
                // double-click the surface, not the header chips
                if (e.OriginalSource is VizSurface)
                    ToggleFullscreen();
            };
            IsVisibleChanged += (_, _) => SyncPoller();
            Closing += (_, _) =>
            {
                _poller?.Dispose();
                _poller = null;
            };
            SetMode(Mode);
        }

        public void SetMode(string mode)
        {
            if (Array.IndexOf(Modes, mode) < 0) return;
            Mode = mode;
            Title = "la.playa visualizer: " + mode;
            TitleText.Text = "visualizer · " + mode;
            _surface.Mode = mode;
            Embed343Panel.Visibility = mode == "343"
                ? Visibility.Visible : Visibility.Collapsed;
            _surface.Visibility = mode == "343"
                ? Visibility.Collapsed : Visibility.Visible;
            foreach (var child in ModePanel.Children)
            {
                if (child is Button b)
                    b.Opacity = (string)b.Tag == mode ? 1 : 0.55;
            }
            _surface.InvalidateVisual();
            SyncPoller();
        }

        private void SyncPoller()
        {
            bool want = IsVisible && Mode != "343";
            if (want && _poller == null)
            {
                _poller = new AnalysisPoller(_services, frame =>
                {
                    _surface.Push(frame);
                    StatusText.Text =
                        (frame.Playing ? "playing" : "paused") +
                        (frame.Title != "" ? " · " + frame.Title : "") +
                        " · post-eq analysis · f11 fullscreen";
                }, bands: 128, scopePoints: 512);
                _poller.Start();
            }
            else if (!want && _poller != null)
            {
                _poller.Dispose();
                _poller = null;
            }
        }

        private void ToggleFullscreen()
        {
            if (!_fullscreen)
            {
                _savedState = WindowState;
                _savedLeft = Left; _savedTop = Top;
                _savedWidth = Width; _savedHeight = Height;
                _savedTopmost = Topmost;
                WindowState = WindowState.Normal;
                RootBorder.CornerRadius = new CornerRadius(0);
                RootBorder.BorderThickness = new Thickness(0);
                // cover the monitor the window is on
                var screen = System.Windows.Forms.Screen.FromHandle(
                    new System.Windows.Interop.WindowInteropHelper(this)
                        .Handle);
                var dpi = VisualTreeHelper.GetDpi(this);
                Left = screen.Bounds.Left / dpi.DpiScaleX;
                Top = screen.Bounds.Top / dpi.DpiScaleY;
                Width = screen.Bounds.Width / dpi.DpiScaleX;
                Height = screen.Bounds.Height / dpi.DpiScaleY;
                Topmost = true;
                _fullscreen = true;
                FullscreenBtn.Content = "windowed";
            }
            else
            {
                RootBorder.CornerRadius = new CornerRadius(12);
                RootBorder.BorderThickness = new Thickness(1);
                Left = _savedLeft; Top = _savedTop;
                Width = _savedWidth; Height = _savedHeight;
                WindowState = _savedState;
                Topmost = _savedTopmost;
                _fullscreen = false;
                FullscreenBtn.Content = "fullscreen";
            }
            _surface.InvalidateVisual();
        }

        private void FullscreenBtn_Click(object sender, RoutedEventArgs e) =>
            ToggleFullscreen();

        private void Open343_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(
                    "https://343.casuconsulto.click/embed/?embed=1&autovj=1")
                { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _services.Log.Error("open 343 embed", ex);
            }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
    }

    // the painting surface: one element, OnRender per mode.
    // panel = spectrum/scope/spectrogram/waveform quadrants.
    public sealed class VizSurface : FrameworkElement
    {
        public string Mode { get; set; } = "panel";
        private AnalysisFrame? _frame;
        private readonly SpectrumSmoother _post = new SpectrumSmoother();
        private readonly SpectrumSmoother _pre = new SpectrumSmoother();
        private readonly MeterSmoother _rmsL = new MeterSmoother();
        private readonly MeterSmoother _rmsR = new MeterSmoother();

        // spectrogram: scrolling bitmap, 2px per frame column
        private const int GramW = 512, GramH = 256, GramStep = 2;
        private readonly WriteableBitmap _gram = new WriteableBitmap(
            GramW, GramH, 96, 96, PixelFormats.Bgra32, null);
        private readonly byte[] _gramPixels = new byte[GramW * GramH * 4];

        public void Push(AnalysisFrame frame)
        {
            _frame = frame;
            _post.Push(frame.PostDb);
            _pre.Push(frame.PreDb);
            _rmsL.Push(frame.RmsL);
            _rmsR.Push(frame.RmsR);
            if (Mode == "spectrogram" || Mode == "panel")
                PushGramColumn(frame);
            InvalidateVisual();
        }

        private void PushGramColumn(AnalysisFrame frame)
        {
            int stride = GramW * 4;
            // shift left by GramStep columns
            for (int y = 0; y < GramH; y++)
            {
                Buffer.BlockCopy(_gramPixels, y * stride + GramStep * 4,
                    _gramPixels, y * stride, stride - GramStep * 4);
            }
            int bands = frame.PostDb.Length;
            for (int y = 0; y < GramH; y++)
            {
                // top = high freq, log band axis
                double ratio = 1.0 - (double)y / (GramH - 1);
                int band = (int)Math.Round(ratio * (bands - 1));
                double db = bands > 0 ? _post.Value[band] : -90;
                var (r, g, b) = GramColor(frame.DbToRatio(db, -84));
                for (int x = GramW - GramStep; x < GramW; x++)
                {
                    int i = y * stride + x * 4;
                    _gramPixels[i] = b;
                    _gramPixels[i + 1] = g;
                    _gramPixels[i + 2] = r;
                    _gramPixels[i + 3] = 255;
                }
            }
            _gram.WritePixels(new Int32Rect(0, 0, GramW, GramH),
                _gramPixels, stride, 0);
        }

        // black -> purple -> pink -> green -> white
        private static (byte, byte, byte) GramColor(double t)
        {
            (double R, double G, double B)[] stops =
            {
                (5, 5, 12), (60, 10, 90), (255, 46, 196),
                (124, 252, 154), (255, 255, 255),
            };
            double pos = Math.Max(0, Math.Min(0.999, t)) * (stops.Length - 1);
            int i = (int)pos;
            double f = pos - i;
            byte Mix(double a, double b) => (byte)(a + (b - a) * f);
            return (Mix(stops[i].R, stops[i + 1].R),
                Mix(stops[i].G, stops[i + 1].G),
                Mix(stops[i].B, stops[i + 1].B));
        }

        private Brush Brush(string key, Color fallback) =>
            Application.Current?.Resources[key] as Brush ??
            new SolidColorBrush(fallback);

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 40 || h < 40) return;
            var rect = new Rect(0, 0, w, h);
            switch (Mode)
            {
                case "spectrum": DrawSpectrum(dc, rect, label: true); break;
                case "scope": DrawScope(dc, rect, label: true); break;
                case "spectrogram":
                    DrawGram(dc, rect, label: true); break;
                case "waveform": DrawWaveform(dc, rect, label: true); break;
                case "mixer": DrawMixer(dc, rect); break;
                default: // panel
                    double hw = w / 2, hh = h / 2;
                    DrawSpectrum(dc, new Rect(0, 0, hw, hh), true);
                    DrawScope(dc, new Rect(hw, 0, hw, hh), true);
                    DrawGram(dc, new Rect(0, hh, hw, hh), true);
                    DrawWaveform(dc, new Rect(hw, hh, hw, hh), true);
                    var line = new Pen(Brush("Line",
                        Color.FromRgb(0x2A, 0x2A, 0x32)), 1);
                    dc.DrawLine(line, new Point(hw, 0), new Point(hw, h));
                    dc.DrawLine(line, new Point(0, hh), new Point(w, hh));
                    break;
            }
        }

        private void Label(DrawingContext dc, Rect r, string text)
        {
            var ft = new FormattedText(text, CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Consolas"), 11,
                Brush("Muted", Color.FromRgb(0x8A, 0x8A, 0x94)),
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point(r.X + 8, r.Y + 6));
        }

        private void DrawSpectrum(DrawingContext dc, Rect r, bool label)
        {
            if (label) Label(dc, r, "spectrum · post-eq bars, pre-eq line");
            if (_frame == null || _post.Value.Length == 0) return;
            var accent = Brush("Accent", Color.FromRgb(0x7C, 0xFC, 0x9A));
            var pink = Brush("Pink", Color.FromRgb(0xFF, 0x2E, 0xC4));
            int bands = _post.Value.Length;
            double barW = r.Width / bands;
            for (int b = 0; b < bands; b++)
            {
                double ratio = _frame.DbToRatio(_post.Value[b]);
                double bh = ratio * (r.Height - 24);
                dc.DrawRectangle(accent, null, new Rect(
                    r.X + b * barW + 0.5, r.Bottom - bh,
                    Math.Max(1, barW - 1), bh));
                double peakY = r.Bottom -
                    _frame.DbToRatio(_post.Peak[b]) * (r.Height - 24);
                dc.DrawRectangle(pink, null, new Rect(
                    r.X + b * barW + 0.5, peakY, Math.Max(1, barW - 1), 2));
            }
            // pre-eq outline for comparison
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                for (int b = 0; b < bands; b++)
                {
                    var p = new Point(r.X + (b + 0.5) * barW,
                        r.Bottom - _frame.DbToRatio(_pre.Value[b]) *
                        (r.Height - 24));
                    if (b == 0) ctx.BeginFigure(p, false, false);
                    else ctx.LineTo(p, true, false);
                }
            }
            var pen = new Pen(pink, 1.2) { };
            pen.Brush = pink.Clone();
            pen.Brush.Opacity = 0.6;
            dc.DrawGeometry(null, pen, geo);
        }

        private void DrawScope(DrawingContext dc, Rect r, bool label)
        {
            if (label) Label(dc, r, "oscilloscope · post-eq stereo");
            var line = new Pen(Brush("Line",
                Color.FromRgb(0x2A, 0x2A, 0x32)), 1);
            dc.DrawLine(line, new Point(r.X, r.Y + r.Height / 2),
                new Point(r.Right, r.Y + r.Height / 2));
            if (_frame == null) return;
            Trace(dc, r, _frame.ScopeL,
                Brush("Accent", Color.FromRgb(0x7C, 0xFC, 0x9A)));
            Trace(dc, r, _frame.ScopeR,
                Brush("Pink", Color.FromRgb(0xFF, 0x2E, 0xC4)));
        }

        private void Trace(DrawingContext dc, Rect r, double[] samples,
            Brush brush)
        {
            if (samples.Length < 2) return;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                for (int i = 0; i < samples.Length; i++)
                {
                    double x = r.X + (double)i / (samples.Length - 1) * r.Width;
                    double y = r.Y + r.Height / 2 -
                        Math.Max(-1, Math.Min(1, samples[i])) *
                        (r.Height / 2 - 14);
                    if (i == 0) ctx.BeginFigure(new Point(x, y), false, false);
                    else ctx.LineTo(new Point(x, y), true, false);
                }
            }
            dc.DrawGeometry(null, new Pen(brush, 1.4), geo);
        }

        private void DrawGram(DrawingContext dc, Rect r, bool label)
        {
            dc.DrawImage(_gram, r);
            if (label) Label(dc, r, "spectrogram · post-eq");
        }

        private void DrawWaveform(DrawingContext dc, Rect r, bool label)
        {
            if (label) Label(dc, r, "waveform · last ~340ms post-eq");
            var line = new Pen(Brush("Line",
                Color.FromRgb(0x2A, 0x2A, 0x32)), 1);
            dc.DrawLine(line, new Point(r.X, r.Y + r.Height / 2),
                new Point(r.Right, r.Y + r.Height / 2));
            if (_frame == null || _frame.WaveMax.Length == 0) return;
            var accent = Brush("Accent", Color.FromRgb(0x7C, 0xFC, 0x9A)).Clone();
            accent.Opacity = 0.75;
            int cols = _frame.WaveMax.Length;
            double colW = r.Width / cols;
            for (int c = 0; c < cols; c++)
            {
                double top = r.Y + r.Height / 2 -
                    Math.Max(-1, Math.Min(1, _frame.WaveMax[c])) *
                    (r.Height / 2 - 14);
                double bottom = r.Y + r.Height / 2 -
                    Math.Max(-1, Math.Min(1, _frame.WaveMin[c])) *
                    (r.Height / 2 - 14);
                dc.DrawRectangle(accent, null, new Rect(
                    r.X + c * colW, top, Math.Max(1, colW - 0.5),
                    Math.Max(1, bottom - top)));
            }
        }

        private void DrawMixer(DrawingContext dc, Rect r)
        {
            Label(dc, r, "mixer · trackist-style readout");
            if (_frame == null) return;
            var accent = Brush("Accent", Color.FromRgb(0x7C, 0xFC, 0x9A));
            var pink = Brush("Pink", Color.FromRgb(0xFF, 0x2E, 0xC4));
            var muted = Brush("Muted", Color.FromRgb(0x8A, 0x8A, 0x94));
            var panel = Brush("Panel2", Color.FromRgb(0x1A, 0x1A, 0x20));
            double x = r.X + 24, y = r.Y + 44;
            double barW = Math.Max(120, r.Width - 220);
            void Row(string name, double ratio, Brush brush, string value)
            {
                var ft = new FormattedText(name,
                    CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Consolas"), 12, muted,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(ft, new Point(x, y));
                dc.DrawRectangle(panel, null,
                    new Rect(x + 110, y + 2, barW, 14));
                dc.DrawRectangle(brush, null, new Rect(x + 110, y + 2,
                    barW * Math.Max(0, Math.Min(1, ratio)), 14));
                var vt = new FormattedText(value,
                    CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Consolas"), 12, muted,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(vt, new Point(x + 118 + barW, y));
                y += 30;
            }
            string Db(double v) => v <= 0.0005 ? "-inf db"
                : (20 * Math.Log10(v)).ToString("0.0",
                    CultureInfo.InvariantCulture) + " db";
            Row("deck a gain", _frame.DeckGains[0],
                _frame.ActiveDeck == 0 ? accent : muted,
                _frame.DeckGains[0].ToString("0.00",
                    CultureInfo.InvariantCulture));
            Row("deck b gain", _frame.DeckGains[1],
                _frame.ActiveDeck == 1 ? accent : muted,
                _frame.DeckGains[1].ToString("0.00",
                    CultureInfo.InvariantCulture));
            Row("volume", _frame.Volume, accent,
                (_frame.Volume * 100).ToString("0",
                    CultureInfo.InvariantCulture) + "%" +
                (_frame.Muted ? " muted" : ""));
            Row("rms l", _rmsL.Value, accent, Db(_rmsL.Value));
            Row("rms r", _rmsR.Value, pink, Db(_rmsR.Value));
            Row("peak l", _rmsL.Peak, accent, Db(_rmsL.Peak));
            Row("peak r", _rmsR.Peak, pink, Db(_rmsR.Peak));
            var info = new FormattedText(
                "eq " + (_frame.EqOn ? "on" : "off") + " (" +
                _frame.EqMode + ") · crossfade " +
                (_frame.CrossfadeOn
                    ? _frame.CrossfadeSecs.ToString("0.0",
                        CultureInfo.InvariantCulture) + "s"
                    : "off") +
                (_frame.Fading ? " · fading now" : "") +
                (_frame.Title != "" ? " · " + _frame.Title : ""),
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Consolas"), 12, muted,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(info, new Point(x, y + 8));
        }
    }
}
