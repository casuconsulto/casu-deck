using System;
using System.Collections.Generic;
using Laplaya.Core.Pet;

namespace CasuDeck.LaPet
{
    // locomotion velocity (oz dec 20 14:28 cst:
    // ordinary travel horrendously fast, zoomies
    // should stay really fast). root: core
    // FloatStep cap was 30 dip/frame = 1800
    // dip/s at chase_speed 100 for EVERY mode.
    // module-local spring with decoupled
    // stiffness + per-mode velocity cap dip/s
    // (defaults inference): ordinary amble,
    // chase/toy brisk, catch lunge, zoomies
    // genuinely fast. chase_speed setting
    // scales ordinary/chase caps.
    public static class PetLocomotion
    {
        public const double OrdinaryCapDipSec = 430;
        public const double ChaseCapDipSec = 640;
        public const double LungeCapDipSec = 950;
        public const double ZoomiesCapDipSec = 1750;

        public static double CapFor(bool zoomies,
            bool lunge, bool chase,
            double chaseSpeedPct)
        {
            if (zoomies) return ZoomiesCapDipSec;
            if (lunge) return LungeCapDipSec;
            var scale = PetMath.Clamp(
                chaseSpeedPct, 25, 200) / 100;
            return (chase ? ChaseCapDipSec
                : OrdinaryCapDipSec) * scale;
        }

        // spring toward desired, velocity capped
        // dip/s; vx/vy dip/frame at 60fps (the
        // window's existing units), dt frames
        public static (double X, double Y,
            double Vx, double Vy) Step(
            double x, double y, double vx, double vy,
            double desiredX, double desiredY,
            double capDipSec, double dtFrames)
        {
            var dt = PetMath.Clamp(dtFrames, 0.25, 3);
            // stiffness rises with cap so zoomies
            // still corners; ordinary stays soft
            var k = 0.028 + capDipSec / 1750 * 0.05;
            var damp = Math.Pow(0.80, dt);
            vx = (vx + (desiredX - x) * k * dt) *
                damp;
            vy = (vy + (desiredY - y) * k * dt) *
                damp;
            var maxV = capDipSec / 60;
            var sp = Math.Sqrt(vx * vx + vy * vy);
            if (sp > maxV)
            {
                vx *= maxV / sp;
                vy *= maxV / sp;
            }
            return (x + vx * dt, y + vy * dt, vx, vy);
        }
    }

    // keycap coalescing (oz dec 20 14:28 cst:
    // keyboard form pauses whole animation,
    // orbiting things freeze; fast typing
    // batching suspected). root: every raw
    // WM_INPUT ran gates + FeedKeycap +
    // InvalidateVisual synchronously on the ui
    // thread, forcing a full glyph-field render
    // per keystroke between 33ms frame ticks;
    // a burst starved the frame timer and dt
    // clamp made orbits pause. now: events
    // coalesce latest-state per scan code,
    // drained once per frame, one render.
    // identity still frame-scoped: queue holds
    // at most one entry per physical cap and
    // empties every frame.
    public sealed class KeycapCoalescer
    {
        private readonly Dictionary<(int, bool),
            bool> _latest = new();
        private readonly List<(int, bool)> _order =
            new();

        public int Pending => _order.Count;

        public void Enqueue(int scan, bool extended,
            bool down)
        {
            var id = (scan, extended);
            if (!_latest.ContainsKey(id))
                _order.Add(id);
            _latest[id] = down;
        }

        // drain up to cap distinct caps; returns
        // how many were delivered
        public int Drain(int cap,
            Action<int, bool, bool> deliver)
        {
            var n = Math.Min(cap, _order.Count);
            for (var i = 0; i < n; i++)
            {
                var id = _order[i];
                deliver(id.Item1, id.Item2,
                    _latest[id]);
                _latest.Remove(id);
            }
            _order.RemoveRange(0, n);
            return n;
        }

        public void Clear()
        {
            _latest.Clear();
            _order.Clear();
        }
    }
}

// caps verified by PetDirectionalTests
// SpeedCapsOrdinaryVsZoomies + coalescer
// burst fixture (dec 20 14:28 cst).
