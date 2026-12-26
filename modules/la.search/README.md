# la.search

la.search is the search window for la.playa, the media player
inside [casu-deck](../../README.md). press `ctrl+alt+win+f`,
find a track, and play it.

## what it does

one query box searches tracks and playlists together, because
you rarely know which one the thing you want is in, and the
unified results come back ranked. the ranking lives in core, in
`UnifiedSearch`, and it caps the results at 200. matching is
term-based, the same way the library filter matches, so both
surfaces answer a query the same way.

the keyboard drives the window. enter plays the selected hit.
shift+enter queues it next, and ctrl+enter queues it last.
up and down move the selection, and esc closes the window.
queue-all-results and catalog refresh are available in the
window too.

the window reads the same catalog cache as la.library and the
bar. that cache is stale-while-revalidate, meaning it serves the
copy it has while a fresh one loads behind it. playlist lists
come from the api, through the host seam, which is the boundary
the host exposes to the module.

restoring the window after a restart or a generation swap
re-filters the saved query. a generation is one loaded copy of
the module's code, and the host can replace it while the deck
keeps running. a restore never plays or queues anything on its
own. the next explicit enter is what acts.

## structure

```
SearchModule.cs          entry: commands, catalog seam, snapshot
SearchWindow.cs          find window
SearchWindow.State.cs    window state + restore shape
```

the `player.search` command is declared in core, in
`SearchCommands`. it stays visible in the palette even when the
module is down, and dispatching it then fails by name.

## config

the module has no ini knobs of its own. the catalog source and
the restore behavior are shell and daemon config, under
`[config]` and `[hub] restore_state`. the window's own restore
state is stored in the ini under `[search] restore.json`.

## lifecycle

the module is hot-swappable. the outgoing generation hands its
state over as a snapshot, a serialized bundle that the incoming
generation restores from. for la.search that snapshot carries
the open state, the query and caret, the selected hit, the
scroll position, and the window geometry.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one
fails. the module has its own artifact, its own version, and
its own update channel, `module-la.search`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
