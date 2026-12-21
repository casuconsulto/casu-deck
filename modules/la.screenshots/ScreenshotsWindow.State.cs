namespace CasuDeck.LaScreenshots
{
    // search-window snapshot/restart state
    // (la.screenshots extraction dec 20 2026):
    // query + caret, selection, scroll offset.
    // geometry/pinned ride the module snapshot
    // beside this; restoring never uploads,
    // copies, or searches beyond the one
    // refresh the restored query implies.
    public sealed class ScreenshotsWindowState
    {
        public string Query { get; set; } = "";
        public int Caret { get; set; }
        public int SelectedIndex { get; set; } = -1;
        public double ScrollOffset { get; set; }
    }
}
