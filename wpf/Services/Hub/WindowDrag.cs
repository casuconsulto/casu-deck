using System;
using System.Windows;
using System.Windows.Input;

namespace LaplayaWpf.Services
{
    // alt+click-drag anywhere moves the window (oz dec 14 2026:
    // every wpf window it opens, not just the bar anchors).
    // tunnelled PreviewMouseLeftButtonDown so alt-drag wins over
    // whatever control is under the cursor -- buttons, sliders,
    // list rows, the eq curve -- and the control never sees the
    // click. plain drag keeps existing behavior (header drag on
    // popups, nothing on the bar, which keeps its own alt-drag
    // anchor snap and does not use this helper).
    public static class WindowDrag
    {
        public static void Attach(Window window)
        {
            window.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0) return;
                if (e.ButtonState != MouseButtonState.Pressed) return;
                e.Handled = true;
                try
                {
                    window.DragMove(); // modal until mouse-up
                }
                catch (InvalidOperationException)
                {
                    // button released between preview and drag;
                    // nothing to move, not an error worth logging
                }
            };
        }
    }
}
