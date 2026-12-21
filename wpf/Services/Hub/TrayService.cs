using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Windows.Forms;

namespace LaplayaWpf.Services
{
    // tray icon via winforms NotifyIcon (no external nuget).
    // created on the ui thread; menu callbacks fire there too.
    // icon is the casu-deck circular glitch-pet embedded
    // as a resource (casu-deck.ico, oz dec 16 22:38 cst); the drawn glyph remains
    // only as a fallback if the resource goes missing.
    public sealed class TrayService : IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private readonly Func<Laplaya.Core.AppConfig> _config;
        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu;
        private ToolStripMenuItem? _approvalsItem;
        private readonly Icon _baseIcon;
        private Icon? _badgeIcon;
        private int _badgeCount = -1;
        private DateTime _lastBalloon = DateTime.MinValue;
        private readonly Log _log;
        // clickable toasts are deck-owned windows routed
        // by id (core ToastRouter), never the winforms
        // balloon: shell-rendered balloon toasts don't
        // reliably raise BalloonTipClicked (oz dec 16
        // 23:04 cst, update approval click did nothing),
        // and the old single click slot let a newer toast
        // steal an older toast's target.
        private readonly Laplaya.Core.Hub.ToastRouter
            _toastRouter = new Laplaya.Core.Hub.ToastRouter();
        private readonly Dictionary<long, ToastWindow>
            _toasts = new Dictionary<long, ToastWindow>();
        // the stack is anchored bottom-right and never
        // drags (oz dec 18 13:08 cst + correction: drag
        // only dismisses the individual toast sideways).

        public sealed class Callbacks
        {
            public Action ToggleBar { get; set; } = () => { };
            public Action Search { get; set; } = () => { };
            public Action Queue { get; set; } = () => { };
            public Action Library { get; set; } = () => { };
            public Action Pond { get; set; } = () => { };
            public Action Eq { get; set; } = () => { };
            public Action CheatSheet { get; set; } = () => { };
            public Action Options { get; set; } = () => { };
            public Action CheckUpdate { get; set; } = () => { };
            public Action Logs { get; set; } = () => { };
            public Action Audit { get; set; } = () => { };
            public Action Approvals { get; set; } = () => { };
            public Action Irc { get; set; } = () => { };
            public Action Pet { get; set; } = () => { };
            public Func<bool> IsPetOut
                { get; set; } = () => false;
            public Action Screenshots { get; set; } =
                () => { };
            public Action ScreenshotsPause { get; set; } =
                () => { };
            public Func<bool> IsScreenshotsPaused
                { get; set; } = () => false;
            public Action DaemonStart { get; set; } = () => { };
            public Action DaemonStop { get; set; } = () => { };
            public Action DaemonStatus { get; set; } = () => { };
            public Action ToggleAppbar { get; set; } = () => { };
            public Func<bool> IsAppbar { get; set; } = () => false;
            public Action Quit { get; set; } = () => { };
            public Action Kill { get; set; } = () => { };
        }

