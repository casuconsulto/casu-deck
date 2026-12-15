using System;

namespace Laplaya.Core
{
    // volume slider vs status poll arbitration (oz dec 14 2026:
    // slider weird + delayed). the poll runs ~1s and the status
    // file can lag a just-sent volume, so applying every poll
    // snapped the thumb back to the pre-drag value mid/after
    // drag. rule: a local change wins until the daemon reports
    // (nearly) that value, or a grace window passes -- after
    // which the daemon is truth again (hotkeys, other clients).
    public sealed class VolumeGate
    {
        public static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(1500);
        private const double Epsilon = 0.005;

        private double _localValue;
        private DateTime _localAt = DateTime.MinValue;
        private bool _hasLocal;

        public void NoteLocal(double value, DateTime now)
        {
            _localValue = Math.Min(1, Math.Max(0, value));
            _localAt = now;
            _hasLocal = true;
        }

        // should a status-poll volume be applied to the slider?
        public bool AcceptStatus(double statusValue, DateTime now)
        {
            if (!_hasLocal) return true;
            if (Math.Abs(statusValue - _localValue) <= Epsilon)
            {
                _hasLocal = false; // daemon caught up
                return true;
            }
            if (now - _localAt >= Grace)
            {
                _hasLocal = false; // grace over, daemon is truth
                return true;
            }
            return false; // stale status, keep local thumb
        }
    }
}
