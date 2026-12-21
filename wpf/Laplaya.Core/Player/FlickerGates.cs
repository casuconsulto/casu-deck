using System;
using System.Collections.Generic;

namespace Laplaya.Core
{
    // queue view gate (oz dec 14 2026: populate playlist into
    // queue, visual queue clears then repopulates randomly).
    // same torn/stale status class as the dec 13 now-playing
    // flicker, plus the queue window rebuilt ItemsSource on
    // every 1s poll. rules:
    //  - null / older status_seq / older queue_version: ignore
    //  - empty queue after non-empty lands immediately only
    //    on an explicit clear (queue_version advanced + state
    //    stopped/empty + no title); every other empty must
    //    sustain EmptyConfirmations snapshots over EmptySpan
    //  - legacy foreign snapshots ignored once a go boot seen
    //  - Signature() tells the view whether rows actually
    //    changed, so unchanged polls never rebuild the list
    public sealed class QueueGate
    {
        public const int EmptyConfirmations = 5;
        public static readonly TimeSpan EmptySpan =
            TimeSpan.FromSeconds(4);

        private StatusSnapshot? _current;
        private int _emptyStreak;
        private long _lastEmptySeq = -1;
        private DateTimeOffset? _firstEmptyAt;
        private DateTimeOffset? _lastEmptyAt;

        public StatusSnapshot? Current => _current;

        public StatusSnapshot? Accept(StatusSnapshot? next)
        {
            if (next == null) return _current;
            // foreign legacy writer: see StatusGate (dec 14
            // retired ps1 daemon wrote queue-less empty status
            // beside the go daemon and cleared this view).
            if (_current != null && _current.BootId != "" &&
                next.IsLegacyForeign)
                return _current;
            bool restart = _current != null &&
                StatusEpoch.IsRestart(_current, next);
            if (_current != null && !restart)
            {
                if (StatusEpoch.IsStale(_current, next))
                    return _current;
                if (_current.QueueVersion > 0 && next.QueueVersion > 0 &&
                    next.QueueVersion < _current.QueueVersion)
                    return _current;
            }

            bool clearing = next.Queue.Count == 0 &&
                _current != null && _current.Queue.Count > 0;
            // immediate clear only for an explicit daemon clear:
            // queue_version advanced AND state stopped/empty AND
            // no current title. a version-advanced empty that
            // still claims a playing/paused title is a
            // transition artifact and must sustain like any
            // other empty. restart-empty also sustains.
            bool explicitClear = clearing && !restart &&
                _current != null &&
                next.QueueVersion > _current.QueueVersion &&
                next.QueueVersion > 0 &&
                next.Title == "" &&
                (next.State == "stopped" || next.State == "empty");
            if (clearing && !explicitClear)
            {
                if (next.State != "" && next.State != "empty" &&
                    next.State != "stopped")
                    return _current; // inconsistent, never counts
                long stamp = next.StatusSeq > 0
                    ? next.StatusSeq
                    : next.UpdatedAt?.ToUnixTimeMilliseconds() ?? -1;
                if (stamp != _lastEmptySeq)
                {
                    if (_emptyStreak == 0)
                        _firstEmptyAt = next.UpdatedAt;
                    _emptyStreak++;
                    _lastEmptySeq = stamp;
                    _lastEmptyAt = next.UpdatedAt;
                }
                bool sustained = _emptyStreak >= EmptyConfirmations &&
                    (_firstEmptyAt == null || _lastEmptyAt == null ||
                     _lastEmptyAt.Value - _firstEmptyAt.Value >= EmptySpan);
                if (!sustained) return _current;
            }
            else
            {
                _emptyStreak = 0;
                _lastEmptySeq = -1;
                _firstEmptyAt = null;
                _lastEmptyAt = null;
            }
            _current = next;
            return _current;
        }

        // row identity for rebuild decisions: version when the
        // daemon provides it, else ids+index+name+playing
        public static string Signature(StatusSnapshot s) =>
            RowsSignature(s) + ":" + s.Index + ":" +
            (s.IsPlaying ? "1" : "0");

        // row identity only (contents, not current/playing):
        // index or play-state changes update markers in place
        // instead of replacing ItemsSource, which reset scroll
        // and blanked the list on every track change. boot id
        // included: a restarted daemon can reuse version numbers
        // for a different queue.
        // per-track duration rides the signature (oz dec 21
        // 2026 queue runtimes): a duration learned late
        // (stream open, station advertisement, sort enrich)
        // must rebuild the row even if a daemon's
        // queue_version failed to move -- version alone
        // would freeze "--:--" on screen forever. unknown
        // ("?") and real 0 stay distinct.
        public static string RowsSignature(StatusSnapshot s)
        {
            var rows = new List<string>();
            foreach (var q in s.Queue)
                rows.Add(q.Id + "@" + (q.DurationMs.HasValue
                    ? q.DurationMs.Value.ToString(
                        "R", System.Globalization
                            .CultureInfo.InvariantCulture)
                    : "?"));
            string contents = string.Join(",", rows);
            if (s.QueueVersion > 0)
                return s.BootId + "|v" + s.QueueVersion + "|" +
                    s.QueueName + "|" + s.Queue.Count + "|" +
                    contents;
            return s.BootId + "|" + s.QueueName + "|" +
                contents;
        }
    }

    // optimistic local toggle vs status poll (shuffle, repeat,
    // mute, play/pause): a click updates the ui immediately,
    // then a poll carrying pre-click daemon state must not
    // flip it back. local wins until the daemon reports the
    // same value or the grace window passes.
    public sealed class LocalOverrideGate<T>
    {
        public static readonly TimeSpan Grace =
            TimeSpan.FromMilliseconds(1500);

        private T? _local;
        private DateTime _localAt = DateTime.MinValue;
        private bool _hasLocal;

        public void NoteLocal(T value, DateTime now)
        {
            _local = value;
            _localAt = now;
            _hasLocal = true;
        }

        public bool AcceptStatus(T statusValue, DateTime now)
        {
            if (!_hasLocal) return true;
            if (EqualityComparer<T>.Default.Equals(statusValue, _local))
            {
                _hasLocal = false;
                return true;
            }
            if (now - _localAt >= Grace)
            {
                _hasLocal = false;
                return true;
            }
            return false;
        }
    }
}
