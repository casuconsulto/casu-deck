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
    //  - empty title after a track needs EmptyConfirmations
    //    consecutive fresh empty snapshots before clearing
    //    (daemon restart / real stop-empty still lands, ~3 polls)
    //  - stopped/paused with a title applies immediately
    public sealed class StatusGate
    {
        public const int EmptyConfirmations = 3;

        private StatusSnapshot? _current;
        private int _emptyStreak;
        private DateTimeOffset? _lastEmptyAt;

        public StatusSnapshot? Current => _current;

        // returns the snapshot to display; reference-equal to
        // `next` when it was accepted.
        public StatusSnapshot? Accept(StatusSnapshot? next)
        {
            if (next == null) return _current;
            if (_current != null && StatusEpoch.IsStale(_current, next))
                return _current; // stale candidate file
            if (_current != null && StatusEpoch.IsRestart(_current, next))
            {
                // daemon restarted: counters reset, this snapshot
                // is the new epoch -- accept it as-is, even empty
                _emptyStreak = 0;
                _lastEmptyAt = null;
                _current = next;
                return _current;
            }

            bool clearing = next.Title == "" &&
                _current != null && _current.Title != "";
            if (clearing)
            {
                // only count distinct, advancing empty snapshots;
                // re-reading the same stale empty file is one vote
                if (_lastEmptyAt == null || next.UpdatedAt == null ||
                    next.UpdatedAt.Value > _lastEmptyAt.Value)
                {
                    _emptyStreak++;
                    _lastEmptyAt = next.UpdatedAt;
                }
                if (_emptyStreak < EmptyConfirmations) return _current;
            }
            else
            {
                _emptyStreak = 0;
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
