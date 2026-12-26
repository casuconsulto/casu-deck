# la.keys

la.keys is the hotkey engine for [casu-deck](../../README.md).
It is headless: it has no window and no settings rows of its
own. Every keybind in the deck is registered, observed, and
torn down here.

## what it does

The engine handles three kinds of bind.

A **chord** such as `ctrl+alt+win+f` is registered with the
Windows `RegisterHotKey` api. If another app already owns
that chord, registration fails by name in the registration
report. The bind never just silently does nothing.

A **double-tap** such as `double-alt` or `ctrl+double-<key>`
is observed by a passive keyboard hook. The hook never
suppresses the key, so the keys still reach whatever app has
focus. Double-alt summons the prompt.

A **hold bind** such as `hold-capslock` or `ctrl+hold-<key>`
swallows the key while it is held. Pressing dispatches
`<action>`, and releasing dispatches `<action>-release`.
Auto-repeat while held is swallowed silently. While a hold
is active, or while the owning module arms it, esc and enter
can be made conditional: they dispatch `<action>-esc` and
`<action>-enter` instead. Bare esc and enter are captured
only when armed. Modified keys always pass through, and an
unarmed hold eats nothing.

The shell owns bind resolution and action dispatch. That
covers the command registry, the ini `[keys]` overrides, and
capture and rebinding in the palette (the deck's searchable
command list). This module owns registration and the hook,
and it reports what actually registered. `keys.status` in
the palette shows that report, and `keys.reregister` tears
everything down and registers fresh.

During keybind capture, the engine suspends. The chords and
the hook unregister, and synthetic releases fire first, so
capture sees raw keys and no hold is left dangling.

## structure

```
KeysModule.cs     entry: commands, capture-suspend, lifecycle
HotkeyEngine.cs   RegisterHotKey + hook, hold/double-tap state
```

The bind semantics that are pure logic live in core and are
unit-tested there. That includes press and release detection,
capture, and conflict checks.

## config

The ini `[keys]` section holds `<slug>=<spec>` overrides in
human format, such as `ctrl+win+kp6`, `double-alt`, and
`hold-capslock`, plus `double_tap_ms` for the double-tap
timing window. A legacy `[keybinds]` section is migrated on
load. Rebinding happens in the palette or in options, and it
re-registers live. A duplicate bind blocks the change, and
an overlapping bind warns.

## lifecycle

la.keys is a hot-swappable generation, meaning the deck can
replace the loaded build while running. When a generation
drains, it unregisters every chord and the hook before the
next generation activates, so two generations never collide
with each other. If a new generation is refused, the running
one keeps holding the chords. The bundled artifact and the
host's last-good copy are the fallback. The module has its
own artifact, version, and `module-la.keys` update channel,
so a change here ships without rebuilding the shell. See
[docs/hot-swap.md](../../docs/hot-swap.md).
