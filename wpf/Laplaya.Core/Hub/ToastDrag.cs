using System;

namespace Laplaya.Core.Hub
{
    // toast drag gestures (oz dec 18 13:08 cst: "i tried
    // to drag and dismiss the notifications and it just
    // moved them all. maybe support being able to dismiss
    // notifications by dragging to the side and not moving
    // the whole notify stack").
    //
    // one gesture, decided once the pointer has moved far
    // enough to read intent, then locked for the rest of
    // the drag (correction same minute: no stack dragging
    // at all -- drag only dismisses the individual toast):
    //   swipe -- predominantly horizontal: this toast
    //     alone follows the pointer sideways and fades;
    //     release past the dismiss threshold slides it out
    //     and settles dismissed, release short of it snaps
    //     back into the stack.
    //   ignored -- vertical or diagonal: nothing moves.
    //     the stack is anchored; it never drags.
    // pure so the gesture math is testable without a
    // desktop; ToastWindow owns capture/animation.
    public enum ToastDragMode
    {
        Undecided,
        Ignored,
        Swipe,
    }

    public static class ToastDrag
    {
        // movement before a drag counts as a drag at all
        // (below this a release is still a click).
        public const double ClickSlopPx = 6;
        // movement before intent is read and the mode locks.
        public const double DecidePx = 14;
        // horizontal must dominate vertical by this factor
        // to read as a sideways dismiss; diagonals and
        // verticals are ignored.
        public const double HorizontalDominance = 1.5;
        // release distance that dismisses: the larger of a
        // fixed floor and a fraction of the toast width, so
        // a short flick doesn't kill a wide toast and a
        // deliberate shove always does.
        public const double DismissFloorPx = 90;
        public const double DismissWidthFraction = 0.25;

        public static ToastDragMode Decide(
            double dx, double dy)
        {
            if (Math.Abs(dx) < DecidePx &&
                Math.Abs(dy) < DecidePx)
                return ToastDragMode.Undecided;
            return Math.Abs(dx) >=
                    HorizontalDominance * Math.Abs(dy)
                ? ToastDragMode.Swipe
                : ToastDragMode.Ignored;
        }

        public static double DismissThresholdPx(
            double toastWidth)
        {
            return Math.Max(DismissFloorPx,
                DismissWidthFraction *
                    Math.Max(0, toastWidth));
        }

        public static bool ShouldDismiss(
            double dx, double toastWidth)
        {
            return Math.Abs(dx) >=
                DismissThresholdPx(toastWidth);
        }

        // fade as the swipe travels: fully opaque at rest,
        // near-gone by the time it has crossed its own
        // width. never fully invisible mid-drag -- the
        // toast under the pointer stays findable.
        public static double SwipeOpacity(
            double dx, double toastWidth)
        {
            var width = Math.Max(1, toastWidth);
            var t = Math.Min(1,
                Math.Abs(dx) / (width * 0.9));
            return Math.Max(0.15, 1 - 0.85 * t);
        }
    }
}
