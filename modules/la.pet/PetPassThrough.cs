using System;
using System.Windows;
using System.Windows.Interop;

namespace CasuDeck.LaPet
{
    // click passthrough outside the hit shape
    // (oz dec 30 2026: "click should passthrough
    // la.pet and that still does not seem to be
    // happening").
    //
    // root cause: the body/mirror/toy windows are
    // per-pixel-alpha layered windows. alpha-0
    // pixels pass clicks, but every painted glyph
    // pixel -- cloud edge, orbit ring, sparkle --
    // is alpha>0 and ate the click even far
    // outside the hit ellipse, where the mouse
    // handlers then ignored it. the click landed
    // nowhere. [pet] click_through passed
    // everything (WS_EX_TRANSPARENT) and the
    // particle window always did; the default
    // mode only ever passed the truly empty
    // pixels.
    //
    // fix: WM_NCHITTEST answers HTTRANSPARENT
    // outside the window's hit shape, so the OS
    // routes the click to the window below
    // regardless of painted glyphs. inside the
    // shape HTCLIENT: poke/drag/menu/grab
    // unchanged. mouse capture during a drag
    // bypasses hit testing, so drags that leave
    // the shape keep working.
    public static class PetPassThrough
    {
        public const int WmNcHitTest = 0x0084;
        public const int HtTransparent = -1;
        public const int HtClient = 1;

        // inHit receives the point in window dips.
        // install before/at source init; the hook
        // attaches when the hwnd exists.
        public static void Install(Window window,
            Func<Point, bool> inHit)
        {
            void Attach()
            {
                var source = PresentationSource
                    .FromVisual(window)
                    as HwndSource;
                source?.AddHook((IntPtr hwnd,
                    int msg, IntPtr wParam,
                    IntPtr lParam,
                    ref bool handled) =>
                {
                    if (msg != WmNcHitTest)
                        return IntPtr.Zero;
                    // lParam: signed screen px
                    var sx = (short)(lParam.ToInt64()
                        & 0xFFFF);
                    var sy = (short)((lParam
                        .ToInt64() >> 16) & 0xFFFF);
                    Point p;
                    try
                    {
                        p = window.PointFromScreen(
                            new Point(sx, sy));
                    }
                    catch
                    {
                        return IntPtr.Zero;
                    }
                    handled = true;
                    // while a drag-select press is
                    // being replayed beneath the pet
                    // (PetDragForward), every pet
                    // window is transparent so the
                    // synthesized press cannot land
                    // on body/mirror/toy
                    return new IntPtr(
                        !PetDragForward.Forwarding
                            && inHit(p)
                        ? HtClient
                        : HtTransparent);
                });
            }
            if (PresentationSource.FromVisual(window)
                    is HwndSource)
                Attach();
            else
                window.SourceInitialized +=
                    (_, _) => Attach();
        }
    }
}
