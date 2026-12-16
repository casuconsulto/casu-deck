using System;
using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    // la.irc panel-local navigation logic (oz dec 16 2026
    // 15:33 cst: keybinds for navigating channels, parting,
    // etc). pure index/priority math; the window owns keys.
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
}
