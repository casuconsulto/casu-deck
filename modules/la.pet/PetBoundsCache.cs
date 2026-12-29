using System;
using System.Windows;

namespace CasuDeck.LaPet
{
    // screen-bounds cache (oz dec 29: freezing /
    // dropping frames generally, library search
    // input included). WorkArea() and
    // DesktopWorkBounds() enumerated
    // System.Windows.Forms.Screen.AllScreens --
    // allocation + winforms interop -- on every
    // call, and Frame calls DomainBounds() /
    // WorkArea() many times per vsync (gaze,
    // locomotion, trail, mirrors, depth). at
    // 60fps that is hundreds of enumerations a
    // second on the shared ui thread. bounds
    // change on display reconfiguration, not
    // per frame: cache 1s, keyed by the pet
    // centre's coarse cell for the per-monitor
    // work area so crossing a seam recomputes
    // instead of clamping to the stale monitor.
    public sealed class PetBoundsCache
    {
        public const double TtlMs = 1000;

        private Rect? _value;
        private DateTime _at;
        private long _keyX;
        private long _keyY;

        public bool TryGet(DateTime now, long keyX,
            long keyY, out Rect value)
        {
            if (_value != null && _keyX == keyX &&
                _keyY == keyY &&
                (now - _at).TotalMilliseconds <
                    TtlMs)
            {
                value = _value.Value;
                return true;
            }
            value = Rect.Empty;
            return false;
        }

        public void Store(DateTime now, long keyX,
            long keyY, Rect value)
        {
            _value = value;
            _at = now;
            _keyX = keyX;
            _keyY = keyY;
        }

        // coarse centre cell: 512dip buckets, so
        // ordinary movement inside a monitor hits
        // the cache and a seam crossing misses
        public static long Cell(double dip) =>
            (long)Math.Floor(dip / 512);
    }
}
