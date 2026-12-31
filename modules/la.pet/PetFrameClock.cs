using System;

namespace CasuDeck.LaPet
{
    // vsync frame clock (oz dec 28 2026: "sometimes
    // la.pet in general is not very smooth even when
    // just walking around. animation gets skippy").
    // the old loop was a 33ms DispatcherTimer: a ~30fps
    // ceiling, timer jitter/coalescing under ui load,
    // and a 16ms interval that beats against the 16.7ms
    // vsync (duplicate/skipped presented frames).
    // frames now ride CompositionTarget.Rendering --
    // one tick per vsync, timestamped by the compositor
    // -- and this clock decides run/skip + dt:
    //   active (moving/acting/exploding/dragging):
    //     every vsync
    //   idle (sitting, breathing, gaze): every other
    //     vsync (~30fps, the old rate; no new idle cost)
    // dt is real elapsed, capped at 50ms so a hitch is
    // brief slow-motion instead of a teleport; a long
    // gap (hidden/fullscreen/sleep) resets to one frame
    // instead of lurching. pure math, window feeds
    // rendering timestamps in seconds.
    public sealed class PetFrameClock
    {
        public const double MaxDtSec = 0.05;
        public const double IdleIntervalSec = 1.0 / 30;
        public const double ResumeGapSec = 0.25;

        private double _lastRun = double.NaN;
        private double _nextDue;

        public void Reset()
        {
            _lastRun = double.NaN;
            _nextDue = 0;
        }

        // returns false when this vsync is skipped
        // (idle half-rate); dt values valid when true
        public bool Tick(double nowSec, bool active,
            out double dtSec, out double dtFrames)
        {
            dtSec = 0;
            dtFrames = 0;
            if (double.IsNaN(_lastRun) ||
                nowSec - _lastRun > ResumeGapSec ||
                nowSec < _lastRun)
            {
                // first frame / resume: one nominal
                // frame, no catch-up lurch
                _lastRun = nowSec;
                _nextDue = nowSec + IdleIntervalSec;
                dtSec = 1.0 / 60;
                dtFrames = 1;
                return true;
            }
            if (!active && nowSec < _nextDue - 0.001)
                return false;
            var raw = nowSec - _lastRun;
            _lastRun = nowSec;
            // idle cadence anchored to the schedule,
            // not to whenever a late frame landed, so
            // spacing stays even instead of drifting
            _nextDue = active
                ? nowSec
                : Math.Max(nowSec,
                    _nextDue + IdleIntervalSec);
            if (_nextDue > nowSec + IdleIntervalSec)
                _nextDue = nowSec + IdleIntervalSec;
            dtSec = Math.Min(MaxDtSec, Math.Max(0, raw));
            // no floor: a floor above real dt is a speed
            // pulse on high-refresh displays
            dtFrames = PetMath.Clamp(dtSec * 60, 0, 3);
            return true;
        }

        // any real translation runs every vsync
        // (oz dec 30 2026 walk jitter "like playing
        // an online game and lagging... actor
        // movement desyncs and stutters"): the
        // active gate enumerated states (acts,
        // follow/wander, chase-until, loco.Moving
        // after its smoothed-speed hysteresis), so
        // slow drift / return-home / perch travel
        // presented at idle half-rate -- position
        // stepped every other vsync, netcode
        // stutter. velocity is the ground truth:
        // vx/vy dip/frame at 60fps, >~2 dip/s is
        // moving however it started.
        public static bool MovingVelocity(
            double vx, double vy) =>
            Math.Sqrt(vx * vx + vy * vy) * 60 > 2;

        // frame-rate-independent smoothing factor:
        // alphaPerFrame authored at 60fps, scaled to
        // the actual step so 30/60/120fps converge at
        // the same wall-clock rate
        public static double SmoothAlpha(
            double alphaPerFrame, double dtFrames)
        {
            if (dtFrames <= 0) return 0;
            return 1 - Math.Pow(1 - alphaPerFrame,
                dtFrames);
        }
    }
}
