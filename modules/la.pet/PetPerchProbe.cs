using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace CasuDeck.LaPet
{
    // surface geometry probes (oz dec 20 21:47 cst).
    // privacy hard lines, same shape as the existing
    // window-rect panes and keyboard transform:
    //   geometry only -- rects, control types, edge
    //     kinds, counts, probe cost. window titles,
    //     element names and text content are never
    //     requested, so they cannot be logged,
    //     persisted, snapshotted or transmitted.
    //   uia cache request asks for BoundingRectangle
    //     + ControlType ONLY (not Name); text ranges
    //     contribute GetBoundingRectangles only
    //     (never GetText).
    //   local only: segments live in memory for the
    //     perch decision, then are dropped. nothing
    //     here writes ini, snapshot or network.
    //   uia is opt-in (surface_perching=uia), runs
    //     on a background thread with node/depth/
    //     time budgets, foreground window only, and
    //     backs off when a probe runs slow -- a
    //     hostile or huge accessibility tree costs
    //     one abandoned probe, never a frozen pet.
    public sealed class PetPerchProbeResult
    {
        public List<PetWindowRect> Windows =
            new List<PetWindowRect>();
        public List<PetEdgeSegment> UiaSegments =
            new List<PetEdgeSegment>();
        public PetRectD? Caret;
        public PetRectD? Focus;
        public IntPtr Foreground;
        public int ForegroundZ;
        public double Ms;
        public int Nodes;
        public bool Slow;
    }

    public static class PetPerchProbe
    {
        // ---- window / taskbar / caret geometry ----
        // fast user32 reads, same enumeration the jet
        // trail panes already run on the ui thread;
        // z-order is EnumWindows order (front first).
        public static PetPerchProbeResult
            ProbeWindows(IReadOnlyCollection<IntPtr>
                    exclude, double dpiScaleX,
                double dpiScaleY)
        {
            var sw = Stopwatch.StartNew();
            var result = new PetPerchProbeResult();
            var fg = GetForegroundWindow();
            result.Foreground = fg;
            var excluded = new HashSet<IntPtr>(exclude);
            var z = 0;
            try
            {
                EnumWindows((hwnd, _) =>
                {
                    if (result.Windows.Count >= 220)
                        return false;
                    if (excluded.Contains(hwnd))
                        return true;
                    if (!IsWindowVisible(hwnd) ||
                        IsIconic(hwnd))
                        return true;
                    if (DwmGetWindowAttribute(hwnd, 14,
                            out int cloaked, 4) == 0 &&
                        cloaked != 0)
                        return true;
                    if (!GetWindowRect(hwnd, out var r))
                        return true;
                    var rect = new PetRectD(
                        r.Left / dpiScaleX,
                        r.Top / dpiScaleY,
                        (r.Right - r.Left) / dpiScaleX,
                        (r.Bottom - r.Top) / dpiScaleY);
                    if (rect.W < 48 || rect.H < 24)
                        return true;
                    // class name classifies the
                    // taskbar only; it is compared and
                    // dropped, never stored or logged
                    var cls = new char[64];
                    var n = GetClassName(hwnd, cls, 64);
                    var name = n > 0
                        ? new string(cls, 0, n) : "";
                    var taskbar = name ==
                            "Shell_TrayWnd" ||
                        name == "Shell_SecondaryTrayWnd";
                    if (hwnd == fg)
                        result.ForegroundZ = z;
                    result.Windows.Add(
                        new PetWindowRect
                    {
                        Rect = rect,
                        SourceKey = hwnd.ToInt64(),
                        Z = z++,
                        Foreground = hwnd == fg,
                        Taskbar = taskbar,
                    });
                    return true;
                }, IntPtr.Zero);
            }
            catch { /* geometry is decoration; a
                       failed probe means no perch */ }
            ProbeCaret(result, dpiScaleX, dpiScaleY);
            result.Ms = sw.Elapsed.TotalMilliseconds;
            return result;
        }

        // typing caret + focused element bounds via
        // GetGUIThreadInfo: rects only, the active-
        // input avoidance input. no key observation
        // (that stays the keyboard transform's own
        // opt-in), no text.
        private static void ProbeCaret(
            PetPerchProbeResult result,
            double dpiScaleX, double dpiScaleY)
        {
            try
            {
                var fg = result.Foreground;
                if (fg == IntPtr.Zero) return;
                var tid = GetWindowThreadProcessId(fg,
                    out _);
                var info = new GuiThreadInfo
                {
                    cbSize = Marshal.SizeOf(
                        typeof(GuiThreadInfo)),
                };
                if (!GetGUIThreadInfo(tid, ref info))
                    return;
                if (info.hwndFocus != IntPtr.Zero &&
                    GetWindowRect(info.hwndFocus,
                        out var fr))
                    result.Focus = new PetRectD(
                        fr.Left / dpiScaleX,
                        fr.Top / dpiScaleY,
                        (fr.Right - fr.Left) /
                            dpiScaleX,
                        (fr.Bottom - fr.Top) /
                            dpiScaleY);
                if (info.hwndCaret != IntPtr.Zero &&
                    info.rcCaret.Right >
                        info.rcCaret.Left)
                {
                    var pt = new Point
                    {
                        X = info.rcCaret.Left,
                        Y = info.rcCaret.Top,
                    };
                    if (ClientToScreen(info.hwndCaret,
                            ref pt))
                        result.Caret = new PetRectD(
                            pt.X / dpiScaleX,
                            pt.Y / dpiScaleY,
                            Math.Max(2, (info.rcCaret
                                .Right - info.rcCaret
                                .Left) / dpiScaleX),
                            Math.Max(8, (info.rcCaret
                                .Bottom - info.rcCaret
                                .Top) / dpiScaleY));
                }
            }
            catch { /* no caret geometry = scorer
                       falls back to focus/cursor */ }
        }

        // ---- uia geometry (opt-in) ----
        // foreground window only, content-view walk,
        // hard budgets. synchronous by design: the
        // caller runs it on a background thread and
        // abandons it past the wait budget; the
        // deadline checks here bound the cooperative
        // case, the caller's backoff bounds the rest.
        public const int UiaNodeBudget = 700;
        public const int UiaDepthBudget = 16;
        public const int UiaDeadlineMs = 140;
        public const int UiaTextProbeBudget = 24;
        public const int UiaRangeBudget = 48;

        public static PetPerchProbeResult ProbeUia(
            IntPtr foreground, int foregroundZ,
            double dpiScaleX, double dpiScaleY)
        {
            var sw = Stopwatch.StartNew();
            var result = new PetPerchProbeResult
            {
                Foreground = foreground,
                ForegroundZ = foregroundZ,
            };
            if (foreground == IntPtr.Zero)
                return result;
            try
            {
                var root = AutomationElement
                    .FromHandle(foreground);
                if (root == null) return result;
                var rootRect = ToDips(
                    root.Current.BoundingRectangle,
                    dpiScaleX, dpiScaleY);
                var cache = new CacheRequest();
                cache.Add(AutomationElement
                    .BoundingRectangleProperty);
                cache.Add(AutomationElement
                    .ControlTypeProperty);
                cache.TreeScope = TreeScope.Element;
                var walker = TreeWalker
                    .ContentViewWalker;
                var seen = new HashSet<string>();
                var textProbes = 0;
                using (cache.Activate())
                {
                    // iterative dfs with explicit
                    // depth; children pushed reversed
                    // so order stays document order
                    var stack = new Stack<
                        (AutomationElement El, int D)>();
                    PushChildren(walker, root, 0, stack);
                    while (stack.Count > 0 &&
                        result.Nodes < UiaNodeBudget)
                    {
                        if ((result.Nodes & 31) == 0 &&
                            sw.ElapsedMilliseconds >
                                UiaDeadlineMs)
                            break;
                        var (el, depth) = stack.Pop();
                        result.Nodes++;
                        try
                        {
                            var type = (ControlType)el
                                .GetCachedPropertyValue(
                                    AutomationElement
                                        .ControlTypeProperty);
                            var rect = ToDips(
                                (System.Windows.Rect)el
                                    .GetCachedPropertyValue(
                                        AutomationElement
                                            .BoundingRectangleProperty),
                                dpiScaleX, dpiScaleY);
                            if (Interesting(type) &&
                                Usable(rect, rootRect))
                            {
                                var key = RectKey(rect,
                                    type);
                                if (seen.Add(key))
                                    AddSegments(result,
                                        el, type, rect,
                                        foregroundZ,
                                        dpiScaleX,
                                        dpiScaleY,
                                        ref textProbes);
                            }
                        }
                        catch { /* one bad element
                                   never sinks the
                                   probe */ }
                        if (depth < UiaDepthBudget)
                            PushChildren(walker, el,
                                depth, stack);
                    }
                }
            }
            catch { /* uia unavailable / app refused:
                       window edges still perch */ }
            result.Ms = sw.Elapsed.TotalMilliseconds;
            result.Slow = result.Ms > 180;
            return result;
        }

        private static void PushChildren(
            TreeWalker walker, AutomationElement parent,
            int depth,
            Stack<(AutomationElement, int)> stack)
        {
            try
            {
                var kids = new List<AutomationElement>();
                var child = walker.GetFirstChild(parent);
                var guard = 0;
                while (child != null && guard++ < 400)
                {
                    kids.Add(child);
                    child = walker.GetNextSibling(child);
                }
                for (var i = kids.Count - 1; i >= 0; i--)
                    stack.Push((kids[i], depth + 1));
            }
            catch { /* subtree refused; siblings in
                       the stack still walk */ }
        }

        private static bool Interesting(
            ControlType type) =>
            type == ControlType.Text ||
            type == ControlType.Edit ||
            type == ControlType.Document ||
            type == ControlType.Image ||
            type == ControlType.Button ||
            type == ControlType.Hyperlink ||
            type == ControlType.ListItem ||
            type == ControlType.TreeItem ||
            type == ControlType.DataItem ||
            type == ControlType.HeaderItem ||
            type == ControlType.TabItem ||
            type == ControlType.MenuItem ||
            type == ControlType.Group ||
            type == ControlType.Pane ||
            type == ControlType.Custom;

        private static bool Usable(PetRectD rect,
            PetRectD root)
        {
            if (rect.W < 48 || rect.H < 8 ||
                rect.H > 900)
                return false;
            // the window itself / full-bleed root
            // panes are window edges, already covered
            if (!root.IsEmpty &&
                rect.W >= root.W * 0.98 &&
                rect.H >= root.H * 0.90)
                return false;
            // must intersect the foreground window
            return root.IsEmpty ||
                rect.Intersects(root.Inflate(4));
        }

        private static string RectKey(PetRectD r,
            ControlType type) =>
            type.ProgrammaticName + ":" +
            (int)Math.Round(r.X) + "," +
            (int)Math.Round(r.Y) + "," +
            (int)Math.Round(r.W) + "," +
            (int)Math.Round(r.H);

        private static long SourceKeyFor(
            AutomationElement el, PetRectD rect)
        {
            try
            {
                var id = el.GetRuntimeId();
                if (id != null && id.Length > 0)
                {
                    unchecked
                    {
                        long h = 1469598103934665603L;
                        foreach (var v in id)
                            h = (h ^ v) *
                                1099511628211L;
                        return h;
                    }
                }
            }
            catch { /* fall through to rect hash */ }
            unchecked
            {
                return ((long)(int)rect.X * 73856093) ^
                    ((long)(int)rect.Y * 19349663) ^
                    ((long)(int)rect.W * 83492791);
            }
        }

        private static void AddSegments(
            PetPerchProbeResult result,
            AutomationElement el, ControlType type,
            PetRectD rect, int z, double dpiScaleX,
            double dpiScaleY, ref int textProbes)
        {
            var source = SourceKeyFor(el, rect);
            void Seg(double y, PetEdgeKind kind,
                double x1, double x2)
            {
                if (x2 - x1 < 40) return;
                result.UiaSegments.Add(
                    new PetEdgeSegment
                {
                    X1 = x1, X2 = x2, Y = y,
                    Kind = kind,
                    SourceKey = source,
                    Z = z,
                    Foreground = true,
                });
            }
            var isText = type == ControlType.Text ||
                type == ControlType.Edit ||
                type == ControlType.Document;
            if (isText &&
                textProbes < UiaTextProbeBudget &&
                TryTextLines(el, dpiScaleX, dpiScaleY,
                    out var lines, out var caret))
            {
                textProbes++;
                // selection/caret geometry only; the
                // range text is never requested
                if (caret != null && result.Caret == null)
                    result.Caret = caret;
                foreach (var line in lines)
                    Seg(line.Bottom,
                        PetEdgeKind.UiaTextLine,
                        line.X, line.Right);
                if (lines.Count > 0) return;
            }
            if (type == ControlType.Image)
            {
                Seg(rect.Y, PetEdgeKind.UiaImageTop,
                    rect.X, rect.Right);
                Seg(rect.Bottom,
                    PetEdgeKind.UiaImageBottom,
                    rect.X, rect.Right);
            }
            else if (isText)
            {
                Seg(rect.Bottom,
                    PetEdgeKind.UiaTextLine,
                    rect.X, rect.Right);
            }
            else
            {
                // bubble/card shape: bottom edge is
                // the perch, top edge the ledge
                Seg(rect.Bottom,
                    PetEdgeKind.UiaElementBottom,
                    rect.X, rect.Right);
                Seg(rect.Y, PetEdgeKind.UiaElementTop,
                    rect.X, rect.Right);
            }
        }

        // text line rects from visible ranges:
        // GetBoundingRectangles only. a range's
        // rects are its line boxes; the bottom of
        // each is the line the cat sits on.
        private static bool TryTextLines(
            AutomationElement el, double dpiScaleX,
            double dpiScaleY,
            out List<PetRectD> lines,
            out PetRectD? caret)
        {
            lines = new List<PetRectD>();
            caret = null;
            try
            {
                if (!el.TryGetCurrentPattern(
                        TextPattern.Pattern,
                        out var patternObj) ||
                    patternObj is not TextPattern tp)
                    return false;
                try
                {
                    var sel = tp.GetSelection();
                    if (sel != null && sel.Length > 0)
                    {
                        var rects = sel[0]
                            .GetBoundingRectangles();
                        if (rects != null &&
                            rects.Length > 0)
                            caret = ToDips(rects[0],
                                dpiScaleX, dpiScaleY)
                                .Inflate(2);
                    }
                }
                catch { /* selection geometry is
                           best-effort avoidance */ }
                var ranges = tp.GetVisibleRanges();
                if (ranges == null) return true;
                var taken = 0;
                foreach (var range in ranges)
                {
                    if (taken >= UiaRangeBudget) break;
                    System.Windows.Rect[] rects;
                    try
                    {
                        rects = range
                            .GetBoundingRectangles();
                    }
                    catch { continue; }
                    if (rects == null) continue;
                    foreach (var r in rects)
                    {
                        if (taken >= UiaRangeBudget)
                            break;
                        var dips = ToDips(r,
                            dpiScaleX, dpiScaleY);
                        if (dips.W < 40 ||
                            dips.H < 6 || dips.H > 80)
                            continue;
                        lines.Add(dips);
                        taken++;
                    }
                }
                return true;
            }
            catch { return false; }
        }

        private static PetRectD ToDips(
            System.Windows.Rect r, double sx, double sy)
        {
            if (r.IsEmpty ||
                double.IsInfinity(r.X) ||
                double.IsInfinity(r.Y))
                return new PetRectD(0, 0, 0, 0);
            return new PetRectD(r.X / sx, r.Y / sy,
                r.Width / sx, r.Height / sy);
        }

        // ---- user32 ----
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X, Y;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThreadInfo
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public NativeRect rcCaret;
        }
        private delegate bool EnumWindowsProc(
            IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(
            EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(
            IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(
            IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(
            IntPtr hWnd, out NativeRect rect);
        [DllImport("user32.dll")]
        private static extern IntPtr
            GetForegroundWindow();
        [DllImport("user32.dll", CharSet =
            CharSet.Unicode)]
        private static extern int GetClassName(
            IntPtr hWnd, char[] className, int maxCount);
        [DllImport("user32.dll")]
        private static extern int
            GetWindowThreadProcessId(IntPtr hWnd,
                out int processId);
        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(
            int threadId, ref GuiThreadInfo info);
        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(
            IntPtr hWnd, ref Point point);
        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(
            IntPtr hWnd, int attr, out int value,
            int size);
    }
}
