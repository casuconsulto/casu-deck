# la.screenshots

screenshot indexer deck slice (oz dec 16 2026
21:42 cst; box contract
cloud-box/screenshot-indexer-contract.md).
extracted to a hot-swap module dec 20 2026
(continue extractions, sequence after la.cast;
docs/hot-swap.md tier 2, docs/module-feed.md).

## shape

headless + windowed, one module
(`modules/la.screenshots`, contract v11):
the watcher pipeline is headless and starts at
Activate with no window; the search window is
its interface. they share the queue/mirror
single-writer state, so they extract together.

module owns:

- watcher over Pictures\Screenshots +
  Videos\Captures (explicit `watch_dirs`
  replaces defaults whole), file-stability
  debounce, sha256 dedupe
- durable queue + local mirror
  (`queue.json`/`mirror.json` in the state
  dir), upload pipeline: POST `/img` form
  (file + captured_at/source/app/title/
  privacy/sha256), bmp->png, >10mb jpeg
  recompress, 413/415 park, auth/network
  retry with backoff, `screenshots-retry`
  unparks
- pause (palette/tray, persisted
  `[screenshots] paused`; nothing captured or
  uploaded while paused, no retro-upload on
  resume) + denylist gates (seed: password
  managers)
- backfill: unindexed pile reported in
  status, `backfill_recent_days` recent-only
  enqueue, never mass-upload
- search window: GET `/screenshots/search`
  (empty query = `/screenshots/recent`),
  thumbnails, enter/double-click copies url;
  offline/token-missing falls back to the
  local mirror and says so
- share/slice upload form (`irc-share` source,
  same endpoint), routed through the
  generation by shell pending pull/complete

box owns: webp q90 transcode, ocr
transcription, harness vision description/
tags, fts+vector index. deck ocr is omitted
(no windows.media.ocr engine in this target);
the box transcribes. originals are never
moved/deleted. privacy=url public-by-url is
oz-approved; clipboard source toggle exists,
default off, not yet implemented (logs
honestly).

## shell seam (contract v11)

- resolved `[screenshots]` config snapshot:
  watch/state dirs resolved shell-side; token
  source + provisioned flag only -- the token
  value, `token_file`, and provisioning never
  cross to the module, ride a snapshot, or
  log. la.screenshots ini reads of
  token/token_file are refused shell-side.
- authenticated indexer http: shell attaches
  `base_url` + scoped bearer to a relative
  path; module owns form fields and status
  semantics.
- toast + clipboard presentation: url copy
  with no-clobber guard (text copied since the
  shot is never clobbered; the snipping-tool
  image is replaced on purpose), clickable
  toast copies again (shell callback, no
  generation pin), status balloon.
- window registration ceremony/fullscreen +
  pin, commands/settings/ini/log.

settings rows declared by the module: the
pipeline rows. `base_url`/`token`/
`token_file`/`state_dir` stay shell seam rows.

token provisioning is unchanged and
shell-owned (choice pending, not reinvented):
paste `token=` in `[screenshots]` once and
restart; the deck dpapi-encrypts it into
`<state_dir>/indexer-token.dpapi` and scrubs
the plaintext. `token_file=` same dpapi+scrub
(file deleted). env
`LAPLAYA_SCREENSHOTS_TOKEN` is runtime-only.
rotation: paste new token, restart.

## swap / fallback

snapshot handoff: pause, pending queue ids,
debounce candidates (duplicate toast
suppressed), clipboard sequences, skip
counters, last url, search window
open/query+caret/selection/scroll,
pinned/geometry. the durable queue rides
`queue.json`; drain stops watchers and waits
for the loops, so generations never
double-write or double-upload -- an upload in
flight at drain stays captured, retries under
the new generation, and server sha256 dedupe
lands one url.

restart restore: ini `[screenshots]
restore.json`, window half only (pause
persists in its own key, queue on disk),
honouring `[hub] restore_state`; restoring
never uploads/copies.

fallback: bundled artifact + host last-good,
no compiled duplicate in the shell. module
absent = named dispatch failure on
bar/tray/palette `hub.screenshots*` (declared
commands survive, ids/actions preserved);
watcher paused by absence -- shots accumulate
in the folder, pause ini state stands,
backfill reports the pile when the module
returns. share upload named-fails; the irc
caller keeps clipboard/save.

own channel/version (0.1 epoch, legacy
watcher/window paths in the build count);
module-only changes publish the la.screenshots
channel snapshot-free after the extraction
snapshot.

device proof owed (lenovo): win+prtsc shot ->
toast + url + clipboard no-clobber, search
window query/thumbnails/enter-copy, pause/
resume tray + palette, module reload mid-
queue with no duplicate upload, zombie absence
in diagnostics.
