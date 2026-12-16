using System;

namespace Laplaya.Core
{
    // daemon respawn policy (oz dec 14 2026 restart-frequency
    // audit). pre-fix: fixed 15s rate limit, force bypassed it,
    // and any failed protocol command could trigger a respawn
    // attempt -- a crash-looping daemon got respawned every
    // 15s forever and each attempt read as another "restart".
    // now: consecutive short-lived/failed spawns back off
    // exponentially (15s -> 30 -> 60 -> 120 -> 300 cap), a
    // daemon that stayed up past StableAfter resets the
    // ladder, and explicit user start/restart (force) still
    // bypasses -- oz pressing start means start.
    public sealed class RespawnBackoff
    {
        public static readonly TimeSpan DefaultBaseDelay = TimeSpan.FromSeconds(15);
        public static readonly TimeSpan DefaultMaxDelay = TimeSpan.FromSeconds(300);
        public static readonly TimeSpan DefaultStableAfter = TimeSpan.FromSeconds(60);
        // [hub] respawn_base/max/stable_secs
        public TimeSpan BaseDelay { get; set; } = DefaultBaseDelay;
        public TimeSpan MaxDelay { get; set; } = DefaultMaxDelay;
        public TimeSpan StableAfter { get; set; } = DefaultStableAfter;

        private int _consecutiveFailures;
        private DateTime _nextAllowedUtc = DateTime.MinValue;

        public int ConsecutiveFailures => _consecutiveFailures;
        public DateTime NextAllowedUtc => _nextAllowedUtc;

        // delay that the nth consecutive failure earns
        public static TimeSpan DelayFor(int failures) =>
            DelayFor(failures, DefaultBaseDelay, DefaultMaxDelay);

        public static TimeSpan DelayFor(int failures,
            TimeSpan baseDelay, TimeSpan maxDelay)
        {
            if (failures <= 0) return TimeSpan.Zero;
            double secs = baseDelay.TotalSeconds *
                Math.Pow(2, Math.Min(failures - 1, 10));
            return TimeSpan.FromSeconds(
                Math.Min(secs, maxDelay.TotalSeconds));
        }

        public TimeSpan DelayForFailure(int failures) =>
            DelayFor(failures, BaseDelay, MaxDelay);

        public bool CanSpawn(DateTime nowUtc, bool force) =>
            force || nowUtc >= _nextAllowedUtc;

        public TimeSpan Remaining(DateTime nowUtc) =>
            _nextAllowedUtc > nowUtc
                ? _nextAllowedUtc - nowUtc
                : TimeSpan.Zero;

        // a spawn that never answered the protocol, or a daemon
        // that exited before StableAfter: climb the ladder.
        public TimeSpan RecordFailure(DateTime nowUtc)
        {
            _consecutiveFailures++;
            var delay = DelayForFailure(_consecutiveFailures);
            _nextAllowedUtc = nowUtc + delay;
            return delay;
        }

        // daemon answered and/or lived long enough: healthy,
        // ladder resets so the next real death respawns fast.
        public void RecordStable()
        {
            _consecutiveFailures = 0;
            _nextAllowedUtc = DateTime.MinValue;
        }

        // spawned process exited: short life = failure (crash
        // loop), long life = it was fine and died later.
        // returns true when counted as a crash-loop failure.
        public bool RecordExit(DateTime spawnedUtc, DateTime exitedUtc,
            bool expected)
        {
            if (expected)
            {
                RecordStable();
                return false;
            }
            if (exitedUtc - spawnedUtc >= StableAfter)
            {
                RecordStable();
                return false;
            }
            RecordFailure(exitedUtc);
            return true;
        }
    }
}
