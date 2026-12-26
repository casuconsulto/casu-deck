# la.palette

la.palette is the command palette for
[casu-deck](../../README.md). press `ctrl+alt+win+/`, type, and
run. every command that every module declares is in the one
searchable list.

## what it does

the list comes from one composed registry. it holds the module
commands, the hub commands, and the theme commands. it also
holds generated commands, such as the per-tenant overlay
commands and the per-act pet previews. the host aggregates all
of these, and this module renders them.

search is fuzzy, because nobody types the exact name of
anything, and matches are ranked in tiers. a title match
ranks first, then id, keywords, owner, and description, with a
plain subsequence match last. results are grouped by owner by
default, which the `[ui] palette_group_by_owner` setting
controls. descriptions wrap, and the selection stays readable
in both themes.

each command row also shows its keybind. pressing right-arrow
on a row expands it into a capture and rebind control. during
capture the palette sees raw keys, because la.keys suspends
itself for the duration. a duplicate bind blocks the change and
names the command that already holds it. an overlapping bind
warns instead. if registering the new bind fails, the row
surfaces the failure with its reason. the row never claims a
bind is set when it is not.

the palette has a pet preview sub-mode as well. it fuzzy-picks
any pet behavior act and previews it, and pressing esc restores
the query you had before.

the palette is a transient surface. it is not reopened on boot.
capture state never rides a generation swap either: a generation
is one loaded copy of a module's code, and when the host drains
the outgoing copy before replacing it, draining ends any capture
in progress, resumes the hotkeys, and discards the
half-captured chord without persisting it.

## structure

```
PaletteModule.cs    entry: registry snapshot, dispatch, snapshot
PaletteWindow.*     palette window, rows, capture ui
```

the ranking, capture, and rebind planning are pure logic in
core, in `CommandRegistry`, `KeyCapture`, and `KeybindEdit`, and
they are unit-tested there. this module is the surface over
them.

## config

grouping is controlled by the ini setting
`[ui] palette_group_by_owner`. the binds themselves live in the
ini under `[keys]`. see [la.keys](../la.keys/README.md) for how
binds work.

## lifecycle

the module is hot-swappable, which means the host can replace
its loaded generation with a newer one while the deck keeps
running. the outgoing generation hands its state over as a
snapshot, a serialized bundle that the incoming generation
restores from. for la.palette that snapshot carries the open
state, the query, the selection, and the expanded row, and the
new generation reopens on them.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one
fails. the module has its own artifact, its own version, and
its own update channel, `module-la.palette`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
