using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Laplaya.Core;
using Laplaya.Core.Player;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // eq editor: parametric (FL Parametric EQ 2 style -- curve,
    // draggable nodes, type/freq/gain/q per band, add/remove)
    // and graphic (10 sliders). both edit the same eqV2 state
    // the daemon realizes as biquads; sends are immediate with
    // in-flight coalescing, like the volume slider.
    public partial class EqWindow : Window
    {
        private const double CurveDb = 18; // display range +-18db

        private readonly AppServices _services;
        private readonly IAppHost _host;
        private readonly Slider[] _sliders = new Slider[EqState.BandCount];
        private readonly TextBlock[] _gainLabels = new TextBlock[EqState.BandCount];
        private bool _loading = true;
        private bool _sendInFlight;
        private bool _sendPending;
        private int _selected;
        private int _dragging = -1;
        // live post-eq spectrum behind the curve (oz dec 15
        // 2026, FL Parametric EQ 2 style): actual output, so
        // dragging a node shows in the background immediately.
        private readonly SpectrumSmoother _spectrum =
            new SpectrumSmoother();
        private AnalysisPoller? _poller;
        private AnalysisFrame? _lastFrame;
        // silhouette | heat (oz dec 16 2026), [ui] spectrum_mode
        private string _spectrumMode = SpectrumDisplay.Silhouette;
        private WriteableBitmap? _heatBitmap;
        private Image? _heatImage;

        private EqState Eq => _services.Eq;
        private EqFilter? Selected =>
            _selected >= 0 && _selected < Eq.Filters.Count
                ? Eq.Filters[_selected] : null;

        public EqWindow(AppServices services, IAppHost host)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            _services = services;
            _host = host;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
                else if (e.Key == Key.Delete && Eq.Mode == "parametric")
                { RemoveSelected(); e.Handled = true; }
            };
            foreach (var t in EqState.FilterTypes) TypeCombo.Items.Add(t);
            BuildBands();
            _spectrumMode = SpectrumDisplay.Normalize(
                _services.Config.SpectrumMode);
            UpdateSpectrumModeBtn();
            RefreshFromState();
            _loading = false;
            Closing += (_, _) =>
            {
                _poller?.Dispose();
                _poller = null;
                if (_sendPending) _ = SendEqAsync();
            };
            IsVisibleChanged += (_, _) => SyncPoller();
        }

        // ---- graphic bands ----

        private void BuildBands()
        {
            for (int i = 0; i < EqState.BandCount; i++)
            {
                BandsGrid.ColumnDefinitions.Add(
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var column = new Grid();
                column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                column.RowDefinitions.Add(new RowDefinition
                    { Height = new GridLength(1, GridUnitType.Star) });
                column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var gain = new TextBlock
                {
                    Style = (Style)FindResource("MutedText"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    FontSize = 10,
                };
                Grid.SetRow(gain, 0);
                column.Children.Add(gain);
                _gainLabels[i] = gain;

                int band = i;
                var slider = new Slider
                {
                    Style = (Style)FindResource("EqSlider"),
                    Minimum = EqState.MinDb,
                    Maximum = EqState.MaxDb,
                    IsMoveToPointEnabled = true,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    ToolTip = EqState.BandLabels[i] + " hz",
                };
                slider.ValueChanged += (_, _) =>
                {
                    if (_loading) return;
                    Eq.Gains[band] = slider.Value;
                    UpdateGainLabel(band);
                    ScheduleSend();
                };
                slider.MouseDoubleClick += (_, _) => slider.Value = 0;
                Grid.SetRow(slider, 1);
                column.Children.Add(slider);
                _sliders[i] = slider;

                var freq = new TextBlock
                {
                    Text = EqState.BandLabels[i],
                    Style = (Style)FindResource("MutedText"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    FontSize = 10,
                };
                Grid.SetRow(freq, 2);
                column.Children.Add(freq);

                Grid.SetColumn(column, i);
                BandsGrid.Children.Add(column);
            }
        }

        // ---- state <-> ui ----

        private void RefreshFromState()
        {
            _loading = true;
            try
            {
                Eq.Sanitize();
                OnToggle.IsChecked = Eq.On;
                ParametricToggle.IsChecked = Eq.Mode == "parametric";
                GainSlider.Value = Eq.Gain;
                GainText.Text = FormatDb(Eq.Gain);
                for (int i = 0; i < EqState.BandCount; i++)
                {
                    _sliders[i].Value = Eq.Gains[i];
                    UpdateGainLabel(i);
                }
                bool parametric = Eq.Mode == "parametric";
                ParametricPanel.Visibility = parametric
                    ? Visibility.Visible : Visibility.Collapsed;
                BandsGrid.Visibility = parametric
                    ? Visibility.Collapsed : Visibility.Visible;
                if (_selected >= Eq.Filters.Count)
                    _selected = Math.Max(0, Eq.Filters.Count - 1);
                BuildPresets(parametric);
                RefreshBandControls();
                DrawCurve();
                SyncPoller();
            }
            finally { _loading = false; }
        }

        private void BuildPresets(bool parametric)
        {
            PresetPanel.Children.Clear();
            var names = parametric
                ? new[] { "flat", "bass", "vocal", "lofi", "telephone", "deharsh" }
                : new[] { "flat", "bass", "vocal", "lofi" };
            foreach (var name in names)
            {
                var btn = new Button
                {
                    Content = name,
                    Tag = name,
                    Margin = new Thickness(6, 0, 0, 0),
                    Style = (Style)FindResource("ChipButton"),
                };
                btn.Click += Preset_Click;
                PresetPanel.Children.Add(btn);
            }
        }

        private void RefreshBandControls()
        {
            bool wasLoading = _loading;
            _loading = true;
            try
            {
                var f = Selected;
                BandText.Text = f == null
                    ? "no bands"
                    : "band " + (_selected + 1) + "/" + Eq.Filters.Count;
                TypeCombo.SelectedItem = f?.Type;
                TypeCombo.IsEnabled = f != null;
                BandOnToggle.IsChecked = f != null && !f.Off;
                BandOnToggle.IsEnabled = f != null;
                FreqSlider.IsEnabled = f != null;
                BandGainSlider.IsEnabled = f != null && f.GainApplies;
                QSlider.IsEnabled = f != null;
                if (f != null)
                {
                    FreqSlider.Value = EqState.FreqToRatio(f.Freq);
                    BandGainSlider.Value = f.Gain;
                    QSlider.Value = QToRatio(f.Q);
                    FreqText.Text = "freq " + FormatFreq(f.Freq);
                    BandGainText.Text = f.GainApplies
                        ? "gain " + FormatDb(f.Gain) : "gain n/a (" + f.Type + ")";
                    QText.Text = "q / width " +
                        f.Q.ToString("0.00", CultureInfo.InvariantCulture);
                }
            }
            finally { _loading = wasLoading; }
        }

        private static double QToRatio(double q) =>
            Math.Log(EqState.ClampRange(q, 0.1, 18) / 0.1) / Math.Log(180);

        private static double RatioToQ(double ratio) =>
            0.1 * Math.Pow(180, EqState.ClampRange(ratio, 0, 1));

        private void UpdateGainLabel(int band) =>
            _gainLabels[band].Text = FormatDb(Eq.Gains[band]);

        private static string FormatDb(double db) =>
            (db > 0 ? "+" : "") +
            db.ToString("0.0", CultureInfo.InvariantCulture) + " db";

        private static string FormatFreq(double freq) =>
            freq >= 1000
                ? (freq / 1000).ToString("0.00", CultureInfo.InvariantCulture) + " khz"
                : Math.Round(freq) + " hz";

        // ---- curve ----

        private double XForFreq(double freq, double width) =>
            EqState.FreqToRatio(freq) * width;

        private double YForDb(double db, double height) =>
            height / 2 - EqState.ClampRange(db, -CurveDb, CurveDb) /
            CurveDb * (height / 2);

        private double DbForY(double y, double height) =>
            EqState.ClampRange((height / 2 - y) / (height / 2) * CurveDb,
                -18, 18);

        private void CurveCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            DrawCurve();
            DrawSpectrum();
        }

        private void DrawCurve()
        {
            if (CurveCanvas == null) return;
            double w = CurveCanvas.ActualWidth, h = CurveCanvas.ActualHeight;
            CurveCanvas.Children.Clear();
            if (w < 40 || h < 40) return;
            var line = (Brush)FindResource("Line");
            var muted = (Brush)FindResource("Muted");
            var accent = (Brush)FindResource("Accent");
            var pink = (Brush)FindResource("Pink");

            // grid: freq decades + 0db center
            foreach (double f in new[] { 50.0, 100, 200, 500, 1000, 2000, 5000, 10000 })
            {
                double x = XForFreq(f, w);
                CurveCanvas.Children.Add(new Line
                {
                    X1 = x, X2 = x, Y1 = 0, Y2 = h,
                    Stroke = line, StrokeThickness = 1, Opacity = 0.5,
                });
                var label = new TextBlock
                {
                    Text = f >= 1000 ? (f / 1000) + "k" : f.ToString("0"),
                    Foreground = muted, FontSize = 9,
                    FontFamily = (FontFamily)FindResource("FontMono"),
                };
                Canvas.SetLeft(label, x + 3);
                Canvas.SetTop(label, h - 15);
                CurveCanvas.Children.Add(label);
            }
            foreach (double db in new[] { -12.0, -6, 0, 6, 12 })
            {
                double y = YForDb(db, h);
                CurveCanvas.Children.Add(new Line
                {
                    X1 = 0, X2 = w, Y1 = y, Y2 = y,
                    Stroke = line, StrokeThickness = db == 0 ? 1.5 : 1,
                    Opacity = db == 0 ? 0.9 : 0.5,
                });
                var label = new TextBlock
                {
                    Text = (db > 0 ? "+" : "") + db.ToString("0"),
                    Foreground = muted, FontSize = 9,
                    FontFamily = (FontFamily)FindResource("FontMono"),
                };
                Canvas.SetLeft(label, 4);
                Canvas.SetTop(label, y - 13);
                CurveCanvas.Children.Add(label);
            }

            // summed response; dimmed when eq off
            var points = new PointCollection();
            int steps = Math.Max(64, (int)w / 3);
            for (int i = 0; i <= steps; i++)
            {
                double freq = EqState.RatioToFreq((double)i / steps);
                double db = Eq.ResponseDb(freq);
                points.Add(new Point(i * w / steps, YForDb(db, h)));
            }
            CurveCanvas.Children.Add(new Polyline
            {
                Points = points,
                Stroke = accent,
                StrokeThickness = 2,
                Opacity = Eq.On ? 1 : 0.35,
            });

            // nodes at (freq, gain) -- pass/notch shapes sit on 0db
            for (int i = 0; i < Eq.Filters.Count; i++)
            {
                var f = Eq.Filters[i];
                double x = XForFreq(f.Freq, w);
                double y = YForDb(f.GainApplies ? f.Gain : 0, h);
                bool selected = i == _selected;
                var node = new Ellipse
                {
                    Width = selected ? 16 : 12,
                    Height = selected ? 16 : 12,
                    Fill = f.Off ? muted : selected ? pink : accent,
                    Stroke = (Brush)FindResource("Bg"),
                    StrokeThickness = 2,
                    Opacity = f.Off ? 0.5 : 1,
                    ToolTip = (i + 1) + " " + f.Type + " " +
                        FormatFreq(f.Freq) + " q" +
                        f.Q.ToString("0.00", CultureInfo.InvariantCulture) +
                        (f.GainApplies ? " " + FormatDb(f.Gain) : "") +
                        (f.Off ? " (off)" : ""),
                };
                Canvas.SetLeft(node, x - node.Width / 2);
                Canvas.SetTop(node, y - node.Height / 2);
                CurveCanvas.Children.Add(node);
                var num = new TextBlock
                {
                    Text = (i + 1).ToString(),
                    Foreground = muted, FontSize = 9,
                    FontFamily = (FontFamily)FindResource("FontMono"),
                };
                Canvas.SetLeft(num, x - 3);
                Canvas.SetTop(num, y - 22);
                CurveCanvas.Children.Add(num);
            }
        }

        private int NodeAt(Point p)
        {
            double w = CurveCanvas.ActualWidth, h = CurveCanvas.ActualHeight;
            int best = -1;
            double bestDist = 18;
            for (int i = 0; i < Eq.Filters.Count; i++)
            {
                var f = Eq.Filters[i];
                double dx = XForFreq(f.Freq, w) - p.X;
                double dy = YForDb(f.GainApplies ? f.Gain : 0, h) - p.Y;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist < bestDist) { bestDist = dist; best = i; }
            }
            return best;
        }

        private void Curve_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var p = e.GetPosition(CurveCanvas);
            int node = NodeAt(p);
            if (e.ClickCount == 2 && node < 0)
            {
                // double-click empty space: add peaking band there
                AddBand(EqState.RatioToFreq(p.X / CurveCanvas.ActualWidth),
                    DbForY(p.Y, CurveCanvas.ActualHeight));
                return;
            }
            if (node >= 0)
            {
                _selected = node;
                _dragging = node;
                CurveCanvas.CaptureMouse();
                RefreshBandControls();
                DrawCurve();
            }
        }

        private void Curve_MouseMove(object sender, MouseEventArgs e)
        {
            if (_dragging < 0 || _dragging >= Eq.Filters.Count) return;
            var p = e.GetPosition(CurveCanvas);
            var f = Eq.Filters[_dragging];
            f.Freq = EqState.RatioToFreq(p.X / CurveCanvas.ActualWidth);
            if (f.GainApplies)
                f.Gain = DbForY(p.Y, CurveCanvas.ActualHeight);
            f.Sanitize();
            RefreshBandControls();
            DrawCurve();
            ScheduleSend();
        }

        private void Curve_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragging >= 0)
            {
                _dragging = -1;
                CurveCanvas.ReleaseMouseCapture();
                ScheduleSend();
            }
        }

        private void Curve_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            int node = NodeAt(e.GetPosition(CurveCanvas));
            if (node >= 0)
            {
                _selected = node;
                RemoveSelected();
            }
        }

        private void Curve_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            int node = NodeAt(e.GetPosition(CurveCanvas));
            int target = node >= 0 ? node : _selected;
            if (target < 0 || target >= Eq.Filters.Count) return;
            _selected = target;
            var f = Eq.Filters[target];
            f.Q = EqState.ClampRange(f.Q * (e.Delta > 0 ? 1.15 : 1 / 1.15),
                0.1, 18);
            RefreshBandControls();
            DrawCurve();
            ScheduleSend();
            e.Handled = true;
        }

        // ---- band controls ----

        private void AddBand(double freq = 1000, double gain = 0)
        {
            if (Eq.Filters.Count >= EqState.MaxFilters)
            {
                StatusText.Text = "band limit " + EqState.MaxFilters;
                return;
            }
            Eq.Filters.Add(new EqFilter
            {
                Type = "peaking", Freq = freq, Q = 1, Gain = gain,
            });
            _selected = Eq.Filters.Count - 1;
            Eq.On = true;
            OnToggle.IsChecked = true;
            RefreshBandControls();
            DrawCurve();
            ScheduleSend();
        }

        private void AddBand_Click(object sender, RoutedEventArgs e) => AddBand();

        private void RemoveSelected()
        {
            if (Selected == null) return;
            Eq.Filters.RemoveAt(_selected);
            _selected = Math.Max(0, Math.Min(_selected, Eq.Filters.Count - 1));
            RefreshBandControls();
            DrawCurve();
            ScheduleSend();
        }

        private void RemoveBand_Click(object sender, RoutedEventArgs e) =>
            RemoveSelected();

        private void TypeCombo_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            if (_loading || Selected == null) return;
            if (TypeCombo.SelectedItem is string type)
            {
                Selected.Type = type;
                RefreshBandControls();
                DrawCurve();
                ScheduleSend();
            }
        }

        private void BandOn_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || Selected == null) return;
            Selected.Off = BandOnToggle.IsChecked != true;
            DrawCurve();
            ScheduleSend();
        }

        private void FreqSlider_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (_loading || Selected == null) return;
            Selected.Freq = EqState.RatioToFreq(FreqSlider.Value);
            FreqText.Text = "freq " + FormatFreq(Selected.Freq);
            DrawCurve();
            ScheduleSend();
        }

        private void BandGainSlider_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (_loading || Selected == null) return;
            Selected.Gain = BandGainSlider.Value;
            BandGainText.Text = "gain " + FormatDb(Selected.Gain);
            DrawCurve();
            ScheduleSend();
        }

        private void QSlider_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (_loading || Selected == null) return;
            Selected.Q = RatioToQ(QSlider.Value);
            QText.Text = "q / width " +
                Selected.Q.ToString("0.00", CultureInfo.InvariantCulture);
            DrawCurve();
            ScheduleSend();
        }

        // ---- header / preamp / presets ----

        private void OnToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Eq.On = OnToggle.IsChecked == true;
            DrawCurve();
            ScheduleSend();
        }

        private void Mode_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Eq.Mode = ParametricToggle.IsChecked == true
                ? "parametric" : "graphic";
            if (Eq.Mode == "parametric") Eq.On = true;
            RefreshFromState();
            ScheduleSend();
        }

        private void GainSlider_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (_loading) return;
            Eq.Gain = GainSlider.Value;
            GainText.Text = FormatDb(GainSlider.Value);
            DrawCurve();
            ScheduleSend();
        }

        private void Preset_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var name = (sender as Button)?.Tag as string ?? "flat";
                bool ok = Eq.Mode == "parametric"
                    ? EqPresets.TryApplyParametric(name, Eq)
                    : EqPresets.TryApply(name, Eq);
                if (ok)
                {
                    if (name != "flat") Eq.On = true;
                    _selected = 0;
                    RefreshFromState();
                    StatusText.Text = "preset: " + name;
                    ScheduleSend();
                }
            }
            catch (Exception ex)
            {
                _services.Log.Error("eq preset", ex);
            }
        }

        // immediate send, coalesce while in flight (no debounce:
        // dragging a node should be heard as it moves)
        private void ScheduleSend()
        {
            if (_sendInFlight)
            {
                _sendPending = true;
                return;
            }
            _sendInFlight = true;
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    await SendEqAsync();
                    bool again = false;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        again = _sendPending;
                        _sendPending = false;
                        if (!again) _sendInFlight = false;
                    });
                    if (!again) break;
                }
            });
        }

        private async Task SendEqAsync()
        {
            try
            {
                EqState eq = null!;
                await Dispatcher.InvokeAsync(() => eq = Eq.Clone());
                var error = await _services.SendAsync("eq", Protocol.EqArgs(eq));
                if (error == "")
                {
                    await Dispatcher.InvokeAsync(() =>
                        StatusText.Text = "eq sent to daemon");
                    return;
                }
                // daemon offline: persist to ini so it applies on
                // next daemon start (daemon writes eq_json itself
                // when it receives the verb, so no double-write)
                await _services.Ini.SetAsync("audio", "eq_json", eq.ToJsonString());
                await Dispatcher.InvokeAsync(() =>
                {
                    StatusText.Text = "daemon offline; eq saved to ini";
                    _host.ShowError(error);
                });
            }
            catch (Exception ex)
            {
                _services.Log.Error("eq send", ex);
            }
        }

        // ---- live post-eq spectrum background ----

        private void Spectrum_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            SyncPoller();
            if (SpectrumToggle.IsChecked != true)
                SpectrumCanvas.Children.Clear();
        }

        private void SyncPoller()
        {
            bool want = IsVisible && Eq.Mode == "parametric" &&
                SpectrumToggle.IsChecked == true;
            if (want && _poller == null)
            {
                _poller = new AnalysisPoller(_services, OnAnalysisFrame,
                    bands: 128, scopePoints: 64);
                _poller.Start();
            }
            else if (!want && _poller != null)
            {
                _poller.Dispose();
                _poller = null;
            }
        }

        private void OnAnalysisFrame(AnalysisFrame frame)
        {
            _lastFrame = frame;
            // post-eq only: the background is the actual output
            _spectrum.Push(frame.PostDb);
            DrawSpectrum();
        }

        private void UpdateSpectrumModeBtn() =>
            SpectrumModeBtn.Content =
                _spectrumMode == SpectrumDisplay.Heat
                    ? "heat" : "silhouette";

        private void SpectrumMode_Click(object sender,
            RoutedEventArgs e)
        {
            _spectrumMode = SpectrumDisplay.Toggle(_spectrumMode);
            UpdateSpectrumModeBtn();
            _ = _services.Ini.SetAsync("ui", "spectrum_mode",
                _spectrumMode);
            DrawSpectrum();
        }

        // heat: FL Parametric EQ 2 style -- x log freq, column
        // full height, amplitude is color (red most, blue
        // least). one bitmap, columns = bands, slight vertical
        // fade so the curve stays readable over it.
        private void DrawHeat(double w, double h)
        {
            int bands = _spectrum.Value.Length;
            const int rows = 48;
            if (_heatBitmap == null ||
                _heatBitmap.PixelWidth != bands)
            {
                _heatBitmap = new WriteableBitmap(bands, rows,
                    96, 96, PixelFormats.Bgra32, null);
                _heatImage = new Image
                {
                    Source = _heatBitmap,
                    Stretch = Stretch.Fill,
                    Opacity = 0.85,
                    IsHitTestVisible = false,
                };
                RenderOptions.SetBitmapScalingMode(_heatImage,
                    BitmapScalingMode.Linear);
            }
            var pixels = new byte[bands * rows * 4];
            for (int b = 0; b < bands; b++)
            {
                double t = _lastFrame!.DbToRatio(
                    _spectrum.Value[b]);
                var (r, g, bl) = SpectrumDisplay.HeatColor(t);
                for (int y = 0; y < rows; y++)
                {
                    // y=0 top brightest, fade toward bottom
                    double fade = 1.0 - 0.45 * y / (rows - 1);
                    int i = (y * bands + b) * 4;
                    pixels[i] = (byte)(bl * fade);
                    pixels[i + 1] = (byte)(g * fade);
                    pixels[i + 2] = (byte)(r * fade);
                    pixels[i + 3] = 255;
                }
            }
            _heatBitmap.WritePixels(
                new Int32Rect(0, 0, bands, rows), pixels,
                bands * 4, 0);
            _heatImage!.Width = w;
            _heatImage.Height = h;
            SpectrumCanvas.Children.Add(_heatImage);
        }

        private void DrawSpectrum()
        {
            if (SpectrumCanvas == null || _lastFrame == null) return;
            double w = CurveCanvas.ActualWidth;
            double h = CurveCanvas.ActualHeight;
            SpectrumCanvas.Children.Clear();
            if (w < 40 || h < 40 || _spectrum.Value.Length == 0) return;
            if (_spectrumMode == SpectrumDisplay.Heat)
            {
                DrawHeat(w, h);
                return;
            }
            var accent = (Brush)FindResource("Accent");
            var pink = (Brush)FindResource("Pink");
            int bands = _spectrum.Value.Length;
            // filled silhouette from the bottom, x = log freq
            // (same mapping as nodes), y = db -72..0
            var points = new PointCollection { new Point(0, h) };
            for (int b = 0; b < bands; b++)
            {
                double x = EqState.FreqToRatio(
                    _lastFrame.BandCenterFreq(b)) * w;
                double y = h - _lastFrame.DbToRatio(_spectrum.Value[b]) * h;
                points.Add(new Point(x, y));
            }
            points.Add(new Point(w, h));
            SpectrumCanvas.Children.Add(new Polygon
            {
                Points = points,
                Fill = accent,
                Opacity = 0.20,
            });
            var edge = new PointCollection();
            for (int b = 0; b < bands; b++)
            {
                double x = EqState.FreqToRatio(
                    _lastFrame.BandCenterFreq(b)) * w;
                double y = h - _lastFrame.DbToRatio(_spectrum.Value[b]) * h;
                edge.Add(new Point(x, y));
            }
            SpectrumCanvas.Children.Add(new Polyline
            {
                Points = edge,
                Stroke = accent,
                StrokeThickness = 1.2,
                Opacity = 0.55,
            });
            // peak hold trace, faint pink
            var peaks = new PointCollection();
            for (int b = 0; b < bands; b++)
            {
                double x = EqState.FreqToRatio(
                    _lastFrame.BandCenterFreq(b)) * w;
                double y = h - _lastFrame.DbToRatio(_spectrum.Peak[b]) * h;
                peaks.Add(new Point(x, y));
            }
            SpectrumCanvas.Children.Add(new Polyline
            {
                Points = peaks,
                Stroke = pink,
                StrokeThickness = 1,
                Opacity = 0.35,
            });
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
    }
}
