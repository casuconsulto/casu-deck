using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using Laplaya.Core.Hub;

namespace CasuDeck.LaIrc
{
    // generation snapshot + restart restore + drain
    // (la.irc extraction, dec 20 2026; surface
    // extraction dec 25 2026). one json
    // schema serves both: the host hands it across a
    // generation swap (CaptureSnapshot/
    // RestoreSnapshot), and the window persists it
    // debounced to ini [bouncer] restore.json so a
    // deck restart reopens what was open -- the job
    // the shell ui snapshot did before extraction.
    // surface/session fields live here; open +
    // pop_out + window geometry are merged in by
    // the slide-out host window (IrcWindow), schema
    // unchanged. capture reads shared session place
    // (draft/caret/scroll/selection), so an overlay
    // surface's state survives a generation swap
    // exactly like the slide-out's.
    // session/token never ride it: the client reads
    // ini [bouncer] session at connect, a 401 parks
    // in memory only, and the next generation
    // retries the ini session exactly like a hub
    // reload does (named, not silent).
    public partial class IrcSurface
    {
        private bool _surfaceDrained;
        private double? _pendingScrollOffset;
        private DispatcherTimer? _restoreTimer;

        internal bool _drained =>
            _surfaceDrained || _session.Drained;
        internal bool IsDrained => _drained;

        internal string CaptureSnapshotJson()
        {
            // live composer place wins over the last
            // mirrored value (caret set without a
            // selection-change event, e.g. unfocused)
            NotePlaceChanged();
            var obj = new JsonObject
            {
                ["schema"] = 1,
                ["selected"] = _state.SelectedId,
                ["draft"] = _session.Draft,
                ["caret"] = _session.CaretIndex,
                ["selection_start"] =
                    _session.SelectionStart,
                ["selection_length"] =
                    _session.SelectionLength,
                ["scroll_offset"] =
                    _session.ScrollOffset,
                ["stick"] = _stickToBottom,
                ["users_hidden"] = _usersHidden,
                ["search_query"] = _searchQuery,
                // grouping/layout: cache json carries
                // server doc + pending offline edit +
                // rev, newer than the ini copy
                ["layout_cache"] = _layout.CacheJson(),
                ["collapsed"] = new JsonArray(
                    _collapsed.Select(c =>
                        (JsonNode)c).ToArray()),
            };
            return obj.ToJsonString();
        }

        // returns true when the snapshot said open;
        // caller (module Activate) shows the panel.
        // incompatible schema throws: host logs it
        // and the generation starts fresh, never a
        // crash loop.
        internal bool RestoreSnapshotJson(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return false;
            var obj = JsonNode.Parse(json) as JsonObject
                ?? throw new InvalidOperationException(
                    "la.irc snapshot is not a json object");
            int schema = obj["schema"]?.GetValue<int>()
                ?? 0;
            if (schema != 1)
                throw new InvalidOperationException(
                    "la.irc snapshot schema " + schema +
                    " not supported (want 1)");
            bool B(string k) =>
                obj[k]?.GetValue<bool>() ?? false;
            string S(string k) =>
                obj[k]?.GetValue<string>() ?? "";
            double D(string k, double fb) =>
                obj[k]?.GetValue<double>() ?? fb;

            var layoutCache = S("layout_cache");
            if (layoutCache != "")
            {
                _layout = IrcLayoutSync.ParseCache(
                    layoutCache);
                NoteFutureLayout();
            }
            if (obj["collapsed"] is JsonArray collapsed)
            {
                _collapsed.Clear();
                foreach (var c in collapsed)
                    if (c?.GetValue<string>() is string k
                        && k != "")
                        _collapsed.Add(k);
            }
            if (B("users_hidden") != _usersHidden)
                ToggleUsers();
            _searchQuery = S("search_query");
            RestoreSnapshotState(
                S("selected"), S("draft"));
            int caret = obj["caret"]?.GetValue<int>()
                ?? _session.Draft.Length;
            _session.CaretIndex = Math.Max(0,
                Math.Min(caret, _session.Draft.Length));
            _session.SelectionStart =
                obj["selection_start"]?.GetValue<int>()
                ?? _session.CaretIndex;
            _session.SelectionLength =
                obj["selection_length"]?.GetValue<int>()
                ?? 0;
            ApplySharedPlace();
            _stickToBottom = B("stick");
            _pendingScrollOffset = _stickToBottom
                ? null : D("scroll_offset", 0);
            RefreshConversations();
            return B("open");
        }

        // legacy shell ui-snapshot seed (first boot
        // after extraction): shell dispatches the old
        // irc open/pop-out/selection/draft/geometry
        // once; from then on restore.json owns it.
        internal void RestoreLegacySurface(
            string selected, string draft)
        {
            RestoreSnapshotState(selected, draft);
            ScheduleRestorePersist();
        }

        // debounced restart-restore persist; honours
        // [hub] restore_state like the shell snapshot
        internal void ScheduleRestorePersist()
        {
            if (_drained || !Cfg.RestoreState) return;
            _restoreTimer ??= new DispatcherTimer
            {
                Interval =
                    TimeSpan.FromMilliseconds(750),
            };
            _restoreTimer.Stop();
            _restoreTimer.Tick -= OnRestoreTimerTick;
            _restoreTimer.Tick += OnRestoreTimerTick;
            _restoreTimer.Start();
        }

        private void OnRestoreTimerTick(object? sender,
            EventArgs e)
        {
            _restoreTimer?.Stop();
            if (_drained || !Cfg.RestoreState) return;
            SaveIni("restore.json",
                CaptureSnapshotJson());
        }

        internal void ApplyPendingScroll()
        {
            if (_pendingScrollOffset == null) return;
            double offset = _pendingScrollOffset.Value;
            _pendingScrollOffset = null;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_drained)
                    MsgScroll.ScrollToVerticalOffset(
                        offset);
            }), DispatcherPriority.Loaded);
        }

        internal void ApplyConfigChanged()
        {
            if (_drained) return;
            ApplyConfigKnobs();
            ApplyTerminalComposer();
            // hub reload / options save: retry a
            // parked ini session instead of demanding
            // the passcode again (oz dec 17)
            _ = _client.RefreshAsync();
            RefreshStatus();
        }

        // surface drain: stop this surface's timers,
        // detach from the session, drop template/
        // binding/namescope roots into module types
        // (conv rows) so nothing in the wpf caches
        // keeps this generation alive. session-level
        // teardown (ws, ansi viewers) is
        // IrcSession.Drain, orchestrated by the
        // module/window so a second surface is not
        // killed by the first one's drain.
        internal void DrainSurface()
        {
            if (_surfaceDrained) return;
            _surfaceDrained = true;
            _restoreTimer?.Stop();
            _coalesceTimer?.Stop();
            _caretTimer?.Stop();
            _layoutPutTimer?.Stop();
            SlashPopup.IsOpen = false;
            _session.Detach(this);
            ConvList.ItemsSource = null;
            ConvList.ItemTemplate = null;
            UsersList.ItemsSource = null;
            UsersList.ItemTemplate = null;
            if (Content is System.Windows
                    .FrameworkElement root)
                root.Resources.Clear();
            System.Windows.NameScope.SetNameScope(
                this, null);
            Content = null;
        }
    }
}
