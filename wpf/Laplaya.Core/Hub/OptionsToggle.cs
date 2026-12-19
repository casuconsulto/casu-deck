namespace Laplaya.Core.Hub
{
    // options window focus/toggle decision (oz dec 18 2026
    // 14:56 cst: ctrl+alt+win+p is daemon status, which
    // opens options focused on debug; pressing it again
    // killed the window and reopened it instead of
    // toggling closed -- ShowOptions recreated the window
    // for every focus request, visible or not).
    // true toggle per entry point: same focus again
    // closes, different focus refocuses the live window
    // in place (no kill/recreate), plain options toggles.
    public enum OptionsFocus { None, Auth, Fonts, Debug, Pet }

    public enum OptionsToggleAction { Show, Refocus, Close }

    public static class OptionsToggle
    {
        public static OptionsToggleAction Decide(
            bool isVisible, OptionsFocus current,
            OptionsFocus requested)
        {
            if (!isVisible) return OptionsToggleAction.Show;
            if (requested == OptionsFocus.None)
                return OptionsToggleAction.Close;
            return current == requested
                ? OptionsToggleAction.Close
                : OptionsToggleAction.Refocus;
        }
    }
}
