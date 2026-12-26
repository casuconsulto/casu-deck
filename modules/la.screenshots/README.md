# la.screenshots

la.screenshots is screenshot indexing for
[casu-deck](../../README.md). take a screenshot, get a url, and
find it again later by what is in it, instead of by what you
named it. you did not name it. the module is a headless
watcher and a search window in one.

## what it does

the watcher pipeline watches `Pictures\Screenshots` and
`Videos\Captures`. it debounces filesystem events, dedupes by
sha256, and uploads each shot to the indexer through a durable
on-disk queue. queue rows survive restarts and generation swaps
— a generation is one loaded copy of the module's code, and the
host can replace it while the deck keeps running. retries are
safe because the server dedupes by hash. a backfill pass covers
shots that were taken while the deck was down.

when an upload lands, a clickable toast shows the url. the url
is also copied to the clipboard, in a way that never clobbers
something you copied in the meantime. uploads can be paused and
resumed, and a denylist names folders that should never upload.

the search window finds indexed screenshots by their ocr text
and their description, with thumbnails. its palette commands
are `hub.screenshots` and `hub.screenshots-pause`, plus a status
command that reports queue counts, the watched directories, and
the unindexed count, and a retry-failed command. the share and
slice uploads from la.irc ride the same endpoint and the same
token, through the host seam.

the token itself never crosses into the module. the shell
attaches the base url and the scoped bearer credential to a
relative path, and the module owns the form fields. there are
three ways to provision the token. you can paste it into the
ini, after which it is dpapi-encrypted and the plaintext is
scrubbed. you can put it in a token file. or you can supply it
through the environment at runtime.

## structure

```
ScreenshotsModule.cs        entry: commands, host seams, snapshot
ScreenshotPipeline.cs       watcher, queue, upload, backfill
ScreenshotsWindow.*         search window
ScreenshotsWindow.State.cs  window state + restore shape
```

## config

settings live in the ini under `[screenshots]`. they cover the
watch and state directories, the base url, token provisioning,
pause, the denylist, and the clipboard behavior. see
`laplaya-remote.ini.example` and
[docs/la-screenshots.md](../../docs/la-screenshots.md).

## lifecycle

the module is hot-swappable. the outgoing generation hands its
state over as a snapshot, a serialized bundle that the incoming
generation restores from. for la.screenshots that snapshot
carries the pause state, the pending queue ids, and the search
window state. the durable queue itself rides `queue.json` on
disk. when a generation drains, it stops its watchers and waits
for its loops, so two generations never double-write or
double-upload.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one
fails. the module has its own artifact, its own version, and
its own update channel, `module-la.screenshots`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
