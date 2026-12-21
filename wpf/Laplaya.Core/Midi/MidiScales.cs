using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Midi
{
    // la.midi scale library (oz dec 21 2026
    // 02:16-02:17 cst: typing keyboard modes
    // from trackist, as a deck submodule).
    // ported from trackist js/scales.js +
    // js/keyboard.js (renoise-tracker tree):
    // same ids, names, groups, degree strings,
    // so a mode picked here means the same
    // geometry there. 'chromatic' is the
    // no-scale selection (regular piano
    // geometry, historical id kept);
    // 'chromatic-flat' is a real 12-degree
    // scale laid out as straight degree rows.
    // degree labels stay ascii (b2, #4) like
    // trackist: bundled fonts lack the flat/
    // sharp glyphs.
    public sealed class MidiScale
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public string Group { get; init; } = "";
        // degree labels, root first ("1 b2 2")
        public string[] Degrees { get; init; } =
            Array.Empty<string>();
        // semitone offset per degree, parallel
        // to Degrees (12-tone only, like
        // trackist v1; cents groundwork there
        // does not cross until it sounds here)
        public int[] Semitones { get; init; } =
            Array.Empty<int>();

        public bool IsRegularPiano =>
            Id == MidiScales.RegularPianoId;
    }

    public static class MidiScales
    {
        public const string RegularPianoId =
            "chromatic";
        public const string FlatChromaticId =
            "chromatic-flat";
        public const string DefaultModeId =
            RegularPianoId;

        // degree label -> semitones from root
        // (trackist DEGREE_SEMITONES verbatim,
        // enharmonic spellings included)
        private static readonly
            Dictionary<string, int> DegreeSemitones =
            new Dictionary<string, int>
            {
                ["1"] = 0, ["b2"] = 1, ["2"] = 2,
                ["#2"] = 3, ["b3"] = 3, ["3"] = 4,
                ["b4"] = 4, ["4"] = 5, ["#4"] = 6,
                ["b5"] = 6, ["5"] = 7, ["#5"] = 8,
                ["b6"] = 8, ["6"] = 9, ["#6"] = 10,
                ["b7"] = 10, ["7"] = 11,
            };

        private static MidiScale S(string id,
            string name, string group,
            string degrees)
        {
            var labels = degrees.Split(' ');
            return new MidiScale
            {
                Id = id,
                Name = name,
                Group = group,
                Degrees = labels,
                Semitones = labels.Select(d =>
                    DegreeSemitones.TryGetValue(d,
                        out var semi)
                        ? semi
                        : throw new
                            InvalidOperationException(
                            "scale " + id +
                            ": unknown degree " + d))
                    .ToArray(),
            };
        }

        private const string Modes =
            "modes of major";
        private const string Minor =
            "minor variants and modes";
        private const string Harmonic =
            "harmonic major / double harmonic";
        private const string Penta =
            "pentatonic / blues / japanese / folk";
        private const string Symmetric =
            "symmetric / jazz";

        // trackist SCALES order verbatim (50):
        // regular piano + flat chromatic first,
        // then the named library
        public static readonly
            IReadOnlyList<MidiScale> All = new[]
        {
            S("chromatic", "regular piano",
                "chromatic",
                "1 b2 2 b3 3 4 b5 5 b6 6 b7 7"),
            S("chromatic-flat",
                "chromatic (flat)", "chromatic",
                "1 b2 2 b3 3 4 b5 5 b6 6 b7 7"),
            S("ionian", "ionian / major", Modes,
                "1 2 3 4 5 6 7"),
            S("dorian", "dorian", Modes,
                "1 2 b3 4 5 6 b7"),
            S("phrygian", "phrygian", Modes,
                "1 b2 b3 4 5 b6 b7"),
            S("lydian", "lydian", Modes,
                "1 2 3 #4 5 6 7"),
            S("mixolydian", "mixolydian", Modes,
                "1 2 3 4 5 6 b7"),
            S("aeolian",
                "aeolian / natural minor", Modes,
                "1 2 b3 4 5 b6 b7"),
            S("locrian", "locrian", Modes,
                "1 b2 b3 4 b5 b6 b7"),
            S("harmonic-minor", "harmonic minor",
                Minor, "1 2 b3 4 5 b6 7"),
            S("melodic-minor", "melodic minor",
                Minor, "1 2 b3 4 5 6 7"),
            S("dorian-b2", "dorian b2", Minor,
                "1 b2 b3 4 5 6 b7"),
            S("lydian-augmented",
                "lydian augmented", Minor,
                "1 2 3 #4 #5 6 7"),
            S("lydian-dominant",
                "lydian dominant", Minor,
                "1 2 3 #4 5 6 b7"),
            S("mixolydian-b6",
                "mixolydian b6 / hindu", Minor,
                "1 2 3 4 5 b6 b7"),
            S("locrian-natural-2",
                "locrian natural 2 / " +
                "half-diminished", Minor,
                "1 2 b3 4 b5 b6 b7"),
            S("altered",
                "altered / super locrian", Minor,
                "1 b2 b3 b4 b5 b6 b7"),
            S("locrian-natural-6",
                "locrian natural 6", Minor,
                "1 b2 b3 4 b5 6 b7"),
            S("ionian-augmented",
                "ionian augmented", Minor,
                "1 2 3 4 #5 6 7"),
            S("ukrainian-dorian",
                "ukrainian dorian / romanian " +
                "minor", Minor,
                "1 2 b3 #4 5 6 b7"),
            S("phrygian-dominant",
                "phrygian dominant / spanish / " +
                "hijaz", Minor,
                "1 b2 3 4 5 b6 b7"),
            S("lydian-sharp-2", "lydian #2", Minor,
                "1 #2 3 #4 5 6 7"),
            S("harmonic-major", "harmonic major",
                Harmonic, "1 2 3 4 5 b6 7"),
            S("double-harmonic",
                "double harmonic / byzantine",
                Harmonic, "1 b2 3 4 5 b6 7"),
            S("hungarian-minor",
                "hungarian minor", Harmonic,
                "1 2 b3 #4 5 b6 7"),
            S("hungarian-major",
                "hungarian major", Harmonic,
                "1 #2 3 #4 5 6 b7"),
            S("neapolitan-major",
                "neapolitan major", Harmonic,
                "1 b2 b3 4 5 6 7"),
            S("neapolitan-minor",
                "neapolitan minor", Harmonic,
                "1 b2 b3 4 5 b6 7"),
            S("persian", "persian", Harmonic,
                "1 b2 3 4 b5 b6 7"),
            // trackist flags this degree set as
            // oz-approved over the major-locrian
            // reading; kept as approved
            S("arabian", "arabian", Harmonic,
                "1 2 3 4 b5 6 b7"),
            S("enigmatic", "enigmatic", Harmonic,
                "1 b2 3 #4 #5 #6 7"),
            S("prometheus", "prometheus",
                Harmonic, "1 2 3 #4 6 b7"),
            S("major-pentatonic",
                "major pentatonic", Penta,
                "1 2 3 5 6"),
            S("minor-pentatonic",
                "minor pentatonic", Penta,
                "1 b3 4 5 b7"),
            S("minor-blues", "minor blues", Penta,
                "1 b3 4 b5 5 b7"),
            S("major-blues", "major blues", Penta,
                "1 2 b3 3 5 6"),
            S("egyptian", "egyptian", Penta,
                "1 2 4 5 b7"),
            S("hirajoshi", "hirajoshi", Penta,
                "1 2 b3 5 b6"),
            S("in", "in / miyako-bushi", Penta,
                "1 b2 4 5 b6"),
            S("yo", "yo", Penta, "1 2 4 5 6"),
            S("iwato", "iwato", Penta,
                "1 b2 4 b5 b7"),
            S("kumoi", "kumoi", Penta,
                "1 2 b3 5 6"),
            S("whole-tone", "whole tone",
                Symmetric, "1 2 3 #4 #5 b7"),
            S("diminished-half-whole",
                "diminished half-whole", Symmetric,
                "1 b2 b3 3 #4 5 6 b7"),
            S("diminished-whole-half",
                "diminished whole-half", Symmetric,
                "1 2 b3 4 b5 b6 6 7"),
            S("augmented", "augmented", Symmetric,
                "1 b3 3 5 #5 7"),
            S("bebop-dominant", "bebop dominant",
                Symmetric, "1 2 3 4 5 6 b7 7"),
            S("bebop-major", "bebop major",
                Symmetric, "1 2 3 4 5 #5 6 7"),
            S("bebop-minor", "bebop minor",
                Symmetric, "1 2 b3 3 4 5 6 b7"),
            S("tritone", "tritone", Symmetric,
                "1 b2 3 b5 5 b7"),
        };

        public static MidiScale? ById(string? id) =>
            All.FirstOrDefault(s =>
                string.Equals(s.Id, (id ?? "").Trim(),
                    StringComparison
                        .OrdinalIgnoreCase));

        // unknown id falls back to regular
        // piano, named by the caller (config
        // warns; the window shows the mode it
        // actually runs)
        public static MidiScale ByIdOrDefault(
            string? id) =>
            ById(id) ?? All[0];

        public static string[] Ids =>
            All.Select(s => s.Id).ToArray();
    }

    // root pitch class 0..11 <-> name. sharps
    // only, trackist spelling (F#, never Gb);
    // flat spellings parse too so ini
    // root=Eb means what oz typed.
    public static class MidiRoot
    {
        public static readonly string[] Names =
        {
            "C", "C#", "D", "D#", "E", "F",
            "F#", "G", "G#", "A", "A#", "B",
        };

        public static string Name(int root) =>
            Names[((root % 12) + 12) % 12];

        public static bool TryParse(string? text,
            out int root)
        {
            root = 0;
            var t = (text ?? "").Trim();
            if (t == "") return false;
            // bare number 0..11 accepted (ini
            // hand-edits, snapshot json)
            if (int.TryParse(t, out var n))
            {
                if (n < 0 || n > 11) return false;
                root = n;
                return true;
            }
            var flat = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["Db"] = 1, ["Eb"] = 3, ["Gb"] = 6,
                ["Ab"] = 8, ["Bb"] = 10,
            };
            if (flat.TryGetValue(t, out root))
                return true;
            for (int i = 0; i < Names.Length; i++)
            {
                if (string.Equals(Names[i], t,
                        StringComparison
                            .OrdinalIgnoreCase))
                {
                    root = i;
                    return true;
                }
            }
            return false;
        }

        // note name with trackist octave
        // numbering: base = octave*12 + root,
        // so midi 48 = C4, 54 = F#4 (their
        // test vectors), 60 = C5 here -- not
        // the yamaha C3=60 spelling. one
        // numbering across trackist + deck.
        public static string NoteName(int midi)
        {
            if (midi < 0 || midi > 127)
                return "?" + midi;
            return Name(midi % 12) + (midi / 12);
        }
    }
}
