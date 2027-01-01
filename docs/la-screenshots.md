# la.screenshots

la.screenshots watches your screenshot folders, uploads new shots
to the indexer, and gives you a search window over everything it
has indexed. take a shot, get a toast with a url, and the url is
already on your clipboard. it is a hot-swap module like the rest;
see [hot-swap.md](hot-swap.md) and [module-feed.md](module-feed.md)
for how modules ship and swap.

## shape

headless + windowed, one module (`modules/la.screenshots`, contract
v24): the watcher pipeline is headless and starts at Activate with
no window; the search window is its interface. they share the
queue/mirror single-writer state, so they extract together.

module owns:

- watcher over Pictures\Screenshots + Videos\Captures (explicit
  `watch_dirs` replaces defaults whole), file-stability debounce,
  sha256 dedupe
- durable queue + local mirror (`queue.json`/`mirror.json` in the
  state dir), upload pipeline: POST `/img` form (file +
  captured_at/source/app/title/privacy/sha256), bmp->png, >10mb jpeg
  recompress, 413/415 park, auth/network retry with backoff,
  `screenshots-retry` unparks
- pause (palette/tray, persisted `[screenshots] paused`; nothing
  captured or uploaded while paused, no retro-upload on resume) +
  denylist gates (seed: password managers)
- backfill: unindexed pile reported in status,
  `backfill_recent_days` recent-only enqueue, never mass-upload
- search window: GET `/screenshots/search` (empty query =
  `/screenshots/recent`), thumbnails, enter/double-click copies url;
  offline/token-missing falls back to the local mirror and says so
- share/slice upload form (`irc-share` source, same endpoint),
  routed through the generation by shell pending pull/complete

box owns: webp q90 transcode, ocr transcription, harness vision
description/tags, fts+vector index. deck ocr is omitted (no
windows.media.ocr engine in this target); the box transcribes.
originals are never moved or deleted. `privacy=url` means
public-by-url, and that is the accepted shape. a clipboard source
toggle exists in settings, default off; the clipboard source
itself is planned, not built, and the log says so plainly.

## shell seam (contract v11, shrunk v24)

- seam facts only: token source + provisioned flag and the restore
  switch -- the token value, `token_file`, and provisioning never
  cross to the module, ride a snapshot, or log. la.screenshots ini
  reads of token/token_file are refused shell-side, and the secret
  env names are stripped before the module resolver sees them.
- the module claims the `[screenshots]` section whole (step 8):
  it declares every settings row plus the written
  `paused`/`restore.json` excluded keys, resolves the section
  itself from the host-lent values + env, and the host persists
  the declaration (`declared-settings.json`) so the section keeps
  resolving in options while the generation is down. core holds
  no screenshots domain and no `[screenshots]` rows.
- authenticated indexer http: the shell attaches `base_url` and
  the scoped bearer credential to a relative path; the module owns
  form fields and status semantics.
- toast + clipboard presentation: url copy with no-clobber guard
  (text copied since the shot is never clobbered; the snipping-tool
  image is replaced on purpose), clickable toast copies again (shell
  callback, no generation pin), status balloon.
- window registration ceremony/fullscreen + pin,
  commands/settings/ini/log.

the shell seam still consumes `base_url`/`token`/`token_file`/
`state_dir` raw shell-side (http, provisioning, token dir) and
`copy_url` for clipboard presentation; the registry shape of
those rows is the module's declaration.

token provisioning is shell-owned: paste the token into
`[screenshots]` once and restart; the
deck dpapi-encrypts it into `<state_dir>/indexer-token.dpapi` and
scrubs the plaintext. `token_file=` same dpapi+scrub (file deleted).
env `LAPLAYA_SCREENSHOTS_TOKEN` is runtime-only. rotation: paste new
token, restart.

## swap / fallback

snapshot handoff: pause, pending queue ids, debounce candidates
(duplicate toast suppressed), clipboard sequences, skip counters,
last url, search window open/query+caret/selection/scroll,
pinned/geometry. the durable queue rides `queue.json`; drain stops
watchers and waits for the loops, so generations never double-write
or double-upload -- an upload in flight at drain stays captured,
retries under the new generation, and server sha256 dedupe lands one
url.

restart restore: ini `[screenshots] restore.json`, window half only
(pause persists in its own key, queue on disk), honouring
`[hub] restore_state`; restoring never uploads/copies.

fallback: bundled artifact + host last-good, no compiled duplicate
in the shell. module absent = named dispatch failure on
bar/tray/palette `hub.screenshots*` (declared commands survive,
ids/actions preserved); watcher paused by absence -- shots
accumulate in the folder, pause ini state stands, backfill reports
the pile when the module returns. share upload named-fails; the irc
caller keeps clipboard/save.

it ships on its own channel and version (0.1 epoch), so a
module-only change publishes without a snapshot bump.

checking it on hardware means: a win+prtsc shot produces a toast,
a url, and a clipboard copy that does not clobber; the search
window answers a query with thumbnails and enter copies; pause
and resume work from tray and palette; a module reload mid-queue
uploads nothing twice; and diagnostics shows no zombie watcher.
