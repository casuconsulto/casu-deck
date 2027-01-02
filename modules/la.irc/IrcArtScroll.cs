using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace CasuDeck.LaIrc
{
    // touchpad sideways swipe over inline ansi (oz
    // jan 2 2027): windows delivers it as
    // WM_MOUSEHWHEEL; wpf raises no event for it, so
    // the art ScrollViewer never saw the gesture.
    // one hwnd hook per inline art block, armed on
    // Loaded, removed on Unloaded (rows rebuild
    // constantly; a leaked hook would root the row
    // and double-scroll). the hook only claims the
    // message when the pointer is actually over this
    // block and it genuinely overflows sideways --
    // everywhere else the gesture keeps its stock
    // meaning. math lives in IrcWheel (pure, tested).
    public static class IrcArtScroll
    {
        public static void AttachHorizontalWheel(
            ScrollViewer artScroll)
        {
            HwndSource? source = null;
            HwndSourceHook? hook = null;

            void Detach()
            {
                if (source != null && hook != null)
                {
                    try { source.RemoveHook(hook); }
                    catch { /* source already gone */ }
                }
                source = null;
                hook = null;
            }

            artScroll.Loaded += (_, _) =>
            {
                Detach();
                var window = Window.GetWindow(artScroll);
                if (window == null) return;
                source = PresentationSource
                    .FromVisual(window) as HwndSource;
                if (source == null) return;
                hook = (IntPtr hwnd, int msg,
                    IntPtr wParam, IntPtr lParam,
                    ref bool handled) =>
                {
                    if (msg != IrcWheel.WmMouseHWheel ||
                        artScroll.ScrollableWidth <= 0)
                        return IntPtr.Zero;
                    var (x, y) = IrcWheel.HWheelPoint(
                        lParam.ToInt64());
                    Point local;
                    try
                    {
                        local = artScroll.PointFromScreen(
                            new Point(x, y));
                    }
                    catch (InvalidOperationException)
                    {
                        return IntPtr.Zero;
                    }
                    if (local.X < 0 || local.Y < 0 ||
                        local.X > artScroll.ActualWidth ||
                        local.Y > artScroll.ActualHeight)
                        return IntPtr.Zero;
                    artScroll.ScrollToHorizontalOffset(
                        IrcWheel.HorizontalOffset(
                            artScroll.HorizontalOffset,
                            artScroll.ScrollableWidth,
                            IrcWheel.HWheelDelta(
                                wParam.ToInt64()),
                            shiftWheel: false));
                    handled = true;
                    return IntPtr.Zero;
                };
                source.AddHook(hook);
            };
            artScroll.Unloaded += (_, _) => Detach();
        }
    }
}
