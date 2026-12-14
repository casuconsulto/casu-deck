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
    //  - empty queue after non-empty only lands when the daemon
    //    queue_version advanced (a real clear/load) or after
    //    EmptyConfirmations distinct advancing snapshots
    //    (older daemons without versions)
    //  - Signature() tells the view whether rows actually
    //    changed, so unchanged polls never rebuild the list
    public sealed class QueueGate
    {
        public const int EmptyConfirmations = 3;

        private StatusSnapshot? _current;
        private int _emptyStreak;
        private long _lastEmptySeq = -1;

        public StatusSnapshot? Current => _current;

        public StatusSnapshot? Accept(StatusSnapshot? next)
        {
            if (next == null) return _current;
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
            bool versionAdvanced = restart || (_current != null &&
                next.QueueVersion > _current.QueueVersion &&
                next.QueueVersion > 0);
            if (clearing && !versionAdvanced)
            {
                long stamp = next.StatusSeq > 0
                    ? next.StatusSeq
                    : next.UpdatedAt?.ToUnixTimeMilliseconds() ?? -1;
                if (stamp != _lastEmptySeq)
                {
                    _emptyStreak++;
                    _lastEmptySeq = stamp;
                }
                if (_emptyStreak < EmptyConfirmations) return _current;
            }
            else
            {
                _emptyStreak = 0;
                _lastEmptySeq = -1;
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
        public static string RowsSignature(StatusSnapshot s)
        {
            if (s.QueueVersion > 0)
                return s.BootId + "|v" + s.QueueVersion + "|" +
                    s.QueueName + "|" + s.Queue.Count;
            var ids = new List<string>();
            foreach (var q in s.Queue) ids.Add(q.Id);
            return s.BootId + "|" + s.QueueName + "|" +
                string.Join(",", ids);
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
