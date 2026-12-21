using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CasuDeck.LaOptions
{
    // oz dec 19 2026: options mousewheel "stops dead" in
    // places. wpf nested-scrollviewer trap: the inner pane
    // consumes the wheel even when its content fits or it
    // sits at its boundary, so the outer scroller never
    // sees it and scrolling depends on where the cursor
    // happens to rest. same class as the irc ansi viewer
    // fix (dec 16), generalized: wheel scrolls the inner
    // pane while it can move that direction; at its
    // boundary (or when it cannot scroll at all) the wheel
    // falls through to the outer scroller.
    public static class NestedWheel
    {
        // px per wheel notch at the default 3-line setting;
        // scaled by the system wheel-lines value so a
        // 1-line or page setting still reads right.
        private const double LinePx = 16;

        public static void Attach(ScrollViewer outer)
        {
            outer.PreviewMouseWheel += (_, e) =>
                OnPreviewWheel(outer, e);
        }

        // pure decision, pinned by tests: can this pane
        // still move in the wheel's direction?
        public static bool CanScroll(double offset,
            double scrollable, int delta)
        {
            if (delta == 0 || scrollable <= 0.5) return false;
            // delta > 0 = wheel up = offset decreases
            return delta > 0
                ? offset > 0.5
                : offset < scrollable - 0.5;
        }

        private static void OnPreviewWheel(
            ScrollViewer outer, MouseWheelEventArgs e)
        {
            if (e.Handled || e.Delta == 0) return;
            var mods = Keyboard.Modifiers;
            // ctrl+wheel is zoom territory, never ours.
            if ((mods & ModifierKeys.Control) != 0) return;
            bool shift = (mods & ModifierKeys.Shift) != 0;

            var inner = InnermostPane(outer, e.OriginalSource
                as DependencyObject, out bool comboOwns);
            if (comboOwns) return;
            if (inner == null) return; // outer handles natively

            if (shift)
            {
                // shift+wheel = horizontal: inner pane keeps
                // it while it can move; never turn it into
                // outer vertical scroll.
                return;
            }
            if (CanScroll(inner.VerticalOffset,
                    inner.ScrollableHeight, e.Delta))
                return; // inner scrolls, outer stays

            ScrollOuter(outer, e.Delta);
            e.Handled = true;
        }

        private static void ScrollOuter(ScrollViewer outer,
            int delta)
        {
            int lines = SystemParameters.WheelScrollLines;
            double px;
            if (lines < 0)
            {
                // page-at-a-time system setting
                px = outer.ViewportHeight * Math.Sign(delta);
            }
            else
            {
                px = delta / 120.0 * Math.Max(1, lines)
                    * LinePx;
            }
            double target = Math.Max(0, Math.Min(
                outer.ScrollableHeight,
                outer.VerticalOffset - px));
            outer.ScrollToVerticalOffset(target);
        }

        // walk from the hit element up to (not past) the
        // outer scroller; first scrollviewer met is the
        // pane the cursor is actually over. a focused or
        // open combobox owns the wheel (selection change)
        // ahead of any pane around it.
        private static ScrollViewer? InnermostPane(
            ScrollViewer outer, DependencyObject? node,
            out bool comboOwns)
        {
            comboOwns = false;
            while (node != null && !ReferenceEquals(node, outer))
            {
                if (node is ComboBox combo &&
                    (combo.IsDropDownOpen ||
                     combo.IsKeyboardFocusWithin))
                {
                    comboOwns = true;
                    return null;
                }
                if (node is ScrollViewer pane) return pane;
                node = VisualTreeHelper.GetParent(node)
                    ?? (node as FrameworkElement)?.Parent;
            }
            return null;
        }
    }
}