        public TrayService(Callbacks cb, Log log,
            Func<Laplaya.Core.AppConfig>? config = null)
        {
            _config = config ??
                (() => new Laplaya.Core.AppConfig());
            _log = log;
            _menu = new ContextMenuStrip
            {
                BackColor = Color.FromArgb(18, 18, 22),
                ForeColor = Color.FromArgb(232, 232, 232),
                Font = new Font("Consolas", 9.5f),
                ShowImageMargin = false,
            };
            void Add(string text, Action action)
            {
                var item = new ToolStripMenuItem(text)
                {
                    BackColor = Color.FromArgb(18, 18, 22),
                    ForeColor = Color.FromArgb(232, 232, 232),
                };
                item.Click += (_, _) =>
                {
                    try { action(); }
                    catch (Exception ex) { log.Error("tray menu " + text, ex); }
                };
                _menu.Items.Add(item);
            }
            void Separator() => _menu.Items.Add(new ToolStripSeparator());

            Add("show / hide bar", cb.ToggleBar);
            Add("search tracks", cb.Search);
            Add("queue slideout", cb.Queue);
            Add("library browser", cb.Library);
            Add("retention-pond", cb.Pond);
            Add("eq", cb.Eq);
            Add("keybinds", cb.CheatSheet);
            Add("options", cb.Options);
            Add("check for updates", cb.CheckUpdate);
            Add("logs", cb.Logs);
            _approvalsItem = new ToolStripMenuItem("approvals queue")
            {
                BackColor = Color.FromArgb(18, 18, 22),
                ForeColor = Color.FromArgb(232, 232, 232),
            };
            _approvalsItem.Click += (_, _) =>
            {
                try { cb.Approvals(); }
                catch (Exception ex)
                { log.Error("tray menu approvals", ex); }
            };
            _menu.Items.Add(_approvalsItem);
            Add("mcp audit + views", cb.Audit);
            Add("irc (la.irc)", cb.Irc);
            var petItem = new ToolStripMenuItem(
                "pet (la.pet)")
            {
                BackColor =
                    Color.FromArgb(18, 18, 22),
                ForeColor =
                    Color.FromArgb(232, 232, 232),
                CheckOnClick = false,
            };
            petItem.Click += (_, _) =>
            {
                try { cb.Pet(); }
                catch (Exception ex)
                {
                    log.Error("tray pet", ex);
                }
            };
            _menu.Items.Add(petItem);
            _menu.Opening += (_, _) =>
            {
                try
                {
                    petItem.Checked = cb.IsPetOut();
                }
                catch { }
            };
            Add("screenshots search", cb.Screenshots);
            var screenshotsPauseItem =
                new ToolStripMenuItem(
                    "pause screenshots")
                {
                    BackColor =
                        Color.FromArgb(18, 18, 22),
                    ForeColor =
                        Color.FromArgb(232, 232, 232),
                    CheckOnClick = false,
                };
            screenshotsPauseItem.Click += (_, _) =>
            {
                try { cb.ScreenshotsPause(); }
                catch (Exception ex)
                {
                    log.Error("tray screenshots pause",
                        ex);
                }
            };
            _menu.Items.Add(screenshotsPauseItem);
            _menu.Opening += (_, _) =>
            {
                try
                {
                    screenshotsPauseItem.Checked =
                        cb.IsScreenshotsPaused();
                }
                catch { }
            };
            var appbarItem = new ToolStripMenuItem(
                "appbar strip (reserve space)")
            {
                BackColor = Color.FromArgb(18, 18, 22),
                ForeColor = Color.FromArgb(232, 232, 232),
                CheckOnClick = false,
            };
            appbarItem.Click += (_, _) =>
            {
                try { cb.ToggleAppbar(); }
                catch (Exception ex) { log.Error("tray appbar", ex); }
            };
            _menu.Items.Add(appbarItem);
            _menu.Opening += (_, _) =>
            {
                try { appbarItem.Checked = cb.IsAppbar(); }
                catch { }
            };
            Separator();
            Add("daemon start", cb.DaemonStart);
            Add("daemon stop", cb.DaemonStop);
            Add("daemon status", cb.DaemonStatus);
            Separator();
            Add("quit (ui only)", cb.Quit);
            Add("kill player", cb.Kill);

            _baseIcon = LoadIcon(log);
            _icon = new NotifyIcon
            {
                Icon = _baseIcon,
                Text = "casu-deck",
                ContextMenuStrip = _menu,
                Visible = true,
            };
            // single left click toggles show/hide (oz dec
            // 18 13:45 cst); right click opens the menu
            // above. no DoubleClick handler: it would fire
            // after two single clicks and toggle a third
            // time, netting a double-click to one toggle
            // the user didn't ask for.
            _icon.MouseClick += (_, e) =>
            {
                var button = e.Button switch
                {
                    MouseButtons.Left =>
                        Laplaya.Core.Hub.TrayButton.Left,
                    MouseButtons.Right =>
                        Laplaya.Core.Hub.TrayButton.Right,
                    MouseButtons.Middle =>
                        Laplaya.Core.Hub.TrayButton.Middle,
                    _ => Laplaya.Core.Hub.TrayButton.Other,
                };
                if (!Laplaya.Core.Hub.TrayClick
                        .ShouldToggleBar(button)) return;
                try
                {
                    log.Write("tray click: toggle bar");
                    cb.ToggleBar();
                }
                catch (Exception ex) { log.Error("tray click", ex); }
            };
            // no BalloonTipClicked handler: clickable
            // notifications are ToastWindows (below); plain
            // ShowBalloon nudges carry no click target, so a
            // stale handler can never fire for them.
        }

