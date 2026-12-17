using System;
using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    // clickable-toast routing (oz dec 16 23:04 cst: clicked
    // the update-approval notification, nothing happened).
    // root cause shape: winforms NotifyIcon balloon tips are
    // re-rendered by win10/11 as shell toasts, and
    // BalloonTipClicked is not reliably raised for them
    // (diagnostics: approval toast shown 23:04:31, no click
    // ever logged, queue only opened via palette 23:05:05).
    // the old design also kept ONE click slot, so a newer
    // toast silently replaced an older toast's target.
    //
    // fix: clickable notifications are deck-owned toast
    // windows, each registered here under its own id with
    // its own handler. click/dismiss/expire address exactly
    // one toast; handlers fire at most once; the stack is
    // capped with oldest-first eviction the shell logs.
    // pure so routing is testable without a desktop.
    public sealed class ToastRouter
    {
        public const int DefaultCap = 4;

        private sealed class Entry
        {
            public string Route = "";
            public Action Handler = () => { };
        }

        private readonly int _cap;
        private readonly Dictionary<long, Entry> _entries =
            new Dictionary<long, Entry>();
        private readonly Queue<long> _order =
            new Queue<long>();
        private long _nextId;

        public ToastRouter(int cap = DefaultCap)
        {
            _cap = Math.Max(1, cap);
        }

        public int Count => _entries.Count;

        // register a toast; returns its id plus any ids
        // evicted to stay within the cap (oldest first).
        // evicted handlers are dropped, never fired.
        public (long Id, long[] Evicted) Register(
            string route, Action handler)
        {
            var id = ++_nextId;
            _entries[id] = new Entry
            {
                Route = route ?? "",
                Handler = handler ?? (() => { }),
            };
            _order.Enqueue(id);
            var evicted = new List<long>();
            while (_entries.Count > _cap &&
                   _order.Count > 0)
            {
                var oldest = _order.Dequeue();
                if (oldest == id) break;
                if (_entries.Remove(oldest))
                    evicted.Add(oldest);
            }
            return (id, evicted.ToArray());
        }

        public string RouteOf(long id) =>
            _entries.TryGetValue(id, out var e)
                ? e.Route : "";

        // click: remove first (handler fires at most once,
        // even if it re-enters), then invoke. unknown /
        // already-dismissed / expired id = false, no-op.
        public bool Click(long id)
        {
            if (!_entries.TryGetValue(id, out var e))
                return false;
            _entries.Remove(id);
            e.Handler();
            return true;
        }

        // dismiss/expire/evict: drop without firing.
        public bool Remove(long id) => _entries.Remove(id);

        public void Clear() => _entries.Clear();
    }
}
