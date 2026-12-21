namespace CasuDeck.LaSearch
{
    // search window state handoff (swap
    // snapshot + ini [search] restore.json
    // restart restore, same shape): query +
    // caret/selection, selected hit id
    // (pl:<id> / tr:<id>), results scroll.
    // geometry/pinned ride the module
    // snapshot beside this. restoring never
    // plays or queues: the query re-filters
    // through the normal path, the selection
    // lands on the first repaint that holds
    // it, the next explicit enter acts.
    public sealed class SearchWindowState
    {
        public string Query { get; set; } = "";
        public int QueryCaret { get; set; }
        public int QuerySelStart { get; set; }
        public int QuerySelLength { get; set; }
        public string SelectedId { get; set; } =
            "";
        public double ScrollOffset { get; set; }
    }

    public sealed partial class SearchWindow
    {
        internal SearchWindowState CaptureState()
        {
            var selected = Selected;
            var scroller = FindScroller(_results);
            return new SearchWindowState
            {
                Query = _query.Text,
                QueryCaret = _query.CaretIndex,
                QuerySelStart =
                    _query.SelectionStart,
                QuerySelLength =
                    _query.SelectionLength,
                SelectedId = selected == null
                    ? "" : HitId(selected),
                ScrollOffset = scroller
                    ?.VerticalOffset ?? 0,
            };
        }

        internal void RestoreState(
            SearchWindowState state)
        {
            _restoreSelectionId =
                state.SelectedId ?? "";
            _restoreScroll = state.ScrollOffset;
            // setting the query re-filters
            // through the normal TextChanged
            // path (compiled-in parity)
            if (_query.Text != state.Query)
                _query.Text = state.Query ?? "";
            else
                ScheduleFilter(immediate: true);
            int caret = System.Math.Min(
                System.Math.Max(0,
                    state.QueryCaret),
                _query.Text.Length);
            _query.CaretIndex = caret;
            int selStart = System.Math.Min(
                System.Math.Max(0,
                    state.QuerySelStart),
                _query.Text.Length);
            int selLength = System.Math.Min(
                System.Math.Max(0,
                    state.QuerySelLength),
                _query.Text.Length - selStart);
            if (selLength > 0)
                _query.Select(selStart, selLength);
        }

        // legacy shell ui-snapshot seed: query
        // only (geometry rides the module
        // snapshot shape beside it)
        internal void RestoreQuery(string query)
        {
            if (_query.Text != query)
                _query.Text = query;
            _query.CaretIndex =
                _query.Text.Length;
        }
    }
}
