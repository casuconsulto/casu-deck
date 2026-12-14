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
            // seq is authoritative when present: updated_at has
            // ms resolution and candidate files can tie/flip
            if (_current != null && _current.StatusSeq > 0 &&
                next.StatusSeq > 0 && next.StatusSeq < _current.StatusSeq)
                return _current; // stale candidate file
            if (_current?.UpdatedAt != null && next.UpdatedAt != null &&
                next.UpdatedAt.Value < _current.UpdatedAt.Value)
                return _current; // stale candidate file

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
                if (best == null ||
                    c.StatusSeq > best.StatusSeq ||
                    (c.StatusSeq == best.StatusSeq &&
                     (c.UpdatedAt ?? DateTimeOffset.MinValue) >
                     (best.UpdatedAt ?? DateTimeOffset.MinValue)))
                    best = c;
            }
            return best;
        }
    }
}
