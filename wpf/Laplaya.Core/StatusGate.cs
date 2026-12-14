using System;
using System.Collections.Generic;

namespace Laplaya.Core
{
    // anti-flicker gate for status polls (oz dec 13 2026: bar
    // flipped between the paused track and "nothing playing").
    // causes: a torn/sharing-violated read of the live status
    // file fell through to a stale status file in another
    // candidate dir, and every parsed snapshot was applied
    // unconditionally. rules here:
    //  - null (read/parse failure) never clears the display
    //  - a snapshot older than the displayed one is stale: ignore
    //  - empty title after a track needs explicit empty/
    //    stopped state sustained over EmptyConfirmations
    //    distinct snapshots spanning EmptySpan before clearing
    //  - legacy foreign snapshots (no boot_id/seq: retired
    //    ps1/rust daemon still writing the status file) are
    //    ignored once a go-daemon snapshot has been seen
    //  - stopped/paused with a title applies immediately
    public sealed class StatusGate
    {
        // empty-after-track must be explicit (state empty/
        // stopped) AND sustained: this many distinct advancing
        // snapshots spanning EmptySpan. oz dec 14 round 3: a
        // retired ps1 daemon wrote empty status ~1/s beside
        // the go daemon; 3 confirmations was not enough when
        // poll phase drift produced runs of foreign empties.
        public const int EmptyConfirmations = 5;
        public static readonly TimeSpan EmptySpan =
            TimeSpan.FromSeconds(4);

        private StatusSnapshot? _current;
        private int _emptyStreak;
        private DateTimeOffset? _firstEmptyAt;
        private DateTimeOffset? _lastEmptyAt;

        public StatusSnapshot? Current => _current;

        // returns the snapshot to display; reference-equal to
        // `next` when it was accepted.
        public StatusSnapshot? Accept(StatusSnapshot? next)
        {
            if (next == null) return _current;
            // foreign legacy writer (retired ps1/rust daemon:
            // no boot_id, no seq, no queue): once a go-daemon
            // snapshot has been seen, legacy snapshots are
            // never display state again, however fresh. this
            // is the dec 14 flicker root cause.
            if (_current != null && _current.BootId != "" &&
                next.IsLegacyForeign)
                return _current;
            if (_current != null && StatusEpoch.IsStale(_current, next))
                return _current; // stale candidate file
            bool clearing = next.Title == "" &&
                _current != null && _current.Title != "";
            if (clearing)
            {
                // inconsistent empty (claims playing/paused with
                // no title) never counts toward clearing
                if (next.State != "" && next.State != "empty" &&
                    next.State != "stopped")
                    return _current;
                if (_lastEmptyAt == null || next.UpdatedAt == null ||
                    next.UpdatedAt.Value > _lastEmptyAt.Value)
                {
                    if (_emptyStreak == 0)
                        _firstEmptyAt = next.UpdatedAt;
                    _emptyStreak++;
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
                _firstEmptyAt = null;
                _lastEmptyAt = null;
            }
            _current = next;
            return _current;
        }
    }

    // daemon epoch handling shared by the status/queue gates.
    // status_seq and queue_version are per-process counters:
    // after a daemon restart they start over from small
    // numbers, so "smaller seq = stale" is only true within
    // one boot. boot_id names the epoch; for older daemons
    // without it, a seq regression with a newer updated_at
    // is the restart tell.
    public static class StatusEpoch
    {
        public static bool IsRestart(StatusSnapshot current,
            StatusSnapshot next)
        {
            if (current.BootId != "" && next.BootId != "" &&
                current.BootId != next.BootId)
                return !Older(next, current);
            // no boot ids: counters went backwards while wall
            // clock advanced = restarted daemon
            return next.StatusSeq > 0 && current.StatusSeq > 0 &&
                next.StatusSeq < current.StatusSeq &&
                current.UpdatedAt != null && next.UpdatedAt != null &&
                next.UpdatedAt.Value > current.UpdatedAt.Value;
        }

        public static bool IsStale(StatusSnapshot current,
            StatusSnapshot next)
        {
            if (IsRestart(current, next)) return false;
            if (Older(next, current)) return true;
            // same epoch (or unknown): smaller seq is a stale
            // candidate file, even on an updated_at tie
            return current.StatusSeq > 0 && next.StatusSeq > 0 &&
                next.StatusSeq < current.StatusSeq;
        }

        private static bool Older(StatusSnapshot a, StatusSnapshot b) =>
            a.UpdatedAt != null && b.UpdatedAt != null &&
            a.UpdatedAt.Value < b.UpdatedAt.Value;
    }

    public static class StatusSelection
    {
        // freshest candidate wins, never first-parseable: a stale
        // laplaya-status.json beside the exe must not shadow the
        // live one in cache_dir when a read races a rename.
        public static StatusSnapshot? Freshest(
            IEnumerable<StatusSnapshot?> candidates)
        {
            StatusSnapshot? best = null;
            foreach (var c in candidates)
            {
                if (c == null) continue;
                if (best == null) { best = c; continue; }
                // updated_at first: seq/version reset when the
                // daemon restarts, so a stale candidate from the
                // previous boot can carry a much larger seq than
                // the live file and shadow it for hours (oz dec
                // 14 queue viewer stopped updating). seq only
                // breaks updated_at ties within one boot.
                var cAt = c.UpdatedAt ?? DateTimeOffset.MinValue;
                var bAt = best.UpdatedAt ?? DateTimeOffset.MinValue;
                if (cAt > bAt ||
                    (cAt == bAt && c.StatusSeq > best.StatusSeq))
                    best = c;
            }
            return best;
        }
    }
}
