# la.search

find a track, play it: the search window for la.playa inside
[casu-deck](../../README.md) (`ctrl+alt+win+f`).

## what it does

- one query box over unified track + playlist results, ranked
  in core (`UnifiedSearch`, capped at 200), term-based like
  the library filter so both surfaces answer the same way.
- enter plays, shift+enter queues next, ctrl+enter queues
  last, up/down picks, esc closes. queue-all-results and
  catalog refresh are in the window too.
- reads the same stale-while-revalidate catalog cache as
  la.library and the bar — one cache, so search never finds
  a track the library doesn't know, or the reverse. playlist
  lists come from the api through the host seam.

restoring the window after a restart or swap re-filters the
query; it never plays or queues anything on its own. the next
explicit enter acts.

## structure

```
SearchModule.cs          entry: commands, catalog seam, snapshot
SearchWindow.cs          find window
SearchWindow.State.cs    window state + restore shape
```

commands (`player.search`) are declared in core
(`SearchCommands`) and stay palette-visible when the module
is down; dispatch fails by name.

## config

no ini knobs of its own — catalog source and restore behavior
are shell/daemon config (`[config]`, `[hub] restore_state`).
window restore state is ini `[search] restore.json`.

## lifecycle

hot-swappable generation: open state, query and caret,
selected hit, scroll, and geometry ride the snapshot.
bundled artifact plus host last-good fallback; own artifact,
version, and `module-la.search` update channel. see
[docs/hot-swap.md](../../docs/hot-swap.md).
