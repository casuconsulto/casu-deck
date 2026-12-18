namespace Laplaya.Core.Hub
{
    // tray icon click (oz dec 18 13:45 cst: "clicking
    // tray icon should toggle show and hide"). single
    // left click toggles the bar; right click stays the
    // context menu, middle/other buttons do nothing.
    // no double-click handler on top: it would fire
    // after two single clicks and toggle a third time.
    // pure so the button decision is testable without
    // a desktop; TrayService maps winforms MouseButtons.
    public enum TrayButton
    {
        Left,
        Right,
        Middle,
        Other,
    }

    public static class TrayClick
    {
        public static bool ShouldToggleBar(TrayButton button) =>
            button == TrayButton.Left;
    }
}