        // persistent pending-approvals badge (oz dec 16
        // 22:37 cst): count drawn on the tray icon itself
        // until the queue empties, plus tooltip + menu.
        public void SetApprovalsCount(int count)
        {
            try
            {
                if (count != _badgeCount)
                {
                    _badgeCount = count;
                    var old = _badgeIcon;
                    _badgeIcon = count > 0
                        ? DrawBadgeIcon(_baseIcon, count)
                        : null;
                    _icon.Icon = _badgeIcon ?? _baseIcon;
                    old?.Dispose();
                }
                _icon.Text = count > 0
                    ? "casu-deck · " + count +
                      (count == 1 ? " approval" : " approvals") +
                      " pending"
                    : "casu-deck";
                if (_approvalsItem != null)
                    _approvalsItem.Text = count > 0
                        ? "approvals queue (" + count + " pending)"
                        : "approvals queue";
            }
            catch { }
        }

        // clickable toast (approvals / la.irc / screenshot
        // url): deck-owned window, own id + handler, click
        // routes to exactly this toast. route labels the
        // click path in the log (approval:<id>:queue etc).
        // no error-balloon throttle here -- callers already
        // coalesce (irc per conversation, approvals by
        // escalation stage).
        public void ShowClickableBalloon(string title,
            string text, Action onClick, string route = "",
            string kind = "")
        {
            try
            {
                // notifications are nudges, never documents
                // (oz dec 18 json-wall toast): cap/summarize
                // every toast body at this one sink.
                text = Laplaya.Core.Hub.ToastText
                    .ForToast(text);
                var cfg = _config();
                _toastRouter.SetCap(cfg.ToastStackMax);
                var toastKind = Laplaya.Core.Hub
                    .ToastDurations.NormalizeKind(kind, route);
                var secs = Laplaya.Core.Hub.ToastDurations
                    .Resolve(cfg, toastKind, route);
                // irc messages stack as one dwelling
                // toast (oz dec 17 14:36 cst); approval
                // cards dwell individually. share-image
                // toasts (title "share image", same sink)
                // stay individual.
                if (toastKind ==
                        Laplaya.Core.Hub.ToastDurations.Irc
                    && route == "irc"
                    && title.StartsWith("la.irc ",
                        StringComparison.Ordinal))
                {
                    var agg = _toastRouter
                        .RegisterAggregate(route, onClick,
                            toastKind, "irc");
                    if (agg.Updated &&
                        _toasts.TryGetValue(agg.Id,
                            out var existing))
                    {
                        existing.UpdateContent(
                            title + " · " + agg.Count +
                                " notifications",
                            text, secs);
                        RestackToasts();
                        _log.Write("toast aggregated: id=" +
                            agg.Id + " count=" + agg.Count);
                        return;
                    }
                    ShowToastWindow(agg.Id, agg.Evicted,
                        title, text, secs, route,
                        toastKind);
                    return;
                }
                var (id, evicted) = _toastRouter.Register(
                    route, onClick, toastKind);
                ShowToastWindow(id, evicted, title, text,
                    secs, route, toastKind);
            }
            catch (Exception ex)
            {
                _log.Error("showing clickable toast route=" +
                    route, ex);
            }
        }

