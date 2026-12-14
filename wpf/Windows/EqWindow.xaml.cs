using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Laplaya.Core;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    public partial class EqWindow : Window
    {
        private readonly AppServices _services;
        private readonly IAppHost _host;
        private readonly Slider[] _sliders = new Slider[EqState.BandCount];
        private readonly TextBlock[] _gainLabels = new TextBlock[EqState.BandCount];
        private bool _loading = true;
        private CancellationTokenSource? _sendCts;

        public EqWindow(AppServices services, IAppHost host)
        {
            InitializeComponent();
            _services = services;
            _host = host;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            };
            BuildBands();
            RefreshFromState();
            _loading = false;
            Closing += (_, _) =>
            {
                // flush a pending debounced send
                if (_sendCts != null && !_sendCts.IsCancellationRequested)
                    _ = SendEqAsync();
            };
        }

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
                    TickFrequency = 1,
                    IsSnapToTickEnabled = true,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    ToolTip = EqState.BandLabels[i] + " hz",
                };
                slider.ValueChanged += (_, _) =>
                {
                    if (_loading) return;
                    _services.Eq.Gains[band] = slider.Value;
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

        private void RefreshFromState()
        {
            _loading = true;
            try
            {
                var eq = _services.Eq;
                eq.Sanitize();
                OnToggle.IsChecked = eq.On;
                GainSlider.Value = eq.Gain;
                GainText.Text = FormatDb(eq.Gain);
                for (int i = 0; i < EqState.BandCount; i++)
                {
                    _sliders[i].Value = eq.Gains[i];
                    UpdateGainLabel(i);
                }
            }
            finally { _loading = false; }
        }

        private void UpdateGainLabel(int band) =>
            _gainLabels[band].Text = FormatDb(_services.Eq.Gains[band]);

        private static string FormatDb(double db) =>
            (db > 0 ? "+" : "") + db.ToString("0") + " db";

        private void OnToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            _services.Eq.On = OnToggle.IsChecked == true;
            ScheduleSend();
        }

        private void GainSlider_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (_loading) return;
            _services.Eq.Gain = GainSlider.Value;
            GainText.Text = FormatDb(GainSlider.Value);
            ScheduleSend();
        }

        private void Preset_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var name = (sender as Button)?.Tag as string ?? "flat";
                if (EqPresets.TryApply(name, _services.Eq))
                {
                    if (name != "flat") _services.Eq.On = true;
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

        private void ScheduleSend()
        {
            _sendCts?.Cancel();
            var cts = new CancellationTokenSource();
            _sendCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(150, cts.Token);
                    await SendEqAsync();
                }
                catch (OperationCanceledException) { }
            });
        }

        private async Task SendEqAsync()
        {
            try
            {
                var eq = _services.Eq.Clone();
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

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
    }
}
