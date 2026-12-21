using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Laplaya.Core;

namespace LaplayaWpf
{
    // queue slideout (oz dec 14 2026: "queue viewer slides out
    // as part of player bar (attached panel expands from
    // bar/strip, animate) not separate window. playlists
    // inside library viewer"). the panel lives in the bar
    // window: horizontal bar grows a panel above/below
    // (toward screen center), vertical strip grows one
    // inward; appbar reservation stays strip-sized, the panel
    // overlays inward and closing restores the strip exactly.
    // queue state rides the bar's gated status poll -- no
    // second poller, no status-file reads.
    //
    // oz dec 14 video/screenshot regression: after the queue
    // slid back in, the strip came back the wrong width with
    // shuffle/repeat/find/lib/list clipped at the edge. cause:
    // RootGrid kept its two slideout columns (star panel +
    // auto bar) after close, so the bar sized to its content
    // desired width instead of the strip width and overflowed
    // the window. fixes here: panel/bar columns are fixed
    // pixel sizes (content never reflows or squeezes during
    // the animation, the window edge reveals/clips the panel
    // side only), close resets RootGrid to a single cell, and
    // PositionAtAnchor re-registers the appbar at the exact
    // configured strip_width. geometry math + tests live in
    // Laplaya.Core QueueSlideout.
    public partial class MainWindow
    {
        private bool _queueOpen;
        private double _queuePanelSize; // width (vertical) / height
        private bool _queueAnimating;
        private string _queueRowsSignature = "";
        private List<QueueRow> _queueRows = new List<QueueRow>();
        private string _queueLastMessage = "";
        private StatusSnapshot? _queueStatus;

        public sealed class QueueRow : INotifyPropertyChanged
        {
            public int Index { get; set; }
            public string TrackId { get; set; } = "";
            public string Number { get; set; } = "";
            public string Title { get; set; } = "";
            public string Artist { get; set; } = "";
            // title is the primary line, artist secondary under
            // it (never a right-hand column that can squeeze
            // the title to nothing -- oz dec 14 rows showed
            // only "— ozmos" repeated)
            public string ArtistText => Artist;
            // per-track runtime (oz dec 21 2026): catalog
            // duration_ms via the status queue entry;
            // unknown renders --:--, never 0:00 (real 0
            // stays 0:00). formatting shared with the
            // now-playing readout (TrackDuration).
            public double? DurationMs { get; set; }
            public string DurationText =>
                Laplaya.Core.Player.TrackDuration
                    .FormatMs(DurationMs);
            public string ToolTipText =>
                (Artist == "" ? Title : Title + " — " + Artist)
                + " · " + DurationText;
            private string _marker = "";
            public string Marker
            {
                get => _marker;
                set
                {
                    if (_marker == value) return;
                    _marker = value;
                    PropertyChanged?.Invoke(this,
                        new PropertyChangedEventArgs(nameof(Marker)));
                }
            }
            public event PropertyChangedEventHandler? PropertyChanged;
        }

        public bool QueuePanelOpen => _queueOpen;

        // host verb: toggle the slideout (list button, menu,
        // ctrl+alt+win+q / ctrl+win+kp8, tray)
        public void ShowQueue()
        {
            if (!IsVisible) ShowBar();
            bool opening = !_queueOpen;
            ToggleQueuePanel(opening);
            if (opening)
            {
                // layering (oz dec 16 21:24 cst): queue is a
                // panel inside this bar window, and opening
                // it never raised/activated the bar -- with
                // the la.irc slide-out up (topmost, last
                // activated) the queue opened hidden behind
                // it. opening brings the bar to the front of
                // its band and focuses the filter box.
                Services.TransientFocus.Ensure(this,
                    QueueFilterBox,
                    m => _services.Log.Write(m), "queue",
                    preserveCaret: true);
            }
        }

        // esc with a non-empty filter clears the filter
        // first; esc again (or empty filter) closes. called
        // from the window PreviewKeyDown, which tunnels
        // before the textbox sees the key.
        public bool QueueEscapeClearsFilter()
        {
            if (!_queueOpen ||
                !QueueFilter.IsFiltering(QueueFilterBox.Text))
                return false;
            QueueFilterBox.Clear();
            return true;
        }

