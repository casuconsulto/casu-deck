using System;
using System.Runtime.InteropServices;
using Laplaya.Core;

namespace LaplayaWpf.Services
{
    // windows appbar (SHAppBarMessage): registering the bar as an
    // appbar on a side edge reserves that strip of the monitor --
    // the shell shrinks the work area, so maximized and
    // fullscreen windows stop at the strip instead of extending
    // under/over it (oz dec 14). ABM_NEW registers, ABM_QUERYPOS
    // lets the shell adjust around the taskbar + other appbars,
    // ABM_SETPOS commits the reservation, ABM_REMOVE releases it.
    // all rects here are physical pixels; the caller converts
    // dips <-> px with the target monitor's dpi scale and moves
    // the window to the approved rect with SetWindowPos, so
    // mixed-dpi multi-monitor placement stays exact/flush.
    public sealed class AppBarService : IDisposable
    {
        private const uint ABM_NEW = 0x00000000;
        private const uint ABM_REMOVE = 0x00000001;
        private const uint ABM_QUERYPOS = 0x00000002;
        private const uint ABM_SETPOS = 0x00000003;
        private const uint ABM_ACTIVATE = 0x00000006;
        private const uint ABM_WINDOWPOSCHANGED = 0x00000009;

        public const uint ABE_LEFT = 0;
        public const uint ABE_TOP = 1;
        public const uint ABE_RIGHT = 2;
        public const uint ABE_BOTTOM = 3;

