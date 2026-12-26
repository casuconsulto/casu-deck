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

        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu;
        private ToolStripMenuItem? _approvalsItem;
        private readonly Icon _baseIcon;
        private Icon? _badgeIcon;
        private int _badgeCount = -1;
        private readonly Log _log;
        // toasts are the la.toasts module's windows
        // (contract v14, dec 20 2026 final
        // extraction); the tray keeps icon/menu/
        // approvals badge only. no compiled
        // duplicate toast window in the shell.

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
            public Action Restart { get; set; } = () => { };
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

        public TrayService(Callbacks cb, Log log)
        {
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
            // oz dec 25 2026: half-applied update
            // (daemon files swapped, brain handoff
            // refused) says "restart casu-deck to
            // finish" -- the tray must offer that
            // restart, not just quit/kill.
            Add("restart casu-deck (finish update)",
                cb.Restart);
            Add("logs (la.logia)", cb.Logs);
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
            // notifications are la.toasts windows.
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
                // change-only (dec 21 2026 tray
                // churn): _icon.Text set is a
                // NIM_MODIFY to explorer even when
                // identical; feed polls call this
                // far more often than count changes
                var tip = count > 0
                    ? "casu-deck · " + count +
                      (count == 1 ? " approval" : " approvals") +
                      " pending"
                    : "casu-deck";
                if (_icon.Text != tip) _icon.Text = tip;
                var item = count > 0
                    ? "approvals queue (" + count + " pending)"
                    : "approvals queue";
                if (_approvalsItem != null &&
                    _approvalsItem.Text != item)
                    _approvalsItem.Text = item;
            }
            catch { }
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
