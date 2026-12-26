# la.midi

la.midi turns your typing keyboard into a midi controller. it is
a deck module in the la.* namespace (`modules/la.midi`), not a
standalone app, with its own artifact, channel, and version per
the boundary rule in [hot-swap.md](hot-swap.md). it pins contracts
v15, shared with la.trackist in one snapshot.

open it with `midi.open` in the palette, arm it in the window, and
the letter rows play notes into whatever daw is listening on the
virtual port. the modes are the trackist typing-keyboard modes,
ported from trackist source (`renoise-tracker/js/keyboard.js`,
`js/scales.js`, `tools/test-keyboard.js`; test vectors ported
verbatim into core tests):

- regular piano: z-/ whites + accidentals, q-p upper octave.
- flat chromatic + 48 named scales: degree-rows, z/a/q/1 row roots
  on successive octaves, degree wrap within a row.
- kp2/kp8 octave, kp4/kp6 transpose root (wrap bumps octave).
- backslash / kp0 all-off (legacy a/1 in regular piano only).
- no armed badge anywhere: the window itself shows
  mode/root/octave/held notes/key map; nothing on the bar/pet.

custom scales from trackist are not ported. the mode list is the
named 50, and that limit is stated plainly rather than papered
over.

## capture rules

- palette `midi.open` / `midi.toggle` (window show/hide; arming
  stays explicit in the window) / `midi.panic`.
- keys capture ONLY while armed AND the window focused. esc disarms
  (esc again closes). focus loss disarms. ctrl/alt/win chords never
  capture. auto-repeat sustains, never retriggers.
- physical keys by scan code to trackist e.code names
  (layout-independent positions, like the browser), wpf key
  fallback. us-layout scan table; other layouts keep positions,
  labels may differ.
- stuck-note invariant: octave/transpose/mode/root changes release
  held notes first; disarm/focus-loss/drain release + panic cc123;
  port/channel switch releases on the old port first; drain resets +
  closes the port and removes handlers, so a generation swap cannot
  stick a note. two keys on one pitch refcount.

## midi out, and the virtual port question

system output via winmm `midiOut`: enumerate, select, short messages
(note on/off, cc123). settings `[midi] port` (empty = auto),
`channel` 1, `velocity` 100, `mode` chromatic, `root` C, `octave` 4;
env `LAPLAYA_MIDI_PORT`; invalid values warn + default. rows ride
the options registry, group `midi`.

the honest answer: windows has no built-in virtual midi port
creation.
a daw sees the deck only through a loopback driver port (loopMIDI /
teVirtualMIDI / loopbe / midi yoke class). auto-select picks a
virtual-style port only and refuses to silently play into hardware
or the gs wavetable synth; a configured port name matches exact then
substring. when no virtual-style port exists the window shows named
guidance (install loopMIDI, create a port, refresh) and nothing
sounds. never fake a port.

## snapshot / restore

snapshot v1: open, pinned, geometry, mode/root/octave. armed NEVER
restores: capture is an explicit act, every generation starts
disarmed. restart restore: ini `[midi] restore.json`, honouring
`[hub] restore_state`, same rule.

## checking it on hardware

these are the checks that only mean anything on a real machine,
with a real daw listening:

- loopMIDI installed and a port created; the status line names
  the port, and the daw receives notes on the configured channel.
- key feel: piano rows, scale degree rows, kp2/kp8, kp4/kp6,
  backslash all-off.
- arm, esc, and focus loss: no stuck notes in the daw after
  disarming mid-chord, shifting octave mid-hold, or toggling the
  window.
- no loopMIDI: the guidance text shows, and nothing sounds.
