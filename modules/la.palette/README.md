# la.palette

the command palette for [casu-deck](../../README.md):
`ctrl+alt+win+/`, type, run. every command every module
declares, in one searchable list.

## what it does

- one composed registry: module commands, hub commands, theme
  commands, generated commands (per-tenant overlay commands,
  per-act pet previews) — aggregated by the host, rendered
  here. no duplicate registry to drift.
- fuzzy search with ranked tiers — title, then id, keywords,
  owner, description, subsequence last — grouped by owner by
  default (`[ui] palette_group_by_owner`), descriptions
  wrapped, selection readable in both themes.
- keybind rows: each command shows its bind; right-arrow
  expands capture/rebind. capture sees raw keys (la.keys
  suspends), duplicates block naming the holder, overlaps
  warn, and a registration failure surfaces with its reason —
  the row never claims a bind is set when it isn't.
- pet preview sub-mode: fuzzy-pick any pet behavior act and
  preview it; esc restores your query.

the palette is a transient surface: it is deliberately not
reopened on boot, and capture state never rides a generation
swap — draining ends any capture, resumes hotkeys, and
discards the half-captured chord unpersisted.

## structure

```
PaletteModule.cs    entry: registry snapshot, dispatch, snapshot
PaletteWindow.*     palette window, rows, capture ui
```

ranking, capture, and rebind planning are pure logic in core
(`CommandRegistry`, `KeyCapture`, `KeybindEdit`) and
unit-tested there; this module is the surface.

## config

ini `[ui] palette_group_by_owner`; binds themselves are ini
`[keys]` (see [la.keys](../la.keys/README.md)).

## lifecycle

hot-swappable generation: open state, query, selection, and
expanded row ride the snapshot and the new generation reopens
on them. bundled artifact plus host last-good fallback; own
artifact, version, and `module-la.palette` update channel.
see [docs/hot-swap.md](../../docs/hot-swap.md).
