# la.library

the library browser for la.playa inside
[casu-deck](../../README.md): every artist, track, and playlist
the player api knows about, playable and queueable from the
desktop.

## what it does

- artists tab: term-based filtering over the whole catalog
  (an artist match shows their tracks; otherwise track terms
  match), counts that reflect the filter, sorting, and
  multi-select with atomic actions — play, queue next, queue
  last, delete from queue (labeled as queue-only, because it
  is), and right-click cast to tv.
- playlists tab: system playlists and api playlists — load,
  shuffle, queue next — plus save the current queue as a
  playlist, build a shuffled queue from an artist, a search,
  or everything, and open a local `.m3u` file.
- recheck: refresh the catalog on demand. the catalog cache is
  stale-while-revalidate — memory/disk paints immediately,
  refresh happens behind it, a failed refresh keeps the cache
  and says so — and is shared with la.search and the bar so
  surfaces never disagree about what exists. the daemon also
  resyncs on its own cadence.
- unknown tracks are named, not silently dropped: if the
  daemon can't resolve an id it says which and triggers a
  resync.

## structure

```
LibraryModule.cs          entry: commands, catalog seam, snapshot
LibraryWindow.*           artists/playlists window
```

catalog caching, playlist fetch, and queue/player verbs are
host seams; ranking/filter logic that is pure lives in core.

## config

ini `[player] sort_default` is this surface's row;
`library_refresh_mins` / `cache_hours` are daemon rows in
`[config]`. restore state honors `[hub] restore_state`. see
`laplaya-remote.ini.example`.

## lifecycle

hot-swappable generation: open tab, query, selection (by id,
re-applied against the cache), sort, and scrolls ride the
snapshot; catalog tracks never do — the shared cache re-serves
them. bundled artifact plus host last-good fallback; own
artifact, version, and `module-la.library` update channel.
see [docs/hot-swap.md](../../docs/hot-swap.md).
