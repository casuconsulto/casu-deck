using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace LaplayaWpf.Windows
{
    // ancestor walks from a mouse OriginalSource (build 96
    // crash, oz dec 16 21:35 cst: opening la.irc threw
    // "'Run' is not a Visual or Visual3D" repeatedly).
    // OriginalSource over text is a Run/Hyperlink inline --
    // a FrameworkContentElement, not a Visual -- so
    // VisualTreeHelper.GetParent(run) throws
    // InvalidOperationException. walk content elements via
    // their logical Parent until a Visual, then the visual
    // tree. every OriginalSource walk goes through here.
    public static class VisualAncestor
    {
        public static DependencyObject? ParentOf(
            DependencyObject? node)
        {
            switch (node)
            {
                case null:
                    return null;
                case FrameworkContentElement content:
                    return content.Parent;
                case Visual:
                case System.Windows.Media.Media3D.Visual3D:
                    return VisualTreeHelper.GetParent(node);
                default:
                    return LogicalTreeHelper.GetParent(node);
            }
        }

        // first ancestor (inclusive) of type T, stopping
        // before stopAt when given
        public static T? Ancestor<T>(
            DependencyObject? source,
            DependencyObject? stopAt = null)
            where T : DependencyObject
        {
            for (var node = source;
                 node != null && node != stopAt;
                 node = ParentOf(node))
                if (node is T hit) return hit;
            return null;
        }

        // lift an inline/content source to the nearest
        // Visual (for ContainerFromElement, which walks
        // the visual tree itself and throws on a Run)
        public static DependencyObject? LiftToVisual(
            DependencyObject? source)
        {
            for (var node = source; node != null;
                 node = ParentOf(node))
                if (node is Visual ||
                    node is System.Windows.Media.Media3D
                        .Visual3D)
                    return node;
            return null;
        }

        public static DependencyObject? ContainerFromElement(
            ItemsControl control, DependencyObject? source)
        {
            var visual = LiftToVisual(source);
            return visual == null
                ? null
                : ItemsControl.ContainerFromElement(
                    control, visual);
        }
    }

    // click-drag text selection over read-only TextBlocks
    // (oz dec 16 2026 21:15 cst): message bodies, topic,
    // header, users, conversations. wpf TextBlock has no
    // selection, so this hit-tests TextPointers, draws the
    // highlight as an adorner, and owns ctrl+c copy via
    // CurrentText. a plain click is untouched -- mention,
    // links, ansi, list selection all keep their handlers;
    // only a drag past the threshold captures the mouse
    // and suppresses the click on release. selection can
    // span rows inside one scope (drag across messages).
    // one live selection at a time across all scopes.
    // generic selection rules (core-extraction
    // step 4): the drag threshold, row joining,
    // and soft-wrap control stripping the shell
    // selection seam needs. la.irc keeps its own
    // copies as module domain; values here are
    // the same constants (4px threshold, blank
    // edge rows dropped, U+2060/U+200B stripped)
    // so copied text is unchanged.
    internal static class SelectionRules
    {
        public const double DragThresholdPx = 4;

        public static bool IsDrag(double dx, double dy) =>
            Math.Abs(dx) > DragThresholdPx ||
            Math.Abs(dy) > DragThresholdPx;

        public static string JoinRows(
            IEnumerable<string> rows)
        {
            var list = rows.ToList();
            while (list.Count > 0 &&
                   list[0].Trim() == "")
                list.RemoveAt(0);
            while (list.Count > 0 &&
                   list[list.Count - 1].Trim() == "")
                list.RemoveAt(list.Count - 1);
            return string.Join("\n", list);
        }

        public static string StripWrapControls(
            string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;
            if (text.IndexOf('\u2060') < 0 &&
                text.IndexOf('\u200b') < 0)
                return text;
            var sb = new System.Text.StringBuilder(
                text.Length);
            foreach (var c in text)
                if (c != '\u2060' && c != '\u200b')
                    sb.Append(c);
            return sb.ToString();
        }
    }

    public sealed class TextSelection : IDisposable
    {
        private static TextSelection? _current;
        public static string CurrentText =>
            _current?._text ?? "";

        public static void ClearCurrent() =>
            _current?.Clear();

        private readonly FrameworkElement _scope;
        private readonly Func<List<TextBlock>> _blocks;
        // conversations list: a drag must not switch
        // conversation, so down is intercepted and the
        // click is replayed on release if it stayed a
        // click. token = whatever the window wants back.
        private readonly Func<MouseButtonEventArgs, object?>?
            _interceptDown;
        private readonly Action<object>? _clickFallback;
        // downs this scope must not claim at all (the
        // conversation drag grip: grouping drag owns it)
        private readonly Func<MouseButtonEventArgs, bool>?
            _ignoreDown;

        private Point _downPoint;
        private TextBlock? _startBlock;
        private TextPointer? _start;
        private object? _pendingClick;
        private bool _down;
        private bool _dragging;
        private string _text = "";
        private readonly Dictionary<TextBlock,
            SelectionAdorner> _adorners =
            new Dictionary<TextBlock, SelectionAdorner>();

        public TextSelection(FrameworkElement scope,
            Func<List<TextBlock>> blocks,
            Func<MouseButtonEventArgs, object?>?
                interceptDown = null,
            Action<object>? clickFallback = null,
            Func<MouseButtonEventArgs, bool>?
                ignoreDown = null)
        {
            _scope = scope;
            _blocks = blocks;
            _interceptDown = interceptDown;
            _clickFallback = clickFallback;
            _ignoreDown = ignoreDown;
            scope.PreviewMouseLeftButtonDown += OnDown;
            scope.PreviewMouseMove += OnMove;
            scope.PreviewMouseLeftButtonUp += OnUp;
        }

        // module generation drain (la.irc extraction):
        // unhook scope handlers + drop a live selection
        // this scope owns, so nothing here roots the
        // module window past drain.
        public void Dispose()
        {
            _scope.PreviewMouseLeftButtonDown -= OnDown;
            _scope.PreviewMouseMove -= OnMove;
            _scope.PreviewMouseLeftButtonUp -= OnUp;
            Clear();
        }

        // every TextBlock under root, in tree order,
        // skipping button chrome (button labels are not
        // readable text surfaces)
        public static List<TextBlock> BlocksUnder(
            DependencyObject root)
        {
            var list = new List<TextBlock>();
            void Walk(DependencyObject node)
            {
                if (node is Button) return;
                if (node is TextBlock tb &&
                    (tb.Tag as string) != "drag-grip")
                    list.Add(tb);
                // visual children only exist on Visuals; a
                // content element here must not throw
                if (node is not Visual &&
                    node is not System.Windows.Media.Media3D
                        .Visual3D)
                    return;
                int n = VisualTreeHelper
                    .GetChildrenCount(node);
                for (int i = 0; i < n; i++)
                    Walk(VisualTreeHelper.GetChild(node, i));
            }
            Walk(root);
            return list;
        }

        private TextBlock? BlockAt(Point scopePoint,
            object originalSource)
        {
            // exact hit first: ancestor TextBlock of the
            // element actually pressed
            // OriginalSource over a message row is a Run
            // inline, not a Visual (build 96 crash):
            // VisualAncestor walks content parents first
            var hit = VisualAncestor.Ancestor<TextBlock>(
                originalSource as DependencyObject, _scope);
            if (hit != null) return hit;
            // gap between rows: nearest block by vertical
            // distance so cross-row drags stay smooth
            TextBlock? best = null;
            double bestDist = double.MaxValue;
            foreach (var tb in _blocks())
            {
                if (!tb.IsVisible) continue;
                Rect r;
                try
                {
                    r = tb.TransformToAncestor(_scope)
                        .TransformBounds(new Rect(
                            tb.RenderSize));
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                double dist = scopePoint.Y < r.Top
                    ? r.Top - scopePoint.Y
                    : scopePoint.Y > r.Bottom
                        ? scopePoint.Y - r.Bottom : 0;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = tb;
                }
            }
            return best;
        }

        private static TextPointer? PointerAt(
            TextBlock tb, Point scopePoint,
            FrameworkElement scope)
        {
            Point local;
            try
            {
                local = scope.TransformToDescendant(tb)
                    .Transform(scopePoint);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
            return tb.GetPositionFromPoint(local, true);
        }

        // downs on scroll/button chrome are never text
        // selection (oz jan 2 2027: dragging the la.irc
        // inline-ansi horizontal scrollbar stopped as
        // soon as the pointer left the bar). BlockAt
        // falls back to the nearest TextBlock, so a
        // thumb down armed selection, and the first
        // move past the threshold CaptureMouse()d the
        // scope -- stealing capture from the Thumb,
        // whose drag then died off-bar. stock Thumb
        // capture only works if selection never arms.
        public static bool IsChromeDown(object? source,
            DependencyObject? scope)
        {
            var node = source as DependencyObject;
            return VisualAncestor.Ancestor<
                       System.Windows.Controls.Primitives
                           .ScrollBar>(node, scope) != null
                || VisualAncestor.Ancestor<Slider>(
                       node, scope) != null
                || VisualAncestor.Ancestor<
                       System.Windows.Controls.Primitives
                           .ButtonBase>(node, scope) != null;
        }

        private void OnDown(object sender,
            MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;
            if (IsChromeDown(e.OriginalSource, _scope))
                return;
            if (_ignoreDown?.Invoke(e) == true) return;
            var point = e.GetPosition(_scope);
            var block = BlockAt(point, e.OriginalSource);
            if (block == null) return;
            var pointer = PointerAt(block, point, _scope);
            if (pointer == null) return;
            if (_current != null && _current != this)
                _current.Clear();
            Clear();
            _down = true;
            _dragging = false;
            _downPoint = point;
            _startBlock = block;
            _start = pointer;
            _pendingClick = _interceptDown?.Invoke(e);
            if (_pendingClick != null) e.Handled = true;
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (!_down ||
                e.LeftButton != MouseButtonState.Pressed ||
                _startBlock == null || _start == null)
                return;
            var point = e.GetPosition(_scope);
            if (!_dragging)
            {
                if (!SelectionRules.IsDrag(
                        point.X - _downPoint.X,
                        point.Y - _downPoint.Y))
                    return;
                _dragging = true;
                _current = this;
                _scope.CaptureMouse();
            }
            var endBlock = BlockAt(point, e.OriginalSource)
                ?? _startBlock;
            var end = PointerAt(endBlock, point, _scope);
            if (end != null)
                UpdateSelection(endBlock, end);
            e.Handled = true;
        }

        private void OnUp(object sender,
            MouseButtonEventArgs e)
        {
            if (!_down) return;
            _down = false;
            if (_dragging)
            {
                _dragging = false;
                _scope.ReleaseMouseCapture();
                // the drag was selection, not a click:
                // mention/link/ansi/list handlers never see
                // this release
                e.Handled = true;
                if (_text == "") Clear();
            }
            else if (_pendingClick != null)
            {
                var token = _pendingClick;
                _pendingClick = null;
                e.Handled = true;
                _clickFallback?.Invoke(token);
            }
            _pendingClick = null;
        }

        private void UpdateSelection(TextBlock endBlock,
            TextPointer end)
        {
            var blocks = _blocks();
            int startIdx = blocks.IndexOf(_startBlock!);
            int endIdx = blocks.IndexOf(endBlock);
            if (startIdx < 0 || endIdx < 0)
            {
                // start row was rebuilt away mid-drag
                Clear();
                return;
            }
            bool forward = startIdx < endIdx ||
                (startIdx == endIdx &&
                 _start!.CompareTo(end) <= 0);
            int lo = Math.Min(startIdx, endIdx);
            int hi = Math.Max(startIdx, endIdx);
            var parts = new List<string>();
            var wanted = new Dictionary<TextBlock,
                List<Rect>>();
            for (int i = lo; i <= hi; i++)
            {
                var tb = blocks[i];
                var from = i == (forward ? startIdx : endIdx)
                    ? (forward ? _start! : end)
                    : tb.ContentStart;
                var to = i == (forward ? endIdx : startIdx)
                    ? (forward ? end : _start!)
                    : tb.ContentEnd;
                if (from.CompareTo(to) > 0)
                    (from, to) = (to, from);
                parts.Add(new TextRange(from, to).Text);
                wanted[tb] = LineRects(from, to);
            }
            // soft-wrap break control is display-only;
            // copied text is the original message
            _text = SelectionRules
                .StripWrapControls(
                    SelectionRules.JoinRows(parts));
            // adorners: drop stale, refresh live
            foreach (var tb in _adorners.Keys
                         .Where(b => !wanted.ContainsKey(b))
                         .ToList())
                RemoveAdorner(tb);
            foreach (var kv in wanted)
            {
                if (!_adorners.TryGetValue(kv.Key,
                        out var adorner))
                {
                    var layer = AdornerLayer
                        .GetAdornerLayer(kv.Key);
                    if (layer == null) continue;
                    adorner = new SelectionAdorner(kv.Key);
                    layer.Add(adorner);
                    _adorners[kv.Key] = adorner;
                }
                adorner.Rects = kv.Value;
                adorner.InvalidateVisual();
            }
        }

        // highlight rects in the block's own coordinates,
        // unioned per line
        private static List<Rect> LineRects(
            TextPointer from, TextPointer to)
        {
            var lines = new Dictionary<double, Rect>();
            var pos = from;
            for (int guard = 0; guard < 20000; guard++)
            {
                if (pos.CompareTo(to) >= 0) break;
                var rect = pos.GetCharacterRect(
                    LogicalDirection.Forward);
                if (!rect.IsEmpty && rect.Width > 0)
                {
                    double key = Math.Round(rect.Y);
                    lines[key] = lines.TryGetValue(key,
                        out var union)
                        ? Rect.Union(union, rect) : rect;
                }
                var next = pos.GetNextInsertionPosition(
                    LogicalDirection.Forward);
                if (next == null ||
                    next.CompareTo(pos) <= 0)
                    break;
                pos = next;
            }
            return lines.Values.ToList();
        }

        private void RemoveAdorner(TextBlock tb)
        {
            if (!_adorners.TryGetValue(tb, out var adorner))
                return;
            AdornerLayer.GetAdornerLayer(tb)?.Remove(adorner);
            _adorners.Remove(tb);
        }

        public void Clear()
        {
            foreach (var tb in _adorners.Keys.ToList())
                RemoveAdorner(tb);
            _text = "";
            if (_current == this) _current = null;
        }

        private sealed class SelectionAdorner : Adorner
        {
            private static readonly Brush Fill = MakeFill();
            public List<Rect> Rects { get; set; } =
                new List<Rect>();

            public SelectionAdorner(UIElement adorned)
                : base(adorned)
            {
                IsHitTestVisible = false;
            }

            private static Brush MakeFill()
            {
                var b = new SolidColorBrush(Color.FromArgb(
                    0x66, 0x4D, 0xD8, 0xFF));
                b.Freeze();
                return b;
            }

            protected override void OnRender(
                DrawingContext dc)
            {
                foreach (var rect in Rects)
                    dc.DrawRectangle(Fill, null, rect);
            }
        }
    }
}
