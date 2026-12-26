# la.library

la.library is the library browser for la.playa, the music
player inside [casu-deck](../../README.md). it shows every
artist, track, and playlist the player api knows about, and
all of it is playable and queueable from the desktop. the
whole catalog, no browser tab required.

## what it does

the artists tab filters the whole catalog by terms. when a
term matches an artist, that artist's tracks show. otherwise
the terms match against tracks. the counts reflect the
filter, the list sorts, and multi-select supports atomic
actions on the selection: play, queue next, queue last, and
delete from queue. right-clicking casts to the tv.

the playlists tab lists system playlists and api playlists,
each loadable, shuffleable, and queueable next. from here
you can also save the current queue as a playlist, build a
shuffled queue from an artist, a search, or everything, and
open a local `.m3u` file.

recheck refreshes the catalog on demand. the catalog cache
is stale-while-revalidate: the memory or disk copy paints
immediately, the refresh happens behind it, and a failed
refresh keeps the cache and says so. the cache is shared
with la.search and the bar, so surfaces never disagree about
what exists. the daemon (the deck's background service) also
resyncs the catalog on its own cadence.

unknown tracks are named, never silently dropped. if the
daemon cannot resolve a track id, it says which id failed
and triggers a resync.

## structure

```
LibraryModule.cs          entry: commands, catalog seam, snapshot
LibraryWindow.*           artists/playlists window
```

catalog caching, playlist fetch, and the queue and player
verbs are host seams, meaning the shell provides them and
this module calls through. the ranking and filter logic
that is pure lives in core.

## config

this surface's own ini row is `[player] sort_default`. the
`library_refresh_mins` and `cache_hours` rows in `[config]`
belong to the daemon. restore state honors
`[hub] restore_state`. see `laplaya-remote.ini.example` for
the keys.

## lifecycle

the module is hot-swappable, which means the host can replace its
loaded generation — one loaded copy of the module's code — with a
newer one while the deck keeps running. the outgoing generation
hands its state over as a snapshot, a serialized bundle that the
incoming generation restores from. the open tab, the query, the
selection, the sort, and the scroll positions ride the snapshot
across a swap. the selection rides by id and is re-applied against
the cache. catalog tracks never ride the snapshot, because the
shared cache re-serves them.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one fails.
the module has its own artifact, its own version, and its own
update channel, `module-la.library`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
