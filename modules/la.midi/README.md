# la.midi

la.midi is a typing-keyboard midi controller in
[casu-deck](../../README.md). it plays notes from the
computer keyboard into any application that accepts midi
input.

## what it does

there are three layouts. regular piano is the extended
piano-style mapping, flat chromatic lays notes out in order,
and scale degree-rows map the rows to scale degrees across
50 named scales, with roots on the zaq1 row. numpad 2 and 8
shift the octave, and numpad 4 and 6 transpose. the window
shows the mode, root, octave, selected port, held notes, and
the key map.

capture is explicit. the keyboard is a keyboard until you arm
it, and then it is an instrument. notes are sent only while
the window is armed and focused. pressing esc disarms it, and so does
losing focus. changing mode, octave, or transpose never
leaves a note stuck.

the `midi.panic` command sends all-notes-off plus cc123.
draining the module does the same and closes the port, so a
generation swap cannot stick a note either. a generation is
one loaded build of a module, and the deck can swap in a
newer one while running.

port enumeration happens off the ui thread, because a wedged
midi driver must not freeze the shell. the window names the
ports it found.

Windows has no built-in virtual midi cable, so la.midi sends
to a port something else created. to play into a daw, a
digital audio workstation, install a virtual-port driver such as loopMIDI or
teVirtualMIDI, create a port, select it here as the output,
and enable that same port as an input in the daw. both apps
are clients, and the driver port is the cable between them.
auto-select only takes a virtual-style port. when none is
present, the window says so and shows this guidance instead
of faking a port.

## structure

```
MidiModule.cs       entry: commands, config, snapshot
MidiWindow.cs       keyboard window, layouts, arming
WinMmMidiOut.cs     winmm midi-out wrapper
MidiKeyboard.cs     typing-keyboard mapping + engine
MidiScales.cs       scale library + root names
MidiPorts.cs        output port selection
MidiConfigResolve.cs  ini mode/root validation
```

the layout and scale logic is ported from trackist and
lives in this module with the command declarations,
`MidiCommands`, which declare `midi.open`, `midi.toggle`,
and `midi.panic`. the ini mode and root arrive as raw
text and are validated here; an unknown value falls back
to chromatic/C and logs by name.

## config

the ini `[midi]` section holds the port, channel, velocity,
mode, root, octave, and restore behavior.
`laplaya-remote.ini.example` documents the keys, and
[docs/la-midi.md](../../docs/la-midi.md) covers the module
in more depth.

## lifecycle

the module is hot-swappable, which means the host can replace its
loaded generation — one loaded copy of the module's code — with a
newer one while the deck keeps running. the outgoing generation
hands its state over as a snapshot, a serialized bundle that the
incoming generation restores from. the open and pinned state,
geometry, mode, root, and octave ride the snapshot across a swap.
armed state never restores, because capture is an explicit act.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one fails.
the module has its own artifact, its own version, and its own
update channel, `module-la.midi`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
