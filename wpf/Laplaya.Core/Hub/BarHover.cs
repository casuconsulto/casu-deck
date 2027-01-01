namespace Laplaya.Core.Hub
{
    // bar hover by cursor bounds, not window
    // MouseEnter/Leave alone (oz jan 1 2027:
    // hover darkened the bar active, but below a
    // certain button it dropped to muted/
    // transparent even with no toast up, and a
    // toast over the bar ate mouseover entirely).
    // MouseEnter only fires where hit-testing
    // reaches the bar window -- a topmost toast,
    // a transparent overlay, or a hit region
    // shorter than the visual bar all starve it.
    // the cursor's position against the bar's
    // full visual bounds is the truth the fade
    // should follow; the shell polls it and this
    // decides. edges inclusive: flush-edge bars
    // sit on the screen edge, the last pixel row
    // is still bar.
    public static class BarHover
    {
        public static bool Contains(RectD bar,
            double x, double y) =>
            bar.Width > 0 && bar.Height > 0 &&
            x >= bar.Left && x <= bar.Right &&
            y >= bar.Top && y <= bar.Bottom;
    }
}
