using System;
using System.Collections.Generic;

namespace CasuDeck.LaIrc
{
    // la.irc panel-local navigation logic (oz dec 16 2026
    // 15:33 cst: keybinds for navigating channels, parting,
    // etc). pure index/priority math; the window owns keys.
    // oz dec 16 22:15 cst: alt+down/up and ctrl+tab /
    // ctrl+shift+tab all walk prev/next in flattened
    // displayed render order (pinned/groups/buckets incl.
    // dms; collapsed-group members skipped, not displayed)
    // via StepVisible over the layout render. the visited
    // stack (IrcNavHistory below) is palette
    // irc-back/forward only.
    // these binds are panel-local (window focused only) --
    // the global registry would steal ctrl+tab/alt+1..9 from
    // every other app, so they are cheatsheet context keys
    // + palette commands, not RegisterHotKey chords.
    public static class IrcNav
    {
        // next/prev with wrap; -1 when nothing to go to.
        // current -1 (nothing selected): next -> first,
        // prev -> last.
        public static int Step(int count, int current, int dir)
        {
            if (count <= 0) return -1;
            if (current < 0 || current >= count)
                return dir >= 0 ? 0 : count - 1;
            return ((current + dir) % count + count) % count;
        }

        // alt+1..9 -> index 0..8, bounds-checked
        public static int Jump(int count, int digit)
        {
            int idx = digit - 1;
            return idx >= 0 && idx < count ? idx : -1;
        }

        // next unread, mentions first: scan forward from
        // current (wrapping, current itself last) for a
        // conversation with mention-unread; failing that,
        // same scan for any unread. -1 = nothing unread.
        public static int NextUnread(
            IReadOnlyList<string> ids, int current,
            Func<string, int> unread,
            Func<string, int> mentionUnread)
        {
            int hit = Scan(ids, current,
                id => mentionUnread(id) > 0);
            if (hit >= 0) return hit;
            return Scan(ids, current, id => unread(id) > 0);
        }

        private static int Scan(IReadOnlyList<string> ids,
            int current, Func<string, bool> pred)
        {
            int n = ids.Count;
            if (n == 0) return -1;
            for (int step = 1; step <= n; step++)
            {
                int idx = ((current + step) % n + n) % n;
                if (pred(ids[idx])) return idx;
            }
            return -1;
        }

        // prev/next when the selected conversation is not
        // in the visible nav list (inside a collapsed
        // group, or filtered out): walk the full render
        // order from its position to the next visible id.
        public static string StepVisible(
            IReadOnlyList<string> allIds,
            IReadOnlyList<string> visibleIds,
            string current, int dir)
        {
            if (visibleIds.Count == 0) return "";
            var visible = new HashSet<string>(visibleIds);
            int at = IndexOf(allIds, current);
            if (at < 0)
                return dir >= 0 ? visibleIds[0]
                    : visibleIds[visibleIds.Count - 1];
            for (int step = 1; step <= allIds.Count; step++)
            {
                int idx = ((at + dir * step) % allIds.Count
                    + allIds.Count) % allIds.Count;
                if (visible.Contains(allIds[idx]))
                    return allIds[idx];
            }
            return "";
        }

        private static int IndexOf(
            IReadOnlyList<string> ids, string id)
        {
            for (int i = 0; i < ids.Count; i++)
                if (ids[i] == id) return i;
            return -1;
        }

        public enum PartKind { None, PartChannel, CloseDm }

        // part vs dm-close are different verbs: a channel
        // parts on the daemon (rejoinable), a dm close is
        // local. the keybind names both honestly.
        public static PartKind PartAction(bool hasSelection,
            bool dm) =>
            !hasSelection ? PartKind.None
            : dm ? PartKind.CloseDm
            : PartKind.PartChannel;
    }

    // wheel routing for embedded blocks in the message
    // list (oz dec 16 21:49 cst): inline ansi sits in a
    // horizontal ScrollViewer, which eats plain wheel and
    // stops the message list scrolling under it. plain
    // wheel is vertical intent -- it bubbles to the
    // message list always; shift+wheel keeps the block's
    // own horizontal scroll when it genuinely overflows.
    // (the ansi popout is its own window, untouched.)
    public static class IrcWheel
    {
        public static bool BubbleToMessageList(
            bool shiftHeld, double scrollableWidth) =>
            !(shiftHeld && scrollableWidth > 0);

        // horizontal intent (oz jan 2 2027): touchpad
        // two-finger sideways swipe arrives as
        // WM_MOUSEHWHEEL, which wpf has no event for,
        // and shift+wheel was left to a ScrollViewer
        // that scrolls vertically regardless -- so
        // inline ansi could not be scrolled sideways
        // by gesture at all. both routes land here.
        // hwheel delta > 0 = tilt/swipe right = offset
        // grows; shift+wheel keeps wheel sign (down,
        // delta < 0, = right). 120 units (one notch)
        // = 48px; touchpads send small deltas, so the
        // scale is linear, never notched.
        public const int WmMouseHWheel = 0x020E;

        public static double HorizontalOffset(
            double current, double scrollableWidth,
            int delta, bool shiftWheel)
        {
            if (scrollableWidth <= 0) return current;
            double px = delta * 0.4;
            double next = shiftWheel
                ? current - px : current + px;
            return Math.Max(0,
                Math.Min(scrollableWidth, next));
        }

        // WM_MOUSEHWHEEL wParam: delta is the signed
        // high word; lParam: signed screen x/y shorts
        public static int HWheelDelta(long wParam) =>
            (short)((wParam >> 16) & 0xffff);

        public static (int X, int Y) HWheelPoint(
            long lParam) =>
            ((short)(lParam & 0xffff),
             (short)((lParam >> 16) & 0xffff));
    }

    // visited-conversation stack for palette irc-back /
    // irc-forward. every ordinary selection visits;
    // back/forward move the pointer without recording; a
    // fresh visit truncates the forward stack. entries
    // that stop being valid (parted, filtered) are skipped
    // over, not deleted -- rejoining makes them reachable
    // again.
    public sealed class IrcNavHistory
    {
        private readonly List<string> _stack =
            new List<string>();
        private int _at = -1;

        public string Current =>
            _at >= 0 && _at < _stack.Count
                ? _stack[_at] : "";

        public void Visit(string id)
        {
            if (id == "" || id == Current) return;
            _stack.RemoveRange(_at + 1,
                _stack.Count - _at - 1);
            _stack.Add(id);
            _at = _stack.Count - 1;
        }

        public string Back(Func<string, bool> valid) =>
            Move(-1, valid);

        public string Forward(Func<string, bool> valid) =>
            Move(1, valid);

        private string Move(int dir,
            Func<string, bool> valid)
        {
            for (int i = _at + dir;
                 i >= 0 && i < _stack.Count; i += dir)
            {
                if (_stack[i] == Current) continue;
                if (!valid(_stack[i])) continue;
                _at = i;
                return _stack[i];
            }
            return "";
        }
    }
}