        private void ShowToastWindow(long id,
            long[] evicted, string title, string text,
            int secs, string route, string toastKind)
        {
            try
            {
                foreach (var evictId in evicted)
                {
                    if (_toasts.TryGetValue(evictId,
                            out var old))
                    {
                        _toasts.Remove(evictId);
                        old.Settle("evicted");
                    }
                }
                var toast = new ToastWindow(title, text,
                    secs)
                {
                    ToastId = id,
                };
                toast.Clicked += w =>
                {
                    _toasts.Remove(w.ToastId);
                    _log.Write("toast clicked: id=" +
                        w.ToastId + " route=" +
                        _toastRouter.RouteOf(w.ToastId));
                    try { _toastRouter.Click(w.ToastId); }
                    catch (Exception ex)
                    {
                        _log.Error("toast click handler " +
                            "route=" + route, ex);
                    }
                    RestackToasts();
                };
                toast.Settled += (w, how) =>
                {
                    _toasts.Remove(w.ToastId);
                    _toastRouter.Remove(w.ToastId);
                    _log.Write("toast " + how + ": id=" +
                        w.ToastId + " route=" + route);
                    RestackToasts();
                };
                _toasts[id] = toast;
                toast.Show();
                RestackToasts();
                _log.Write("toast shown: id=" + id +
                    " kind=" + toastKind + " secs=" +
                    (secs == 0 ? "persistent"
                        : secs.ToString()) +
                    " route=" + route + " title=" + title);
            }
            catch (Exception ex)
            {
                _log.Error("showing clickable toast route=" +
                    route, ex);
            }
        }

        // approval ids whose toast window is on screen,
        // most recent first: a visible toast counts as
        // the approval being visible for y/n/u (oz dec 17
        // 14:08 cst). route shape approval:<id>:queue|card;
        // proposal toasts share the route but resolve to
        // non-approvals in core, so y/n never answers them.
        public int ToastCount => _toasts.Count;

        public List<string> VisibleApprovalToastIds()
        {
            var ids = new List<string>();
            foreach (var route in
                     _toastRouter.RoutesNewestFirst())
            {
                if (!route.StartsWith("approval:",
                        StringComparison.Ordinal)) continue;
                var rest = route.Substring("approval:".Length);
                var sep = rest.LastIndexOf(':');
                if (sep <= 0) continue;
                var approvalId = rest.Substring(0, sep);
                // window must actually be on screen
                var onScreen = false;
                foreach (var kv in _toasts)
                    if (kv.Value.IsVisible &&
                        _toastRouter.RouteOf(kv.Key) == route)
                    { onScreen = true; break; }
                if (onScreen && !ids.Contains(approvalId))
                    ids.Add(approvalId);
            }
            return ids;
        }

        // settle toasts by route prefix without firing
        // handlers (approval resolved/expired: its toast
        // clears, stack moves up). returns count settled.
        public int DismissToastsByRoutePrefix(
            string prefix, string how = "resolved")
        {
            var settled = 0;
            foreach (var id in _toastRouter
                         .IdsWithRoutePrefix(prefix))
            {
                if (_toasts.TryGetValue(id, out var toast))
                {
                    toast.Settle(how);
                    settled++;
                }
                else
                {
                    _toastRouter.Remove(id);
                }
            }
            if (settled > 0) RestackToasts();
            return settled;
        }

        // opening irc clears pending irc notifications
        // (oz dec 18 14:01 cst): settle the aggregate
        // message toast without firing its click handler;
        // share-image/approval toasts stay. returns count.
        public int DismissIrcNotifications()
        {
            var settled = 0;
            foreach (var id in _toastRouter
                         .IdsWithAggregateKey("irc"))
            {
                if (_toasts.TryGetValue(id, out var toast))
                {
                    toast.Settle("irc-opened");
                    settled++;
                }
                else
                {
                    _toastRouter.Remove(id);
                }
            }
            if (settled > 0)
            {
                RestackToasts();
                _log.Write("irc notifications cleared " +
                    "on open: " + settled);
            }
            return settled;
        }

        // stack upward from the work-area bottom-right:
        // work area excludes taskbar and the appbar strip,
        // so toasts never hide under either; topmost band
        // keeps them above slide-outs without focus steal.
        private void RestackToasts()
        {
            try
            {
                var work = System.Windows.SystemParameters
                    .WorkArea;
                double bottom = work.Bottom - 12;
                var ids = new List<long>(_toasts.Keys);
                ids.Sort();
                foreach (var id in ids)
                {
                    var toast = _toasts[id];
                    toast.UpdateLayout();
                    double height = toast.ActualHeight > 0
                        ? toast.ActualHeight : 84;
                    // a toast mid-swipe owns its Left;
                    // restack only keeps its row.
                    if (!toast.IsSwiping)
                        toast.Left = work.Right -
                            toast.Width - 12;
                    toast.Top = bottom - height;
                    bottom -= height + 8;
                }
            }
            catch (Exception ex)
            {
                _log.Error("restacking toasts", ex);
            }
        }

