using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Midi;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.midi typing keyboard (oz dec 21 2026):
    // mapping vectors ported from trackist
    // tools/test-keyboard.js (same numbers,
    // same geometries), plus the deck-only
    // stuck-note invariant: every release
    // path (keyup, octave, transpose, mode,
    // root, disarm, panic) note-offs what it
    // note-on'd, refcounted per pitch.
    public class MidiKeyboardTests
    {
        private static int? Note(string code,
            string mode = "phrygian", int root = 6,
            int octave = 4) =>
            MidiKeyboard.NoteForKey(code,
                MidiScales.ByIdOrDefault(mode),
                root, octave);

        private static string Notes(
            IEnumerable<string> codes,
            string mode = "phrygian", int root = 6,
            int octave = 4) =>
            string.Join(",", codes.Select(c =>
                Note(c, mode, root, octave)
                    ?.ToString() ?? "null"));

        [Fact]
        public void ScaleRowsDegreesFromRoot()
        {
            // F# phrygian oct 4: F#4 = 54,
            // degrees 0,1,3,5,7,8,10
            Assert.Equal(
                "54,55,57,59,61,62,64,66,67,69",
                Notes(new[]
                {
                    "KeyZ", "KeyX", "KeyC", "KeyV",
                    "KeyB", "KeyN", "KeyM", "Comma",
                    "Period", "Slash",
                }));
        }

        [Fact]
        public void ScaleRowsZaq1SuccessiveRoots()
        {
            Assert.Equal(54, Note("KeyZ"));
            Assert.Equal(66, Note("KeyA"));
            Assert.Equal(78, Note("KeyQ"));
            Assert.Equal(90, Note("Digit1"));
            // rows continue degrees, wrap past
            // scale length
            Assert.Equal(67, Note("KeyS"));
            Assert.Equal(83, Note("Quote"));
            Assert.Equal(97, Note("BracketRight"));
            Assert.Equal(109, Note("Equal"));
        }

        [Fact]
        public void ScaleRowsPentatonicWrapsEvery5()
        {
            Assert.Equal(
                "48,51,53,55,58,60,63,65,67,70",
                Notes(new[]
                {
                    "KeyZ", "KeyX", "KeyC", "KeyV",
                    "KeyB", "KeyN", "KeyM", "Comma",
                    "Period", "Slash",
                }, "minor-pentatonic", root: 0));
        }

        [Fact]
        public void FlatChromaticPreset()
        {
            var flat = MidiScales.ById(
                "chromatic-flat");
            Assert.NotNull(flat);
            Assert.Equal(
                "1 b2 2 b3 3 4 b5 5 b6 6 b7 7",
                string.Join(" ", flat!.Degrees));
            Assert.Equal(
                "0,1,2,3,4,5,6,7,8,9,10,11",
                string.Join(",", flat.Semitones));
            Assert.Equal("48,49,50,51,52,53,54,55",
                Notes(new[]
                {
                    "KeyZ", "KeyX", "KeyC", "KeyV",
                    "KeyB", "KeyN", "KeyM", "Comma",
                }, "chromatic-flat", root: 0));
            Assert.Equal(72, Note("KeyQ",
                "chromatic-flat", root: 0));
            Assert.Equal(83, Note("BracketRight",
                "chromatic-flat", root: 0));
            Assert.Equal(84, Note("Digit1",
                "chromatic-flat", root: 0));
            Assert.Equal(95, Note("Equal",
                "chromatic-flat", root: 0));
            // regular piano keeps the old id,
            // relabelled, geometry unchanged
            Assert.Equal("regular piano",
                MidiScales.ById("chromatic")!.Name);
            Assert.Equal("chromatic (flat)",
                flat.Name);
        }

        [Fact]
        public void RegularPianoExtended()
        {
            Assert.Equal(
                "48,50,52,53,55,57,59,60,62,64",
                Notes(new[]
                {
                    "KeyZ", "KeyX", "KeyC", "KeyV",
                    "KeyB", "KeyN", "KeyM", "Comma",
                    "Period", "Slash",
                }, "chromatic", root: 0));
            Assert.Equal("49,51,54,56,58,61,63",
                Notes(new[]
                {
                    "KeyS", "KeyD", "KeyG", "KeyH",
                    "KeyJ", "KeyL", "Semicolon",
                }, "chromatic", root: 0));
            Assert.Equal(
                "60,62,64,65,67,69,71,72,74,76",
                Notes(new[]
                {
                    "KeyQ", "KeyW", "KeyE", "KeyR",
                    "KeyT", "KeyY", "KeyU", "KeyI",
                    "KeyO", "KeyP",
                }, "chromatic", root: 0));
            Assert.Equal("61,63,66,68,70,73,75",
                Notes(new[]
                {
                    "Digit2", "Digit3", "Digit5",
                    "Digit6", "Digit7", "Digit9",
                    "Digit0",
                }, "chromatic", root: 0));
            // base follows shared root state
            Assert.Equal(54, Note("KeyZ",
                "chromatic", root: 6));
            Assert.Equal(66, Note("KeyQ",
                "chromatic", root: 6));
            // unmapped in both geometries
            Assert.Null(Note("KeyA", "chromatic",
                root: 0));
            Assert.Null(Note("Digit1", "chromatic",
                root: 0));
            Assert.Null(Note("Backslash"));
            Assert.Null(Note("F1"));
        }

        [Fact]
        public void RangeGuardNeverClamps()
        {
            Assert.Null(Note("Equal", octave: 8));
            Assert.Null(Note("KeyP", "chromatic",
                root: 11, octave: 8));
            Assert.Equal(0, Note("KeyZ", root: 0,
                octave: 0));
            Assert.Equal(119, Note("KeyM",
                "chromatic", root: 0, octave: 9));
        }

        [Fact]
        public void TransposeWrapAndOctaveClamp()
        {
            Assert.Equal((0, 5),
                MidiKeyboard.TransposeRoot(11, 4,
                    1));
            Assert.Equal((11, 3),
                MidiKeyboard.TransposeRoot(0, 4,
                    -1));
            Assert.Equal((7, 4),
                MidiKeyboard.TransposeRoot(6, 4,
                    1));
            Assert.Equal((0, 8),
                MidiKeyboard.TransposeRoot(11, 8,
                    1));
            Assert.Equal((11, 0),
                MidiKeyboard.TransposeRoot(0, 0,
                    -1));
            Assert.Equal(0,
                MidiKeyboard.ClampOctave(-1));
            Assert.Equal(8,
                MidiKeyboard.ClampOctave(9));
            Assert.Equal(4,
                MidiKeyboard.ClampOctave(4));
        }

        [Fact]
        public void ScaleLibraryShape()
        {
            Assert.Equal(50, MidiScales.All.Count);
            Assert.Equal(50,
                MidiScales.Ids.Distinct().Count());
            Assert.All(MidiScales.All, s =>
            {
                Assert.Equal(s.Degrees.Length,
                    s.Semitones.Length);
                Assert.Equal(0, s.Semitones[0]);
                Assert.Equal("1", s.Degrees[0]);
            });
            Assert.False(MidiKeyboard.IsScaleMode(
                "chromatic"));
            Assert.True(MidiKeyboard.IsScaleMode(
                "chromatic-flat"));
            Assert.True(MidiKeyboard.IsScaleMode(
                "phrygian"));
            // unknown mode falls back, named
            Assert.Equal("chromatic",
                MidiScales.ByIdOrDefault("nope").Id);
        }

        [Fact]
        public void RootParseAndNoteNames()
        {
            Assert.True(MidiRoot.TryParse("F#",
                out var fs));
            Assert.Equal(6, fs);
            Assert.True(MidiRoot.TryParse("Eb",
                out var eb));
            Assert.Equal(3, eb);
            Assert.True(MidiRoot.TryParse("11",
                out var b));
            Assert.Equal(11, b);
            Assert.False(MidiRoot.TryParse("H",
                out _));
            Assert.False(MidiRoot.TryParse("12",
                out _));
            // trackist octave numbering
            Assert.Equal("C4", MidiRoot.NoteName(48));
            Assert.Equal("F#4",
                MidiRoot.NoteName(54));
            Assert.Equal("C5", MidiRoot.NoteName(60));
        }

        // ---- engine: stuck-note invariant ----

        private sealed class FakeSink :
            IMidiNoteSink
        {
            public List<string> Events { get; } =
                new List<string>();
            public void NoteOn(int midi,
                int velocity) =>
                Events.Add("on:" + midi + ":" +
                    velocity);
            public void NoteOff(int midi) =>
                Events.Add("off:" + midi);
            public void AllNotesOff() =>
                Events.Add("cc123");
        }

        private static (MidiKeyboardEngine,
            FakeSink) Engine(
            string mode = "chromatic", int root = 0,
            int octave = 4)
        {
            var sink = new FakeSink();
            return (new MidiKeyboardEngine(sink,
                MidiScales.ByIdOrDefault(mode),
                root, octave, 100), sink);
        }

        [Fact]
        public void EngineNoteOnOffRepeat()
        {
            var (e, sink) = Engine();
            Assert.Equal("note",
                e.KeyDown("KeyZ", repeat: false));
            // auto-repeat sustains, no retrigger
            Assert.Equal("ignore",
                e.KeyDown("KeyZ", repeat: true));
            Assert.Equal(new[] { "on:48:100" },
                sink.Events);
            Assert.Equal(new[] { 48 }, e.HeldNotes);
            Assert.Equal("note", e.KeyUp("KeyZ"));
            Assert.Equal(
                new[] { "on:48:100", "off:48" },
                sink.Events);
            Assert.Empty(e.HeldNotes);
            // stray keyup is harmless
            Assert.Equal("unmapped",
                e.KeyUp("KeyZ"));
        }

        [Fact]
        public void EngineSamePitchRefcounts()
        {
            // regular piano: comma (60) and q
            // (60) are the same pitch
            var (e, sink) = Engine();
            e.KeyDown("Comma", false);
            e.KeyDown("KeyQ", false);
            Assert.Equal(new[] { "on:60:100" },
                sink.Events);
            e.KeyUp("Comma");
            // still held by q: no note-off yet
            Assert.Equal(new[] { "on:60:100" },
                sink.Events);
            e.KeyUp("KeyQ");
            Assert.Equal(
                new[] { "on:60:100", "off:60" },
                sink.Events);
        }

        [Fact]
        public void EngineOctaveTransposeRelease()
        {
            var (e, sink) = Engine();
            e.KeyDown("KeyZ", false);
            // kp8 octave up releases first
            Assert.Equal("octave",
                e.KeyDown("Numpad8", false));
            Assert.Equal(5, e.Octave);
            Assert.Equal(
                new[] { "on:48:100", "off:48" },
                sink.Events);
            // keyup of the released key: no
            // phantom note-off at the new pitch
            Assert.Equal("unmapped",
                e.KeyUp("KeyZ"));
            Assert.Equal(2, sink.Events.Count);
            // transpose kp6 root C->C#
            e.KeyDown("KeyZ", false);
            Assert.Equal("transpose",
                e.KeyDown("Numpad6", false));
            Assert.Equal(1, e.Root);
            Assert.Equal("off:60",
                sink.Events[sink.Events.Count - 1]);
            // kp2/kp4 the other way
            Assert.Equal("octave",
                e.KeyDown("Numpad2", false));
            Assert.Equal(4, e.Octave);
            Assert.Equal("transpose",
                e.KeyDown("Numpad4", false));
            Assert.Equal(0, e.Root);
        }

        [Fact]
        public void EngineModeRootChangeRelease()
        {
            var (e, sink) = Engine();
            e.KeyDown("KeyZ", false);
            e.KeyDown("KeyX", false);
            e.SetMode(MidiScales.ByIdOrDefault(
                "phrygian"));
            Assert.Equal(
                new[]
                {
                    "on:48:100", "on:50:100",
                    "off:48", "off:50",
                }, sink.Events);
            Assert.False(e.AnyHeld);
            e.KeyDown("KeyZ", false);
            e.SetRootOctave(6, 4);
            Assert.Equal("off:48",
                sink.Events[sink.Events.Count - 1]);
            Assert.Equal(6, e.Root);
            // same-state set is a no-op, held
            // notes keep sounding
            e.KeyDown("KeyZ", false);
            int count = sink.Events.Count;
            e.SetRootOctave(6, 4);
            e.SetMode(MidiScales.ByIdOrDefault(
                "phrygian"));
            Assert.Equal(count, sink.Events.Count);
            Assert.True(e.AnyHeld);
        }

        [Fact]
        public void EngineDisarmAndOffKeysPanic()
        {
            var (e, sink) = Engine();
            e.KeyDown("KeyZ", false);
            e.KeyDown("KeyC", false);
            e.Disarm();
            Assert.Equal(
                new[]
                {
                    "on:48:100", "on:52:100",
                    "off:48", "off:52", "cc123",
                }, sink.Events);
            Assert.False(e.AnyHeld);
            // backslash off: release, no cc123
            sink.Events.Clear();
            e.KeyDown("KeyZ", false);
            Assert.Equal("off",
                e.KeyDown("Backslash", false));
            Assert.Equal(
                new[] { "on:48:100", "off:48" },
                sink.Events);
            // kp0 off too; legacy a/1 off in
            // regular piano only
            e.KeyDown("KeyZ", false);
            Assert.Equal("off",
                e.KeyDown("Numpad0", false));
            e.KeyDown("KeyZ", false);
            Assert.Equal("off",
                e.KeyDown("KeyA", false));
            // in scale mode a is an octave root
            var (e2, sink2) = Engine("phrygian",
                root: 6);
            Assert.Equal("note",
                e2.KeyDown("KeyA", false));
            Assert.Equal(new[] { "on:66:100" },
                sink2.Events);
        }

        [Fact]
        public void EngineOutOfRangeAndUnmapped()
        {
            var (e, sink) = Engine("phrygian",
                root: 6, octave: 8);
            // mapped but past 119: swallowed,
            // nothing sounds, nothing stuck
            Assert.Equal("ignore",
                e.KeyDown("Equal", false));
            Assert.Equal("unmapped",
                e.KeyDown("F1", false));
            Assert.Empty(sink.Events);
            Assert.False(e.AnyHeld);
        }

        [Fact]
        public void PortSelectionHonest()
        {
            MidiPortInfo P(int i, string n) =>
                new MidiPortInfo
                {
                    Index = i, Name = n,
                };
            // configured exact + substring
            var ports = new[]
            {
                P(0, "Microsoft GS Wavetable Synth"),
                P(1, "loopMIDI Port"),
                P(2, "USB Keyboard"),
            };
            Assert.Equal(1, MidiPorts.Select(
                ports, "loopMIDI Port").Port!.Index);
            Assert.Equal(1, MidiPorts.Select(
                ports, "loopmidi").Port!.Index);
            // configured missing: none, named
            var missing = MidiPorts.Select(ports,
                "nope");
            Assert.Null(missing.Port);
            Assert.Contains("not found",
                missing.Reason);
            // unconfigured: virtual-style wins,
            // hardware/synth never auto-picked
            Assert.Equal(1, MidiPorts.Select(
                ports, "").Port!.Index);
            var hwOnly = MidiPorts.Select(new[]
            {
                P(0, "Microsoft GS Wavetable Synth"),
                P(1, "USB Keyboard"),
            }, "");
            Assert.Null(hwOnly.Port);
            Assert.Contains("loopMIDI",
                hwOnly.Reason);
            Assert.False(hwOnly.HasVirtualStyle);
            // no ports at all: guidance, no fake
            var none = MidiPorts.Select(
                Array.Empty<MidiPortInfo>(), "");
            Assert.Null(none.Port);
            Assert.Contains("cannot create",
                none.Reason);
            Assert.True(MidiPorts.IsVirtualStyle(
                "teVirtualMIDI Port 1"));
            Assert.False(MidiPorts.IsVirtualStyle(
                "Microsoft GS Wavetable Synth"));
        }
    }
}
