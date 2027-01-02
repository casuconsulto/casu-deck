# la.keys

la.keys is the hotkey engine for [casu-deck](../../README.md).
it is headless: it has no window and no settings rows of its
own. it is all plumbing, and plumbing should be invisible
until it leaks. every keybind in the deck is registered,
observed, and torn down here.

## what it does

the engine handles four kinds of bind.

a **modal chord** starts with a prefix such as `win+/`.
the prefix arms a key tree — prefixes nest, so `win+/ p`
opens the sticky player mode and `win+/ p v up` descends
through a one-shot volume prefix inside it. node kinds
are named: `modal-prefix` (one-shot), `mode-prefix`
(sticky until esc or timeout), and `command` (leaf).
while the tree is armed the status segment shows the
path and the live children, esc pops one level, an
unknown step closes the tree and names itself, and
`[keys] modal_timeout_ms` (default 3000) closes it on
expiry. modal binds are configurable in ini `[keys]` as
space-separated sequences (`sem-search=win+/ f`), and a
local custom bind shadows the modal default for its
slug — a custom chord on `win+/` itself stands the tree
down by name rather than being stolen. windows claims
`win+/` for IME reconversion; while this module holds
the hook the prefix wins, and rebinding `modal-prefix`
gives it back.

a **chord** such as `ctrl+alt+win+/` is registered with the
Windows `RegisterHotKey` api. if another app already owns
that chord, registration fails by name in the registration
report. the bind never just silently does nothing.

a **double-tap** such as `double-alt` or `ctrl+double-<key>`
is observed by a passive keyboard hook. the hook never
suppresses the key, so the keys still reach whatever app has
focus. double-alt summons the prompt. the hook runs on its
own thread with its own message pump, never the shell's ui
thread, so a busy shell cannot stall keystrokes on their way
to other apps.

a **hold bind** such as `hold-capslock` or `ctrl+hold-<key>`
swallows the key while it is held. pressing dispatches
`<action>`, and releasing dispatches `<action>-release`.
auto-repeat while held is swallowed silently. while a hold
is active, or while the owning module arms it, esc and enter
can be made conditional: they dispatch `<action>-esc` and
`<action>-enter` instead. bare esc and enter are captured
only when armed. modified keys always pass through, and an
unarmed hold eats nothing.

the shell owns bind resolution and action dispatch. that
covers the command registry, the ini `[keys]` overrides, and
capture and rebinding in the palette (the deck's searchable
command list). this module owns registration and the hook,
and it reports what actually registered. `keys.status` in
the palette shows that report, and `keys.reregister` tears
everything down and registers fresh.

during keybind capture, the engine suspends. the chords and
the hook unregister, and synthetic releases fire first, so
capture sees raw keys and no hold is left dangling.

## structure

```
KeysModule.cs     entry: commands, capture-suspend, lifecycle
HotkeyEngine.cs   RegisterHotKey + hook, hold/double-tap state
```

the bind semantics that are pure logic live in core and are
unit-tested there. that includes press and release detection,
capture, and conflict checks.

## config

the ini `[keys]` section holds `<slug>=<spec>` overrides in
human format, such as `ctrl+win+kp6`, `double-alt`,
`hold-capslock`, and modal sequences such as `win+/ f`,
plus `double_tap_ms` and `modal_timeout_ms` for the
timing windows. a legacy `[keybinds]` section is migrated on
load. rebinding happens in the palette or in options, and it
re-registers live. a duplicate bind blocks the change, and
an overlapping bind warns.

## lifecycle

the module is hot-swappable, which means the host can replace its
loaded generation — one loaded copy of the module's code — with a
newer one while the deck keeps running. the outgoing generation
hands its state over as a snapshot, a serialized bundle that the
incoming generation restores from. when a generation drains, it
unregisters every chord and the hook before the next generation
activates, so two generations never collide with each other. if a
new generation is refused, the running one keeps holding the
chords.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one fails.
the module has its own artifact, its own version, and its own
update channel, `module-la.keys`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