        // wparam of the callback message when the shell wants the
        // appbar to reposition (taskbar moved, another appbar
        // registered, display changed)
        public const int ABN_POSCHANGED = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct APPBARDATA
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        [DllImport("shell32.dll", SetLastError = true)]
        private static extern IntPtr SHAppBarMessage(uint dwMessage,
            ref APPBARDATA pData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint RegisterWindowMessage(string lpString);

        private readonly Log _log;
        private IntPtr _hwnd = IntPtr.Zero;
        private uint _edge;
        // last shell-approved rect + churn
        // counters (dec 21 2026 dnd/tray
        // bursts): SETPOS only on real change,
        // suppressions counted for diagnostics
        private RectD? _lastApproved;
        private int _setPosCount;
        private int _suppressedCount;

        public AppBarService(Log log)
        {
            _log = log;
            CallbackMessage = RegisterWindowMessage("laplaya-appbar");
        }

        // message id the shell posts to the bar hwnd; hook it in
        // the window proc and reposition on ABN_POSCHANGED
        public uint CallbackMessage { get; }

        public bool Registered => _hwnd != IntPtr.Zero;

        public static uint EdgeFor(string? anchor) =>
            AnchorMath.Normalize(anchor) switch
            {
                "left-center" => ABE_LEFT,
                "top-center" => ABE_TOP,
                "bottom-center" => ABE_BOTTOM,
                _ => ABE_RIGHT,
            };

        // register (if needed) + reserve the strip. proposed is
        // the desired physical-pixel rect; returns the rect the
        // shell approved, which the caller must move the window
        // to. on failure returns proposed and logs -- the bar
        // still shows, it just doesn't reserve space.
        public RectD RegisterOrUpdate(IntPtr hwnd, string? anchor,
            RectD proposed)
        {
            uint edge = EdgeFor(anchor);
            try
            {
                if (_hwnd != IntPtr.Zero && (_hwnd != hwnd || _edge != edge))
                    Unregister();
                if (_hwnd == IntPtr.Zero)
                {
                    var data = NewData(hwnd, edge, proposed);
                    var ok = SHAppBarMessage(ABM_NEW, ref data);
                    if (ok == IntPtr.Zero)
                    {
                        _log.Write("appbar ABM_NEW failed (win32 " +
                            Marshal.GetLastWin32Error() +
                            "); strip will overlay instead of reserving");
                        return proposed;
                    }
                    _hwnd = hwnd;
                    _edge = edge;
                    _log.Write("appbar registered edge=" +
                        (edge == ABE_LEFT ? "left" : "right"));
                }
                return SetPos(hwnd, edge, proposed);
            }
            catch (Exception ex)
            {
                _log.Error("appbar register/update", ex);
                return proposed;
            }
        }

        private RectD SetPos(IntPtr hwnd, uint edge, RectD proposed)
        {
            int width = Math.Max(1,
                (int)Math.Round(proposed.Width));
            var data = NewData(hwnd, edge, proposed);
            // shell adjusts rc around taskbar + other appbars
            SHAppBarMessage(ABM_QUERYPOS, ref data);
            // keep our width: QUERYPOS may have shifted the inner
            // edge to avoid another appbar on the same side
            int height = Math.Max(1,
                (int)Math.Round(proposed.Height));
            if (edge == ABE_LEFT)
                data.rc.Right = data.rc.Left + width;
            else if (edge == ABE_RIGHT)
                data.rc.Left = data.rc.Right - width;
            else if (edge == ABE_TOP)
                data.rc.Bottom = data.rc.Top + height;
            else
                data.rc.Top = data.rc.Bottom - height;
            var queried = new RectD(data.rc.Left, data.rc.Top,
                data.rc.Right - data.rc.Left,
                data.rc.Bottom - data.rc.Top);
            // churn guard (dec 21 2026): SETPOS
            // broadcasts ABN_POSCHANGED, whose
            // handler repositions into another
            // SETPOS -- commit only when the
            // approved rect actually changed, so
            // the echo dies here. a real taskbar
            // move changes the queried rect and
            // still lands.
            if (!AppbarPlacement.ShouldSetPos(
                    registered: true, _lastApproved,
                    queried))
            {
                _suppressedCount++;
                if (_suppressedCount == 1 ||
                    _suppressedCount % 20 == 0)
                    _log.Write("appbar setpos suppressed" +
                        " (approved unchanged " +
                        Fmt(queried) + ") count=" +
                        _suppressedCount +
                        " setpos=" + _setPosCount);
                return _lastApproved!.Value;
            }
            SHAppBarMessage(ABM_SETPOS, ref data);
            _setPosCount++;
            _lastApproved = queried;
            _log.Write("appbar setpos proposed=" + Fmt(proposed) +
                " approved=" + Fmt(queried) +
                " count=" + _setPosCount);
            return queried;
        }

        // release the reservation: hide, quit, kill, anchor or
        // appbar-mode change all come through here, so the work
        // area never keeps a ghost strip
        public void Unregister()
        {
            if (_hwnd == IntPtr.Zero) return;
            try
            {
                var data = NewData(_hwnd, _edge, new RectD(0, 0, 0, 0));
                SHAppBarMessage(ABM_REMOVE, ref data);
                _log.Write("appbar unregistered");
            }
            catch (Exception ex)
            {
                _log.Error("appbar unregister", ex);
            }
            finally
            {
                _hwnd = IntPtr.Zero;
                _lastApproved = null;
            }
        }

        // shell bookkeeping the docs ask appbars to forward
        public void NotifyActivate()
        {
            if (_hwnd == IntPtr.Zero) return;
            try
            {
                var data = NewData(_hwnd, _edge, new RectD(0, 0, 0, 0));
                SHAppBarMessage(ABM_ACTIVATE, ref data);
            }
            catch { }
        }

        public void NotifyWindowPosChanged()
        {
            if (_hwnd == IntPtr.Zero) return;
            try
            {
                var data = NewData(_hwnd, _edge, new RectD(0, 0, 0, 0));
                SHAppBarMessage(ABM_WINDOWPOSCHANGED, ref data);
            }
            catch { }
        }

        private APPBARDATA NewData(IntPtr hwnd, uint edge, RectD rc) =>
            new APPBARDATA
            {
                cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
                hWnd = hwnd,
                uCallbackMessage = CallbackMessage,
                uEdge = edge,
                rc = new RECT
                {
                    Left = (int)Math.Round(rc.Left),
                    Top = (int)Math.Round(rc.Top),
                    Right = (int)Math.Round(rc.Right),
                    Bottom = (int)Math.Round(rc.Bottom),
                },
                lParam = IntPtr.Zero,
            };

        private static string Fmt(RectD r) =>
            "(" + (int)r.Left + "," + (int)r.Top + " " +
            (int)r.Width + "x" + (int)r.Height + ")";

        public void Dispose() => Unregister();
    }

