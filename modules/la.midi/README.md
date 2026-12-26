# la.midi

la.midi is a typing-keyboard midi controller in
[casu-deck](../../README.md). It plays notes from the
computer keyboard into any application that accepts midi
input.

## what it does

There are three layouts. Regular piano is the extended
piano-style mapping, flat chromatic lays notes out in order,
and scale degree-rows map the rows to scale degrees across
50 named scales, with roots on the zaq1 row. Numpad 2 and 8
shift the octave, and numpad 4 and 6 transpose. The window
shows the mode, root, octave, selected port, held notes, and
the key map.

Capture is explicit. Notes are sent only while the window is
armed and focused. Pressing esc disarms it, and so does
losing focus. Changing mode, octave, or transpose never
leaves a note stuck.

The `midi.panic` command sends all-notes-off plus cc123.
Draining the module does the same and closes the port, so a
generation swap cannot stick a note either. A generation is
one loaded build of a module, and the deck can swap in a
newer one while running.

Port enumeration happens off the ui thread, because a wedged
midi driver must not freeze the shell. The window names the
ports it found.

Windows has no built-in virtual midi cable, so la.midi sends
to a port something else created. To play into a daw,
install a virtual-port driver such as loopMIDI or
teVirtualMIDI, create a port, select it here as the output,
and enable that same port as an input in the daw. Both apps
are clients, and the driver port is the cable between them.
Auto-select only takes a virtual-style port. When none is
present, the window says so and shows this guidance instead
of faking a port.

## structure

```
MidiModule.cs     entry: commands, config, snapshot
MidiWindow.cs     keyboard window, layouts, arming
WinMmMidiOut.cs   winmm midi-out wrapper
```

The layout and scale logic is ported from trackist. It lives
with the core command declarations, `MidiCommands`, which
declare `midi.open`, `midi.toggle`, and `midi.panic`.

## config

The ini `[midi]` section holds the port, channel, velocity,
mode, root, octave, and restore behavior.
`laplaya-remote.ini.example` documents the keys, and
[docs/la-midi.md](../../docs/la-midi.md) covers the module
in more depth.

## lifecycle

la.midi is a hot-swappable generation. The open and pinned
state, geometry, mode, root, and octave ride the snapshot
across a swap. Armed state never restores, because capture
is an explicit act. If a new generation fails, the bundled
artifact and the host's last-good copy are the fallback. The
module has its own artifact, version, and `module-la.midi`
update channel, so a change here ships without rebuilding
the shell. See [docs/hot-swap.md](../../docs/hot-swap.md).
