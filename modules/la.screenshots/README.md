# la.screenshots

screenshot indexing for [casu-deck](../../README.md): take a
screenshot, get a url, find it again later by what's in it.
headless watcher and search window in one module, because
they share the queue.

## what it does

- watcher pipeline: watches `Pictures\Screenshots` and
  `Videos\Captures`, debounces, dedupes by sha256, and uploads
  to the indexer through a durable on-disk queue — rows survive
  restarts and generation swaps, retries are safe because the
  server dedupes by hash. backfill covers shots taken while
  the deck was down.
- on upload: a clickable toast with the url, and clipboard
  copy that never clobbers something you copied in the
  meantime. pause/resume and a denylist for folders that
  should never upload.
- search window: find indexed screenshots by ocr text and
  description, with thumbnails. `hub.screenshots`,
  `hub.screenshots-pause`, status (queue counts, watching
  dirs, unindexed), and retry-failed are palette commands.
- share/slice uploads from la.irc ride the same endpoint and
  token through the host seam.

the token never crosses into the module: the shell attaches
the base url and scoped bearer to a relative path, and the
module owns the form fields. provisioning is ini paste →
dpapi-encrypted + plaintext scrubbed, a token file, or env
at runtime.

## structure

```
ScreenshotsModule.cs        entry: commands, host seams, snapshot
ScreenshotPipeline.cs       watcher, queue, upload, backfill
ScreenshotsWindow.*         search window
ScreenshotsWindow.State.cs  window state + restore shape
```

## config

ini `[screenshots]`: watch/state dirs, base url, token
provisioning, pause, denylist, clipboard behavior. see
`laplaya-remote.ini.example` and
[docs/la-screenshots.md](../../docs/la-screenshots.md).

## lifecycle

hot-swappable generation: pause state, pending queue ids, and
search window state ride the snapshot; the durable queue
rides `queue.json`. drain stops watchers and waits for loops
so generations never double-write or double-upload. bundled
artifact plus host last-good fallback; own artifact, version,
and `module-la.screenshots` update channel. see
[docs/hot-swap.md](../../docs/hot-swap.md).