    // one monitor in physical pixels + its dpi scale, so anchor
    // placement can be computed monitor-locally in dips and then
    // converted to exact pixels (mixed-dpi safe)
    public readonly struct MonitorInfo
    {
        public MonitorInfo(RectD boundsPx, RectD workPx, double dpiScale)
        {
            BoundsPx = boundsPx;
            WorkPx = workPx;
            DpiScale = dpiScale <= 0 ? 1 : dpiScale;
        }
        public RectD BoundsPx { get; }  // full monitor rect, px
        public RectD WorkPx { get; }    // work area (no taskbar), px
        public double DpiScale { get; } // 1.0 = 96 dpi

        // work area in dips, relative to the monitor's top-left
        public RectD WorkDip => new RectD(
            (WorkPx.Left - BoundsPx.Left) / DpiScale,
            (WorkPx.Top - BoundsPx.Top) / DpiScale,
            WorkPx.Width / DpiScale,
            WorkPx.Height / DpiScale);

        // monitor-local dip point/size -> physical px rect
        public RectD ToPx(double leftDip, double topDip,
            double widthDip, double heightDip) => new RectD(
                BoundsPx.Left + leftDip * DpiScale,
                BoundsPx.Top + topDip * DpiScale,
                widthDip * DpiScale,
                heightDip * DpiScale);
    }

    public static class Monitors
    {
        private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
        private const int MDT_EFFECTIVE_DPI = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X, Y;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd,
            uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt,
            uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor,
            ref MONITORINFOEX lpmi);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hMonitor,
            int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd,
            out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hwnd,
            IntPtr hwndInsertAfter, int x, int y, int cx, int cy,
            uint uFlags);

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;

        // monitor the window currently sits on (nearest)
        public static MonitorInfo ForWindow(IntPtr hwnd)
        {
            if (hwnd != IntPtr.Zero)
            {
                var h = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                if (h != IntPtr.Zero) return Describe(h);
            }
            return Primary();
        }

        // monitor under a physical-pixel point (drag targeting)
        public static MonitorInfo ForPointPx(double x, double y)
        {
            var h = MonitorFromPoint(
                new POINT { X = (int)Math.Round(x), Y = (int)Math.Round(y) },
                MONITOR_DEFAULTTONEAREST);
            return h != IntPtr.Zero ? Describe(h) : Primary();
        }

        public static MonitorInfo Primary() =>
            ForPointPx(0, 0);

        // cursor position in physical px (alt-drag monitor pick)
        public static (double X, double Y) CursorPx()
        {
            return GetCursorPos(out var p) ? (p.X, p.Y) : (0, 0);
        }

        // window rect in physical px, null if no handle yet
        public static RectD? WindowRectPx(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return null;
            if (!GetWindowRect(hwnd, out var r)) return null;
            return new RectD(r.Left, r.Top,
                r.Right - r.Left, r.Bottom - r.Top);
        }

        // move+size in physical px, bypassing wpf dip coords so
        // flush edges land on the exact pixel at any dpi
        public static void MoveWindowPx(IntPtr hwnd, RectD rectPx)
        {
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, IntPtr.Zero,
                (int)Math.Round(rectPx.Left),
                (int)Math.Round(rectPx.Top),
                Math.Max(1, (int)Math.Round(rectPx.Width)),
                Math.Max(1, (int)Math.Round(rectPx.Height)),
                SWP_NOZORDER | SWP_NOACTIVATE);
        }

        private static MonitorInfo Describe(IntPtr hMonitor)
        {
            var info = new MONITORINFOEX
            {
                cbSize = Marshal.SizeOf<MONITORINFOEX>(),
                szDevice = "",
            };
            if (!GetMonitorInfo(hMonitor, ref info))
            {
                // fall back to a plain 1080p-ish primary so the bar
                // still places somewhere sane
                return new MonitorInfo(
                    new RectD(0, 0, 1920, 1080),
                    new RectD(0, 0, 1920, 1040), 1);
            }
            double scale = 1;
            try
            {
                if (GetDpiForMonitor(hMonitor, MDT_EFFECTIVE_DPI,
                        out var dpiX, out _) == 0 && dpiX > 0)
                    scale = dpiX / 96.0;
            }
            catch
            {
                // shcore missing (ancient windows): assume 96dpi
            }
            return new MonitorInfo(
                FromRect(info.rcMonitor), FromRect(info.rcWork), scale);
        }

        private static RectD FromRect(RECT r) => new RectD(
            r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }
}
