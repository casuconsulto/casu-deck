# la.midi

oz dec 21 2026 02:16-02:17 cst: typing keyboard as a
submodule, not standalone. interpretation: a deck module in
the la.* namespace (`modules/la.midi`), own artifact/channel/
version per the boundary rule, contracts v15 pinned (shared
bump with la.trackist, one snapshot).

trackist typing-keyboard modes, ported from trackist source
(`renoise-tracker/js/keyboard.js`, `js/scales.js`,
`tools/test-keyboard.js`; test vectors ported verbatim into
core tests):

- regular piano: z-/ whites + accidentals, q-p upper octave.
- flat chromatic + 48 named scales: degree-rows, z/a/q/1 row
  roots on successive octaves, degree wrap within a row.
- kp2/kp8 octave, kp4/kp6 transpose root (wrap bumps octave).
- backslash / kp0 all-off (legacy a/1 in regular piano only).
- no armed badge anywhere: the window itself shows
  mode/root/octave/held notes/key map; nothing on the bar/pet.

custom scales from trackist are not ported; the mode list is
the named 50. limitation, named.

## capture rules

- palette `midi.open` / `midi.toggle` (window show/hide;
  arming stays explicit in the window) / `midi.panic`.
- keys capture ONLY while armed AND the window focused.
  esc disarms (esc again closes). focus loss disarms.
  ctrl/alt/win chords never capture. auto-repeat sustains,
  never retriggers.
- physical keys by scan code to trackist e.code names
  (layout-independent positions, like the browser), wpf key
  fallback. us-layout scan table; other layouts keep
  positions, labels may differ.
- stuck-note invariant: octave/transpose/mode/root changes
  release held notes first; disarm/focus-loss/drain release +
  panic cc123; port/channel switch releases on the old port
  first; drain resets + closes the port and removes handlers,
  so a generation swap cannot stick a note. two keys on one
  pitch refcount.

## midi out + virtual port verdict

system output via winmm `midiOut`: enumerate, select, short
messages (note on/off, cc123). settings `[midi] port`
(empty = auto), `channel` 1, `velocity` 100, `mode`
chromatic, `root` C, `octave` 4; env `LAPLAYA_MIDI_PORT`;
invalid values warn + default. rows ride the options
registry, group `midi`.

honest verdict: windows has NO built-in virtual midi port
creation. a daw sees the deck only through a loopback driver
port (loopMIDI / teVirtualMIDI / loopbe / midi yoke class).
auto-select picks a virtual-style port only and refuses to
silently play into hardware or the gs wavetable synth; a
configured port name matches exact then substring. when no
virtual-style port exists the window shows named guidance
(install loopMIDI, create a port, refresh) and nothing
sounds. never fake a port.

## snapshot / restore

snapshot v1: open, pinned, geometry, mode/root/octave.
armed NEVER restores: capture is an explicit act, every
generation starts disarmed. restart restore: ini
`[midi] restore.json`, honouring `[hub] restore_state`,
same rule.

## device checks owed (oz, lenovo)

- loopMIDI installed + port created; status line names it;
  daw receives notes on the configured channel.
- key feel: piano rows, scale degree rows, kp2/kp8,
  kp4/kp6, backslash all-off.
- arm/esc/focus-loss: no stuck notes in the daw after
  disarm mid-chord, octave shift mid-hold, window toggle.
- no loopMIDI: guidance text shows, nothing sounds.
