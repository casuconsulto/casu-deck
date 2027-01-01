using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Text.Json.Nodes;
using System.Windows;
using CasuDeck.Contracts;
using Laplaya.Core;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaToasts
{
    // la.toasts entry (oz dec 19 15:43 boundary
    // rule: own window/interface = own
    // hotswappable module; dec 20 23:55 cst
    // process toasts, final in sequence).
    //
    // cross-cutting split (contract v14): the
    // module owns the toast windows, the
    // bottom-right stack, routing, per-kind
    // durations, drag-dismiss, hover pause,
    // aggregate dwelling, restack, and the
    // visible-approval-target report (core
    // ToastRouter/ToastDurations/ToastDrag/
    // ToastText unchanged). the shell lends the
    // raise entry points every surface already
    // calls (one bridge reroutes approval/irc/
    // screenshot/info/error sinks here), click
    // dispatch back to shell/modules by route
    // string, legacy callback tokens held
    // shell-side, ini config as data, window
    // registration (ceremony topmost drop +
    // reassert), the fullscreen/dnd gate (oz dec
    // 25 2026: non-urgent toasts queue in
    // fullscreen/dnd and flush after; approval/
    // proposal/error always show so approval
    // visibility and visible-target honesty still
    // win), and the appbar subtitle
    // flash fallback.
    //
    // snapshot handoff: pending toasts (title/
    // body/route/kind/click token/aggregate
    // count/remaining secs) survive a generation
    // swap -- drain closes windows silently
    // without settling, so shell click tokens
    // stay live. no restart restore: pending
    // approvals re-surface via queue/badge.
    // raises before Activate queue and flush
    // after the restore, in arrival order.
    // activate/restore failures are guarded per
    // toast and never fail the load (la.themes
    // first-install lesson). fallback: bundled
    // artifact + host last-good; module absent =
    // named raise failure + subtitle flash,
    // approval queue/badge/card untouched.
    // owner toasts, hub.toasts.dismiss-all.
    // own channel/version 0.1 epoch.
    //
    // channel proof (dec 21 2026): comment-only
    // module change; ci must publish the
    // la.toasts channel snapshot-free.
    public sealed class ToastsModule :
        ICasuModule, IToastSink
    {
        public string Id => "la.toasts";
        public string Version =>
            typeof(ToastsModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // v21: commands declared in-module
        // (core-extraction step 3); floor 21
        // refuses pre-move generations by name
        public int ContractVersion => 21;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = ToastsCommands.All
            .Select(c => new ModuleCommandDescriptor
            {
                Id = c.Id,
                Module = c.Module,
                Title = c.Title,
                Description = c.Description,
                Action = c.Action,
                Keywords = c.Keywords,
                    // legacy hub./player. spelling,
                    // declared explicitly (v21)
                    LegacyId =
                        c.Id.StartsWith("hub.") ||
                        c.Id.StartsWith("player."),
            }).ToList();

        // [hub] toast rows: meanings owned here,
        // rendering + ini persistence stay the
        // options registry's (la.themes shape).
        // balloon_secs is legacy/dead, undeclared.
        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } = OptionsRegistry.All
            .Where(o => o.Section == "hub" &&
                (o.Key.StartsWith("toast_",
                     StringComparison.Ordinal) ||
                 o.Key == "balloon_throttle_secs" ||
                 o.Key == "balloon_clickable_secs"))
            .Select(o => new ModuleSettingsRowDescriptor
            {
                Section = o.Section,
                Key = o.Key,
                Label = o.Label,
                Group = o.Group,
                Kind = o.Kind.ToString()
                    .ToLowerInvariant(),
                Default = o.Default,
                Help = o.Help,
                Min = o.Min,
                Max = o.Max,
                Step = o.Step,
                Choices = o.Choices,
            }).ToList();

        private sealed class Entry
        {
            public ToastRaiseRequest Request =
                new ToastRaiseRequest();
            public string Title = "";
            public DateTime ShownAtUtc =
                DateTime.UtcNow;
            public int Count = 1;
            public ToastWindow? Window;
            public IDisposable? Handle;
        }

        private IModuleHostContext? _host;
        private IDisposable? _subscription;
        private bool _drained;
        private bool _activated;
        private readonly ToastRouter _router =
            new ToastRouter();
        private readonly Dictionary<long, Entry>
            _entries = new Dictionary<long, Entry>();
        private readonly List<ToastRaiseRequest>
            _queued = new List<ToastRaiseRequest>();
        private readonly List<(ToastRaiseRequest
            Request, int Count, int RemainingSecs)>
            _restore = new List<(ToastRaiseRequest,
                int, int)>();

        internal int StackCount => _entries.Count;
        internal int QueuedCount => _queued.Count;
        internal int GatedCount => _gated.Count;

        // fullscreen/dnd gate (oz dec 25 2026):
        // non-urgent toasts queue while a fullscreen
        // game or windows dnd owns the screen and
        // flush after; approval/proposal/error always
        // show (core ToastGate decides). visible
        // non-urgent toasts park back into the queue
        // when the gate closes under them. probes are
        // overridable for tests; production reads the
        // shell fullscreen probe + shell32
        // SHQueryUserNotificationState.
        private readonly List<(ToastRaiseRequest
            Request, int Count, int RemainingSecs)>
            _gated = new List<(ToastRaiseRequest,
                int, int)>();
        private DispatcherTimer? _gateTimer;
        private bool _gateWasClosed;
        internal Func<bool>? FullscreenProbeOverride;
        internal Func<int>? NotificationStateOverride;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            // subscribe in Initialize: raises that
            // arrive before Activate (boot load
            // order, swap cutover) queue here
            // instead of hitting the fallback
            _subscription = host.SubscribeToasts(this);
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            _activated = true;
            // guarded per toast: a restore/queue
            // failure names itself and the stack
            // stays up (first-install lesson)
            var restore = _restore.ToList();
            _restore.Clear();
            foreach (var (request, count, secs) in
                     restore)
            {
                try
                {
                    ShowOrGate(request, count, secs);
                }
                catch (Exception ex)
                {
                    _host.LogError(
                        "la.toasts restore route=" +
                        request.Route, ex);
                }
            }
            var queued = _queued.ToList();
            _queued.Clear();
            foreach (var request in queued)
            {
                try { ShowOrGate(request, 1, null); }
                catch (Exception ex)
                {
                    _host.LogError(
                        "la.toasts queued raise route=" +
                        request.Route, ex);
                }
            }
            _gateTimer?.Stop();
            _gateTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2),
            };
            _gateTimer.Tick += (_, _) => GateTick();
            _gateTimer.Start();
            ReportState();
            _host.Log("la.toasts active: stack=" +
                _entries.Count + " restored=" +
                restore.Count + " queued=" +
                queued.Count);
        }

        public void OnConfigChanged()
        {
            // config is read live at every raise
            // (compiled-in parity); nothing to do
        }

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.toasts generation not active");
            if (action == "toasts-dismiss-all")
            {
                var count = _entries.Count +
                    _queued.Count + _gated.Count;
                DismissRoutePrefix("");
                return count == 0
                    ? "no toasts to dismiss"
                    : "dismissed " + count +
                      " toast(s); approvals stay " +
                      "in the queue/badge";
            }
            throw new InvalidOperationException(
                "unknown la.toasts action " + action);
        }

        // ---- IToastSink ----

        public void Raise(ToastRaiseRequest request)
        {
            if (_drained) return;
            // defense in depth (oz dec 21 03:45
            // cst empty toast): the shell bridge
            // guards too, but a generation never
            // renders an empty bar.
            if (ToastText.IsEmptyToast(
                    request.Title, request.Body))
            {
                _host?.Log(
                    "toast suppressed in " +
                    "la.toasts (empty title/body): " +
                    "route=" + request.Route +
                    " kind=" + request.Kind);
                return;
            }
            if (!_activated)
            {
                _queued.Add(request);
                return;
            }
            ShowOrGate(request, 1, null);
        }

        // ---- fullscreen/dnd gate ----

        private bool GateEnabled()
        {
            var v = _host?.GetIniValue("hub",
                "toast_queue_fullscreen");
            return v == null ||
                !(v.Equals("false",
                      StringComparison
                          .OrdinalIgnoreCase) ||
                  v == "0" ||
                  v.Equals("off",
                      StringComparison
                          .OrdinalIgnoreCase));
        }

        private bool FullscreenNow() =>
            FullscreenProbeOverride?.Invoke() ??
            _host?.ForegroundIsFullscreen() ?? false;

        private int NotificationStateNow() =>
            NotificationStateOverride?.Invoke() ??
            QueryNotificationState();

        private static int QueryNotificationState()
        {
            try
            {
                return SHQueryUserNotificationState(
                    out var state) == 0 ? state : 0;
            }
            catch { return 0; }
        }

        [DllImport("shell32.dll")]
        private static extern int
            SHQueryUserNotificationState(
                out int state);

        private void ShowOrGate(
            ToastRaiseRequest request, int count,
            int? remainingSecs)
        {
            var fs = FullscreenNow();
            var quns = NotificationStateNow();
            if (ToastGate.ShouldQueue(request.Kind,
                    request.Route, fs, quns,
                    GateEnabled()))
            {
                EnqueueGated(request, count,
                    remainingSecs ?? -1);
                _host?.Log("toast queued (" +
                    ToastGate.Reason(fs, quns) +
                    "): route=" + request.Route +
                    " kind=" + request.Kind +
                    " gated=" + _gated.Count);
                ReportState();
                return;
            }
            Show(request, count, remainingSecs);
        }

        private void EnqueueGated(
            ToastRaiseRequest request, int count,
            int remainingSecs)
        {
            if (request.AggregateKey != "")
            {
                for (int i = 0; i < _gated.Count; i++)
                {
                    if (_gated[i].Request
                            .AggregateKey ==
                        request.AggregateKey)
                    {
                        _gated[i] = (request,
                            _gated[i].Count + count,
                            remainingSecs);
                        return;
                    }
                }
            }
            _gated.Add((request, count,
                remainingSecs));
        }

        // 2s poll: park visible non-urgent toasts
        // when the gate closes, flush the queue
        // when it opens. internal for tests.
        internal void GateTick()
        {
            if (_drained || !_activated) return;
            var fs = FullscreenNow();
            var quns = NotificationStateNow();
            var closed = GateEnabled() &&
                ToastGate.GateClosed(fs, quns);
            if (closed)
            {
                if (!_gateWasClosed)
                    _host?.Log("toast gate closed (" +
                        ToastGate.Reason(fs, quns) +
                        "); non-urgent toasts queue");
                _gateWasClosed = true;
                ParkVisible();
                return;
            }
            if (_gateWasClosed)
                _host?.Log("toast gate open; " +
                    "flushing " + _gated.Count +
                    " queued toast(s)");
            _gateWasClosed = false;
            if (_gated.Count == 0) return;
            var flush = _gated.ToList();
            _gated.Clear();
            foreach (var (request, count, secs) in
                     flush)
            {
                try
                {
                    ShowOrGate(request, count,
                        secs >= 0 ? secs : null);
                }
                catch (Exception ex)
                {
                    _host?.LogError(
                        "la.toasts gated flush route=" +
                        request.Route, ex);
                }
            }
            ReportState();
        }

        private void ParkVisible()
        {
            var parked = 0;
            foreach (var kv in _entries.ToList())
            {
                var entry = kv.Value;
                if (ToastGate.AlwaysShows(
                        entry.Request.Kind,
                        entry.Request.Route))
                    continue;
                _entries.Remove(kv.Key);
                _router.Remove(kv.Key);
                var remaining = entry.Window == null
                    ? -1
                    : (int)Math.Ceiling(
                        entry.Window.RemainingSecs);
                try { entry.Window?.CloseSilently(); }
                catch { /* park continues */ }
                entry.Handle?.Dispose();
                EnqueueGated(entry.Request,
                    entry.Count, remaining);
                parked++;
            }
            if (parked > 0)
            {
                _host?.Log("toast gate parked " +
                    parked + " visible toast(s); " +
                    "gated=" + _gated.Count);
                Restack();
                ReportState();
            }
        }

        public void DismissRoutePrefix(string prefix)
        {
            _gated.RemoveAll(g =>
                g.Request.Route.StartsWith(prefix,
                    StringComparison.Ordinal));
            _queued.RemoveAll(r =>
                r.Route.StartsWith(prefix,
                    StringComparison.Ordinal));
            _restore.RemoveAll(r =>
                r.Request.Route.StartsWith(prefix,
                    StringComparison.Ordinal));
            foreach (var id in
                     _router.IdsWithRoutePrefix(prefix))
                SettleEntry(id, "resolved");
            ReportState();
        }

        public void DismissAggregate(
            string aggregateKey)
        {
            _gated.RemoveAll(g =>
                g.Request.AggregateKey ==
                aggregateKey);
            _queued.RemoveAll(r =>
                r.AggregateKey == aggregateKey);
            _restore.RemoveAll(r =>
                r.Request.AggregateKey ==
                aggregateKey);
            foreach (var id in
                     _router.IdsWithAggregateKey(
                         aggregateKey))
                SettleEntry(id, "irc-opened");
            ReportState();
        }

        public void DismissClickToken(
            string clickToken)
        {
            _gated.RemoveAll(g =>
                g.Request.ClickToken == clickToken);
            _queued.RemoveAll(r =>
                r.ClickToken == clickToken);
            _restore.RemoveAll(r =>
                r.Request.ClickToken == clickToken);
            foreach (var kv in _entries.ToList())
                if (kv.Value.Request.ClickToken ==
                    clickToken)
                    SettleEntry(kv.Key, "resolved");
            ReportState();
        }

        // ---- stack ----

        private AppConfig ConfigForDurations()
        {
            var cfg = _host!.GetToastsConfig();
            return new AppConfig
            {
                ToastSecs = cfg.ToastSecs,
                ToastApprovalSecs =
                    cfg.ToastApprovalSecs,
                ToastProposalSecs =
                    cfg.ToastProposalSecs,
                ToastIrcSecs = cfg.ToastIrcSecs,
                ToastScreenshotSecs =
                    cfg.ToastScreenshotSecs,
                ToastInfoSecs = cfg.ToastInfoSecs,
                ToastErrorSecs = cfg.ToastErrorSecs,
                ToastMaxSecs = cfg.ToastMaxSecs,
                ToastStackMax = cfg.ToastStackMax,
            };
        }

        private void Show(ToastRaiseRequest request,
            int count, int? remainingSecs)
        {
            var host = _host!;
            var body = ToastText.ForToast(request.Body);
            var cfg = ConfigForDurations();
            _router.SetCap(cfg.ToastStackMax);
            var kind = ToastDurations.NormalizeKind(
                request.Kind, request.Route);
            // remaining -1 = queued, never shown:
            // resolve fresh; >= 0 = snapshot
            // remaining (0 persistent). the max
            // lifetime cap bounds restored toasts
            // too (oz dec 25 2026).
            var secs = remainingSecs is >= 0
                ? ToastDurations.Cap(
                    remainingSecs.Value,
                    cfg.ToastMaxSecs)
                : ToastDurations.Resolve(cfg, kind,
                    request.Route);
            long id;
            long[] evicted;
            if (request.AggregateKey != "")
            {
                var agg = _router.RegisterAggregate(
                    request.Route,
                    () => DispatchClick(request),
                    kind, request.AggregateKey);
                id = agg.Id;
                evicted = agg.Evicted;
                if (agg.Updated &&
                    _entries.TryGetValue(id,
                        out var existing))
                {
                    // aggregate dwelling never
                    // extends past the max lifetime
                    // cap (oz dec 25 2026)
                    var aggSecs = ToastDurations
                        .AggregateRemaining(secs,
                            cfg.ToastMaxSecs,
                            (DateTime.UtcNow -
                             existing.ShownAtUtc)
                                .TotalSeconds);
                    if (aggSecs < 0)
                    {
                        SettleEntry(id, "expired");
                        ReportState();
                        return;
                    }
                    existing.Request = request;
                    existing.Count++;
                    existing.Title = request.Title;
                    existing.Window?.UpdateContent(
                        request.Title + " · " +
                        existing.Count +
                        " notifications",
                        body, aggSecs);
                    Restack();
                    host.Log("toast aggregated: id=" +
                        id + " count=" +
                        existing.Count);
                    ReportState();
                    return;
                }
            }
            else
            {
                (id, evicted) = _router.Register(
                    request.Route,
                    () => DispatchClick(request),
                    kind);
            }
            foreach (var evictId in evicted)
                SettleEntry(evictId, "evicted");
            var entry = new Entry
            {
                Request = request,
                Title = request.Title,
                Count = count,
            };
            var title = count > 1
                ? request.Title + " · " + count +
                  " notifications"
                : request.Title;
            var window = new ToastWindow(title, body,
                secs)
            {
                ToastId = id,
            };
            entry.Window = window;
            _entries[id] = entry;
            window.Clicked += w =>
            {
                _entries.Remove(w.ToastId);
                entry.Handle?.Dispose();
                host.Log("toast clicked: id=" +
                    w.ToastId + " route=" +
                    request.Route);
                try { _router.Click(w.ToastId); }
                catch (Exception ex)
                {
                    host.LogError(
                        "toast click handler route=" +
                        request.Route, ex);
                }
                Restack();
                ReportState();
            };
            window.Settled += (w, how) =>
            {
                _entries.Remove(w.ToastId);
                entry.Handle?.Dispose();
                _router.Remove(w.ToastId);
                host.Log("toast " + how + ": id=" +
                    w.ToastId + " route=" +
                    request.Route);
                host.ToastSettled(request.Route,
                    request.ClickToken, how);
                Restack();
                ReportState();
            };
            entry.Handle = host.RegisterWindow(
                window,
                new ModuleWindowDescriptor
                {
                    Key = "toast-" + id,
                    Title = "casu-deck notification",
                    DefaultPinned = true,
                    // gate queues non-urgent kinds;
                    // urgent toasts stay visible in
                    // fullscreen by design
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            window.Show();
            Restack();
            host.Log("toast shown: id=" + id +
                " kind=" + kind + " secs=" +
                (secs == 0 ? "persistent"
                    : secs.ToString()) +
                " route=" + request.Route +
                " title=" + request.Title);
            ReportState();
        }

        private void DispatchClick(
            ToastRaiseRequest request) =>
            _host?.DispatchToastClick(request.Route,
                request.ClickToken);

        private void SettleEntry(long id, string how)
        {
            if (_entries.TryGetValue(id,
                    out var entry) &&
                entry.Window != null)
            {
                entry.Window.Settle(how);
            }
            else
            {
                _entries.Remove(id);
                _router.Remove(id);
            }
        }

        // stack from the work-area bottom-right,
        // shifted clear of the bar's live bounds
        // (core ToastPlacement; oz jan 1 2027: the
        // stack covered the bar's library button
        // and ate its hover/click). bar bounds
        // ride the config snapshot, read per
        // restack so anchor moves apply to the
        // next toast; old shells lend zero bounds
        // and the legacy corner stands.
        private void Restack()
        {
            try
            {
                var work = SystemParameters.WorkArea;
                var ids = new List<long>(
                    _entries.Keys);
                ids.Sort();
                var heights = new List<double>();
                double width = 380;
                double stackHeight = 0;
                foreach (var id in ids)
                {
                    var toast = _entries[id].Window;
                    if (toast == null)
                    {
                        heights.Add(0);
                        continue;
                    }
                    toast.UpdateLayout();
                    double height =
                        toast.ActualHeight > 0
                            ? toast.ActualHeight : 84;
                    heights.Add(height);
                    width = toast.Width;
                    stackHeight += height +
                        (stackHeight > 0 ? 8 : 0);
                }
                var cfg = _host?.GetToastsConfig();
                var bar = cfg != null && cfg.BarVisible
                    ? new RectD(cfg.BarLeft, cfg.BarTop,
                        cfg.BarWidth, cfg.BarHeight)
                    : new RectD(0, 0, 0, 0);
                var place = ToastPlacement.Place(
                    new RectD(work.Left, work.Top,
                        work.Width, work.Height),
                    bar, width, stackHeight);
                double edge = place.EdgeY;
                for (int i = 0; i < ids.Count; i++)
                {
                    var toast =
                        _entries[ids[i]].Window;
                    if (toast == null) continue;
                    double height = heights[i];
                    if (!toast.IsSwiping)
                        toast.Left = place.Left;
                    if (place.GrowUp)
                    {
                        toast.Top = edge - height;
                        edge -= height + 8;
                    }
                    else
                    {
                        toast.Top = edge;
                        edge += height + 8;
                    }
                }
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "restacking toasts", ex);
            }
        }

        internal List<string> VisibleApprovalIds()
        {
            var ids = new List<string>();
            foreach (var route in
                     _router.RoutesNewestFirst())
            {
                if (!route.StartsWith("approval:",
                        StringComparison.Ordinal))
                    continue;
                var rest = route.Substring(
                    "approval:".Length);
                var sep = rest.LastIndexOf(':');
                if (sep <= 0) continue;
                var approvalId =
                    rest.Substring(0, sep);
                var onScreen = _entries.Values.Any(
                    e => e.Request.Route == route &&
                         e.Window != null &&
                         e.Window.IsVisible);
                if (onScreen &&
                    !ids.Contains(approvalId))
                    ids.Add(approvalId);
            }
            return ids;
        }

        private void ReportState() =>
            _host?.ReportToastState(
                VisibleApprovalIds(),
                _entries.Count);

        // ---- snapshot handoff ----

        public string? CaptureSnapshot()
        {
            var toasts = new JsonArray();
            foreach (var kv in _entries.OrderBy(
                         kv => kv.Key))
            {
                var entry = kv.Value;
                var remaining = entry.Window == null
                    ? 0
                    : (int)Math.Ceiling(
                        entry.Window.RemainingSecs);
                toasts.Add(new JsonObject
                {
                    ["title"] = entry.Title,
                    ["body"] = entry.Request.Body,
                    ["route"] = entry.Request.Route,
                    ["kind"] = entry.Request.Kind,
                    ["token"] =
                        entry.Request.ClickToken,
                    ["aggregate"] =
                        entry.Request.AggregateKey,
                    ["count"] = entry.Count,
                    ["remaining"] = remaining,
                });
            }
            foreach (var request in _queued)
            {
                toasts.Add(new JsonObject
                {
                    ["title"] = request.Title,
                    ["body"] = request.Body,
                    ["route"] = request.Route,
                    ["kind"] = request.Kind,
                    ["token"] = request.ClickToken,
                    ["aggregate"] =
                        request.AggregateKey,
                    ["count"] = 1,
                    ["remaining"] = -1,
                });
            }
            foreach (var (request, count, secs) in
                     _gated)
            {
                toasts.Add(new JsonObject
                {
                    ["title"] = request.Title,
                    ["body"] = request.Body,
                    ["route"] = request.Route,
                    ["kind"] = request.Kind,
                    ["token"] = request.ClickToken,
                    ["aggregate"] =
                        request.AggregateKey,
                    ["count"] = count,
                    ["remaining"] = secs,
                });
            }
            return new JsonObject
            {
                ["v"] = 1,
                ["toasts"] = toasts,
            }.ToJsonString();
        }

        public void RestoreSnapshot(
            string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(
                    snapshotJson))
                return;
            try
            {
                var obj = JsonNode.Parse(snapshotJson)
                    as JsonObject;
                if (obj == null ||
                    (obj["v"]?.GetValue<int>() ?? 0)
                        != 1 ||
                    obj["toasts"] is not JsonArray arr)
                {
                    _host?.Log("la.toasts snapshot " +
                        "incompatible; fresh start");
                    return;
                }
                foreach (var node in arr)
                {
                    if (node is not JsonObject t)
                        continue;
                    string S(string k) =>
                        t[k]?.GetValue<string>() ?? "";
                    var remaining =
                        t["remaining"]?.GetValue<int>()
                        ?? -1;
                    _restore.Add((
                        new ToastRaiseRequest
                        {
                            Title = S("title"),
                            Body = S("body"),
                            Route = S("route"),
                            Kind = S("kind"),
                            ClickToken = S("token"),
                            AggregateKey =
                                S("aggregate"),
                        },
                        Math.Max(1,
                            t["count"]
                                ?.GetValue<int>() ?? 1),
                        remaining));
                }
                _host?.Log("la.toasts snapshot " +
                    "restored (" + _restore.Count +
                    " pending toast(s))");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.toasts snapshot restore", ex);
            }
        }

        public void Drain()
        {
            if (_drained) return;
            _drained = true;
            _gateTimer?.Stop();
            _gateTimer = null;
            // close silently, never settle: pending
            // toasts ride the snapshot, click
            // tokens stay live shell-side
            foreach (var entry in _entries.Values)
            {
                try { entry.Window?.CloseSilently(); }
                catch { /* drain continues */ }
                entry.Handle?.Dispose();
            }
            _entries.Clear();
            _subscription?.Dispose();
            _subscription = null;
        }

        public void Dispose()
        {
            Drain();
            _host = null;
        }
    }
}
