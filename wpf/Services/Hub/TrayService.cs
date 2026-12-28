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
    //
    // menu content is declared surfaces (contract
    // v20, surfaces slice 1): the shell hands a
    // model provider, the menu rebuilds from it on
    // every open so checked state, counts, and
    // module presence read live -- a drained
    // module's items withdraw with no shell edit.
    // the badge (count on icon + tooltip) renders
    // for whichever tray item holds the claim.
    public sealed class TrayService : IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu;
        private readonly Icon _baseIcon;
        private Icon? _badgeIcon;
        private int _badgeCount = -1;
        private string _badgeNounSingular = "";
        private string _badgeNounPlural = "";
        private readonly Log _log;
        // toasts are the la.toasts module's windows
        // (contract v14, dec 20 2026 final
        // extraction); the tray keeps icon/menu/
        // badge only. no compiled duplicate toast
        // window in the shell.

        // one menu entry as the shell resolved it
        // from the surface snapshot at open time
        public sealed class MenuEntry
        {
            public string Text { get; set; } = "";
            // null = no check mark
            public bool? Checked { get; set; }
            public bool SeparatorBefore { get; set; }
            public Action Invoke { get; set; } =
                () => { };
        }

        public TrayService(
            Func<IReadOnlyList<MenuEntry>> menuModel,
            Action toggleBar, Log log)
        {
            _log = log;
            _menu = new ContextMenuStrip
            {
                BackColor = Color.FromArgb(18, 18, 22),
                ForeColor = Color.FromArgb(232, 232, 232),
                Font = new Font("Consolas", 9.5f),
                ShowImageMargin = false,
            };
            _menu.Opening += (_, _) =>
            {
                // rebuild whole from declarations:
                // membership, order, checked state,
                // and badge text are live reads
                _menu.Items.Clear();
                IReadOnlyList<MenuEntry> entries;
                try { entries = menuModel(); }
                catch (Exception ex)
                {
                    log.Error("tray menu model", ex);
                    return;
                }
                foreach (var entry in entries)
                {
                    if (entry.SeparatorBefore &&
                        _menu.Items.Count > 0)
                        _menu.Items.Add(
                            new ToolStripSeparator());
                    var item = new ToolStripMenuItem(
                        entry.Text)
                    {
                        BackColor =
                            Color.FromArgb(18, 18, 22),
                        ForeColor =
                            Color.FromArgb(232, 232, 232),
                        CheckOnClick = false,
                        Checked = entry.Checked ?? false,
                    };
                    var invoke = entry.Invoke;
                    var text = entry.Text;
                    item.Click += (_, _) =>
                    {
                        try { invoke(); }
                        catch (Exception ex)
                        {
                            log.Error("tray menu " +
                                text, ex);
                        }
                    };
                    _menu.Items.Add(item);
                }
            };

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
                    toggleBar();
                }
                catch (Exception ex) { log.Error("tray click", ex); }
            };
            // no BalloonTipClicked handler: clickable
            // notifications are la.toasts windows.
        }

        // persistent badge for the claiming tray
        // item (oz dec 16 22:37 cst approvals
        // shape): count drawn on the tray icon
        // itself until it empties, plus tooltip.
        // count 0 / no claim clears both.
        public void SetBadge(int count,
            string nounSingular, string nounPlural)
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
                _badgeNounSingular = nounSingular;
                _badgeNounPlural = nounPlural;
                // change-only (dec 21 2026 tray
                // churn): _icon.Text set is a
                // NIM_MODIFY to explorer even when
                // identical; feed polls call this
                // far more often than count changes
                var tip = count > 0
                    ? "casu-deck · " + count + " " +
                      (count == 1
                          ? _badgeNounSingular
                          : _badgeNounPlural) +
                      " pending"
                    : "casu-deck";
                if (_icon.Text != tip) _icon.Text = tip;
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
