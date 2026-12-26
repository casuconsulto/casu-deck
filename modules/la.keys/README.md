# la.keys

the hotkey engine for [casu-deck](../../README.md). headless —
no window, no settings rows of its own. every keybind in the
deck is registered, observed, and torn down here.

## what it does

three kinds of bind, one engine:

- **chords** (`ctrl+alt+win+f`): registered with windows
  `RegisterHotKey`. a chord another app already owns fails by
  name in the registration report instead of silently doing
  nothing.
- **double-taps** (`double-alt`, `ctrl+double-<key>`): observed
  by a passive keyboard hook that never suppresses the key.
  double-alt summons the prompt.
- **hold binds** (`hold-capslock`, `ctrl+hold-<key>`): the key
  is swallowed while held; the press edge dispatches
  `<action>`, the release edge dispatches `<action>-release`.
  auto-repeat is swallowed silently. while a hold is active —
  or while the owning module arms it — esc and enter can be
  made conditional (`<action>-esc`, `<action>-enter`): bare
  esc/enter is captured only when armed, modified keys always
  pass through, and an unarmed hold eats nothing. this is the
  seam dictation-style modules build on.

the shell owns bind resolution — the command registry, ini
`[keys]` overrides, and palette capture/rebind — and action
dispatch. this module owns registration and the hook, and
reports what actually registered (`keys.status` in the
palette; `keys.reregister` tears everything down and registers
fresh). during keybind capture the engine suspends — chords
and hook unregister, synthetic releases fire first — so
capture sees raw keys.

## structure

```
KeysModule.cs     entry: commands, capture-suspend, lifecycle
HotkeyEngine.cs   RegisterHotKey + hook, hold/double-tap state
```

bind semantics that are pure logic (press/release detection,
capture, conflict checks) live in core and are unit-tested
there.

## config

ini `[keys]`: `<slug>=<spec>` overrides in human format
(`ctrl+win+kp6`, `double-alt`, `hold-capslock`) plus
`double_tap_ms`. legacy `[keybinds]` is migrated on load.
rebinding happens in the palette or options and re-registers
live; duplicates block, overlaps warn.

## lifecycle

hot-swappable generation: drain unregisters every chord and
the hook before the next generation activates, so generations
never collide with each other. a refused generation leaves
the running one holding the chords. bundled artifact plus
host last-good fallback; own artifact, version, and
`module-la.keys` update channel. see
[docs/hot-swap.md](../../docs/hot-swap.md).
