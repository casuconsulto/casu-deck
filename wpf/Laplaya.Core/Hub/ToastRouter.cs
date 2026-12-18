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
    // capped (config toast_stack_max) with oldest-first
    // eviction of unprotected toasts -- approval/proposal
    // toasts are never evicted (oz dec 17 13:52 cst:
    // persistent stack, dismiss one by one), so a stack
    // of only approvals may exceed the cap rather than
    // silently drop one.
    // pure so routing is testable without a desktop.
    public sealed class ToastRouter
    {
        public const int DefaultCap = 8;

        private sealed class Entry
        {
            public string Route = "";
            public string Kind = "";
            public bool Protected;
            public string AggregateKey = "";
            public int Count = 1;
            public Action Handler = () => { };
        }

        private int _cap;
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

        public void SetCap(int cap) =>
            _cap = Math.Clamp(cap, 1, 32);

        // register a toast; returns its id plus any ids
        // evicted to stay within the cap (oldest first).
        // evicted handlers are dropped, never fired.
        public (long Id, long[] Evicted) Register(
            string route, Action handler,
            string kind = "")
        {
            var id = ++_nextId;
            var normalized =
                ToastDurations.NormalizeKind(kind, route);
            _entries[id] = new Entry
            {
                Route = route ?? "",
                Kind = normalized,
                Protected =
                    normalized == ToastDurations.Approval ||
                    normalized == ToastDurations.Proposal,
                Handler = handler ?? (() => { }),
            };
            _order.Enqueue(id);
            var evicted = new List<long>();
            while (_entries.Count > _cap)
            {
                long victim = 0;
                foreach (var candidate in _order)
                {
                    if (candidate == id) continue;
                    if (_entries.TryGetValue(candidate,
                            out var e) && !e.Protected)
                    {
                        victim = candidate;
                        break;
                    }
                }
                if (victim == 0) break;
                _entries.Remove(victim);
                evicted.Add(victim);
            }
            return (id, evicted.ToArray());
        }

        // aggregate register (oz dec 17 14:36 cst: irc
        // messages stack as ONE dwelling toast, approval
        // cards dwell individually). same aggregate key
        // updates the existing entry in place -- handler
        // becomes the latest, count grows -- instead of
        // stacking another persistent window.
        public (long Id, long[] Evicted, bool Updated,
            int Count) RegisterAggregate(string route,
            Action handler, string kind,
            string aggregateKey)
        {
            if (!string.IsNullOrEmpty(aggregateKey))
                foreach (var kv in _entries)
                    if (kv.Value.AggregateKey ==
                        aggregateKey)
                    {
                        kv.Value.Handler =
                            handler ?? (() => { });
                        kv.Value.Route = route ?? "";
                        kv.Value.Count++;
                        return (kv.Key,
                            Array.Empty<long>(), true,
                            kv.Value.Count);
                    }
            var (id, evicted) = Register(route, handler,
                kind);
            if (_entries.TryGetValue(id, out var e))
                e.AggregateKey = aggregateKey ?? "";
            return (id, evicted, false, 1);
        }

        public int CountOf(long id) =>
            _entries.TryGetValue(id, out var e)
                ? e.Count : 0;

        public string KindOf(long id) =>
            _entries.TryGetValue(id, out var e)
                ? e.Kind : "";

        // ids whose route starts with prefix (approval
        // resolution clears exactly that card's toasts).
        public long[] IdsWithRoutePrefix(string prefix)
        {
            var ids = new List<long>();
            foreach (var kv in _entries)
                if (kv.Value.Route.StartsWith(prefix,
                        StringComparison.Ordinal))
                    ids.Add(kv.Key);
            ids.Sort();
            return ids.ToArray();
        }

        // ids registered under an aggregate key (opening
        // irc clears its pending message toast -- oz dec
        // 18 14:01 cst -- without touching share-image or
        // approval toasts sharing the sink).
        public long[] IdsWithAggregateKey(string key)
        {
            var ids = new List<long>();
            if (!string.IsNullOrEmpty(key))
                foreach (var kv in _entries)
                    if (kv.Value.AggregateKey == key)
                        ids.Add(kv.Key);
            ids.Sort();
            return ids.ToArray();
        }

        // live routes newest-first (registration order
        // reversed): the most recent on-screen toast is
        // the y/n/u target when nothing else is visible
        public string[] RoutesNewestFirst()
        {
            var routes = new List<string>();
            var ids = new List<long>(_order);
            for (var i = ids.Count - 1; i >= 0; i--)
                if (_entries.TryGetValue(ids[i], out var e))
                    routes.Add(e.Route);
            return routes.ToArray();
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
