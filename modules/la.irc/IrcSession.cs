using System;
using System.Collections.Generic;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaIrc
{
    // how a host (slide-out window today, la.lay
    // overlay next) lends window-shaped things to a
    // surface without the surface owning a window:
    // close/dismiss and the slide-out-only pop-out
    // toggle. overlay hosts pass no pop toggle and
    // the button hides.
    public sealed class IrcSurfaceHost
    {
        public Action CloseRequested { get; init; } =
            () => { };
        // surface asks its host to show it (toast
        // click / irc-open); host shows its window
        // then calls OnSummoned
        public Action? SummonRequested { get; init; }
        public Action? PopToggleRequested { get; init; }
    }

    // shared session + state for every la.irc surface
    // (la.lay slice 1 extraction, oz dec 25 2026):
    // one bouncer client, one conversation state, one
    // layout/notify/prefs set, regardless of surface
    // count. surfaces are separate control instances
    // per host, bound to this; a control is never
    // reparented and never has two parents. draft,
    // caret, composer selection, scroll offset and
    // stick-to-bottom live here so moving between
    // slide-out and overlay keeps the user's place.
    //
    // envelope application (state reducer, layout doc,
    // toasts) runs exactly once: the first attached
    // surface applies, the rest re-render from shared
    // state. the slide-out surface attaches at module
    // Initialize and lives for the generation, so an
    // applier always exists; if it ever detaches with
    // others remaining, the next surface is promoted
    // and later envelopes apply there -- dispatch is
    // serialized on the ui dispatcher, never double.
    public sealed class IrcSession : IDisposable
    {
        public IModuleHostContext Host { get; }
        public BouncerClient Client { get; }
        public IrcState State { get; } = new IrcState();
        public IrcLayoutSync Layout { get; set; } =
            new IrcLayoutSync();
        public HashSet<string> Collapsed { get; } =
            new HashSet<string>();
        public IrcNotifySettings Notify { get; set; } =
            new IrcNotifySettings();
        public IrcNotifyCoalescer Coalescer { get; } =
            new IrcNotifyCoalescer();
        public Dictionary<string, int> MentionUnread
            { get; } = new Dictionary<string, int>();
        public Dictionary<string, string> LastToastText
            { get; } =
            new Dictionary<string, string>();

        public bool Drained { get; private set; }
        public bool PrefsLoaded { get; set; }
        public bool AnsiInline { get; set; }
        public bool DescribeImages { get; set; }
        public bool PreserveFilename { get; set; }
        public bool UsersHidden { get; set; }
        public string ConnectionText { get; set; } =
            "not connected";
        // identity-gate reason while tokenless; a
        // surface created after the gate fired reads
        // it here instead of missing the event
        public string PairingReason { get; set; } = "";
        public long HelloWatermarkSeq { get; set; }
        public double ConnectUnix { get; set; }
        public string SearchQuery { get; set; } = "";

        // shared place-keeping across surfaces
        public string Draft { get; set; } = "";
        public int CaretIndex { get; set; }
        public int SelectionStart { get; set; }
        public int SelectionLength { get; set; }
        public double ScrollOffset { get; set; }
        public bool StickToBottom { get; set; } = true;

        private readonly List<IrcSurface> _surfaces =
            new List<IrcSurface>();
        private Dispatcher? _dispatcher;

        public IrcSession(IModuleHostContext host)
        {
            Host = host;
            Client = new BouncerClient(host);
            Client.Envelope += env => Dispatch(s =>
                s.OnSessionEnvelope(env,
                    ReferenceEquals(s, Applier)));
            Client.ConnectionChanged += text =>
            {
                ConnectionText = text;
                Dispatch(s => s.OnSessionConnection());
            };
            Client.NeedsPairing += reason =>
            {
                PairingReason = reason;
                Dispatch(s =>
                    s.OnSessionNeedsPairing(reason));
            };
        }

        public IrcSurface? Applier =>
            _surfaces.Count > 0 ? _surfaces[0] : null;

        public IReadOnlyList<IrcSurface> Surfaces =>
            _surfaces;

        internal void Attach(IrcSurface surface)
        {
            if (!_surfaces.Contains(surface))
                _surfaces.Add(surface);
            _dispatcher ??= surface.Dispatcher;
        }

        internal void Detach(IrcSurface surface) =>
            _surfaces.Remove(surface);

        // a surface edited draft/caret/selection/scroll:
        // mirror into the others (each surface guards
        // against applying to itself / while focused)
        internal void NotePlaceChanged(
            IrcSurface from)
        {
            foreach (var s in _surfaces.ToArray())
                if (!ReferenceEquals(s, from))
                    s.ApplySharedPlace();
        }

        // state changed under one surface (selection,
        // async history/users landing): siblings
        // re-render from shared state
        internal void BroadcastRefresh(
            IrcSurface? except = null)
        {
            foreach (var s in _surfaces.ToArray())
                if (!ReferenceEquals(s, except))
                    s.RefreshFromSession();
        }

        private void Dispatch(Action<IrcSurface> act)
        {
            var d = _dispatcher;
            if (d == null) return;
            d.BeginInvoke(new Action(() =>
            {
                if (Drained) return;
                foreach (var s in _surfaces.ToArray())
                    act(s);
            }));
        }

        // generation drain: session-level teardown once.
        // surfaces drain their own controls; the host
        // window closes itself.
        public void Drain()
        {
            if (Drained) return;
            Drained = true;
            AnsiViewerWindow.CloseAll();
            Client.Dispose();
        }

        public void Dispose() => Drain();
    }
}
