using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Midi
{
    // la.midi typing keyboard (oz dec 21 2026
    // 02:16-02:17 cst): trackist's two
    // geometries, ported from js/keyboard.js
    // so the mapping is provable without a
    // window or a midi port (core tests carry
    // the trackist test vectors verbatim).
    //
    //  - regular piano (mode 'chromatic', the
    //    no-scale selection): piano geometry
    //    with accidentals, two octaves, z-/
    //    lower and q-p upper, whites on the
    //    letter row, sharps above.
    //  - scale playing (every other mode,
    //    incl. flat chromatic): straight
    //    degree rows, zaq1 = root of
    //    successive octaves:
    //      1234567890-=  root +3 octaves
    //      qwertyuiop[]  root +2
    //      asdfghjkl;'   root +1
    //      zxcvbnm,./    root, current octave
    //    each key right is the next scale
    //    degree, wrapping into the next
    //    octave past the scale length.
    //
    // both share one root/octave state: z
    // sounds root at the current octave.
    // kp4/kp6 transpose the root, kp2/kp8
    // shift the octave. keys are physical
    // positions (e.code names: KeyZ, Digit1,
    // Comma...), so rows follow hardware,
    // not the printed layout; the module
    // translates wpf keys to codes by scan
    // code. notes outside midi 0..119 never
    // sound (trackist range; 120 is OFF
    // there) -- no clamping to a wrong pitch.
    //
    // context difference from trackist, named:
    // trackist has no armed state (the note
    // lane is the keyboard). the deck has no
    // note lane, so capture is explicit: the
    // window arms, esc/focus-loss disarms,
    // and only then do keys reach this
    // engine. no appbar/pet badge either way
    // (oz dec 13 no-badge rule stands); the
    // window itself shows armed/mode/root/
    // octave/held.
    public static class MidiKeyboard
    {
        public const int MidiMin = 0;
        public const int MidiMax = 119;
        public const int OctaveMin = 0;
        public const int OctaveMax = 8;

        // scale-mode rows, bottom first; index
        // in row = degree index (trackist
        // SCALE_ROWS verbatim)
        public static readonly string[][] ScaleRows =
        {
            new[]
            {
                "KeyZ", "KeyX", "KeyC", "KeyV",
                "KeyB", "KeyN", "KeyM", "Comma",
                "Period", "Slash",
            },
            new[]
            {
                "KeyA", "KeyS", "KeyD", "KeyF",
                "KeyG", "KeyH", "KeyJ", "KeyK",
                "KeyL", "Semicolon", "Quote",
            },
            new[]
            {
                "KeyQ", "KeyW", "KeyE", "KeyR",
                "KeyT", "KeyY", "KeyU", "KeyI",
                "KeyO", "KeyP", "BracketLeft",
                "BracketRight",
            },
            new[]
            {
                "Digit1", "Digit2", "Digit3",
                "Digit4", "Digit5", "Digit6",
                "Digit7", "Digit8", "Digit9",
                "Digit0", "Minus", "Equal",
            },
        };

        // regular piano: code -> semitones
        // above base (trackist REGULAR_MAP
        // verbatim; lower z-/ whites
        // zxcvbnm,./ sharps s d g h j l ;,
        // upper q-p whites, sharps 2 3 5 6 7
        // 9 0)
        public static readonly
            IReadOnlyDictionary<string, int>
            RegularMap = new Dictionary<string, int>
            {
                ["KeyZ"] = 0, ["KeyS"] = 1,
                ["KeyX"] = 2, ["KeyD"] = 3,
                ["KeyC"] = 4, ["KeyV"] = 5,
                ["KeyG"] = 6, ["KeyB"] = 7,
                ["KeyH"] = 8, ["KeyN"] = 9,
                ["KeyJ"] = 10, ["KeyM"] = 11,
                ["Comma"] = 12, ["KeyL"] = 13,
                ["Period"] = 14,
                ["Semicolon"] = 15, ["Slash"] = 16,
                ["KeyQ"] = 12, ["Digit2"] = 13,
                ["KeyW"] = 14, ["Digit3"] = 15,
                ["KeyE"] = 16, ["KeyR"] = 17,
                ["Digit5"] = 18, ["KeyT"] = 19,
                ["Digit6"] = 20, ["KeyY"] = 21,
                ["Digit7"] = 22, ["KeyU"] = 23,
                ["KeyI"] = 24, ["Digit9"] = 25,
                ["KeyO"] = 26, ["Digit0"] = 27,
                ["KeyP"] = 28,
            };

        private static readonly Dictionary<string,
            (int OctaveOffset, int DegreeIndex)>
            ScaleKeyPos = BuildScaleKeyPos();

        private static Dictionary<string,
            (int, int)> BuildScaleKeyPos()
        {
            var map = new Dictionary<string,
                (int, int)>();
            for (int row = 0;
                 row < ScaleRows.Length; row++)
                for (int i = 0;
                     i < ScaleRows[row].Length; i++)
                    map[ScaleRows[row][i]] = (row, i);
            return map;
        }

        public static bool IsScaleMode(
            string? modeId) =>
            !string.Equals(modeId,
                MidiScales.RegularPianoId,
                StringComparison.OrdinalIgnoreCase);

        public static int ClampOctave(int octave) =>
            Math.Max(OctaveMin,
                Math.Min(OctaveMax, octave));

        // transpose root by delta semitones;
        // wrapping b->c bumps the octave (c->b
        // drops it) so the board moves one
        // semitone instead of jumping eleven;
        // at the octave clamp the root still
        // wraps, octave stays (trackist
        // transposeRoot verbatim)
        public static (int Root, int Octave)
            TransposeRoot(int root, int octave,
                int delta)
        {
            int nextRoot = root + delta;
            int nextOctave = octave;
            while (nextRoot > 11)
            {
                nextRoot -= 12;
                nextOctave++;
            }
            while (nextRoot < 0)
            {
                nextRoot += 12;
                nextOctave--;
            }
            return (nextRoot,
                ClampOctave(nextOctave));
        }

        private static int? InRange(int midi) =>
            midi >= MidiMin && midi <= MidiMax
                ? midi
                : (int?)null;

        // midi note for a physical key, or
        // null when the key is outside the
        // active geometry or the note is out
        // of range (trackist noteForKey)
        public static int? NoteForKey(string code,
            MidiScale scale, int root, int octave)
        {
            int baseNote = octave * 12 + root;
            if (scale.IsRegularPiano)
            {
                return RegularMap.TryGetValue(code,
                        out var semi)
                    ? InRange(baseNote + semi)
                    : null;
            }
            if (!ScaleKeyPos.TryGetValue(code,
                    out var pos) ||
                scale.Semitones.Length == 0)
                return null;
            int len = scale.Semitones.Length;
            return InRange(baseNote +
                pos.OctaveOffset * 12 +
                pos.DegreeIndex / len * 12 +
                scale.Semitones[
                    pos.DegreeIndex % len]);
        }

        // is this key part of the active
        // geometry at all (even out of range)?
        // distinguishes "swallow" from "let it
        // type" in the window
        public static bool IsMappedKey(string code,
            MidiScale scale) =>
            scale.IsRegularPiano
                ? RegularMap.ContainsKey(code)
                : ScaleKeyPos.ContainsKey(code);

        // keypad control keys, both geometries
        // (trackist KEYPAD): kp2/kp8 octave,
        // kp4/kp6 transpose root
        public static bool TryKeypad(string code,
            out string kind, out int delta)
        {
            kind = "";
            delta = 0;
            switch (code)
            {
                case "Numpad2":
                    kind = "octave"; delta = -1;
                    return true;
                case "Numpad8":
                    kind = "octave"; delta = 1;
                    return true;
                case "Numpad4":
                    kind = "transpose"; delta = -1;
                    return true;
                case "Numpad6":
                    kind = "transpose"; delta = 1;
                    return true;
                default:
                    return false;
            }
        }

        // note-off keys (trackist OFF): backslash
        // + kp0 in both geometries, legacy a/1
        // in regular piano only (in scale mode
        // they are octave roots). deck meaning:
        // release everything held (no pattern
        // to write OFF into).
        public static bool IsOffKey(string code,
            MidiScale scale) =>
            code == "Backslash" ||
            code == "Numpad0" ||
            (scale.IsRegularPiano &&
             (code == "KeyA" || code == "Digit1"));

        // display label for a physical code
        // (key map rows in the window)
        public static string KeyLabel(string code)
        {
            if (code.StartsWith("Key",
                    StringComparison.Ordinal))
                return code.Substring(3)
                    .ToLowerInvariant();
            if (code.StartsWith("Digit",
                    StringComparison.Ordinal))
                return code.Substring(5);
            switch (code)
            {
                case "Comma": return ",";
                case "Period": return ".";
                case "Slash": return "/";
                case "Semicolon": return ";";
                case "Quote": return "'";
                case "BracketLeft": return "[";
                case "BracketRight": return "]";
                case "Minus": return "-";
                case "Equal": return "=";
                case "Backslash": return "\\";
                default: return code;
            }
        }

        // key-map rows for display, top row
        // first, as (key label, note name or
        // "--" out of range / unmapped)
        public static List<List<(string Key,
            string Note)>> KeyMapRows(
            MidiScale scale, int root, int octave)
        {
            var rows = new List<List<(string,
                string)>>();
            if (scale.IsRegularPiano)
            {
                // two piano rows: upper octave
                // (digits/q-p) over lower (a-row
                // sharps + z-/ whites), in
                // physical left-to-right order
                rows.Add(Row(new[]
                {
                    "Digit1", "Digit2", "KeyW",
                    "Digit3", "KeyE", "KeyR",
                    "Digit5", "KeyT", "Digit6",
                    "KeyY", "Digit7", "KeyU",
                    "KeyI", "Digit9", "KeyO",
                    "Digit0", "KeyP",
                }, scale, root, octave));
                rows.Add(Row(new[]
                {
                    "KeyA", "KeyS", "KeyX",
                    "KeyD", "KeyC", "KeyV",
                    "KeyG", "KeyB", "KeyH",
                    "KeyN", "KeyJ", "KeyM",
                    "Comma", "KeyL", "Period",
                    "Semicolon", "Slash",
                }, scale, root, octave));
                rows.Add(Row(new[]
                {
                    "KeyZ", "KeyX", "KeyC",
                    "KeyV", "KeyB", "KeyN",
                    "KeyM", "Comma", "Period",
                    "Slash",
                }, scale, root, octave));
                return rows;
            }
            for (int r = ScaleRows.Length - 1;
                 r >= 0; r--)
                rows.Add(Row(ScaleRows[r], scale,
                    root, octave));
            return rows;
        }

        private static List<(string, string)> Row(
            string[] codes, MidiScale scale,
            int root, int octave) =>
            codes.Select(code =>
            {
                var midi = NoteForKey(code, scale,
                    root, octave);
                return (KeyLabel(code),
                    midi.HasValue
                        ? MidiRoot.NoteName(
                            midi.Value)
                        : "--");
            }).ToList();
    }

    // where notes go. the module's winmm
    // output implements this; core tests use
    // a recording fake. AllNotesOff is the
    // panic path (cc123 on the wire).
    public interface IMidiNoteSink
    {
        void NoteOn(int midi, int velocity);
        void NoteOff(int midi);
        void AllNotesOff();
    }

    // the sounding state machine: mode/root/
    // octave + held keys -> sink calls, with
    // the stuck-note rule as the invariant:
    // every note-on is matched by a note-off
    // on key release, and ANY state change
    // that would orphan a held note (octave,
    // transpose, mode, root, disarm, panic,
    // drain) releases everything first.
    // two keys sounding the same pitch
    // refcount: the pitch stops when the
    // last key lifts, never before.
    public sealed class MidiKeyboardEngine
    {
        private readonly IMidiNoteSink _sink;
        // physical code -> sounding midi
        private readonly Dictionary<string, int>
            _held = new Dictionary<string, int>();
        // midi -> keys holding it
        private readonly Dictionary<int, int>
            _pitchRefs = new Dictionary<int, int>();

        public MidiScale Scale { get; private set; }
        public int Root { get; private set; }
        public int Octave { get; private set; }
        public int Velocity { get; private set; }

        public MidiKeyboardEngine(
            IMidiNoteSink sink, MidiScale scale,
            int root, int octave, int velocity)
        {
            _sink = sink;
            Scale = scale;
            Root = ((root % 12) + 12) % 12;
            Octave = MidiKeyboard.ClampOctave(
                octave);
            Velocity = ClampVelocity(velocity);
        }

        public static int ClampVelocity(int v) =>
            Math.Max(1, Math.Min(127, v));

        public IReadOnlyList<int> HeldNotes =>
            _pitchRefs.Keys.OrderBy(m => m)
                .ToList();

        public bool AnyHeld => _held.Count > 0;

        // one keydown. repeat = os auto-repeat
        // (held key sustains, never retriggers).
        // returns what happened for the window
        // status line: note/off/octave/
        // transpose/ignore/unmapped.
        public string KeyDown(string code,
            bool repeat)
        {
            if (MidiKeyboard.TryKeypad(code,
                    out var kind, out var delta))
            {
                if (repeat) return "ignore";
                if (kind == "octave")
                    ShiftOctave(delta);
                else
                    Transpose(delta);
                return kind;
            }
            if (MidiKeyboard.IsOffKey(code, Scale))
            {
                if (repeat) return "ignore";
                ReleaseAll(panic: false);
                return "off";
            }
            if (!MidiKeyboard.IsMappedKey(code,
                    Scale))
                return "unmapped";
            if (repeat || _held.ContainsKey(code))
                return "ignore";
            var midi = MidiKeyboard.NoteForKey(
                code, Scale, Root, Octave);
            if (!midi.HasValue) return "ignore";
            _held[code] = midi.Value;
            _pitchRefs.TryGetValue(midi.Value,
                out var refs);
            _pitchRefs[midi.Value] = refs + 1;
            if (refs == 0)
                _sink.NoteOn(midi.Value, Velocity);
            return "note";
        }

        public string KeyUp(string code)
        {
            if (!_held.TryGetValue(code,
                    out var midi))
                return "unmapped";
            _held.Remove(code);
            ReleasePitch(midi);
            return "note";
        }

        private void ReleasePitch(int midi)
        {
            if (!_pitchRefs.TryGetValue(midi,
                    out var refs))
                return;
            if (refs <= 1)
            {
                _pitchRefs.Remove(midi);
                _sink.NoteOff(midi);
            }
            else
            {
                _pitchRefs[midi] = refs - 1;
            }
        }

        // release every held note. panic also
        // sends all-notes-off (cc123) for
        // anything the tracker somehow missed
        // (port switch, drain, disarm).
        public void ReleaseAll(bool panic)
        {
            var pitches = _pitchRefs.Keys
                .OrderBy(m => m).ToList();
            _held.Clear();
            _pitchRefs.Clear();
            foreach (var midi in pitches)
                _sink.NoteOff(midi);
            if (panic)
                _sink.AllNotesOff();
        }

        // state changes release first: a held
        // key's pitch belongs to the old
        // geometry, and its keyup would
        // otherwise release a pitch that never
        // sounded (or miss the one that did)
        public void ShiftOctave(int delta)
        {
            int next = MidiKeyboard.ClampOctave(
                Octave + delta);
            if (next == Octave) return;
            ReleaseAll(panic: false);
            Octave = next;
        }

        public void Transpose(int delta)
        {
            var (root, octave) =
                MidiKeyboard.TransposeRoot(Root,
                    Octave, delta);
            if (root == Root && octave == Octave)
                return;
            ReleaseAll(panic: false);
            Root = root;
            Octave = octave;
        }

        public void SetMode(MidiScale scale)
        {
            if (scale.Id == Scale.Id) return;
            ReleaseAll(panic: false);
            Scale = scale;
        }

        public void SetRootOctave(int root,
            int octave)
        {
            root = ((root % 12) + 12) % 12;
            octave = MidiKeyboard.ClampOctave(
                octave);
            if (root == Root && octave == Octave)
                return;
            ReleaseAll(panic: false);
            Root = root;
            Octave = octave;
        }

        public void SetVelocity(int velocity) =>
            Velocity = ClampVelocity(velocity);

        // disarm / focus loss / drain: nothing
        // may keep sounding once capture ends
        public void Disarm() =>
            ReleaseAll(panic: true);
    }
}
