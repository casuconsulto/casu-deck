using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using CasuDeck.Contracts;
using Laplaya.Core;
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

        // ---- cast state feed (contract v10) ----
        // the status poll is the one cast readout;
        // the shell republishes it to the la.cast
        // generation (association/label/mode) and
        // keeps the bar chip itself. read-only:
        // publishing/subscribing never discovers
        // or casts.
        private readonly List<Action<CastStateSnapshot>>
            _castStateSubs =
                new List<Action<CastStateSnapshot>>();
        private CastStateSnapshot _lastCastState =
            new CastStateSnapshot();

        public IDisposable SubscribeCastState(
            Action<CastStateSnapshot> onState)
        {
            _castStateSubs.Add(onState);
            onState(_lastCastState);
            return new CastStateSubscription(this,
                onState);
        }

        private sealed class CastStateSubscription :
            IDisposable
        {
            private MainWindow? _owner;
            private readonly Action<CastStateSnapshot>
                _onState;
            public CastStateSubscription(
                MainWindow owner,
                Action<CastStateSnapshot> onState)
            {
                _owner = owner;
                _onState = onState;
            }
            public void Dispose()
            {
                _owner?._castStateSubs.Remove(_onState);
                _owner = null;
            }
        }

        private void PublishCastState(StatusSnapshot s)
        {
            _lastCastState = new CastStateSnapshot
            {
                Enabled = s.CastEnabled,
                Known = s.CastKnown,
                Device = s.CastDevice,
                Base = s.CastBase,
                Label = s.CastLabel,
                Last = s.CastLast,
                Error = s.CastError,
                Mode = s.Mode,
            };
            foreach (var sub in
                     _castStateSubs.ToArray())
                sub(_lastCastState);
        }

        // library/queue/player cast routing into
        // the la.cast generation: true route =
        // module took it (verb error toasts from
        // the module), null = no generation
        // loaded, caller falls back to the
        // direct daemon verb so cast survives
        // module-down. internal action shape:
        // "<action>:<args>".
        public Task<string?> RouteCastToModuleAsync(
            string action, string args)
        {
            if (_moduleHost != null &&
                _moduleHost.TryExecuteModule(
                    "la.cast", action + ":" + args,
                    out _, out var error))
                return Task.FromResult<string?>(
                    error);
            return Task.FromResult<string?>(null);
        }
    }
}
