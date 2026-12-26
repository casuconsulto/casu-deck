# la.midi

a typing-keyboard midi controller in
[casu-deck](../../README.md): play notes from the computer
keyboard into any application that accepts midi input.

## what it does

- three layouts: regular piano (extended), flat chromatic, and
  scale degree-rows (50 named scales; roots on the zaq1 row).
  numpad 2/8 shifts octave, numpad 4/6 transposes. the window
  shows mode, root, octave, selected port, held notes, and the
  key map.
- capture is explicit: notes are sent only while the window is
  armed and focused. esc or losing focus disarms. mode, octave,
  and transpose changes never leave a note stuck.
- `midi.panic` sends all-notes-off plus cc123; draining the
  module does the same and closes the port, so a generation
  swap cannot stick a note either.
- port enumeration happens off the ui thread — a wedged midi
  driver must not freeze the shell — and the window names what
  it found.

one honest limit: windows has no built-in virtual midi cable.
la.midi sends to a port something else created. to play into
a daw, install a virtual-port driver (loopMIDI or
teVirtualMIDI), create a port, select it here as the output,
and enable that same port as an input in the daw — both apps
are clients, the driver port is the cable between them.
auto-select only takes a virtual-style port; with none present
the window says so and shows the guidance instead of faking
one.

## structure

```
MidiModule.cs     entry: commands, config, snapshot
MidiWindow.cs     keyboard window, layouts, arming
WinMmMidiOut.cs   winmm midi-out wrapper
```

layout/scale logic is ported from trackist and lives with
core command declarations (`MidiCommands`: `midi.open`,
`midi.toggle`, `midi.panic`).

## config

ini `[midi]`: port, channel, velocity, mode, root, octave,
restore. see `laplaya-remote.ini.example` and
[docs/la-midi.md](../../docs/la-midi.md).

## lifecycle

hot-swappable generation: open/pinned/geometry/mode/root/octave
ride the snapshot; armed never restores — capture is an
explicit act. bundled artifact plus host last-good fallback;
own artifact, version, and `module-la.midi` update channel.
see [docs/hot-swap.md](../../docs/hot-swap.md).
