using System;
using System.Collections.Generic;
using System.Windows;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace LaplayaWpf
{
    // la.toasts shell bridge (contract v14, snapshot publish, oz dec
    // 20 2026 23:55 cst process toasts, final in
    // sequence): every surface raises toasts
    // through here -- approval/irc/screenshot/
    // info/error sinks and the generic v14
    // ShowToast -- and the la.toasts generation
    // owns the windows/stack/routing/durations/
    // drag. the bridge lends what only the shell
    // can own: click-target dispatch by route
    // (approval queue/card, irc conversation,
    // screenshot/copy clipboard), legacy callback
    // tokens held shell-side (never a module
    // callback, so pending toasts survive a
    // toasts generation swap in its snapshot),
    // the visible-approval-target cache the
    // approve/veto keybinds read, plain-balloon
    // throttling, and the appbar status segment flash
    // fallback. module absent = named raise
    // failure in the log + status segment flash;
    // approval queue/badge/card paths never
    // depend on this stack. raises before the
    // generation subscribes (boot load order)
    // queue and flush on subscribe.
    public partial class MainWindow
    {
        private IToastSink? _toastSink;
        private int _toastSinkGeneration;
        private readonly List<ToastRaiseRequest>
            _pendingToasts =
                new List<ToastRaiseRequest>();
        private readonly Dictionary<string,
            (Action Click, string OriginModule,
                int OriginGeneration)>
            _toastClickCallbacks =
                new Dictionary<string,
                    (Action, string, int)>();
        private long _nextToastToken;
        private List<string> _visibleApprovalToastIds
            = new List<string>();
        private int _toastStackCount;
        private DateTime _lastBalloon =
            DateTime.MinValue;

        // one raise entry for every surface.
        // onClick is the legacy callback form
        // (pre-v14 ShowIrcToast): held here keyed
        // by token, dropped on settle or when the
        // originating generation drains.
        public void RaiseToast(string title,
            string body, string route, string kind,
            Action? onClick = null,
            string originModule = "",
            int originGeneration = 0)
        {
            // no empty toast fires (oz dec 21
            // 03:45 cst): guard at the one raise
            // seam every surface shares, named in
            // the log with route/kind so the
            // caller is findable.
            if (ToastText.IsEmptyToast(title, body))
            {
                _services.Log.Write(
                    "toast suppressed (empty " +
                    "title/body): route=" +
                    (route ?? "") + " kind=" +
                    (kind ?? "") + " title=\"" +
                    (title ?? "") + "\" body=\"" +
                    (body ?? "") + "\" origin=" +
                    originModule);
                return;
            }
            var request = new ToastRaiseRequest
            {
                Title = title ?? "",
                Body = body ?? "",
                Route = route ?? "",
                Kind = kind ?? "",
                // irc messages dwell as one
                // aggregate toast (oz dec 17 14:36
                // cst); share/slice toasts sharing
                // the irc kind stay individual --
                // only the message shape aggregates
                AggregateKey =
                    ToastDurations.NormalizeKind(
                        kind, route) ==
                        ToastDurations.Irc &&
                    (route == "irc" ||
                     (route ?? "").StartsWith(
                         "irc:",
                         StringComparison.Ordinal)) &&
                    (title ?? "").StartsWith(
                        "la.irc ",
                        StringComparison.Ordinal)
                        ? "irc" : "",
            };
            if (onClick != null)
            {
                var token = "cb-" +
                    (++_nextToastToken);
                request.ClickToken = token;
                _toastClickCallbacks[token] =
                    (onClick, originModule,
                        originGeneration);
            }
            // la.logia founding seam: every toast shown
            // is a structured log entry (kind toast,
            // slice 4 spool); if oz saw it, diagnostics
            // cursor can return it.
            _services.Log.WriteStructured("toast",
                "toast shown kind=" + (kind ?? "") +
                " route=" + (route ?? "") +
                " title=\"" + (title ?? "") +
                "\" body=\"" + (body ?? "") +
                "\" origin=" + originModule,
                new System.Collections.Generic
                    .Dictionary<string, object?>
                {
                    ["toast_kind"] = kind ?? "",
                    ["route"] = route ?? "",
                    ["title"] = title ?? "",
                    ["body"] = body ?? "",
                },
                originModule, originGeneration,
                (kind ?? "") == "error" ? "error" : "info");
            if (_toastSink != null)
            {
                try { _toastSink.Raise(request); }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "la.toasts raise route=" +
                        request.Route, ex);
                    ToastRaiseFailed(request);
                }
                return;
            }
            if (!_services.Config.ModulesEnabled)
            {
                ToastRaiseFailed(request,
                    "modules disabled");
                return;
            }
            // generation not subscribed yet (boot
            // load order: approvals/themes raise
            // before la.toasts loads): queue,
            // flush on subscribe. cap keeps a
            // permanently-absent module from
            // growing this without bound --
            // approval/proposal raises are never
            // dropped from the queue.
            _pendingToasts.Add(request);
            while (_pendingToasts.Count > 32)
            {
                var drop = _pendingToasts.FindIndex(
                    r => ToastDurations
                        .NormalizeKind(r.Kind,
                            r.Route) is not
                        (ToastDurations.Approval or
                         ToastDurations.Proposal));
                if (drop < 0) break;
                var dropped = _pendingToasts[drop];
                _pendingToasts.RemoveAt(drop);
                _services.Log.Write(
                    "la.toasts raise dropped " +
                    "(queue cap, module not " +
                    "subscribed): route=" +
                    dropped.Route + " title=" +
                    dropped.Title);
                if (dropped.ClickToken != "")
                    _toastClickCallbacks.Remove(
                        dropped.ClickToken);
            }
        }

        // named failure + fallback surface: log
        // line naming la.toasts, status segment flash
        // carrying the toast text. approval
        // visibility still stands on queue/badge/
        // card; this is the nudge fallback, never
        // a second toast stack in the shell.
        private void ToastRaiseFailed(
            ToastRaiseRequest request,
            string why = "module not loaded")
        {
            _services.Log.Write(
                "la.toasts unavailable (" + why +
                "): toast not shown route=" +
                request.Route + " kind=" +
                request.Kind + " title=" +
                request.Title +
                " (status segment flash fallback; " +
                "approval queue/badge unaffected)");
            if (request.ClickToken != "")
                _toastClickCallbacks.Remove(
                    request.ClickToken);
            var text = request.Body == ""
                ? request.Title
                : request.Title + " · " +
                  request.Body;
            var error = ToastDurations
                .NormalizeKind(request.Kind,
                    request.Route) ==
                ToastDurations.Error;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(
                    () => FlashStatusSegment(text,
                        error)));
                return;
            }
            FlashStatusSegment(text, error);
        }

        // shell.status segment flash (shell bar
        // chrome, not toast stack, not the player
        // subtitle): ShowInfo/ShowError and the
        // toast fallback share this.
        private void FlashStatusSegment(string message,
            bool error)
        {
            if (!ToastText.IsMeaningful(message))
                return;
            _flashText = ToastText
                .ForSubtitle(message);
            _flashIsError = error;
            _flashUntil = DateTime.Now.AddSeconds(
                error ? 8 : 5);
            UpdateStatusSegment();
        }

        // modal chord armed indicator (contract v26):
        // hook-thread caller, queue onto ui. null
        // clears only the modal-owned text.
        public void NotifyModalChordArmed(
            string? indicator)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(
                    () => NotifyModalChordArmed(indicator)));
                return;
            }
            _modalIndicatorText = indicator ?? "";
            UpdateStatusSegment();
        }

        // plain info/error nudges: throttled
        // (balloon_throttle_secs), click just
        // dismisses. compiled-in tray parity.
        public void RaiseBalloon(string title,
            string text, bool error = false)
        {
            if (DateTime.Now - _lastBalloon <
                TimeSpan.FromSeconds(_services
                    .Config.BalloonThrottleSecs))
                return;
            _lastBalloon = DateTime.Now;
            RaiseToast(title, text,
                error ? "error" : "info",
                error ? "error" : "info");
        }

        public void DismissToastsByRoutePrefix(
            string prefix)
        {
            if (_toastSink != null)
            {
                try
                {
                    _toastSink.DismissRoutePrefix(
                        prefix);
                }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "la.toasts dismiss prefix=" +
                        prefix, ex);
                }
                return;
            }
            // not subscribed: queued raises with
            // the prefix die here instead of
            // surfacing stale on subscribe
            _pendingToasts.RemoveAll(r =>
                r.Route.StartsWith(prefix,
                    StringComparison.Ordinal));
        }

        // opening irc clears pending irc message
        // notifications (oz dec 18 14:01 cst);
        // share-image/approval toasts stay.
        public void DismissIrcNotifications()
        {
            if (_toastSink != null)
            {
                try
                {
                    _toastSink.DismissAggregate(
                        "irc");
                }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "la.toasts dismiss irc " +
                        "aggregate", ex);
                }
                return;
            }
            _pendingToasts.RemoveAll(r =>
                r.AggregateKey == "irc");
        }

        // approval ids whose toast is on screen,
        // most recent first (module-reported
        // cache; empty when la.toasts is down --
        // y/n/u then target queue/card only,
        // never a hidden toast).
        public List<string>
            VisibleApprovalToastIds() =>
            new List<string>(
                _visibleApprovalToastIds);

        // la.toasts generation subscription
        // (Initialize): flush queued raises in
        // arrival order. dispose (generation
        // drain) drops the sink so a dead
        // generation is never raised into.
        public IDisposable SubscribeToasts(
            IToastSink sink, int generation)
        {
            _toastSink = sink;
            _toastSinkGeneration = generation;
            var queued = new List<ToastRaiseRequest>(
                _pendingToasts);
            _pendingToasts.Clear();
            foreach (var request in queued)
            {
                try { sink.Raise(request); }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "la.toasts queued raise " +
                        "route=" + request.Route,
                        ex);
                    ToastRaiseFailed(request);
                }
            }
            return new ToastSubscription(this, sink);
        }

        private sealed class ToastSubscription :
            IDisposable
        {
            private MainWindow? _owner;
            private readonly IToastSink _sink;

            public ToastSubscription(
                MainWindow owner, IToastSink sink)
            {
                _owner = owner;
                _sink = sink;
            }

            public void Dispose()
            {
                if (_owner != null &&
                    ReferenceEquals(
                        _owner._toastSink, _sink))
                {
                    _owner._toastSink = null;
                    _owner._visibleApprovalToastIds =
                        new List<string>();
                    _owner._toastStackCount = 0;
                }
                _owner = null;
            }
        }

        // click dispatch back to shell/modules,
        // exactly once: legacy token callback
        // first, else route identity.
        public void DispatchToastClick(string route,
            string clickToken)
        {
            _services.Log.Write("toast clicked: " +
                "route=" + route +
                (clickToken != ""
                    ? " token=" + clickToken : ""));
            if (clickToken != "" &&
                _toastClickCallbacks.TryGetValue(
                    clickToken, out var entry))
            {
                _toastClickCallbacks.Remove(
                    clickToken);
                try { entry.Click(); }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "toast click callback " +
                        "route=" + route, ex);
                }
                return;
            }
            try
            {
                if (route.StartsWith("approval:",
                        StringComparison.Ordinal))
                {
                    var rest = route.Substring(
                        "approval:".Length);
                    var sep = rest.LastIndexOf(':');
                    if (sep <= 0) return;
                    var id = rest.Substring(0, sep);
                    if (rest.Substring(sep + 1) ==
                        "card")
                        OpenDialogueCard(id);
                    else
                        OpenApprovalsQueue(id);
                    return;
                }
                if (route.StartsWith("irc:",
                        StringComparison.Ordinal))
                {
                    var conversation =
                        route.Substring(4);
                    if (!ExecuteModuleActionFor(
                            "la.irc",
                            "irc-open:" +
                            conversation))
                    {
                        _services.Log.Write(
                            "toast click: la.irc " +
                            "unavailable for " +
                            conversation +
                            "; opening panel");
                        ToggleIrc();
                    }
                    return;
                }
                if (route.StartsWith("screenshot:",
                        StringComparison.Ordinal))
                {
                    CopyScreenshotUrl(
                        route.Substring(
                            "screenshot:".Length));
                    return;
                }
                if (route.StartsWith("copy:",
                        StringComparison.Ordinal))
                {
                    var text = route.Substring(5);
                    try
                    {
                        Clipboard.SetText(text);
                        ShowInfo("copied " + text);
                    }
                    catch (Exception ex)
                    {
                        ShowError("copy failed: " +
                            ex.Message);
                    }
                    return;
                }
                if (route.StartsWith("logia:",
                        StringComparison.Ordinal))
                {
                    // slice 3 viewer lands filtered;
                    // until then named, not silent.
                    if (!ExecuteModuleActionFor(
                            "la.logia",
                            "logia-open:" +
                            route.Substring(6)))
                        _services.Log.Write(
                            "toast click: logia viewer " +
                            "not built yet, filter=" +
                            route.Substring(6));
                    return;
                }
                if (route.StartsWith("logos:",
                        StringComparison.Ordinal))
                {
                    // take recovery: logos:<take>
                    // opens that take in la.logos.
                    var rest = route.Substring(
                        "logos:".Length);
                    if (!ExecuteModuleActionFor(
                            "la.logos",
                            "logos-take-open:" + rest))
                        _services.Log.Write(
                            "toast click: la.logos " +
                            "unavailable for " + rest);
                    return;
                }
                // info/error/irc-share noop routes:
                // click dismisses, nothing else --
                // compiled-in parity, named in log
                _services.Log.Write(
                    "toast click: no target for " +
                    "route=" + route);
            }
            catch (Exception ex)
            {
                _services.Log.Error(
                    "toast click dispatch route=" +
                    route, ex);
            }
        }

        public void ReportToastState(
            IReadOnlyList<string> visibleApprovalIds,
            int stackCount)
        {
            _visibleApprovalToastIds =
                new List<string>(visibleApprovalIds);
            _toastStackCount = stackCount;
        }

        public void ToastSettled(string route,
            string clickToken, string how)
        {
            if (clickToken != "")
                _toastClickCallbacks.Remove(
                    clickToken);
        }

        // originating generation drained: its
        // legacy callback toasts settle in the
        // stack and the callbacks drop, so a
        // live toast never pins a dead
        // generation (la.irc extraction rule).
        public void DropToastOrigin(
            string moduleId, int generation)
        {
            var tokens = new List<string>();
            foreach (var kv in _toastClickCallbacks)
                if (kv.Value.OriginModule ==
                        moduleId &&
                    kv.Value.OriginGeneration ==
                        generation)
                    tokens.Add(kv.Key);
            foreach (var token in tokens)
            {
                _toastClickCallbacks.Remove(token);
                try
                {
                    _toastSink?.DismissClickToken(
                        token);
                }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "la.toasts dismiss token " +
                        token, ex);
                }
            }
            if (moduleId == "la.irc")
                DismissIrcNotifications();
        }

        // hub.toasts.dismiss-all dispatch: absent
        // generation is a named failure; approval
        // queue/badge visibility is untouched
        public void ExecuteToastsAction(string action)
        {
            if (_moduleHost != null &&
                _moduleHost.TryExecuteModule(
                    "la.toasts", action,
                    out var message, out var error))
            {
                if (error != "") ShowError(error);
                else if (!string.IsNullOrEmpty(message))
                    ShowInfo(message);
                return;
            }
            ShowError(action + ": la.toasts module " +
                "not loaded (approval queue/badge " +
                "unaffected)");
            DismissAllToasts();
        }

        public void DismissAllToasts()
        {
            if (_toastSink != null)
            {
                try
                {
                    _toastSink.DismissRoutePrefix("");
                }
                catch (Exception ex)
                {
                    _services.Log.Error(
                        "la.toasts dismiss-all", ex);
                }
                return;
            }
            _pendingToasts.Clear();
            _services.Log.Write(
                "la.toasts unavailable: dismiss-all " +
                "cleared queued raises only " +
                "(approval queue/badge unaffected)");
        }
    }
}