        public void ToggleQueuePanel(bool open)
        {
            if (_queueAnimating || open == _queueOpen) return;
            bool vertical = AnchorMath.IsVertical(_anchor);
            bool panelAfter = QueueSlideout.PanelAfter(_anchor);
            double stripWidth = AnchorMath.ClampStripWidth(
                _services.Config.StripWidth);
            // work area in window (dip) coords for the clamp
            var mon = TargetMonitor();
            var work = new RectD(
                mon.WorkPx.Left / mon.DpiScale,
                mon.WorkPx.Top / mon.DpiScale,
                mon.WorkPx.Width / mon.DpiScale,
                mon.WorkPx.Height / mon.DpiScale);

            double fromW = Width, fromH = Height;
            double fromL = Left, fromT = Top;
            double toW = fromW, toH = fromH, toL = fromL, toT = fromT;
            if (open)
            {
                // fixed readable panel size regardless of strip
                // width, shrunk only by the room actually
                // available inward from the flush edge
                double room = vertical
                    ? (panelAfter
                        ? work.Right - (fromL + fromW)
                        : fromL - work.Left)
                    : (panelAfter
                        ? work.Bottom - (fromT + fromH)
                        : fromT - work.Top);
                double panel = vertical
                    ? QueueSlideout.PanelWidthFor(work.Width,
                        stripWidth)
                    : QueueSlideout.PanelHeightFor(work.Height,
                        fromH);
                _queuePanelSize = Math.Max(0,
                    Math.Min(panel, room));
                if (vertical)
                {
                    toW = fromW + _queuePanelSize;
                    if (!panelAfter) toL = fromL - _queuePanelSize;
                }
                else
                {
                    toH = fromH + _queuePanelSize;
                    if (!panelAfter) toT = fromT - _queuePanelSize;
                }
            }
            else if (vertical)
            {
                // animate back to the exact configured strip
                // width; PositionAtAnchor then re-registers
                // the appbar reservation at that same width
                toW = stripWidth;
                if (!panelAfter) toL = fromL + (fromW - toW);
            }
            else
            {
                toH = AnchorMath.HorizontalHeight;
                if (!panelAfter) toT = fromT + (fromH - toH);
            }

            _queueOpen = open;
            // bar column at its actual current width opening
            // (appbar-approved px may differ a hair from the
            // dip strip_width), exact strip_width closing
            LayoutQueuePanel(vertical, panelAfter,
                vertical ? (open ? fromW : stripWidth) : fromW,
                vertical ? fromH : AnchorMath.HorizontalHeight);
            if (open)
            {
                QueuePanel.Visibility = Visibility.Visible;
                if (_status != null) UpdateQueuePanel(_status);
            }
            _queueAnimating = true;
            var dur = new Duration(TimeSpan.FromMilliseconds(190));
            var ease = new QuadraticEase
            {
                EasingMode = EasingMode.EaseOut,
            };
            void Anim(DependencyProperty prop, double from, double to)
            {
                var a = new DoubleAnimation(from, to, dur)
                {
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.Stop,
                };
                BeginAnimation(prop, a);
            }
            Anim(WidthProperty, fromW, toW);
            Anim(HeightProperty, fromH, toH);
            Anim(LeftProperty, fromL, toL);
            Anim(TopProperty, fromT, toT);
            var fade = new DoubleAnimation(
                open ? 0 : 1, open ? 1 : 0, dur)
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.Stop,
            };
            fade.Completed += (_, _) =>
            {
                _queueAnimating = false;
                if (open)
                {
                    Width = toW; Height = toH;
                    Left = toL; Top = toT;
                    QueuePanel.Opacity = 1;
                }
                else
                {
                    // single-cell grid first, then exact
                    // flush/strip + appbar restore: the strip
                    // must come back at configured strip_width
                    // with nothing clipped (oz dec 14)
                    ResetQueueLayout();
                    PositionAtAnchor(_anchor);
                }
            };
            QueuePanel.BeginAnimation(OpacityProperty, fade);
        }

        // instant close for anchor/hide/display changes: the
        // panel must never distort flush placement math.
        private void CloseQueuePanelInstant()
        {
            bool wasOpen = _queueOpen ||
                QueuePanel.Visibility == Visibility.Visible;
            _queueOpen = false;
            _queueAnimating = false;
            BeginAnimation(WidthProperty, null);
            BeginAnimation(HeightProperty, null);
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            QueuePanel.BeginAnimation(OpacityProperty, null);
            if (wasOpen) ResetQueueLayout();
        }