        public void ShowBalloon(string title, string text, bool error = false)
        {
            // throttled: errors surface in the bar + log first,
            // balloons are only a nudge
            if (DateTime.Now - _lastBalloon <
                TimeSpan.FromSeconds(
                    _config().BalloonThrottleSecs)) return;
            _lastBalloon = DateTime.Now;
            // plain info/error nudges are toast windows
            // too now (per-kind duration, hover pause,
            // sideways-drag dismiss); click just dismisses.
            ShowClickableBalloon(title, text,
                () => { },
                route: error ? "error" : "info",
                kind: error ? "error" : "info");
        }

        private static Icon DrawBadgeIcon(Icon baseIcon,
            int count)
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D
                    .SmoothingMode.AntiAlias;
                g.DrawIcon(baseIcon, new Rectangle(0, 0, 32, 32));
                using var bg = new SolidBrush(
                    Color.FromArgb(255, 46, 196));
                g.FillEllipse(bg, 15, 15, 17, 17);
                var text = count > 9 ? "9+" : count.ToString();
                using var font = new Font("Consolas",
                    text.Length > 1 ? 9f : 11f, FontStyle.Bold);
                using var fg = new SolidBrush(Color.White);
                var size = g.MeasureString(text, font);
                g.DrawString(text, font, fg,
                    23.5f - size.Width / 2,
                    23.5f - size.Height / 2);
            }
            var handle = bmp.GetHicon();
            try
            {
                using var fromHandle = Icon.FromHandle(handle);
                return (Icon)fromHandle.Clone();
            }
            finally { DestroyIcon(handle); }
        }

        private static Icon LoadIcon(Log log)
        {
            try
            {
                var assembly = typeof(TrayService).Assembly;
                using var stream = assembly
                    .GetManifestResourceStream(
                        Laplaya.Core.AppIdentity.IconResource)
                    ?? assembly.GetManifestResourceStream(
                        Laplaya.Core.AppIdentity.LegacyIconResource);
                if (stream != null)
                {
                    // 32px entry: crisp at tray size on hidpi,
                    // windows scales down for 16px trays
                    return new Icon(stream, 32, 32);
                }
                log.Write("tray icon resource casu-deck.ico missing; " +
                    "using drawn fallback");
            }
            catch (Exception ex)
            {
                log.Error("loading tray icon resource", ex);
            }
            return DrawFallbackIcon();
        }

        private static Icon DrawFallbackIcon()
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using var bg = new SolidBrush(Color.FromArgb(10, 10, 12));
                g.FillEllipse(bg, 1, 1, 30, 30);
                using var accent = new SolidBrush(Color.FromArgb(124, 252, 154));
                g.FillPolygon(accent, new[]
                {
                    new PointF(12, 9), new PointF(12, 23), new PointF(24, 16),
                });
                using var pink = new SolidBrush(Color.FromArgb(255, 46, 196));
                g.FillEllipse(pink, 23, 4, 6, 6);
            }
            var handle = bmp.GetHicon();
            try
            {
                using var fromHandle = Icon.FromHandle(handle);
                return (Icon)fromHandle.Clone();
            }
            finally
            {
                DestroyIcon(handle);
            }
        }

        public void Dispose()
        {
            try
            {
                foreach (var toast in
                         new List<ToastWindow>(_toasts.Values))
                    toast.Settle("disposed");
                _toasts.Clear();
                _toastRouter.Clear();
                _icon.Visible = false;
                _icon.Dispose();
                _badgeIcon?.Dispose();
                _baseIcon.Dispose();
                _menu.Dispose();
            }
            catch { }
        }
    }
}
