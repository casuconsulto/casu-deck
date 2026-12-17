using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Windows
{
    // la.irc grouping (oz dec 16 2026 21:02 cst): render
    // from the shared layout doc (daemon /state/layout,
    // bownser go/STATE-STORE.md), drag-reorder / drag-pin /
    // add-to-group, context-menu equivalents for every drag
    // outcome, collapse as local view state, ini
    // [bouncer] layout.json offline cache, 409 = server
    // wins with an honest note. model/render/mutations/sync
    // live in core IrcLayout.cs; this file is geometry,
    // menus, and io.
    //
    // drag vs text selection (dec 16 21:15 ruling): the
    // grip (⠿) drags the row, the text still drag-selects,
    // a click still switches / collapses. neither ruling
    // eats the other.
    public partial class IrcWindow
    {
        private const string LayoutDragFormat =
            "laplaya-irc-layout-row";

        private IrcLayoutSync _layout = new IrcLayoutSync();
        private readonly HashSet<string> _collapsed =
            new HashSet<string>();
        private IrcLayoutRender _layoutRender =
            new IrcLayoutRender();
        private readonly IrcNavHistory _navHistory =
            new IrcNavHistory();
        private ConvRow? _menuRow;
        private ConvRow? _dragCandidate;
        private Point _dragStart;
        private ConvRow? _draggingRow;
        private ConvRow? _dropRow;
        private bool _layoutPutBusy;
        private System.Windows.Threading.DispatcherTimer?
            _layoutPutTimer;
        private long _layoutFutureNotedRev = -1;
        private Action<string>? _groupEditAction;

        // ---- render ----

        private void RefreshConversations()
        {
            var visible =
                _state.DaemonOrderConversations(ShowAll);
            var byId = visible.ToDictionary(c => c.Id);
            _layoutRender = IrcLayoutDoc.Render(
                _layout.CurrentDoc, visible, _collapsed,
                includeEmptyBuckets: _draggingRow != null);
            var selectedId = _state.SelectedId;
            _suppressConvSelection = true;
            try
            {
                var existing = _convRows.ToDictionary(
                    r => r.Key);
                _convRows.Clear();
                foreach (var row in _layoutRender.Rows)
                {
                    var key = RowKey(row);
                    var convRow = existing.TryGetValue(key,
                        out var old) ? old
                        : new ConvRow { Key = key };
                    FillConvRow(convRow, row, byId);
                    _convRows.Add(convRow);
                }
                var restore = _convRows.FirstOrDefault(r =>
                    r.Row.Kind ==
                        IrcLayoutRowKind.Entry &&
                    r.Row.EntryId == selectedId);
                ConvList.SelectedItem = restore;
            }
            finally { _suppressConvSelection = false; }
            var sel = _state.Selected;
            TopicText.Text = sel == null
                ? "pick a conversation"
                : sel.DisplayName +
                  (sel.Topic != ""
                      ? " — " + IrcFormat.PlainText(sel.Topic)
                      : "") +
                  (sel.Users > 0
                      ? " · " + sel.Users + " users" : "");
            PartBtn.Visibility = sel != null && !sel.Dm
                ? Visibility.Visible : Visibility.Collapsed;
            RefreshNotifyButton();
            RefreshArchiveBar();
        }

        private static string RowKey(IrcLayoutRow row) =>
            row.Kind + "|" + row.Tree + "|" + row.GroupId +
            "|" + row.EntryId + "|" + row.PinnedSection;

        private void FillConvRow(ConvRow convRow,
            IrcLayoutRow row,
            Dictionary<string, IrcConversation> byId)
        {
            convRow.Row = row;
            convRow.Id = row.Kind == IrcLayoutRowKind.Entry
                ? row.EntryId : row.GroupId;
            convRow.Grip =
                row.Kind == IrcLayoutRowKind.Divider
                    ? "" : "⠿";
            convRow.RowBackground = row.IsHeader
                ? (Brush)FindResource("Panel2")
                : Brushes.Transparent;
            convRow.TextWeight = row.IsHeader
                ? FontWeights.Bold : FontWeights.Normal;
            convRow.TextFont = row.IsHeader
                ? EmphasisFont() : MonoFont();
            convRow.RowMargin = new Thickness(
                row.Kind == IrcLayoutRowKind.Entry &&
                row.ContainerKey != "pinned:" + row.Tree
                    ? 16 : 0, 0, 0, 0);
            switch (row.Kind)
            {
                case IrcLayoutRowKind.Divider:
                    convRow.Text =
                        "── pinned above · drop to pin ──";
                    convRow.Badge = "";
                    convRow.TextBrush =
                        (Brush)FindResource("Muted");
                    break;
                case IrcLayoutRowKind.GroupHeader:
                case IrcLayoutRowKind.BucketHeader:
                    convRow.Text =
                        (row.Collapsed ? "▸ " : "▾ ") +
                        (row.PinnedSection ? "📌 " : "") +
                        row.Name +
                        (row.Collapsed
                            ? " (" + row.MemberIds.Count + ")"
                            : "");
                    convRow.Badge =
                        BadgeFor(row.MemberIds);
                    convRow.TextBrush = ColorBrush(row.Color);
                    break;
                default:
                    var c = byId.TryGetValue(row.EntryId,
                        out var conv) ? conv : null;
                    convRow.Text =
                        (row.ContainerKey ==
                            "pinned:" + row.Tree
                            ? "📌 " : "") +
                        (c?.DisplayName ?? row.EntryId) +
                        (c != null && c.Dm ? " (dm)" : "");
                    convRow.Badge =
                        BadgeFor(new[] { row.EntryId });
                    convRow.TextBrush =
                        (Brush)FindResource("Ink");
                    break;
            }
        }

        // unread + mention rollup (headers shout for
        // collapsed members; mention badge stays distinct)
        private string BadgeFor(IEnumerable<string> ids)
        {
            int unread = 0, mentions = 0;
            foreach (var id in ids)
            {
                unread += _state.UnreadFor(id);
                if (_mentionUnread.TryGetValue(id, out var m))
                    mentions += m;
            }
            return mentions > 0
                ? "@" + mentions +
                  (unread > mentions ? " · " + unread : "")
                : unread > 0 ? unread.ToString() : "";
        }

        private Brush ColorBrush(string token) => token switch
        {
            "mint" => BrushOf("#7CFC9A"),
            "pink" => BrushOf("#FF2EC4"),
            "cyan" => BrushOf("#4DD8FF"),
            "amber" => BrushOf("#FFD24D"),
            "violet" => BrushOf("#B48CFF"),
            "orange" => BrushOf("#FF8A5C"),
            "red" => BrushOf("#FF5C7A"),
            _ => (Brush)FindResource("Ink"),
        };

        // ---- collapse (local view state, ini only) ----

        private void ToggleCollapsed(string key)
        {
            if (!_collapsed.Remove(key)) _collapsed.Add(key);
            SaveCollapsed();
            RefreshConversations();
        }

        private void SaveCollapsed()
        {
            if (!_prefsLoaded) return;
            var json = System.Text.Json.JsonSerializer
                .Serialize(_collapsed.ToList());
            _ = _services.Ini.SetAsync("bouncer",
                "layout_collapsed.json", json);
        }

        // selecting a conversation inside a collapsed
        // group/bucket expands it locally -- a selected row
        // you cannot see is a lie
        private void EnsureEntryVisible(string id)
        {
            var doc = _layout.CurrentDoc;
            var keys = new List<string>();
            if (doc != null)
            {
                var gid = doc.GroupOfEntry(id);
                if (gid != "") keys.Add(gid);
            }
            var tree = IrcLayoutDoc.EntryType(id);
            if (tree != "")
                keys.Add(IrcLayoutDoc.BucketToken(tree));
            bool changed = false;
            foreach (var key in keys)
                changed |= _collapsed.Remove(key);
            if (changed) SaveCollapsed();
        }

        // ---- layout sync io ----

        private void SaveLayoutCache()
        {
            if (!_prefsLoaded) return;
            _ = _services.Ini.SetAsync("bouncer",
                "layout.json", _layout.CacheJson());
        }

        private void LayoutNote(string note)
        {
            SendStatusText.Text = note;
            _services.Log.Write("irc layout: " + note);
        }

        private void NoteFutureLayout()
        {
            if (!_layout.ReadOnly ||
                _layoutFutureNotedRev == _layout.Rev)
                return;
            _layoutFutureNotedRev = _layout.Rev;
            LayoutNote("layout is from a newer client " +
                "(rev " + _layout.Rev + ") — showing " +
                "rooms/dms buckets, not writing over it");
        }

        // optimistic local apply -> cache -> debounced PUT.
        // a mutation that changes nothing writes nothing
        // (drag that ends where it started).
        private void ApplyLayoutMutation(
            Func<IrcLayoutDoc, bool> mutate, string note)
        {
            if (_layout.ReadOnly)
            {
                NoteFutureLayout();
                return;
            }
            var doc = (_layout.CurrentDoc ??
                IrcLayoutDoc.Default()).Clone();
            var before = doc.ToJson();
            if (!mutate(doc))
            {
                LayoutNote("layout: that move is not " +
                    "allowed (rooms and dms never mix)");
                return;
            }
            doc.Repair();
            if (doc.ToJson() == before) return;
            if (!_layout.ApplyLocal(doc))
            {
                NoteFutureLayout();
                return;
            }
            SaveLayoutCache();
            RefreshConversations();
            if (note != "") LayoutNote(note);
            ScheduleLayoutPut();
        }

        private void ScheduleLayoutPut()
        {
            _layoutPutTimer ??=
                new System.Windows.Threading.DispatcherTimer
                {
                    Interval =
                        TimeSpan.FromMilliseconds(250),
                };
            _layoutPutTimer.Tick -= LayoutPutTimerTick;
            _layoutPutTimer.Tick += LayoutPutTimerTick;
            _layoutPutTimer.Stop();
            _layoutPutTimer.Start();
        }

        private void LayoutPutTimerTick(object? sender,
            EventArgs e)
        {
            _layoutPutTimer?.Stop();
            _ = FlushLayoutPutAsync();
        }

        private async Task FlushLayoutPutAsync()
        {
            if (_layoutPutBusy || !_layout.HasPending ||
                !_client.HasToken)
                return;
            _layoutPutBusy = true;
            try
            {
                while (_layout.HasPending)
                {
                    var putDoc = _layout.PendingDoc!.Clone();
                    var baseRev = _layout.Rev;
                    _layout.NotePutInFlight(putDoc);
                    var (status, rev, docJson, error) =
                        await _client.LayoutPutAsync(baseRev,
                            putDoc.ToJson());
                    if (status != 200)
                        _layout.ClearPutInFlight();
                    switch (status)
                    {
                        case 200:
                            _layout.PutSucceeded(rev, putDoc);
                            SaveLayoutCache();
                            RefreshConversations();
                            break;
                        case 409:
                            // server wins, no merge, no
                            // retry loop; adopt the returned
                            // doc, then refetch to confirm
                            _layout.PutConflict(rev, docJson);
                            SaveLayoutCache();
                            RefreshConversations();
                            LayoutNote("layout changed " +
                                "elsewhere — server version " +
                                "kept, your change was not");
                            await FetchLayoutAsync(
                                authoritative: true);
                            return;
                        case 422:
                            _services.Log.Write(
                                "irc layout PUT 422 (client " +
                                "bug): " + error);
                            LayoutNote("layout write refused " +
                                "by the daemon (" + error +
                                ") — refetching server layout");
                            await FetchLayoutAsync(
                                authoritative: true,
                                dropPendingOnAdopt: true);
                            return;
                        case 401:
                            LayoutNote("layout change queued " +
                                "— login needed to save it");
                            return;
                        case 403:
                            LayoutNote("layout write refused " +
                                "(403, read-only token) — " +
                                "change kept locally only");
                            return;
                        default:
                            LayoutNote("layout change queued " +
                                "offline — will save on " +
                                "reconnect" +
                                (error != ""
                                    ? " (" + error + ")"
                                    : ""));
                            return;
                    }
                }
            }
            finally { _layoutPutBusy = false; }
        }

        private async Task FetchLayoutAsync(
            bool authoritative = false,
            bool dropPendingOnAdopt = false)
        {
            if (!_client.HasToken) return;
            var (status, rev, docJson, error) =
                await _client.LayoutGetAsync();
            if (status != 200)
            {
                if (status != 401)
                    _services.Log.Write("irc layout GET " +
                        status + ": " + error);
                return;
            }
            if (dropPendingOnAdopt && _layout.HasPending)
            {
                _layout.DropPendingAdopt(rev, docJson);
                SaveLayoutCache();
                RefreshConversations();
                NoteFutureLayout();
                return;
            }
            HandleLayoutApply(_layout.ApplyServer(rev,
                docJson, authoritative));
        }

        // hello / resync / ws state envelope layout
        private void OnLayoutEnvelope(IrcEnvelope env)
        {
            if (!env.HasLayout) return;
            if (env.Type == "state" &&
                env.Name != "" && env.Name != "layout")
                return;
            HandleLayoutApply(_layout.ApplyServer(env.Rev,
                env.LayoutDocJson));
        }

        private void HandleLayoutApply(
            IrcLayoutServerApply result)
        {
            switch (result)
            {
                case IrcLayoutServerApply.Adopted:
                    SaveLayoutCache();
                    RefreshConversations();
                    NoteFutureLayout();
                    break;
                case IrcLayoutServerApply.PendingKept:
                    ScheduleLayoutPut();
                    break;
                case IrcLayoutServerApply.Conflict:
                    SaveLayoutCache();
                    RefreshConversations();
                    LayoutNote("layout changed elsewhere " +
                        "— server version kept, your " +
                        "change was not");
                    break;
            }
        }

        // ---- drag ----

        private void AttachLayoutDrag()
        {
            ConvList.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (!IsGrip(e.OriginalSource)) return;
                var item = VisualAncestor
                    .ContainerFromElement(ConvList,
                        e.OriginalSource as DependencyObject)
                    as ListBoxItem;
                if (item?.DataContext is ConvRow row &&
                    row.Row.Kind !=
                        IrcLayoutRowKind.Divider)
                {
                    _dragCandidate = row;
                    _dragStart = e.GetPosition(ConvList);
                    e.Handled = true;
                }
            };
            ConvList.PreviewMouseMove += (_, e) =>
            {
                if (_dragCandidate == null ||
                    e.LeftButton !=
                        MouseButtonState.Pressed)
                    return;
                var point = e.GetPosition(ConvList);
                if (Math.Abs(point.X - _dragStart.X) <
                        SystemParameters
                            .MinimumHorizontalDragDistance &&
                    Math.Abs(point.Y - _dragStart.Y) <
                        SystemParameters
                            .MinimumVerticalDragDistance)
                    return;
                var row = _dragCandidate;
                _dragCandidate = null;
                _draggingRow = row;
                // empty buckets + pin zone become visible
                // drop targets for the duration of the drag
                RefreshConversations();
                PinDropZone.Visibility =
                    _layoutRender.Rows.Any(r =>
                        r.PinnedSection)
                        ? Visibility.Collapsed
                        : Visibility.Visible;
                try
                {
                    var data = new DataObject(
                        LayoutDragFormat, row);
                    DragDrop.DoDragDrop(ConvList, data,
                        DragDropEffects.Move);
                }
                finally
                {
                    _draggingRow = null;
                    PinDropZone.Visibility =
                        Visibility.Collapsed;
                    ClearDropIndicator();
                    RefreshConversations();
                }
            };
            ConvList.PreviewMouseLeftButtonUp += (_, _) =>
                _dragCandidate = null;
            ConvList.DragOver += ConvList_DragOver;
            ConvList.Drop += ConvList_Drop;
            PinDropZone.DragOver += (_, e) =>
            {
                e.Effects = ResolvePinDrop() != null
                    ? DragDropEffects.Move
                    : DragDropEffects.None;
                e.Handled = true;
            };
            PinDropZone.Drop += (_, e) =>
            {
                var apply = ResolvePinDrop();
                if (apply != null)
                    ApplyLayoutMutation(apply.Apply,
                        apply.Note);
                e.Handled = true;
            };
        }

        private static bool IsGrip(object source)
        {
            var node = source as DependencyObject;
            while (node != null)
            {
                if (node is FrameworkElement fe &&
                    (fe.Tag as string) == "drag-grip")
                    return true;
                if (node is ListBoxItem) return false;
                node = VisualAncestor.ParentOf(node);
            }
            return false;
        }

        private ConvRow? RowAt(Point point, out bool after)
        {
            after = false;
            foreach (var row in _convRows)
            {
                if (ConvList.ItemContainerGenerator
                        .ContainerFromItem(row) is not
                    ListBoxItem item || !item.IsVisible)
                    continue;
                Rect bounds;
                try
                {
                    bounds = item.TransformToAncestor(ConvList)
                        .TransformBounds(
                            new Rect(item.RenderSize));
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                if (point.Y >= bounds.Top &&
                    point.Y <= bounds.Bottom)
                {
                    after = point.Y >
                        bounds.Top + bounds.Height / 2;
                    return row;
                }
            }
            return null;
        }

        private void ClearDropIndicator()
        {
            if (_dropRow != null)
            {
                _dropRow.DropThickness = new Thickness(0);
                _dropRow.DropBrush = Brushes.Transparent;
                _dropRow = null;
            }
        }

        private void ShowDropIndicator(ConvRow? row,
            string mode)
        {
            if (_dropRow != row) ClearDropIndicator();
            if (row == null) return;
            _dropRow = row;
            row.DropBrush = (Brush)FindResource("Pink");
            row.DropThickness = mode switch
            {
                "before" => new Thickness(0, 2, 0, 0),
                "after" => new Thickness(0, 0, 0, 2),
                _ => new Thickness(2),
            };
        }

        private void ConvList_DragOver(object sender,
            DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(LayoutDragFormat) ||
                _draggingRow == null)
                return;
            var point = e.GetPosition(ConvList);
            var target = RowAt(point, out var after);
            var resolved = ResolveDrop(target, after, point);
            e.Effects = resolved != null
                ? DragDropEffects.Move
                : DragDropEffects.None;
            ShowDropIndicator(
                resolved == null ? null : target,
                resolved?.Mode ?? "");
            e.Handled = true;
        }

        private void ConvList_Drop(object sender,
            DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(LayoutDragFormat) ||
                _draggingRow == null)
                return;
            var point = e.GetPosition(ConvList);
            var target = RowAt(point, out var after);
            var resolved = ResolveDrop(target, after, point);
            ClearDropIndicator();
            if (resolved != null)
                ApplyLayoutMutation(resolved.Apply,
                    resolved.Note);
            e.Handled = true;
        }

        private sealed class DropResolution
        {
            public string Mode { get; set; } = "into";
            public string Note { get; set; } = "";
            public Func<IrcLayoutDoc, bool> Apply
                { get; set; } = _ => false;
        }

        private DropResolution? ResolvePinDrop()
        {
            var drag = _draggingRow?.Row;
            if (drag == null) return null;
            if (drag.Kind == IrcLayoutRowKind.Entry)
                return new DropResolution
                {
                    Note = "pinned",
                    Apply = doc =>
                        doc.PinEntry(drag.EntryId),
                };
            if (drag.Kind == IrcLayoutRowKind.GroupHeader)
                return new DropResolution
                {
                    Note = "group pinned",
                    Apply = doc =>
                        doc.PinGroup(drag.GroupId),
                };
            return null; // buckets cannot be pinned (v1)
        }

        // drop geometry -> core mutation. cross-type drops
        // resolve null (snap back, no write); the pinned
        // section partitions by type, so a cross-type
        // pinned drop lands at the nearest edge of the
        // dragged row's own partition.
        private DropResolution? ResolveDrop(ConvRow? targetRow,
            bool after, Point point)
        {
            var drag = _draggingRow?.Row;
            if (drag == null) return null;
            var doc = _layout.CurrentDoc ??
                IrcLayoutDoc.Default();
            if (doc.ReadOnly) return null;
            var derived = _layoutRender.BucketMembers;

            if (targetRow == null)
            {
                // below/above the rows: above the divider
                // pins, below unpins to the bucket
                var divider = _convRows.FirstOrDefault(r =>
                    r.Row.Kind == IrcLayoutRowKind.Divider);
                bool aboveDivider = divider != null &&
                    RowTop(divider) is { } top &&
                    point.Y < top;
                if (aboveDivider) return ResolvePinDrop();
                if (drag.Kind == IrcLayoutRowKind.Entry)
                    return new DropResolution
                    {
                        Note = "moved to " + drag.Tree +
                            " bucket",
                        Apply = d => d.MoveEntryToBucket(
                            drag.EntryId,
                            derivedOrder:
                                derived[drag.Tree]),
                    };
                return null;
            }

            var target = targetRow.Row;
            if (target.Kind == IrcLayoutRowKind.Divider)
                return ResolvePinDrop();

            if (drag.Kind == IrcLayoutRowKind.Entry)
                return ResolveEntryDrop(drag, target, after,
                    doc, derived);
            if (drag.Kind == IrcLayoutRowKind.GroupHeader)
                return ResolveGroupDrop(drag, target, after,
                    doc);
            if (drag.Kind == IrcLayoutRowKind.BucketHeader)
                return ResolveBucketDrop(drag, target, after,
                    doc);
            return null;
        }

        private double? RowTop(ConvRow row)
        {
            if (ConvList.ItemContainerGenerator
                    .ContainerFromItem(row) is not
                ListBoxItem item)
                return null;
            try
            {
                return item.TransformToAncestor(ConvList)
                    .TransformBounds(
                        new Rect(item.RenderSize)).Top;
            }
            catch (InvalidOperationException) { return null; }
        }

        // index in tree's pinned list for a drop
        // before/after a rendered pinned slot; cross-type
        // targets clamp to the partition edge nearest them
        private int PinnedDropIndex(IrcLayoutDoc doc,
            string tree, IrcLayoutRow target, bool after,
            string? draggedEntryId, string? draggedGroupId)
        {
            var pinned = doc.TreeOf(tree).Pinned;
            if (target.Tree != tree)
            {
                var order = doc.TypeOrder;
                return order.IndexOf(target.Tree) <
                    order.IndexOf(tree)
                    ? 0 : pinned.Count;
            }
            int slot = pinned.FindIndex(p =>
                target.Kind == IrcLayoutRowKind.Entry
                    ? p.Kind == "entry" &&
                      IrcLayoutDoc.SameEntry(p.Id,
                          target.EntryId)
                    : p.Kind == "group" &&
                      p.Id == target.GroupId);
            if (slot < 0) return pinned.Count;
            int index = slot + (after ? 1 : 0);
            int current = pinned.FindIndex(p =>
                draggedEntryId != null
                    ? p.Kind == "entry" &&
                      IrcLayoutDoc.SameEntry(p.Id,
                          draggedEntryId)
                    : p.Kind == "group" &&
                      p.Id == draggedGroupId);
            if (current >= 0 && current < index) index--;
            return index;
        }

        // index in tree's order list for a drop
        // before/after a rendered regular item (group,
        // bucket, or an entry's container)
        private int OrderDropIndex(IrcLayoutDoc doc,
            string tree, IrcLayoutRow target, bool after,
            string? draggedGroupId)
        {
            var order = doc.TreeOf(tree).Order;
            var item = target.Kind switch
            {
                IrcLayoutRowKind.GroupHeader =>
                    target.GroupId,
                IrcLayoutRowKind.BucketHeader =>
                    target.GroupId,
                _ => target.ContainerKey,
            };
            int slot = order.IndexOf(item);
            if (slot < 0) return order.Count;
            int index = slot + (after ? 1 : 0);
            int current = draggedGroupId == null
                ? -1 : order.IndexOf(draggedGroupId);
            if (current >= 0 && current < index) index--;
            return index;
        }

        private DropResolution? ResolveEntryDrop(
            IrcLayoutRow drag, IrcLayoutRow target,
            bool after, IrcLayoutDoc doc,
            Dictionary<string, List<string>> derived)
        {
            var entryId = drag.EntryId;
            var tree = drag.Tree;
            string mode = after ? "after" : "before";

            // onto a group header: add to that group
            // (typed: same tree only)
            if (target.Kind ==
                IrcLayoutRowKind.GroupHeader)
            {
                if (target.Tree != tree) return null;
                return new DropResolution
                {
                    Mode = "into",
                    Note = "added to group " + target.Name,
                    Apply = d => d.MoveEntryToGroup(
                        entryId, target.GroupId),
                };
            }
            // onto its bucket header: leave group/pinned
            if (target.Kind ==
                IrcLayoutRowKind.BucketHeader)
            {
                if (target.Tree != tree) return null;
                return new DropResolution
                {
                    Mode = "into",
                    Note = "moved to " + tree + " bucket",
                    Apply = d => d.MoveEntryToBucket(
                        entryId,
                        derivedOrder: derived[tree]),
                };
            }
            // entry row in the pinned section: pin at that
            // position within the entry's own partition
            if (target.PinnedSection)
            {
                int index = PinnedDropIndex(doc, tree,
                    target, after, entryId, null);
                return new DropResolution
                {
                    Mode = mode,
                    Note = "pinned",
                    Apply = d => d.PinEntry(entryId, index),
                };
            }
            // regular entry row: same tree only, into the
            // target's container before/after it
            if (target.Tree != tree) return null;
            var container = target.ContainerKey;
            if (container ==
                IrcLayoutDoc.BucketToken(tree))
                return new DropResolution
                {
                    Mode = mode,
                    Note = "moved to " + tree + " bucket",
                    Apply = d => d.MoveEntryToBucket(
                        entryId, target.EntryId, after,
                        derived[tree]),
                };
            return new DropResolution
            {
                Mode = mode,
                Note = "moved to group",
                Apply = d => d.MoveEntryToGroup(entryId,
                    container, target.EntryId, after),
            };
        }

        private DropResolution? ResolveGroupDrop(
            IrcLayoutRow drag, IrcLayoutRow target,
            bool after, IrcLayoutDoc doc)
        {
            var gid = drag.GroupId;
            var tree = drag.Tree;
            string mode = after ? "after" : "before";
            if (target.PinnedSection)
            {
                int index = PinnedDropIndex(doc, tree,
                    target, after, null, gid);
                return new DropResolution
                {
                    Mode = mode,
                    Note = "group pinned",
                    Apply = d => d.MoveGroup(gid,
                        toPinned: true, index),
                };
            }
            if (target.Tree != tree) return null;
            int orderIndex = OrderDropIndex(doc, tree,
                target, after, gid);
            return new DropResolution
            {
                Mode = mode,
                Note = "group moved",
                Apply = d => d.MoveGroup(gid,
                    toPinned: false, orderIndex),
            };
        }

        private DropResolution? ResolveBucketDrop(
            IrcLayoutRow drag, IrcLayoutRow target,
            bool after, IrcLayoutDoc doc)
        {
            var tree = drag.Tree;
            if (target.PinnedSection) return null;
            if (target.Tree != tree)
                // bucket header across the other type
                // block: type_order swaps wholesale
                return new DropResolution
                {
                    Mode = after ? "after" : "before",
                    Note = (tree == IrcLayoutDoc.Rooms
                        ? "dms" : "rooms") + " first",
                    Apply = d => d.SwapTypeOrder(),
                };
            int index = OrderDropIndex(doc, tree, target,
                after, null);
            return new DropResolution
            {
                Mode = after ? "after" : "before",
                Note = tree + " bucket moved",
                Apply = d => d.MoveBucket(tree, index),
            };
        }

        // ---- context menu (every drag outcome has one) --

        private ContextMenu BuildConvMenu()
        {
            var menu = new ContextMenu();
            menu.Opened += (_, _) =>
            {
                menu.Items.Clear();
                var row = _menuRow?.Row;
                if (row == null)
                {
                    var sel = _state.Selected;
                    if (sel == null) return;
                    row = _layoutRender.Rows.FirstOrDefault(
                        r => r.EntryId == sel.Id);
                    if (row == null) return;
                }
                switch (row.Kind)
                {
                    case IrcLayoutRowKind.Entry:
                        BuildEntryMenu(menu, row);
                        break;
                    case IrcLayoutRowKind.GroupHeader:
                        BuildGroupMenu(menu, row);
                        break;
                    case IrcLayoutRowKind.BucketHeader:
                        BuildBucketMenu(menu, row);
                        break;
                    default:
                        menu.Items.Add(new MenuItem
                        {
                            Header = "pinned above — " +
                                "drag a row here to pin it",
                            IsEnabled = false,
                        });
                        break;
                }
            };
            return menu;
        }

        private static MenuItem Item(string header,
            Action act, bool? isChecked = null)
        {
            var item = new MenuItem { Header = header };
            if (isChecked != null)
                item.IsChecked = isChecked.Value;
            item.Click += (_, _) => act();
            return item;
        }

        private void BuildEntryMenu(ContextMenu menu,
            IrcLayoutRow row)
        {
            var doc = _layout.CurrentDoc ??
                IrcLayoutDoc.Default();
            var entryId = row.EntryId;
            bool pinned = doc.IsPinnedEntry(entryId);
            menu.Items.Add(Item(
                pinned ? "unpin" : "pin",
                () => ApplyLayoutMutation(
                    d => pinned
                        ? d.UnpinEntry(entryId)
                        : d.PinEntry(entryId),
                    pinned ? "unpinned" : "pinned")));
            var move = new MenuItem
            {
                Header = "move to group",
            };
            var currentGroup = doc.GroupOfEntry(entryId);
            foreach (var kv in doc.TreeOf(row.Tree).Groups)
            {
                var gid = kv.Key;
                move.Items.Add(Item(kv.Value.Name,
                    () => ApplyLayoutMutation(
                        d => d.MoveEntryToGroup(entryId,
                            gid),
                        "added to group " + kv.Value.Name),
                    isChecked: gid == currentGroup));
            }
            if (move.Items.Count > 0)
                move.Items.Add(new Separator());
            move.Items.Add(Item(
                row.Tree + " bucket (ungroup)",
                () => ApplyLayoutMutation(
                    d => d.MoveEntryToBucket(entryId,
                        derivedOrder: _layoutRender
                            .BucketMembers[row.Tree]),
                    "moved to " + row.Tree + " bucket"),
                isChecked: currentGroup == "" && !pinned));
            move.Items.Add(Item("new group…",
                () => OpenGroupEditor(
                    "new " + row.Tree + " group for " +
                    DisplayOf(entryId), "",
                    name => ApplyLayoutMutation(
                        d => d.CreateGroup(row.Tree, name,
                            entryId) != "",
                        "group created"))));
            menu.Items.Add(move);
            var notify = new MenuItem { Header = "notify" };
            foreach (var item in NotifyMenuItems())
                notify.Items.Add(item);
            menu.Items.Add(notify);
            menu.Items.Add(Item(
                "part / close (ctrl+shift+w)",
                () => _ = PartSelectedAsync()));
            menu.Items.Add(Item("copy name", () =>
            {
                var sel = _state.Selected;
                if (sel != null)
                    CopyToClipboard(sel.DisplayName);
            }));
        }

        private string DisplayOf(string entryId) =>
            _state.DaemonOrderConversations(true)
                .FirstOrDefault(c => c.Id == entryId)
                ?.DisplayName ?? entryId;

        private void BuildGroupMenu(ContextMenu menu,
            IrcLayoutRow row)
        {
            var doc = _layout.CurrentDoc ??
                IrcLayoutDoc.Default();
            var gid = row.GroupId;
            bool pinned = doc.IsPinnedGroup(gid);
            menu.Items.Add(Item(
                row.Collapsed ? "expand" : "collapse",
                () => ToggleCollapsed(gid)));
            menu.Items.Add(Item(
                pinned ? "unpin group" : "pin group",
                () => ApplyLayoutMutation(
                    d => pinned
                        ? d.UnpinGroup(gid)
                        : d.PinGroup(gid),
                    pinned ? "group unpinned"
                        : "group pinned")));
            menu.Items.Add(Item("rename…",
                () => OpenGroupEditor("rename group",
                    row.Name,
                    name => ApplyLayoutMutation(
                        d => d.RenameGroup(gid, name),
                        "group renamed"))));
            var color = new MenuItem { Header = "color" };
            foreach (var token in
                     IrcLayoutDoc.ColorTokens)
            {
                var t = token;
                color.Items.Add(Item(
                    t == "" ? "default" : t,
                    () => ApplyLayoutMutation(
                        d => d.RecolorGroup(gid, t),
                        "group color " +
                        (t == "" ? "default" : t)),
                    isChecked: row.Color == t));
            }
            menu.Items.Add(color);
            menu.Items.Add(Item("new group…",
                () => OpenGroupEditor(
                    "new " + row.Tree + " group", "",
                    name => ApplyLayoutMutation(
                        d => d.CreateGroup(row.Tree, name)
                            != "",
                        "group created"))));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("delete group",
                () => ApplyLayoutMutation(
                    d => d.DeleteGroup(gid),
                    "group deleted — members back in " +
                    "the " + row.Tree + " bucket")));
        }

        private void BuildBucketMenu(ContextMenu menu,
            IrcLayoutRow row)
        {
            var doc = _layout.CurrentDoc ??
                IrcLayoutDoc.Default();
            menu.Items.Add(Item(
                row.Collapsed ? "expand" : "collapse",
                () => ToggleCollapsed(row.GroupId)));
            menu.Items.Add(Item("new group…",
                () => OpenGroupEditor(
                    "new " + row.Tree + " group", "",
                    name => ApplyLayoutMutation(
                        d => d.CreateGroup(row.Tree, name)
                            != "",
                        "group created"))));
            var other = row.Tree == IrcLayoutDoc.Rooms
                ? IrcLayoutDoc.Dms : IrcLayoutDoc.Rooms;
            bool otherFirst =
                doc.TypeOrder.FirstOrDefault() == other;
            menu.Items.Add(Item(
                otherFirst
                    ? "show " + row.Tree + " first"
                    : "show " + other + " first",
                () => ApplyLayoutMutation(
                    d => d.SwapTypeOrder(),
                    (otherFirst ? row.Tree : other) +
                    " first")));
        }

        // ---- group name editor ----

        private void OpenGroupEditor(string title,
            string initial, Action<string> action)
        {
            _groupEditAction = action;
            GroupEditTitle.Text = title;
            GroupEditBox.Text = initial;
            GroupEditPanel.Visibility = Visibility.Visible;
            GroupEditBox.Focus();
            GroupEditBox.SelectAll();
        }

        private void CloseGroupEditor()
        {
            _groupEditAction = null;
            GroupEditPanel.Visibility = Visibility.Collapsed;
            FocusInput();
        }

        private void GroupEditSave_Click(object sender,
            RoutedEventArgs e) => SaveGroupEditor();

        private void GroupEditCancel_Click(object sender,
            RoutedEventArgs e) => CloseGroupEditor();

        private void GroupEditBox_KeyDown(object sender,
            KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                SaveGroupEditor();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CloseGroupEditor();
                e.Handled = true;
            }
        }

        private void SaveGroupEditor()
        {
            var name = GroupEditBox.Text.Trim();
            var action = _groupEditAction;
            if (name == "" || action == null)
            {
                LayoutNote("group name required");
                return;
            }
            CloseGroupEditor();
            action(name);
        }

        // ---- navigation (alt+up/down + ctrl+tab =
        // prev/next flattened displayed order, one source:
        // StepVisible over _layoutRender; palette
        // irc-back/forward = visited stack) --

        private List<string> NavIds() => _layoutRender.NavIds;

        public void NavStep(int dir)
        {
            var id = IrcNav.StepVisible(
                _layoutRender.AllIds, NavIds(),
                _state.SelectedId, dir);
            if (id != "")
                SelectConversation(id, focusComposer: true);
        }

        public void NavBack()
        {
            var id = _navHistory.Back(IsKnownConversation);
            if (id != "")
                SelectConversation(id, focusComposer: true,
                    recordHistory: false);
            else
                SendStatusText.Text = "nothing back";
        }

        public void NavForward()
        {
            var id = _navHistory.Forward(
                IsKnownConversation);
            if (id != "")
                SelectConversation(id, focusComposer: true,
                    recordHistory: false);
            else
                SendStatusText.Text = "nothing forward";
        }

        private bool IsKnownConversation(string id) =>
            _state.DaemonOrderConversations(true)
                .Any(c => c.Id == id);

        public void NavUnread()
        {
            // scans the full render order incl. collapsed
            // members: a mention in a collapsed group is
            // still reachable (and expands on select)
            var ids = _layoutRender.AllIds;
            int idx = IrcNav.NextUnread(ids,
                ids.IndexOf(_state.SelectedId),
                id => _state.UnreadFor(id),
                id => _mentionUnread.TryGetValue(id,
                    out var n) ? n : 0);
            if (idx >= 0)
                SelectConversation(ids[idx],
                    focusComposer: true);
            else
                SendStatusText.Text = "nothing unread";
        }

        public void NavJump(int digit)
        {
            var ids = NavIds();
            int idx = IrcNav.Jump(ids.Count, digit);
            if (idx >= 0)
                SelectConversation(ids[idx],
                    focusComposer: true);
        }
    }
}
