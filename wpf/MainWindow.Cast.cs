using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using CasuDeck.Contracts;
using Laplaya.Core;

namespace LaplayaWpf
{
    // la.cast shell wiring (docs/la-cast.md slice 1;
    // extracted dec 20 2026, contracts v10): the
    // window/client surface is the la.cast module
    // generation; the bar tv chip is its declared
    // status-chip surface (contract v20); the
    // shell keeps the player cast-current icon,
    // the cast-state
    // feed off the status poll, and dispatch
    // routing. palette/bar cast actions route
    // to the module (absent generation = named
    // failure, button survives; the chip is a
    // declared surface and collapses); library/
    // queue/player cast route through the module
    // with a direct-verb fallback so they survive
    // module-down. oz-initiated = direct, no card;
    // agent-initiated cards daemon-side under
    // policy.cast. outcome: toast + bar tv chip
    // via the module's declared surface. no
    // compiled duplicate.
    public partial class MainWindow
    {
        // cast current song icon on the player (oz
        // dec 18 13:43 cst): module route, direct
        // daemon verb fallback, no window either way
        private async void CastCurrentBtn_Click(
            object sender, RoutedEventArgs e)
        {
            var routed = await RouteCastToModuleAsync(
                "cast-send-track", "");
            if (routed != null)
            {
                if (routed != "") ShowError(routed);
                return;
            }
            var error = await _services.SendAsync(
                "cast-send",
                Protocol.CastSendArgs(""));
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
