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
                        _services.SendAsync(cmd, args),
                    _services.Ini.Current.CastLayout);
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

        // general popout toggle, like chat/queue panels:
        // bar button / palette cast.open / tv chip open
        // it, repeating closes it.
        private void ToggleCast()
        {
            if (_castWindow != null &&
                _castWindow.IsVisible)
            {
                _castWindow.Close();
                return;
            }
            ShowCast("remote");
        }

        private void CastChip_Click(object sender,
            RoutedEventArgs e) => ToggleCast();

        // cast current song icon on the player (oz dec
        // 18 13:43 cst): direct daemon verb, no window
        private async void CastCurrentBtn_Click(
            object sender, RoutedEventArgs e)
        {
            var error = await _services.SendAsync(
                "cast-send",
                Laplaya.Core.Protocol.CastSendArgs(""));
            if (error != "") ShowError(error);
        }
    }
}
