using System.Windows;
using LaplayaWpf.Cast;

namespace LaplayaWpf
{
    // la.cast shell wiring (docs/la-cast.md slice 1):
    // palette actions open the cast window (youtube /
    // launch / remote / input) or fire straight at the
    // daemon lane (volume / mute / power). oz-initiated
    // = direct, no card; agent-initiated cards daemon-
    // side. outcome: toast + bar tv chip via status.
    public partial class MainWindow
    {
        private CastWindow? _castWindow;

        private void ShowCast(string focus)
        {
            if (_castWindow == null)
            {
                _castWindow = new CastWindow(
                    (cmd, args) =>
                        _services.SendAsync(cmd, args));
                Windows.WindowPin.Attach(_castWindow,
                    _services.Ini, "cast");
                _castWindow.Closed += (_, _) =>
                    _castWindow = null;
            }
            if (!_castWindow.IsVisible)
                _castWindow.Show();
            _castWindow.Activate();
            _castWindow.FocusSection(focus);
        }

        private void CastChip_Click(object sender,
            RoutedEventArgs e) => ShowCast("remote");
    }
}
