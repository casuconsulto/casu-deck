using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Laplaya.Core.Player;
using LaplayaWpf.Services;
using Microsoft.Web.WebView2.Core;

namespace LaplayaWpf.Windows
{
    // desktop visualizers (oz dec 15 2026): each mode its own
    // window, or a panel of them, any of it fullscreen. all fed
    // by the daemon analysis tap -- post-eq actual output, with
    // pre-eq available for comparison in spectrum mode.
    // modes: spectrum / scope / spectrogram / waveform /
    // mixer / panel / 343 (webview2-hosted embed, fed
    // post-eq bins; browser fallback, see hub.md).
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

        // 343 embed state
        private Embed343Options _embedOptions = new Embed343Options();
        private bool _embedReady;
        private bool _embedFailed;
        private bool _embedInitStarted;
        private bool _embedOptionsLoaded;
        // starts true: the sensitivity slider's xaml Value
        // fires ValueChanged during InitializeComponent,
        // before the controls after it in the options bar
        // (SensitivityText/AutoVjCheck/MouseBox) exist --
        // EmbedOptionsChanged dereferenced them and every
        // visualizer keybind died with an NRE (oz dec 15
        // 2026). InitEmbedOptionControls clears it once the
        // whole tree is built, same _loading pattern as
        // EqWindow/OptionsWindow.
        private bool _applyingEmbedOptions = true;
        private readonly DispatcherTimer _embedPersistTimer =
            new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };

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
                    Margin = new Thickness(4, 0, 0, 6),
                    Style = (Style)FindResource("ChipButton"),
                };
                ShortcutTooltip.Apply(btn, "visualizer: " + m,
                    m == "panel" ? "viz" : "viz-" + m,
                    _services.Binds);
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
                try { Embed343View.Dispose(); } catch { }
            };
            _embedPersistTimer.Tick += (_, _) =>
            {
                _embedPersistTimer.Stop();
                _ = PersistEmbedOptionsAsync();
            };
            _surface.SpectrumMode = SpectrumDisplay.Normalize(
                _services.Config.SpectrumMode);
            UpdateSpectrumModeBtn();
            ShortcutTooltip.ApplyText(FullscreenBtn,
                "fullscreen", "f11");
            InitEmbedOptionControls();
            SetMode(Mode);
        }

        public void SetMode(string mode)
        {
            if (Array.IndexOf(Modes, mode) < 0) return;
            Mode = mode;
            Title = "la.playa visualizer: " + mode;
            TitleText.Text = "visualizer · " + mode;
            _surface.Mode = mode;
            bool embed = mode == "343";
            Embed343OptionsBar.Visibility = embed
                ? Visibility.Visible : Visibility.Collapsed;
            Embed343View.Visibility = embed && !_embedFailed
                ? Visibility.Visible : Visibility.Collapsed;
            Embed343Fallback.Visibility = embed && _embedFailed
                ? Visibility.Visible : Visibility.Collapsed;
            _surface.Visibility = embed
                ? Visibility.Collapsed : Visibility.Visible;
            if (embed) _ = EnsureEmbedAsync();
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
            bool want = IsVisible;
            if (want && _poller == null)
            {
                _poller = new AnalysisPoller(_services, frame =>
                {
                    if (Mode == "343") PostEmbedAudio(frame);
                    else _surface.Push(frame);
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

        private void UpdateSpectrumModeBtn() =>
            SpectrumModeBtn.Content =
                _surface.SpectrumMode == SpectrumDisplay.Heat
                    ? "heat" : "silhouette";

        private void SpectrumMode_Click(object sender,
            RoutedEventArgs e)
        {
            _surface.SpectrumMode =
                SpectrumDisplay.Toggle(_surface.SpectrumMode);
            UpdateSpectrumModeBtn();
            _ = _services.Ini.SetAsync("ui", "spectrum_mode",
                _surface.SpectrumMode);
            _surface.InvalidateVisual();
        }

        private void FullscreenBtn_Click(object sender, RoutedEventArgs e) =>
            ToggleFullscreen();

        // ---- 343 embed (webview2 host) ---------------------
        // hosting was never the blocker: the embed serves
        // fine from the [viz343] origin, wpf just had no
        // webview. options ride the url on first load, then
        // `set` postMessages; audio bins post at poll rate.
        // the bridge script translates host messages into
        // same-origin window postMessages (the embed's
        // origin check accepts its own origin) and forwards
        // embed events (ready/error) back to the host.
        private const string EmbedBridgeScript = @"
window.chrome.webview.addEventListener('message', function (e) {
  window.postMessage(e.data, window.location.origin);
});
window.addEventListener('message', function (e) {
  if (e.data && e.data.type === '343-viz' && e.data.event) {
    window.chrome.webview.postMessage(e.data);
  }
});";

        private void InitEmbedOptionControls()
        {
            _applyingEmbedOptions = true;
            try
            {
                ReactivityBox.Items.Clear();
                foreach (var (id, label) in Embed343Options.DefaultModes)
                    ReactivityBox.Items.Add(new ComboBoxItem
                    { Content = label, Tag = id });
                MouseBox.Items.Clear();
                foreach (var m in Embed343Options.MouseModes)
                    MouseBox.Items.Add(new ComboBoxItem
                    { Content = m, Tag = m });
                ApplyEmbedOptionsToControls();
            }
            finally { _applyingEmbedOptions = false; }
        }

        private void ApplyEmbedOptionsToControls()
        {
            _applyingEmbedOptions = true;
            try
            {
                SelectCombo(ReactivityBox, _embedOptions.Reactivity);
                SelectCombo(MouseBox, _embedOptions.Mouse);
                SensitivitySlider.Value = _embedOptions.Sensitivity;
                SensitivityText.Text = _embedOptions.Sensitivity
                    .ToString("0.00", CultureInfo.InvariantCulture) + "x";
                AutoVjCheck.IsChecked = _embedOptions.AutoVj;
            }
            finally { _applyingEmbedOptions = false; }
        }

        private static void SelectCombo(ComboBox? box, string tag)
        {
            if (box == null) return;
            foreach (var item in box.Items)
                if (item is ComboBoxItem c && (string)c.Tag == tag)
                {
                    box.SelectedItem = c;
                    return;
                }
        }

        private static string ComboTag(ComboBox? box, string fallback) =>
            box?.SelectedItem is ComboBoxItem c && c.Tag is string tag
                ? tag : fallback;

        private async Task EnsureEmbedAsync()
        {
            if (!_embedOptionsLoaded)
            {
                _embedOptionsLoaded = true;
                try
                {
                    var values = await _services.Ini
                        .SectionValuesAsync("viz343");
                    _embedOptions = Embed343Options.FromIni(values);
                    _embedOptions.Origin =
                        _services.Config.Viz343Origin;
                    ApplyEmbedOptionsToControls();
                }
                catch (Exception ex)
                {
                    _services.Log.Error("loading viz343 options", ex);
                }
            }
            if (_embedInitStarted || _embedFailed) return;
            _embedInitStarted = true;
            try
            {
                var userData = Path.Combine(
                    _services.Config.CacheDir, "webview2-343");
                var env = await CoreWebView2Environment.CreateAsync(
                    null, userData);
                await Embed343View.EnsureCoreWebView2Async(env);
                var core = Embed343View.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    EmbedBridgeScript);
                core.WebMessageReceived += Embed_WebMessageReceived;
                core.NavigationStarting += (_, e) =>
                {
                    // only the embed origin navigates in-window;
                    // anything else goes to the browser
                    if (!Embed343Feed.IsEmbedUrl(e.Uri,
                            _embedOptions.Origin))
                    {
                        e.Cancel = true;
                        OpenInBrowser(e.Uri);
                    }
                };
                core.NewWindowRequested += (_, e) =>
                {
                    e.Handled = true;
                    OpenInBrowser(e.Uri);
                };
                core.NavigationCompleted += (_, e) =>
                {
                    if (!e.IsSuccess && Mode == "343")
                        ShowEmbedFallback(
                            "the embed did not load (" +
                            e.WebErrorStatus + "). check the " +
                            "connection, retry, or open it in " +
                            "the browser with the same options.");
                };
                core.Navigate(_embedOptions.Url());
            }
            catch (Exception ex)
            {
                // missing webview2 runtime lands here
                _services.Log.Error("webview2 343 embed init", ex);
                ShowEmbedFallback(
                    "webview2 could not start here (" +
                    ex.GetType().Name + "). the embed still " +
                    "works in the browser with the same options; " +
                    "installing the microsoft edge webview2 " +
                    "runtime enables it in-window.");
            }
        }

        private void ShowEmbedFallback(string text)
        {
            _embedFailed = true;
            _embedReady = false;
            Embed343FallbackText.Text = text;
            if (Mode == "343")
            {
                Embed343View.Visibility = Visibility.Collapsed;
                Embed343Fallback.Visibility = Visibility.Visible;
            }
            StatusText.Text = "343 embed fallback · browser keeps " +
                "the same options";
        }

        private void Embed_WebMessageReceived(object? sender,
            CoreWebView2WebMessageReceivedEventArgs e)
        {
            string json;
            try { json = e.WebMessageAsJson; }
            catch { return; }
            if (!Embed343Feed.TryParseEvent(json, out var ev,
                    out var modes, out var message))
                return;
            if (ev == "ready")
            {
                _embedReady = true;
                if (modes.Count > 0)
                {
                    _applyingEmbedOptions = true;
                    try
                    {
                        ReactivityBox.Items.Clear();
                        foreach (var (id, label) in modes)
                            ReactivityBox.Items.Add(new ComboBoxItem
                            { Content = label, Tag = id });
                    }
                    finally { _applyingEmbedOptions = false; }
                    ApplyEmbedOptionsToControls();
                }
                PostEmbedMessage(_embedOptions.SetMessageJson());
                StatusText.Text =
                    "343 embed live in-window · post-eq bins · " +
                    "f11 fullscreen";
            }
            else if (ev == "error")
            {
                _services.Log.Write("343 embed error: " + message);
                ShowEmbedFallback(
                    "the embed reported an error" +
                    (message != "" ? " (" + message + ")" : "") +
                    ". retry, or open it in the browser.");
            }
        }

        private void PostEmbedMessage(string json)
        {
            if (!_embedReady || Embed343View?.CoreWebView2 == null)
                return;
            try
            {
                Embed343View.CoreWebView2.PostWebMessageAsJson(json);
            }
            catch (Exception ex)
            {
                _services.Log.Error("posting to 343 embed", ex);
            }
        }

        private void PostEmbedAudio(AnalysisFrame frame)
        {
            if (!_embedReady) return;
            PostEmbedMessage(Embed343Feed.AudioMessageJson(frame));
        }

        private void EmbedOptionsChanged()
        {
            // belt and braces beside _applyingEmbedOptions:
            // xaml change events can fire mid-InitializeComponent
            // while later named controls are still null
            if (_applyingEmbedOptions || ReactivityBox == null ||
                SensitivitySlider == null || SensitivityText == null ||
                AutoVjCheck == null || MouseBox == null)
                return;
            _embedOptions = new Embed343Options
            {
                Origin = _embedOptions.Origin,
                Reactivity = ComboTag(ReactivityBox, "pulse"),
                Sensitivity = SensitivitySlider.Value,
                AutoVj = AutoVjCheck.IsChecked == true,
                Mouse = ComboTag(MouseBox, "off"),
            }.Normalized();
            SensitivityText.Text = _embedOptions.Sensitivity
                .ToString("0.00", CultureInfo.InvariantCulture) + "x";
            PostEmbedMessage(_embedOptions.SetMessageJson());
            _embedPersistTimer.Stop();
            _embedPersistTimer.Start();
        }

        private async Task PersistEmbedOptionsAsync()
        {
            try
            {
                await _services.Ini.SetManyAsync(
                    _embedOptions.ToIni());
            }
            catch (Exception ex)
            {
                _services.Log.Error("saving viz343 options", ex);
            }
        }

        private void ReactivityBox_Changed(object sender,
            SelectionChangedEventArgs e) => EmbedOptionsChanged();

        private void MouseBox_Changed(object sender,
            SelectionChangedEventArgs e) => EmbedOptionsChanged();

        private void SensitivitySlider_Changed(object sender,
            RoutedPropertyChangedEventArgs<double> e) =>
            EmbedOptionsChanged();

        private void AutoVjCheck_Changed(object sender,
            RoutedEventArgs e) => EmbedOptionsChanged();

        private void Burst343_Click(object sender, RoutedEventArgs e) =>
            PostEmbedMessage(Embed343Feed.BurstMessageJson());

        private void Retry343_Click(object sender, RoutedEventArgs e)
        {
            _embedFailed = false;
            _embedReady = false;
            _embedInitStarted = false;
            Embed343Fallback.Visibility = Visibility.Collapsed;
            Embed343View.Visibility = Visibility.Visible;
            if (Embed343View.CoreWebView2 != null)
            {
                _embedInitStarted = true;
                Embed343View.CoreWebView2.Navigate(
                    _embedOptions.Url());
            }
            else
            {
                _ = EnsureEmbedAsync();
            }
        }

        private void OpenInBrowser(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url)
                { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _services.Log.Error("open 343 embed", ex);
            }
        }

        private void Open343_Click(object sender, RoutedEventArgs e) =>
            OpenInBrowser(_embedOptions.Url());

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
    }

    // the painting surface: one element, OnRender per mode.
    // panel = spectrum/scope/spectrogram/waveform quadrants.
    public sealed class VizSurface : FrameworkElement
    {
        public string Mode { get; set; } = "panel";
        // silhouette | heat, shared [ui] spectrum_mode
        public string SpectrumMode { get; set; } =
            SpectrumDisplay.Silhouette;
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
                new Typeface((FontFamily)FindResource("FontMono"),
                    FontStyles.Normal, FontWeights.Normal,
                    FontStretches.Normal), 11,
                Brush("Muted", Color.FromRgb(0x8A, 0x8A, 0x94)),
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point(r.X + 8, r.Y + 6));
        }

        private void DrawSpectrum(DrawingContext dc, Rect r, bool label)
        {
            if (_frame == null || _post.Value.Length == 0)
            {
                if (label) Label(dc, r,
                    "spectrum · post-eq bars, pre-eq line");
                return;
            }
            if (SpectrumMode == SpectrumDisplay.Heat)
            {
                // FL style: full-height columns, color =
                // amplitude, red most / blue least (oz dec 16)
                int hb = _post.Value.Length;
                double hw = r.Width / hb;
                for (int b = 0; b < hb; b++)
                {
                    var (cr, cg, cb) = SpectrumDisplay.HeatColor(
                        _frame.DbToRatio(_post.Value[b]));
                    dc.DrawRectangle(
                        new SolidColorBrush(
                            Color.FromRgb(cr, cg, cb)), null,
                        new Rect(r.X + b * hw, r.Y,
                            Math.Max(1, hw + 0.5), r.Height));
                }
                if (label) Label(dc, r,
                    "spectrum · heat · post-eq");
                return;
            }
            if (label) Label(dc, r, "spectrum · post-eq bars, pre-eq line");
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
                    new Typeface((FontFamily)FindResource("FontMono"),
                    FontStyles.Normal, FontWeights.Normal,
                    FontStretches.Normal), 12, muted,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(ft, new Point(x, y));
                dc.DrawRectangle(panel, null,
                    new Rect(x + 110, y + 2, barW, 14));
                dc.DrawRectangle(brush, null, new Rect(x + 110, y + 2,
                    barW * Math.Max(0, Math.Min(1, ratio)), 14));
                var vt = new FormattedText(value,
                    CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface((FontFamily)FindResource("FontMono"),
                    FontStyles.Normal, FontWeights.Normal,
                    FontStretches.Normal), 12, muted,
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
                new Typeface((FontFamily)FindResource("FontMono"),
                    FontStyles.Normal, FontWeights.Normal,
                    FontStretches.Normal), 12, muted,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(info, new Point(x, y + 8));
        }
    }
}
