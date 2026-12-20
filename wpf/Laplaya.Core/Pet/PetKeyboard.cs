using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Pet
{
    // la.pet keyboard transform (oz dec 19 14:01 cst
    // idea, built dec 19 16:18 cst "wants to see it
    // happen"; docs/la-pet.md keyboard section).
    // occasionally while typing he morphs into a
    // glyph keyboard, pressed caps animate that frame,
    // typing idle returns him to cat form.
    //
    // privacy hard lines, by construction here:
    // - this state machine holds NO key history. the
    //   only key identity anywhere is the currently
    //   pressed cap set (render state, cleared on key
    //   up / press tail expiry / transform end /
    //   reset), and it is never serialized, logged,
    //   or exposed as a sequence.
    // - typing-burst detection is timing/count only:
    //   a bounded list of key-down timestamps, no
    //   identity attached, cleared when the burst
    //   resolves either way.
    // - transitions are reported as fixed strings
    //   ("keyboard transform on") with no key data,
    //   so log/snapshot audits have nothing to find.
    // the shell observer (raw input, keybinds seam)
    // owns capture + ceremony/password gates; this
    // core owns layout data, burst/probability, and
    // the transform state machine. pure + tested.

    // one physical keycap: scan code (set 1) +
    // extended flag is the identity (layout-independent
    // position), label/width are layout data.
    public sealed class PetKeycap
    {
        public int Scan;
        public bool Extended;
        public string Label = "";
        public double Width = 1;
        public int Row;
        // left edge in key units within the row
        public double X;
    }

    public static class PetKeyboardLayouts
    {
        public static readonly string[] Choices =
            { "qwerty", "dvorak", "colemak", "qwertz",
              "azerty" };

        public static string Normalize(string? raw)
        {
            var v = (raw ?? "").Trim()
                .ToLowerInvariant();
            return Choices.Contains(v) ? v : "qwerty";
        }

        // physical rows: (scan, extended, width).
        // generic 15-unit board, nothing oz-specific
        // hardcoded as doctrine: layout is config
        // data, labels below are per-layout data.
        private static readonly (int Scan, bool Ext,
            double W)[][] Rows =
        {
            new[] { (0x29,false,1.0),(0x02,false,1.0),
                (0x03,false,1.0),(0x04,false,1.0),
                (0x05,false,1.0),(0x06,false,1.0),
                (0x07,false,1.0),(0x08,false,1.0),
                (0x09,false,1.0),(0x0A,false,1.0),
                (0x0B,false,1.0),(0x0C,false,1.0),
                (0x0D,false,1.0),(0x0E,false,2.0) },
            new[] { (0x0F,false,1.5),(0x10,false,1.0),
                (0x11,false,1.0),(0x12,false,1.0),
                (0x13,false,1.0),(0x14,false,1.0),
                (0x15,false,1.0),(0x16,false,1.0),
                (0x17,false,1.0),(0x18,false,1.0),
                (0x19,false,1.0),(0x1A,false,1.0),
                (0x1B,false,1.0),(0x2B,false,1.5) },
            new[] { (0x3A,false,1.75),(0x1E,false,1.0),
                (0x1F,false,1.0),(0x20,false,1.0),
                (0x21,false,1.0),(0x22,false,1.0),
                (0x23,false,1.0),(0x24,false,1.0),
                (0x25,false,1.0),(0x26,false,1.0),
                (0x27,false,1.0),(0x28,false,1.0),
                (0x1C,false,2.25) },
            new[] { (0x2A,false,2.25),(0x2C,false,1.0),
                (0x2D,false,1.0),(0x2E,false,1.0),
                (0x2F,false,1.0),(0x30,false,1.0),
                (0x31,false,1.0),(0x32,false,1.0),
                (0x33,false,1.0),(0x34,false,1.0),
                (0x35,false,1.0),(0x36,false,2.75) },
            new[] { (0x1D,false,1.25),(0x5B,true,1.25),
                (0x38,false,1.25),(0x39,false,6.25),
                (0x38,true,1.25),(0x5C,true,1.25),
                (0x5D,true,1.25),(0x1D,true,1.25) },
        };

        // labels per layout, row-major, matching Rows
        // lengths exactly (test pins it).
        private static readonly Dictionary<string,
            string[][]> Labels = new()
        {
            ["qwerty"] = new[]
            {
                new[] { "`","1","2","3","4","5","6",
                    "7","8","9","0","-","=","bksp" },
                new[] { "tab","q","w","e","r","t","y",
                    "u","i","o","p","[","]","\\" },
                new[] { "caps","a","s","d","f","g","h",
                    "j","k","l",";","'","enter" },
                new[] { "shift","z","x","c","v","b",
                    "n","m",",",".","/","shift" },
                new[] { "ctrl","win","alt","space",
                    "alt","win","menu","ctrl" },
            },
            ["dvorak"] = new[]
            {
                new[] { "`","1","2","3","4","5","6",
                    "7","8","9","0","[","]","bksp" },
                new[] { "tab","'",",",".","p","y","f",
                    "g","c","r","l","/","=","\\" },
                new[] { "caps","a","o","e","u","i","d",
                    "h","t","n","s","-","enter" },
                new[] { "shift",";","q","j","k","x",
                    "b","m","w","v","z","shift" },
                new[] { "ctrl","win","alt","space",
                    "alt","win","menu","ctrl" },
            },
            ["colemak"] = new[]
            {
                new[] { "`","1","2","3","4","5","6",
                    "7","8","9","0","-","=","bksp" },
                new[] { "tab","q","w","f","p","g","j",
                    "l","u","y",";","[","]","\\" },
                new[] { "caps","a","r","s","t","d","h",
                    "n","e","i","o","'","enter" },
                new[] { "shift","z","x","c","v","b",
                    "k","m",",",".","/","shift" },
                new[] { "ctrl","win","alt","space",
                    "alt","win","menu","ctrl" },
            },
            ["qwertz"] = new[]
            {
                new[] { "^","1","2","3","4","5","6",
                    "7","8","9","0","ß","´","bksp" },
                new[] { "tab","q","w","e","r","t","z",
                    "u","i","o","p","ü","+","#" },
                new[] { "caps","a","s","d","f","g","h",
                    "j","k","l","ö","ä","enter" },
                new[] { "shift","y","x","c","v","b",
                    "n","m",",",".","-","shift" },
                new[] { "ctrl","win","alt","space",
                    "alt","win","menu","ctrl" },
            },
            ["azerty"] = new[]
            {
                new[] { "²","&","é","\"","'","(","-",
                    "è","_","ç","à",")","=","bksp" },
                new[] { "tab","a","z","e","r","t","y",
                    "u","i","o","p","^","$","*" },
                new[] { "caps","q","s","d","f","g","h",
                    "j","k","l","m","ù","enter" },
                new[] { "shift","w","x","c","v","b",
                    "n",",",";",":","!","shift" },
                new[] { "ctrl","win","alt","space",
                    "alt","win","menu","ctrl" },
            },
        };

        private static readonly Dictionary<string,
            IReadOnlyList<PetKeycap>> Cache = new();

        public static IReadOnlyList<PetKeycap> Caps(
            string layout)
        {
            layout = Normalize(layout);
            lock (Cache)
            {
                if (Cache.TryGetValue(layout, out var hit))
                    return hit;
                var labels = Labels[layout];
                var caps = new List<PetKeycap>();
                for (var r = 0; r < Rows.Length; r++)
                {
                    var x = 0.0;
                    for (var i = 0;
                         i < Rows[r].Length; i++)
                    {
                        var (scan, ext, w) = Rows[r][i];
                        caps.Add(new PetKeycap
                        {
                            Scan = scan,
                            Extended = ext,
                            Width = w,
                            Row = r,
                            X = x,
                            Label = labels[r][i],
                        });
                        x += w;
                    }
                }
                Cache[layout] = caps;
                return caps;
            }
        }

        public static double BoardUnits => 15;
        public static int BoardRows => Rows.Length;

        // scan identity -> cap in this layout; null =
        // not on the generic board (f-keys, nav
        // cluster, numpad): typing still counts for
        // the burst, no cap lights. honest, named.
        public static PetKeycap? CapFor(string layout,
            int scan, bool extended)
        {
            foreach (var cap in Caps(layout))
                if (cap.Scan == scan &&
                    cap.Extended == extended)
                    return cap;
            return null;
        }

        // vk fallback for the rare event with no scan
        // code: common keys only, position-approximate
        // (qwerty positions). returns (scan, extended)
        // or null.
        public static (int Scan, bool Extended)?
            ScanForVirtualKey(int vk)
        {
            // letters a-z sit at qwerty positions
            const string row1 = "qwertyuiop";
            const string row2 = "asdfghjkl";
            const string row3 = "zxcvbnm";
            if (vk >= 0x41 && vk <= 0x5A)
            {
                var ch = char.ToLowerInvariant(
                    (char)vk);
                var i = row1.IndexOf(ch);
                if (i >= 0) return (0x10 + i, false);
                i = row2.IndexOf(ch);
                if (i >= 0) return (0x1E + i, false);
                i = row3.IndexOf(ch);
                if (i >= 0) return (0x2C + i, false);
            }
            if (vk >= 0x31 && vk <= 0x39)
                return (0x02 + (vk - 0x31), false);
            return vk switch
            {
                0x30 => (0x0B, false),   // 0
                0x20 => (0x39, false),   // space
                0x0D => (0x1C, false),   // enter
                0x09 => (0x0F, false),   // tab
                0x08 => (0x0E, false),   // backspace
                0x1B => (0x01, false),   // esc (off-board)
                0x10 => (0x2A, false),   // shift
                0xA0 => (0x2A, false),
                0xA1 => (0x36, false),
                0x11 => (0x1D, false),   // ctrl
                0xA2 => (0x1D, false),
                0xA3 => (0x1D, true),
                0x12 => (0x38, false),   // alt
                0xA4 => (0x38, false),
                0xA5 => (0x38, true),
                0x14 => (0x3A, false),   // caps
                _ => null,
            };
        }
    }

    // keyboard as glyph cloud (oz dec 19 19:58 cst:
    // "keyboard should be a glyph cloud as well"):
    // caps are glyph-density clusters, not outlined
    // cells on a slab. density in board coordinates
    // (x key units 0..15, y row units 0..5): each cap
    // is a soft-edged rounded box, gaps between caps
    // fall to near void, board rim dissolves (no hard
    // rectangle), pressed cap = denser cluster (dip +
    // bar drawn by the canvas, non-colour cues).
    // pure function; canvas hash-culls + ramp-glyphs
    // it like the cloud/cat fields.
    public static class PetKeyboardCloud
    {
        // cap inset from its key-unit cell: the gap
        public const double GapUnits = 0.10;
        // soft edge width in key units
        public const double SoftUnits = 0.16;

        // keyboard brightness (oz dec 20 01:34 cst:
        // "keyboard form kinda dark"). cluster
        // lightness floor so the board reads on dark
        // desktops even at low battery brightness;
        // pct is [pet] keyboard_brightness.
        public const double LightFloor = 0.48;
        public static double LightFor(
            double battBrightness, double pct)
        {
            var light = 0.72 * battBrightness *
                Math.Max(0.25, pct / 100);
            return PetMath.Clamp(light,
                LightFloor, 0.92);
        }

        private static double BoxSdf(double px,
            double py, double cx, double cy,
            double hx, double hy)
        {
            var dx = Math.Abs(px - cx) - hx;
            var dy = Math.Abs(py - cy) - hy;
            var ox = Math.Max(dx, 0);
            var oy = Math.Max(dy, 0);
            return Math.Sqrt(ox * ox + oy * oy) +
                Math.Min(Math.Max(dx, dy), 0);
        }

        // density 0..1 at board point; pressed is a
        // predicate over cap identity (render state
        // only, same privacy shape as the machine).
        public static double Density(double bx,
            double by, string layout,
            Func<PetKeycap, bool> pressed)
        {
            var best = -1.0;
            foreach (var cap in
                     PetKeyboardLayouts.Caps(layout))
            {
                var cx = cap.X + cap.Width / 2;
                var cy = cap.Row + 0.5;
                var hx = cap.Width / 2 - GapUnits;
                var hy = 0.5 - GapUnits;
                var d = BoxSdf(bx, by, cx, cy, hx, hy);
                // headroom: unpressed caps top out
                // below 1 so pressed reads denser
                var density = PetMath.Clamp01(
                    0.5 - d / SoftUnits) * 0.85;
                if (pressed(cap))
                    density = PetMath.Clamp01(
                        density * 1.35 + 0.30);
                // label legibility (oz dec 19 20:22
                // cst: keycaps sometimes hard to
                // read): cluster calms behind the
                // label zone so glyphs don't fight
                // the letter; pressed calms less
                var ldx = (bx - cx) /
                    Math.Max(0.3, cap.Width * 0.32);
                var ldy = (by - cy) / 0.30;
                var labelZone = Math.Exp(
                    -(ldx * ldx + ldy * ldy));
                density *= 1 - (pressed(cap)
                    ? 0.25 : 0.5) * labelZone;
                if (density > best) best = density;
                if (best >= 1) break;
            }
            // rim dissolve: density falls off toward
            // the board edge so the cloud has no hard
            // rectangular boundary
            var edgeX = Math.Min(bx,
                PetKeyboardLayouts.BoardUnits - bx);
            var edgeY = Math.Min(by,
                PetKeyboardLayouts.BoardRows - by);
            var rim = PetMath.Clamp01(
                Math.Min(edgeX, edgeY) / 0.55);
            // outside the board the cloud dissolves
            // to void within half a key unit
            var outside = Math.Max(0,
                -Math.Min(edgeX, edgeY));
            var fade = PetMath.Clamp01(
                1 - outside / 0.5);
            return best * (0.35 + 0.65 * rim) *
                fade;
        }
    }

    public enum PetKeyboardPhase
    {
        Cat, MorphIn, Keyboard, MorphOut,
    }

    // config snapshot the pet hands the machine each
    // feed/tick; values come from [pet] keyboard_*
    // settings (nothing hardcoded in the machine).
    public readonly struct PetKeyboardConfig
    {
        public readonly double ProbabilityPct;
        public readonly double CooldownSec;
        public readonly double IdleSec;
        public readonly double MaxSec;
        public readonly int BurstKeys;
        public readonly double BurstWindowMs;
        public readonly double MorphMs;
        public readonly double PressMs;
        public PetKeyboardConfig(double probabilityPct,
            double cooldownSec, double idleSec,
            double maxSec, int burstKeys,
            double burstWindowMs, double morphMs,
            double pressMs)
        {
            ProbabilityPct = probabilityPct;
            CooldownSec = cooldownSec;
            IdleSec = idleSec;
            MaxSec = maxSec;
            BurstKeys = burstKeys;
            BurstWindowMs = burstWindowMs;
            MorphMs = morphMs;
            PressMs = pressMs;
        }
    }

    public sealed class PetKeyboardTransform
    {
        // gates, set by the pet/shell each frame.
        // opt-in default off lives in settings; the
        // machine additionally refuses everything
        // while any gate is closed.
        public bool OptIn;
        public bool Ceremony;
        public bool Fullscreen;
        public bool ExclusiveAct;
        public bool ReducedMotion;
        public double EditorWeightPct = 100;
        public BatteryParams? Batt;

        public PetKeyboardPhase Phase { get; private set; }
            = PetKeyboardPhase.Cat;
        // 0 = cat form, 1 = keyboard form
        public double Envelope { get; private set; }

        // currently pressed caps: identity -> expiry
        // (key-up or press tail, whichever first).
        // render state only; see privacy note above.
        private readonly Dictionary<(int, bool), long>
            _pressed = new();
        // physically held caps (nkro): repeat
        // detection is held-set membership, lit
        // expiry is separate (tail from key-up)
        private readonly HashSet<(int, bool)>
            _held = new();
        // burst timing only: key-down timestamps,
        // bounded, no identity.
        private readonly List<long> _burstTimes = new();
        private long _phaseStartMs;
        private long _transformStartMs;
        private long _lastActivityMs;
        private long _cooldownUntilMs;
        private long _retryAfterMs;
        // manual preview (palette pet.preview):
        // board shown by explicit user trigger with
        // no key observation at all; opt-in gate is
        // bypassed for the form only, ceremony /
        // fullscreen still end it, keycap feeding
        // still requires opt-in
        private long _previewUntilMs;

        public bool Active =>
            Phase is PetKeyboardPhase.MorphIn or
                PetKeyboardPhase.Keyboard;
        public bool FormVisible => Envelope > 0.001;

        // visible indicator while the observer is
        // live (opt-in on, no ceremony): a small
        // badge on the cat, the board itself while
        // transformed. shape, never colour-only.
        public bool IndicatorVisible =>
            OptIn && !Ceremony && !Fullscreen;

        private bool GatesOpen =>
            (OptIn || _previewUntilMs > 0) &&
            !Ceremony && !Fullscreen &&
            !ExclusiveAct;

        // transform chance per qualified burst:
        // config base %, editor weight scales (0 =
        // never, exactly), battery-tilted like the
        // toy-catch/carry chances (energy/pace up,
        // droop down). bounded 0..1 at extremes.
        public static double TransformChance(
            double basePct, double editorWeightPct,
            BatteryParams? batt)
        {
            if (!(editorWeightPct > 0)) return 0;
            var chance = PetMath.Clamp(basePct, 0, 100)
                / 100 * PetMath.Clamp(editorWeightPct,
                    0, 300) / 100;
            if (batt != null)
                chance += 0.20 * (batt.Energy - 0.45) +
                    0.12 * batt.Pace -
                    0.25 * batt.Droop;
            return PetMath.Clamp(chance, 0, 1);
        }

        // one keycap event from the shell observer.
        // returns a fixed transition string for the
        // log, or null. never returns key data.
        public string? FeedKeycap(int scan,
            bool extended, bool down, long nowMs,
            PetKeyboardConfig cfg, Func<double> rng)
        {
            if (!OptIn || Ceremony || Fullscreen)
            {
                // gates closed mid-form: end now, drop
                // everything, forward nothing. morph-
                // out already ending: stay silent, do
                // not re-arm cooldown per keystroke
                if (Active)
                    return End(nowMs, cfg,
                        "keyboard transform off (gate)");
                _pressed.Clear(); _held.Clear();
                _burstTimes.Clear();
                return null;
            }
            var id = (scan, extended);
            if (!down)
            {
                // nkro (oz dec 20 01:42 cst): held
                // keys stay lit while held; press
                // tail starts at key-up, not key-down
                // (autorepeat only repeats last key,
                // so tail-from-down expired chords)
                _held.Remove(id);
                _pressed.Remove(id);
                return null;
            }
            // repeat = same cap still within its press
            // tail; an expired entry is a fresh press
            // (no tick may have run to prune it)
            var repeat = _held.Contains(id) &&
                _pressed.TryGetValue(id,
                    out var exp) && exp > nowMs;
            _held.Add(id);
            // press tail: cap stays lit briefly even
            // if the key-up is missed (focus change,
            // ceremony gate), then identity is gone
            // nkro: no simultaneous cap; every
            // key-down refreshes all held caps'
            // lit window, so a chord stays lit
            // while typing (autorepeat only
            // repeats the last key). static hold
            // past the tail expires identity --
            // privacy shape unchanged.
            var tail = (long)Math.Max(50,
                cfg.PressMs);
            foreach (var k in _pressed.Keys
                         .ToList())
                if (_held.Contains(k) &&
                    _pressed[k] > nowMs)
                    _pressed[k] = nowMs + tail;
            _pressed[id] = nowMs + tail;
            _lastActivityMs = nowMs;
            if (Active) return null;
            if (repeat || ExclusiveAct) return null;
            if (Phase == PetKeyboardPhase.MorphOut)
                return null;
            if (nowMs < _cooldownUntilMs ||
                nowMs < _retryAfterMs)
                return null;
            // burst = burst_keys fresh key-downs
            // inside the window (timing/count only)
            _burstTimes.Add(nowMs);
            var window = Math.Max(100, cfg.BurstWindowMs);
            _burstTimes.RemoveAll(
                t => nowMs - t > window);
            var need = Math.Max(2, cfg.BurstKeys);
            if (_burstTimes.Count < need) return null;
            _burstTimes.Clear();
            var chance = TransformChance(
                cfg.ProbabilityPct, EditorWeightPct,
                Batt);
            if (rng() >= chance)
            {
                // failed roll: a fresh burst must
                // form, not a re-roll per keystroke
                _retryAfterMs = nowMs + (long)window;
                return null;
            }
            Phase = ReducedMotion
                ? PetKeyboardPhase.Keyboard
                : PetKeyboardPhase.MorphIn;
            _phaseStartMs = nowMs;
            _transformStartMs = nowMs;
            if (ReducedMotion) Envelope = 1;
            return "keyboard transform on";
        }

        // frame tick: morph envelope, press expiry,
        // typing-idle / max-duration return to cat.
        public string? Tick(long nowMs,
            PetKeyboardConfig cfg)
        {
            // press tails expire identity on time
            if (_pressed.Count > 0)
            {
                var stale = _pressed
                    .Where(kv => kv.Value <= nowMs)
                    .Select(kv => kv.Key).ToList();
                foreach (var k in stale)
                {
                    _pressed.Remove(k);
                    _held.Remove(k);
                }
            }
            if (!GatesOpen && Active)
                return End(nowMs, cfg,
                    "keyboard transform off (gate)");
            switch (Phase)
            {
                case PetKeyboardPhase.MorphIn:
                {
                    var morph = Math.Max(1, cfg.MorphMs);
                    Envelope = PetMath.Clamp01(
                        (nowMs - _phaseStartMs) / morph);
                    if (Envelope >= 1)
                        Phase = PetKeyboardPhase.Keyboard;
                    break;
                }
                case PetKeyboardPhase.Keyboard:
                {
                    Envelope = 1;
                    var idleMs = Math.Max(250,
                        cfg.IdleSec * 1000);
                    var maxMs = Math.Max(idleMs,
                        cfg.MaxSec * 1000);
                    if (nowMs - _lastActivityMs >= idleMs)
                        return End(nowMs, cfg,
                            "keyboard transform off " +
                            "(typing idle)");
                    if (nowMs - _transformStartMs >=
                        maxMs)
                        return End(nowMs, cfg,
                            "keyboard transform off " +
                            "(max duration)");
                    break;
                }
                case PetKeyboardPhase.MorphOut:
                {
                    var morph = Math.Max(1, cfg.MorphMs);
                    Envelope = PetMath.Clamp01(1 -
                        (nowMs - _phaseStartMs) / morph);
                    if (Envelope <= 0)
                    {
                        Phase = PetKeyboardPhase.Cat;
                        _pressed.Clear(); _held.Clear();
                    }
                    break;
                }
            }
            return null;
        }

        private string End(long nowMs,
            PetKeyboardConfig cfg, string why)
        {
            // identity dropped at end, not at morph
            // completion: the morph-out frame shows
            // an unlit board, never the last keys
            _pressed.Clear(); _held.Clear();
            _burstTimes.Clear();
            _previewUntilMs = 0;
            _cooldownUntilMs = nowMs +
                (long)(Math.Max(0, cfg.CooldownSec) *
                    1000);
            if (ReducedMotion || Envelope <= 0.001)
            {
                Phase = PetKeyboardPhase.Cat;
                Envelope = 0;
            }
            else
            {
                Phase = PetKeyboardPhase.MorphOut;
                _phaseStartMs = nowMs;
            }
            return why;
        }

        // manual preview trigger: morph in now,
        // hold until previewMs passes (typing, if
        // opt-in is on, extends via activity as
        // usual). returns fixed transition string.
        public string? ForcePreview(long nowMs,
            PetKeyboardConfig cfg, double previewMs)
        {
            if (Ceremony || Fullscreen ||
                ExclusiveAct)
                return null;
            _previewUntilMs = nowMs +
                (long)Math.Max(1000, previewMs);
            _lastActivityMs = _previewUntilMs -
                (long)(Math.Max(250, cfg.IdleSec *
                    1000));
            _transformStartMs = nowMs;
            Phase = ReducedMotion
                ? PetKeyboardPhase.Keyboard
                : PetKeyboardPhase.MorphIn;
            _phaseStartMs = nowMs;
            if (ReducedMotion) Envelope = 1;
            return "keyboard transform on (preview)";
        }

        // hard reset (settings off, hide, drain,
        // exclusive act, explode): cat form now,
        // nothing retained. cooldown is NOT armed
        // here; End() owns cooldown, a user toggle
        // off/on should not punish with a wait.
        public void Reset()
        {
            Phase = PetKeyboardPhase.Cat;
            Envelope = 0;
            _pressed.Clear(); _held.Clear();
            _burstTimes.Clear();
            _previewUntilMs = 0;
        }

        public bool IsPressed(int scan, bool extended,
            long nowMs) =>
            _pressed.TryGetValue((scan, extended),
                out var expiry) && expiry > nowMs;

        public int PressedCount(long nowMs) =>
            _pressed.Count(kv => kv.Value > nowMs);

        // audit surface: everything the machine would
        // ever say about itself, for log/snapshot
        // scans. fixed vocabulary, no key data --
        // tests feed a known sequence and assert none
        // of it appears here or in transitions.
        public string DescribeForAudit() =>
            "keyboard phase=" + Phase +
            " envelope=" +
            Envelope.ToString("0.00",
                System.Globalization.CultureInfo
                    .InvariantCulture) +
            " pressed=" + _pressed.Count +
            " burst=" + _burstTimes.Count;
    }
}
