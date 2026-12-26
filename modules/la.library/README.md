# la.library

la.library is the library browser for la.playa, the music
player inside [casu-deck](../../README.md). It shows every
artist, track, and playlist the player api knows about, and
all of it is playable and queueable from the desktop.

## what it does

The artists tab filters the whole catalog by terms. When a
term matches an artist, that artist's tracks show. Otherwise
the terms match against tracks. The counts reflect the
filter, the list sorts, and multi-select supports atomic
actions on the selection: play, queue next, queue last, and
delete from queue. Right-clicking casts to the tv.

The playlists tab lists system playlists and api playlists,
each loadable, shuffleable, and queueable next. From here
you can also save the current queue as a playlist, build a
shuffled queue from an artist, a search, or everything, and
open a local `.m3u` file.

Recheck refreshes the catalog on demand. The catalog cache
is stale-while-revalidate: the memory or disk copy paints
immediately, the refresh happens behind it, and a failed
refresh keeps the cache and says so. The cache is shared
with la.search and the bar, so surfaces never disagree about
what exists. The daemon (the deck's background service) also
resyncs the catalog on its own cadence.

Unknown tracks are named, never silently dropped. If the
daemon cannot resolve a track id, it says which id failed
and triggers a resync.

## structure

```
LibraryModule.cs          entry: commands, catalog seam, snapshot
LibraryWindow.*           artists/playlists window
```

Catalog caching, playlist fetch, and the queue and player
verbs are host seams, meaning the shell provides them and
this module calls through. The ranking and filter logic
that is pure lives in core.

## config

This surface's own ini row is `[player] sort_default`. The
`library_refresh_mins` and `cache_hours` rows in `[config]`
belong to the daemon. Restore state honors
`[hub] restore_state`. See `laplaya-remote.ini.example` for
the keys.

## lifecycle

la.library is a hot-swappable generation, meaning the deck
can replace the loaded build while running. The open tab,
the query, the selection, the sort, and the scroll positions
ride the snapshot across a swap. The selection rides by id
and is re-applied against the cache. Catalog tracks never
ride the snapshot, because the shared cache re-serves them.
If a new generation fails, the bundled artifact and the
host's last-good copy are the fallback. The module has its
own artifact, version, and `module-la.library` update
channel, so a change here ships without rebuilding the
shell. See [docs/hot-swap.md](../../docs/hot-swap.md).
