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
    // (la.irc extraction, dec 20 2026). one json
    // schema serves both: the host hands it across a
    // generation swap (CaptureSnapshot/
    // RestoreSnapshot), and the window persists it
    // debounced to ini [bouncer] restore.json so a
    // deck restart reopens what was open -- the job
    // the shell ui snapshot did before extraction.
    // session/token never ride it: the client reads
    // ini [bouncer] session at connect, a 401 parks
    // in memory only, and the next generation
    // retries the ini session exactly like a hub
    // reload does (named, not silent).
    public partial class IrcWindow
    {
        private bool _drained;
        private bool _forceClose;
        private bool _everShown;
        private double? _pendingScrollOffset;
        private DispatcherTimer? _restoreTimer;

        internal bool IsDrained => _drained;

        internal string CaptureSnapshotJson()
        {
            var obj = new JsonObject
            {
                ["schema"] = 1,
                ["open"] = IsVisible,
                ["pop_out"] = _popOut,
                ["selected"] = _state.SelectedId,
                ["draft"] = Composer.Text,
                ["caret"] = Composer.CaretIndex,
                ["scroll_offset"] =
                    MsgScroll.VerticalOffset,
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
            if (_popOut && IsVisible)
            {
                obj["left"] = Left;
                obj["top"] = Top;
                obj["width"] = Width;
                obj["height"] = Height;
            }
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
            RestoreSnapshotState(B("pop_out"),
                S("selected"), S("draft"));
            int caret = obj["caret"]?.GetValue<int>()
                ?? Composer.Text.Length;
            Composer.CaretIndex = Math.Max(0,
                Math.Min(caret, Composer.Text.Length));
            _stickToBottom = B("stick");
            _pendingScrollOffset = _stickToBottom
                ? null : D("scroll_offset", 0);
            if (B("pop_out") && obj["width"] != null)
            {
                Width = Math.Max(MinWidth,
                    D("width", Width));
                Height = Math.Max(MinHeight,
                    D("height", Height));
                Left = D("left", Left);
                Top = D("top", Top);
            }
            RefreshConversations();
            return B("open");
        }

        // legacy shell ui-snapshot seed (first boot
        // after extraction): shell dispatches the old
        // irc open/pop-out/selection/draft/geometry
        // once; from then on restore.json owns it.
        internal void RestoreLegacy(bool open,
            bool popOut, string selected, string draft,
            double? left, double? top, double? width,
            double? height)
        {
            RestoreSnapshotState(popOut, selected,
                draft);
            if (popOut && width != null &&
                height != null)
            {
                Width = Math.Max(MinWidth, width.Value);
                Height = Math.Max(MinHeight,
                    height.Value);
                if (left != null) Left = left.Value;
                if (top != null) Top = top.Value;
            }
            if (open && !IsVisible) ShowPanel();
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

        // generation drain: stop timers, drop the ws,
        // close ansi viewers, close (not hide) the
        // window so pin/selection/registry entries
        // release and the context can collect.
        internal void DrainWindow()
        {
            if (_drained) return;
            // persist before the flag: restart restore
            // gets the final state, swap snapshot was
            // already captured by the host
            if (Cfg.RestoreState)
                SaveIni("restore.json",
                    CaptureSnapshotJson());
            _drained = true;
            _restoreTimer?.Stop();
            _coalesceTimer?.Stop();
            _caretTimer?.Stop();
            _layoutPutTimer?.Stop();
            SlashPopup.IsOpen = false;
            _state.SetPanelVisible(false);
            AnsiViewerWindow.CloseAll();
            _client.Dispose();
            _forceClose = true;
            // never-shown window: Close() before first
            // Show may not raise Closed, leaving wpf
            // window internals (and anything keyed off
            // Closed) holding the generation -- gen 1/3
            // zombies dec 20 2026, panel closed the
            // whole time. show offscreen + transparent
            // first so the real close path runs.
            if (!_everShown)
            {
                try
                {
                    Left = -10000;
                    Top = -10000;
                    Opacity = 0;
                    Show();
                }
                catch { /* close still attempted */ }
            }
            try { Close(); }
            catch { /* already closed */ }
            // drop template/binding/namescope roots
            // into module types (conv rows) so nothing
            // in the wpf caches keeps this generation
            // alive
            ConvList.ItemsSource = null;
            ConvList.ItemTemplate = null;
            UsersList.ItemsSource = null;
            UsersList.ItemTemplate = null;
            if (Content is System.Windows.FrameworkElement
                    root)
                root.Resources.Clear();
            System.Windows.NameScope.SetNameScope(
                this, null);
            Content = null;
        }
    }
}