        // back to the plain bar: one star cell, no fixed
        // sizes, panel collapsed. without this the slideout's
        // star/auto columns linger and the bar sizes to its
        // content instead of the strip width (the dec 14
        // clipped-controls regression).
        private void ResetQueueLayout()
        {
            QueuePanel.Opacity = 0;
            QueuePanel.Visibility = Visibility.Collapsed;
            QueuePanel.Width = double.NaN;
            QueuePanel.Height = double.NaN;
            BarGrid.Width = double.NaN;
            BarGrid.Height = double.NaN;
            RootGrid.Width = double.NaN;
            RootGrid.Height = double.NaN;
            RootGrid.HorizontalAlignment =
                HorizontalAlignment.Stretch;
            RootGrid.VerticalAlignment =
                VerticalAlignment.Stretch;
            RootGrid.RowDefinitions.Clear();
            RootGrid.ColumnDefinitions.Clear();
            RootGrid.RowDefinitions.Add(new RowDefinition
            {
                Height = new GridLength(1, GridUnitType.Star),
            });
            RootGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star),
            });
            Grid.SetRow(BarGrid, 0);
            Grid.SetColumn(BarGrid, 0);
            Grid.SetRow(QueuePanel, 0);
            Grid.SetColumn(QueuePanel, 0);
            _queuePanelSize = 0;
        }

        // fixed pixel columns/rows for bar + panel, and the
        // root grid pinned to the flush edge: during the
        // animation the window is smaller than the content
        // and clips only the panel side, so neither the strip
        // controls nor the queue rows reflow, squeeze, or
        // overlap mid-slide.
        private void LayoutQueuePanel(bool vertical,
            bool panelAfter, double barWidth, double barHeight)
        {
            RootGrid.RowDefinitions.Clear();
            RootGrid.ColumnDefinitions.Clear();
            if (vertical)
            {
                double panel = _queuePanelSize;
                RootGrid.Width = barWidth + panel;
                RootGrid.Height = double.NaN;
                RootGrid.HorizontalAlignment = panelAfter
                    ? HorizontalAlignment.Left
                    : HorizontalAlignment.Right;
                RootGrid.VerticalAlignment =
                    VerticalAlignment.Stretch;
                RootGrid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(panelAfter
                        ? barWidth : panel),
                });
                RootGrid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(panelAfter
                        ? panel : barWidth),
                });
                RootGrid.RowDefinitions.Add(new RowDefinition
                {
                    Height = new GridLength(1, GridUnitType.Star),
                });
                Grid.SetColumn(BarGrid, panelAfter ? 0 : 1);
                Grid.SetColumn(QueuePanel, panelAfter ? 1 : 0);
                Grid.SetRow(BarGrid, 0);
                Grid.SetRow(QueuePanel, 0);
                BarGrid.Width = barWidth;
                BarGrid.Height = double.NaN;
                QueuePanel.Width = panel;
                QueuePanel.Height = double.NaN;
                QueuePanel.BorderThickness = panelAfter
                    ? new Thickness(1, 0, 0, 0)
                    : new Thickness(0, 0, 1, 0);
            }
            else
            {
                double panel = _queuePanelSize;
                RootGrid.Height = barHeight + panel;
                RootGrid.Width = double.NaN;
                RootGrid.VerticalAlignment = panelAfter
                    ? VerticalAlignment.Top
                    : VerticalAlignment.Bottom;
                RootGrid.HorizontalAlignment =
                    HorizontalAlignment.Stretch;
                RootGrid.RowDefinitions.Add(new RowDefinition
                {
                    Height = new GridLength(panelAfter
                        ? barHeight : panel),
                });
                RootGrid.RowDefinitions.Add(new RowDefinition
                {
                    Height = new GridLength(panelAfter
                        ? panel : barHeight),
                });
                RootGrid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                });
                Grid.SetRow(BarGrid, panelAfter ? 0 : 1);
                Grid.SetRow(QueuePanel, panelAfter ? 1 : 0);
                Grid.SetColumn(BarGrid, 0);
                Grid.SetColumn(QueuePanel, 0);
                BarGrid.Width = double.NaN;
                BarGrid.Height = barHeight;
                QueuePanel.Width = double.NaN;
                QueuePanel.Height = panel;
                QueuePanel.BorderThickness = panelAfter
                    ? new Thickness(0, 1, 0, 0)
                    : new Thickness(0, 0, 0, 1);
            }
        }

        // fed by the bar's gated status poll (ApplyStatus):
        // rows rebuild only on contents signature change,
        // markers/scroll/selection survive track changes.
        private void UpdateQueuePanel(StatusSnapshot status)
        {
            if (!_queueOpen) return;
            _queueStatus = status;
            QueueTitleText.Text = status.QueueName == ""
                ? "queue" : "queue · " + status.QueueName;
            UpdateQueueCountText(status);
            if (status.Message != "" &&
                status.Message != _queueLastMessage)
            {
                _queueLastMessage = status.Message;
                QueueStatusText.Text = status.Message;
            }
            var sig = QueueGate.RowsSignature(status);
            if (sig == _queueRowsSignature &&
                _queueRows.Count == status.Queue.Count)
            {
                UpdateQueueMarkers(status);
                UpdateQueueCountText(status);
                return;
            }
            _queueRowsSignature = sig;
            int selected = (QueueList.SelectedItem as QueueRow)
                ?.Index ?? -1;
            var scroller = FindQueueScroller();
            double offset = scroller?.VerticalOffset ?? 0;
            var rows = new List<QueueRow>();
            for (int i = 0; i < status.Queue.Count; i++)
            {
                var q = status.Queue[i];
                rows.Add(new QueueRow
                {
                    Index = i,
                    Number = (i + 1).ToString(),
                    Title = q.Title,
                    Artist = q.Artist,
                    TrackId = q.Id,
                    DurationMs = q.DurationMs,
                });
            }
            _queueRows = rows;
            UpdateQueueMarkers(status);
            ApplyQueueFilter(selected >= 0
                ? selected : status.Index);
            if (scroller != null && offset > 0)
            {
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    var sv = FindQueueScroller();
                    if (sv != null)
                        sv.ScrollToVerticalOffset(Math.Min(
                            offset, sv.ScrollableHeight));
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            if (status.QueueTotal == 0 && status.Message == "")
                QueueStatusText.Text =
                    "queue empty -- find tracks, or playlists…";
        }

        private void UpdateQueueMarkers(StatusSnapshot status)
        {
            for (int i = 0; i < _queueRows.Count; i++)
                _queueRows[i].Marker = i == status.Index
                    ? (status.IsPlaying ? "▶" : "⏸") : "";
        }

        private ScrollViewer? FindQueueScroller()
        {
            ScrollViewer? Walk(DependencyObject root)
            {
                for (int i = 0;
                     i < VisualTreeHelper.GetChildrenCount(root); i++)
                {
                    var child = VisualTreeHelper.GetChild(root, i);
                    if (child is ScrollViewer sv) return sv;
                    var found = Walk(child);
                    if (found != null) return found;
                }
                return null;
            }
            return Walk(QueueList);
        }

        private QueueRow? SelectedQueueRow =>
            QueueList.SelectedItem as QueueRow;

        // right-click cast (oz dec 18 13:43 cst):
        // routes through the la.cast generation,
        // direct daemon verb fallback when the
        // module is down (queue cast survives)
        private async void QueueCastBtn_Click(
            object sender, RoutedEventArgs e)
        {
            var row = SelectedQueueRow;
            if (row == null || row.TrackId == "") return;
            await QueueGuard(async () =>
            {
                var routed =
                    await RouteCastToModuleAsync(
                        "cast-send-track", row.TrackId);
                if (routed != null)
                {
                    QueueStatusText.Text =
                        routed != "" ? routed
                        : "casting " + row.Title +
                          " to tv";
                    if (routed != "")
                        ShowError(routed);
                    return;
                }
                await QueueSendAsync(
                    "cast-send",
                    Protocol.CastSendArgs(row.TrackId),
                    "casting " + row.Title +
                    " to tv");
            });
        }

        private async Task QueueSendAsync(string cmd,
            System.Text.Json.Nodes.JsonObject args, string okText)
        {
            var error = await _services.SendAsync(cmd, args);
            QueueStatusText.Text = error != "" ? error : okText;
            if (error != "") ShowError(error);
        }

        private async Task QueueGuard(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                _services.Log.Error("queue panel", ex);
                QueueStatusText.Text = ex.Message;
            }
        }

        private void UpdateQueueCountText(
            StatusSnapshot status)
        {
            if (QueueFilter.IsFiltering(QueueFilterBox.Text))
            {
                int shown = QueueFilter.MatchingIndices(
                    _queueRows.ConvertAll(r =>
                        (r.Title, r.Artist)),
                    QueueFilterBox.Text).Count;
                QueueCountText.Text = shown + " of " +
                    _queueRows.Count + " shown";
            }
            else
                QueueCountText.Text = status.QueueTotal == 0
                    ? "empty"
                    : (status.Index + 1) + " / " +
                      status.QueueTotal;
        }

        // filter is a view: subset of the same row objects
        // (real Index preserved for play/remove/move), queue
        // order/playback untouched (oz dec 16 21:24 cst).
        private void ApplyQueueFilter(int selectIndex = -2)
        {
            if (selectIndex == -2)
                selectIndex = SelectedQueueRow?.Index ?? -1;
            var query = QueueFilterBox.Text;
            bool filtering = QueueFilter.IsFiltering(query);
            QueueFilterHint.Visibility = query == ""
                ? Visibility.Visible : Visibility.Collapsed;
            QueueFilterClearBtn.Visibility = filtering
                ? Visibility.Visible : Visibility.Collapsed;
            var visible = filtering
                ? _queueRows.FindAll(r => QueueFilter.Matches(
                    r.Title, r.Artist, query))
                : _queueRows;
            // multi-selection survives filter + status
            // rebuilds (rows are new objects, Index is the
            // identity); fall back to the single requested
            // row when nothing was selected.
            var keep = new HashSet<int>();
            foreach (var item in QueueList.SelectedItems)
                if (item is QueueRow r) keep.Add(r.Index);
            QueueList.ItemsSource = visible;
            QueueList.SelectedItems.Clear();
            foreach (var r in visible)
                if (keep.Contains(r.Index))
                    QueueList.SelectedItems.Add(r);
            if (QueueList.SelectedItems.Count == 0)
            {
                var sel = visible.Find(
                    r => r.Index == selectIndex);
                QueueList.SelectedItem = sel;
            }
            UpdateQueueRemoveLabel();
            if (_queueStatus != null)
                UpdateQueueCountText(_queueStatus);
            if (filtering && visible.Count == 0)
                QueueStatusText.Text =
                    "no queue rows match \u201c" + query.Trim() +
                    "\u201d -- clear the filter";
            else if (filtering)
                QueueStatusText.Text = visible.Count +
                    " matching -- queue itself unchanged";
            else if (QueueStatusText.Text.Contains("matching") ||
                     QueueStatusText.Text.StartsWith(
                         "no queue rows match"))
                QueueStatusText.Text = _queueLastMessage;
        }

        private void QueueFilterBox_TextChanged(object sender,
            TextChangedEventArgs e)
        {
            // xaml events can fire before services exist
            if (_services == null) return;
            ApplyQueueFilter();
        }

        private void QueueFilterClearBtn_Click(object sender,
            RoutedEventArgs e)
        {
            QueueFilterBox.Clear();
            QueueFilterBox.Focus();
        }

        private void QueueCloseBtn_Click(object sender,
            RoutedEventArgs e) => ToggleQueuePanel(false);
        private void QueuePlaylistsBtn_Click(object sender,
            RoutedEventArgs e) => ShowPlaylists();
        // current row: resume paused / no-op playing, never
        // re-queue or restart (oz dec 17 13:56 cst). daemon
        // enforces the same for queue-play itself.
        private async Task QueuePlayRowAsync()
        {
            var row = SelectedQueueRow;
            if (row == null) return;
            var status = _queueStatus;
            var action = status == null
                ? QueuePlayAction.PlayIndex
                : QueuePlay.Decide(row.Index, status.Index,
                    status.IsPlaying, status.State);
            switch (action)
            {
                case QueuePlayAction.AlreadyPlaying:
                    QueueStatusText.Text =
                        "already playing " + row.Title;
                    return;
                case QueuePlayAction.Resume:
                    await QueueSendAsync("play",
                        new System.Text.Json.Nodes.JsonObject(),
                        "resumed " + row.Title);
                    return;
                default:
                    await QueueSendAsync("queue-play",
                        Protocol.QueueIndexArgs(row.Index),
                        "playing " + row.Title);
                    return;
            }
        }
        private bool _queueSortDesc;
        private bool _queueSortInit;
        private string QueueSortSpec()
        {
            if (!_queueSortInit)
            {
                _queueSortInit = true;
                QueueSortCombo.ItemsSource =
                    Laplaya.Core.Player.TrackSort.Keys;
                var def = Laplaya.Core.Player.TrackSort
                    .Normalize(_services.Config.SortDefault);
                QueueSortCombo.SelectedItem =
                    def.Split(':')[0];
                _queueSortDesc = def.EndsWith(":desc");
                QueueSortDirBtn.Content =
                    _queueSortDesc ? "desc ↓" : "asc ↑";
            }
            var key = QueueSortCombo.SelectedItem as string
                ?? "none";
            return key + (_queueSortDesc ? ":desc" : ":asc");
        }
        private void QueueSortDirBtn_Click(object sender,
            RoutedEventArgs e)
        {
            QueueSortSpec();
            _queueSortDesc = !_queueSortDesc;
            QueueSortDirBtn.Content =
                _queueSortDesc ? "desc ↓" : "asc ↑";
        }
        private async void QueueSortBtn_Click(object sender,
            RoutedEventArgs e) => await QueueGuard(async () =>
            {
                var spec = QueueSortSpec();
                await QueueSendAsync("queue-sort",
                    new System.Text.Json.Nodes.JsonObject
                    { ["sort"] = spec },
                    "queue sorted: " + spec);
            });
        private async void QueuePlayBtn_Click(object sender,
            RoutedEventArgs e) =>
            await QueueGuard(QueuePlayRowAsync);
        // multi-select delete (oz dec 17 2026 14:05 cst):
        // shift/ctrl selection, delete key, context menu
        // and the remove button all land here. one atomic
        // queue-remove-many; current playing track kept.
        private async Task QueueRemoveSelectedAsync()
        {
            var indices = new List<int>();
            foreach (var item in QueueList.SelectedItems)
                if (item is QueueRow r) indices.Add(r.Index);
            if (indices.Count == 0) return;
            var status = _queueStatus;
            var plan = QueueSelection.Decide(indices,
                status?.Index ?? -1,
                status?.IsPlaying ?? false);
            if (plan.Remove.Count == 0)
            {
                QueueStatusText.Text =
                    "kept current playing track -- " +
                    "pause it to remove it";
                return;
            }
            await QueueSendAsync("queue-remove-many",
                Protocol.QueueRemoveManyArgs(plan.Remove),
                QueueSelection.RemovedMessage(
                    plan.Remove.Count,
                    plan.KeptCurrentPlaying));
        }
        private async void QueueRemoveBtn_Click(object sender,
            RoutedEventArgs e) =>
            await QueueGuard(QueueRemoveSelectedAsync);
        private async void QueueList_KeyDown(object sender,
            KeyEventArgs e)
        {
            if (e.Key != Key.Delete) return;
            e.Handled = true;
            await QueueGuard(QueueRemoveSelectedAsync);
        }
        private void QueueList_SelectionChanged(object sender,
            SelectionChangedEventArgs e) =>
            UpdateQueueRemoveLabel();
        private void UpdateQueueRemoveLabel()
        {
            int n = QueueList.SelectedItems.Count;
            QueueRemoveBtn.Content = n <= 1
                ? "remove" : "remove " + n;
        }
        private void QueueContextMenu_Opened(object sender,
            RoutedEventArgs e)
        {
            QueueMenuRemove.Header =
                QueueSelection.RemoveLabel(
                    QueueList.SelectedItems.Count);
        }
        // right-click on an unselected row selects just it
        // (standard list behavior); right-click inside an
        // existing multi-selection keeps the selection so
        // "remove N selected" acts on all of it.
        private void QueueList_PreviewMouseRightButtonDown(
            object sender, MouseButtonEventArgs e)
        {
            var hit = e.OriginalSource as DependencyObject;
            while (hit != null && !(hit is ListBoxItem))
                hit = VisualTreeHelper.GetParent(hit);
            if (hit is ListBoxItem item && !item.IsSelected)
            {
                QueueList.SelectedItems.Clear();
                item.IsSelected = true;
            }
        }
        private async void QueueMoveUpBtn_Click(object sender,
            RoutedEventArgs e) => await QueueGuard(() =>
                QueueMoveAsync(-1));
        private async void QueueMoveDownBtn_Click(object sender,
            RoutedEventArgs e) => await QueueGuard(() =>
                QueueMoveAsync(1));
        private async Task QueueMoveAsync(int delta)
        {
            var row = SelectedQueueRow;
            if (row == null) return;
            int to = row.Index + delta;
            if (to < 0) return;
            await QueueSendAsync("queue-move",
                Protocol.QueueMoveArgs(row.Index, to),
                "moved " + row.Title);
        }
        private async void QueueClearBtn_Click(object sender,
            RoutedEventArgs e) => await QueueGuard(() =>
            QueueSendAsync("queue-clear",
                Protocol.QueueClearArgs(keepCurrent: true),
                "queue cleared (kept current)"));
        private async void QueueList_MouseDoubleClick(object sender,
            MouseButtonEventArgs e) =>
            await QueueGuard(QueuePlayRowAsync);
    }
}
