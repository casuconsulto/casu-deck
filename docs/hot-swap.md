# casu-deck update-in-place / hot-swap roadmap

status: slice 1 (state externalization audit + cheap
gaps) built dec 16 2026, see appendix; slice 2 (holder
extraction, both roles in-process behind
`[hub] holder_enabled`, default off) and slice 3 (holder
process split behind `[hub] holder_process_split`,
default off, `hub_reload` brain handoff with restart
fallback) built dec 17 2026 -- see "slice 3" below.
slice 4 (hub_update trusts the handoff: rename-aside
file swap + brain generation swap + shell handoff,
restart fallback) built dec 17 2026 -- see "slice 4".
holder split enabled + reload-proven on device dec 17;
slice 4 device proof owed. tier 2 core built dec 19
2026 on oz go ("tier2 straight"): contracts + module
host + la.pet as first loadable module, see "tier 2
built slice" below. per-component shipping feed +
hash-diff apply built dec 19 2026 -- see
docs/module-feed.md (manifest v2 beside v1 whole-zip;
daemon/shell/module tiers swap only when their hashes
move); the lanes met same day: la.pet lives at
modules/la.pet/ (feed ci discovery), the host wires
the feed's ModuleSwapTrigger seam + consumes pending
markers, one shared [hub] modules_dir tree. device
proof owed. selective per-component ci builds dec 19
2026 (oz: build/download only the changed module):
path-filtered monorepo ci, explicit dependency graph,
hash-verified carry-over from the previous edge release
-- docs/module-feed.md selective ci section. module
boundary rule (oz dec 19): own window/interface = own
module; headless services (keybinds first) are modules
too, contracts must not require a window.
oz, dec 16 2026 22:41 cst: update-in-place / hot-swap roadmap
wanted very soon. the tier shape below is tacitus framing
for that direction, unratified in detail; oz rulings are
marked as his, everything else is proposal.

## principle

**state and sockets live in the thing that doesn't restart.**

every swap tier is the same move at a different depth: shrink
what has to die to pick up new code, and move everything that
must survive -- playback position, drafts, pending approvals,
irc connections, listening sockets, hotkeys -- into a layer
that outlives the swap. a restart you can see is a bug in the
tier below it; a swap oz can't feel is the acceptance bar.

corollaries:

- **never swap unsigned/unapproved code.** hot-swap changes
  how an approved build lands, not who approves it. edge
  builds still verify hash, still ride the approval policy
  (veto window, phone surface), still audit honestly.
  module-install class stays ask, never standing-answer.
- **last good always runnable.** every tier keeps the previous
  generation intact until the new one proves itself, and
  rollback is a swap back, not a reinstall.
- **drain, don't yank.** in-flight work (a dispatch, a card
  being answered, a track crossfading) finishes or hands off
  explicitly; nothing is silently dropped mid-flight.
- **config, not constants.** paths, ports, timeouts, tier
  enablement are ini values with today's behavior as default,
  per the nothing-hardcoded ruling (oz, dec 16 2026).
- **the watcher invariant holds** (oz, dec 15 2026): a file
  change re-renders/swaps its own tier only. manifest edits
  never trigger module swaps; module swaps never restart the
  daemon; nothing below its tier reaches up.

## where we are (dec 16 2026, build ~112)

- **manifest/ui hot reload: built.** `casu-deck-manifest/v1`,
  watched files, validate-whole-then-swap, last-good + banner
  on invalid, state preserved by object id, registry rebuilds
  atomically. proof surface is the prompt; most windows are
  still compiled xaml/code.
- **update-in-place: built, restart-shaped.** `hub_update`
  stages + verifies the edge build, flushes the ui snapshot
  (playback, queue, windows, irc selection, drafts), restarts
  shell + daemon, restores. rollback on failed boot. oz feels
  it: music gaps, windows blink, irc reconnects.
- **daemon lifecycle:** go daemon owns local protocol listener,
  approval gate, dialogue state, audit; `hub_reload` restarts
  it in place. boot records + verdicts exist
  (`go/internal/daemon/lifecycle.go`).
- **shell registrations:** global hotkeys (`RegisterHotKey`),
  double-alt passive keyboard hook, tray icon, appbar
  reservation, single-instance mutex + intent pipe. all owned
  by the wpf process; all die with it today.

## tier 1 -- manifest/ui hot reload, widened

exists; the work is coverage, not mechanism.

- migrate compiled windows to manifests one surface at a time
  (palette, approvals queue, options, logs are the valuable
  ones -- they change most). each migration keeps the compiled
  window as fallback until the manifest surface proves out on
  device.
- theme/token reload joins this tier: palette + font ini edits
  re-render live, no restart (config-ification set 5).
  slice 1: ini watcher + `[ui] accent`/`font`/
  `font_emphasis` re-apply live, last-good on invalid
  accent (appendix). compiled Theme.xaml brushes other
  than Accent/FontMono/FontEmphasis are not ini tokens
  yet -- named gap, appendix.
- window geometry persistence (`[windows] size.<key>`) is
  state-externalization groundwork for every higher tier:
  geometry must live outside the thing being swapped.
  slice 1: `size.<key>` + `pos.<key>` for singleton
  surfaces, clamped restore (appendix).
- acceptance: edit a manifest/theme/geometry value on the
  lenovo, surface changes with focus/scroll/draft intact;
  break it, last good + banner; no process restarts in log.

## tier 2 -- wpf module swap (collectible assembly load contexts)

compiled-in `la.*` modules become loadable assemblies the
shell can drain, unload, and reload without dying. this is
the same seam as programmatic module attach (hub.md dec 16
rulings: manifest + hash approval, supervised launch, hot
attach registers commands/ui) -- attach is tier 2 with a
provenance gate in front.

shape (tacitus framing):

- **contract assembly in the default context.** a small,
  versioned `CasuDeck.Contracts` (module interface, command
  registration, state snapshot/restore, drain protocol) loads
  once and never unloads. modules reference only contracts +
  core; any module type leaking into shell statics, event
  handlers, or dispatcher queues pins the context forever.
- **one collectible `AssemblyLoadContext` per module
  generation.** load new generation beside old, health-check
  it (construct, register commands into a shadow registry,
  render offscreen), then cut over: swap registry entries
  atomically, hand state across via the snapshot contract,
  drain old (stop accepting commands, finish/cancel in-flight,
  dispose windows/timers/hooks), unload, verify with a weak
  reference + forced gc that the context actually died.
- **unload failure is a first-class outcome.** collectible
  unload is cooperative; one leaked handler and it never
  completes. timeout -> log the leak suspects, keep running
  the new generation, mark the old context zombie, and let
  the next full restart collect it. never block oz on gc.
- **wpf-specific traps, named up front:** compiled xaml/baml
  in a collectible context, `Application.Current` resources,
  data templates keyed by module types, and theme dictionaries
  all root types in the default context. modules ship code +
  manifest ui (tier 1 renderer), not their own xaml, until a
  spike proves baml unloads clean. this is another reason
  tier 1 coverage comes first.
- **state handoff is the snapshot contract**, same schema
  family as ui snapshot restore: module serializes its slice
  (irc selection + composer draft, player queue + position),
  new generation restores. schema versioned; incompatible
  snapshot = fresh start for that module, logged, never a
  crash loop.
- acceptance: swap la.irc generation mid-conversation --
  panel stays open, selection/draft/scroll intact, ws either
  survives (socket in shell-owned service) or reconnects with
  resume before oz can type; swap la.playa mid-track --
  audio does not gap (playback engine is shell/core-owned,
  module is control surface; if the engine must move, it
  moves to the holder in tier 3 first). unload verified by
  weak-ref death in diagnostics, or zombie honestly reported.

### tier 2 built slice (dec 19 2026, oz go)

provenance: oz go dec 19 2026, tier 2 straight, la.pet
first module. built in one feature-set batch; the
per-module feed/ci lane landed the same day
(docs/module-feed.md) and this slice was rebased onto
it: module project at modules/la.pet/ for feed ci
discovery, host api + manifest format below are the
seam, ModuleSwapTrigger wired, pending markers
consumed at startup.

- **contracts** (`wpf/CasuDeck.Contracts`, net8.0, no
  wpf reference, default load context, never unloads):
  `ICasuModule` (id, version, contract version,
  command descriptors, settings-row descriptors,
  initialize / snapshot capture+restore as json string /
  activate / config-changed / execute / drain / dispose),
  `IModuleHostContext` (ini read/write, log, options
  request, window registration, host subscriptions:
  audio bands + keycap events/ceremony state),
  `ModuleWindowDescriptor` + handle. contract version
  is an integer (`ContractVersion.Current` = 2 since
  dec 19 2026 subscriptions, host accepts
  `[MinSupported, Current]` = 1..2), checked in the
  manifest and again on the constructed module;
  refusal names both numbers. a v2 module on a v1
  shell is refused at the manifest gate, last-good
  generation keeps running.
- **module host** (`Laplaya.Core/Hub/Modules/ModuleHost.cs`,
  pure core, ui-thread affinity is the caller's):
  one collectible `AssemblyLoadContext` per generation;
  contracts + core resolve to the default context
  (shared type identity), framework/wpf fall through,
  private deps load from the module dir. artifact
  resolution per id: `[hub] modules_dir/<id>/` (default
  `modules/` beside the exe, env `LAPLAYA_MODULES_DIR`
  -- one tree shared with the component feed), then
  bundled `<exe>/modules/<id>/` (same tree in the
  default layout, deduped), then last-good
  stash. sha256 verified before load; health check =
  construct + id/version/contract match + shadow
  command registry (unique ids/actions, no collision
  with shell/manifest commands, id prefixed by module
  field) + settings-row validation. cutover: snapshot
  capture from old, initialize + restore new, atomic
  command-set swap (immutable snapshot, whole-registry
  recompose in the shell), drain + dispose old, activate
  new. activate failure rolls back to the outgoing
  artifact as loaded (stash-current) with the snapshot
  handed across. unload verified by weak reference in
  the background (`[hub] module_unload_timeout_secs`,
  default 10); timeout = zombie generation named in log,
  options, and diagnostics shell.modules, new generation
  keeps running. `[hub] modules_enabled=false` is the
  kill switch.
- **manifest format** (`module.json` beside the dll,
  the feed lane's contract):
  `{"schema":"casu-deck-module/v1","id":"la.pet",
  "version":"1.0.0","contract_version":2,
  "assembly":"CasuDeck.LaPet.dll",
  "entry_type":"CasuDeck.LaPet.PetModule",
  "sha256":"<hex sha256 of the assembly>"}`.
  assembly is a plain file name (no paths out of the
  module dir); entry_type may be omitted only when the
  assembly has exactly one `ICasuModule`. host api for
  the feed lane: `ModuleHost.LoadAll / LoadInitial /
  Reload(id) / ReloadFrom(id, dir, source) /
  Rollback(id) / States() / CommandSets / TryExecute /
  NotifyConfigChanged / DrainAll`, plus
  `CandidatesFor` / `DiscoverIds` for discovery.
  generations load from a private copy under
  `modules_dir/.stash/generations/`, so the source
  tree is never file-locked by the running generation:
  the feed stages to `<id>.staged-<build>/`, the shell
  trigger swaps via ReloadFrom on the ui thread, then
  promotes the staged tree into `<modules_dir>/<id>`
  and clears any pending marker; markers left by a
  pre-host build are consumed at startup. dropping a
  verified artifact into modules_dir + `module.reload`
  also works; approval is the feed's module.update
  class (docs/module-feed.md).
- **last-good / rollback**: artifact stash under
  `modules_dir/.stash/{current,last-good}/<id>/`,
  rotated at successful activate (previous current
  becomes last-good; same version+sha reload does not
  rotate). manual rollback loads last-good and toggles
  (outgoing becomes last-good), options shows the
  last-good version. initial load walks
  modules_dir -> bundled -> last-good until one loads,
  each refusal logged by name.
- **la.pet extraction** (`modules/la.pet/`,
  `CasuDeck.LaPet.dll`): pet window/canvas/toy/particle
  windows moved out of the shell, code-only (no
  xaml/baml), referencing contracts + core only.
  behaviour unchanged; settings/state persist in ini
  `[pet]` through the host context (enabled, clicks,
  scars, home pos), snapshot carries toy
  position/floating/visibility across generations.
  fallback choice: **bundled artifact, no compiled-in
  duplicate** -- publish copies the module dll +
  generated `module.json` (sha256) into
  `modules/la.pet/` in the deck zip; if a modules_dir
  artifact is missing/corrupt the bundled generation
  loads, named in log/options/diagnostics by source.
  the shell never references module types (build-only
  project reference), so nothing pins the generation.
- **shell-owned window policy**: modules register
  windows (`RegisterWindow`) with key/default-pinned/
  hide-on-fullscreen/click-through; the shell registry
  holds weak references only, applies topmost (pet =
  the named always-on-top exception), the passkey
  ceremony drop clears registered module windows
  explicitly (plus application enumeration), and the
  fullscreen probe lives shell-side with a callback
  into the module. generation drain force-unregisters.
  pet click-through/topmost exception preserved.
- **surfaces**: palette `module.list` / `module.reload`
  / `module.rollback`; options debug section (hidden
  by default) gains an expandable "modules (hot-swap)"
  section -- id/version/generation/state as text
  (never colour alone), source, last-good, zombie
  generations, reload + rollback buttons. diagnostics
  `shell.modules` carries the same state (no paths).
  pet commands register with the module generation and
  leave the palette when it is down; declared command
  ids stay reserved + bindable so keybinds/bar buttons
  keep meaning and dispatch names the dead module.
- **per-artifact versioning** (oz ruling dec 19 2026
  15:27 cst: "la.pet is totally not on build 272; each
  artifact should have its own build history"): scheme
  in docs/module-feed.md -- each artifact's version is
  `<epoch>.<own input-commit count>` stamped
  `+build.<n>.<input-sha>` with a history pointer
  (la.pet `0.3.<n>`, shell/daemon `0.1.<n>` at adoption);
  the global build is only the feed snapshot id, never
  a component version in ui/diagnostics/manifest.
  generation (host swap count) is shown separately and
  is not a version.
- **staged trees are not candidates** (oz bug dec 19
  2026): `modules/la.pet.staged-272` was scanned as a
  module, refused by directory name, and toasted
  failed-to-load while the pending swap then loaded
  the pet fine. discovery now skips `*.staged-*` trees
  and any dir whose manifest names a different module
  (log line, no failed state/toast); test-pinned.
- **tests**: fixture module
  (`wpf/tests/fixtures/TestModule`) driven through the
  real host -- load/activate/dispatch, snapshot handoff
  across reload, atomic cutover (immutable set swap,
  duplicate composition throws), sha256 refusal,
  contract refusal (manifest + module), rollback to
  last-good, activate-failure rollback, initial-load
  fallback to bundled, feed-staged ReloadFrom swap
  with source tree deletable under the running
  generation, unload weakref death with no zombie.
  named gaps: settings rows are declared +
  validated but options still renders the pet group
  from the core registry (module-row rendering is a
  later slice); health check is construct + shadow
  registry, no offscreen render; device proof (swap
  la.pet on the lenovo, ceremony drop over the pet,
  fullscreen hide, zombie absence in diagnostics) is
  oz's check after install.

- **entry-type / generation-copy incident** (snapshot
  275, dec 19 2026 15:41 cst): pet went down
  `state=failed gen0`, error "entry type
  'CasuDeck.LaPet.PetModule' not found" -- the type was
  present and the artifact hash-verified. root cause:
  per-artifact ci stamps pass `-p:Version=<stamp>` as a
  global property, which leaked into the shared
  contracts/core builds, so the module recorded
  references `CasuDeck.Contracts/Laplaya.Core 0.3.9`
  against a shell that had loaded `0.1.208`; dependency
  resolution refused and `GetType(throwOnError: false)`
  reported a present type as missing. fixes, all
  test-pinned: shared assembly identity pinned
  (`AssemblyVersion 0.1.0.0` in contracts + core, at or
  below every installed shell so a module-only swap
  recovers on the current install; bump only with a
  `contract_version` bump, shell+module together),
  module references strip `Version`/
  `InformationalVersion` globals, entry resolution
  throws with the real load reason, generation dirs
  unique per process+attempt (overlap shells no longer
  copy over a mapped dll; sweep skips locked dirs),
  artifact copies payload-first/manifest-last with lock
  retry + hash verify before load/promote/stage-rename,
  staged trees built beside their final name and
  renamed in. recovery: initial load and
  `module.reload`-when-down walk modules_dir -> bundled
  -> stash-current -> last-good; a refused feed swap
  with nothing running recovers on a fallback
  generation (`RolledBack`) without promoting the
  refused tree or clearing its pending marker, so the
  pet comes back immediately and the staged artifact
  retries at next start/feed.

### module boundary ruling (oz dec 19 2026 15:43 cst)

folded after the entry fix above; sequence starts only
once the host is proven and the bug is fixed on oz's
machine.

- **boundary rule**: a surface with its own window /
  interface is its own module. headless services are
  modules too -- no graphical shell required; contracts
  must support a module that registers commands,
  settings, and lifecycle hooks and never opens a
  window (window registration stays optional, never a
  host assumption).
- **keybinds first** (early, before the windowed
  surfaces): the keybind service as a headless module --
  `RegisterHotKey` chords, double-alt / double-tap
  detection, and the rebind registry. generation swap
  unregisters the old generation's chords before
  registering the new one's, so a swap never
  self-collides with win32 error 1409; overlap-shell
  handoff interacts the same way (the 15:41 cst 1409
  burst was the new shell registering while the old
  shell still held every chord -- transient, recovered
  to 38/38, but the module swap must not reproduce it
  in-process).
- **la.keys extracted** (oz dec 20 02:20 cst
  "extract"): `modules/la.keys`, headless, contract
  v3 (host lends bar handle + resolved bind table +
  dispatch + registration report; v3 module on v2 shell
  refused by name, last-good holds chords). module owns
  RegisterHotKey + passive double-tap hook +
  registration lifecycle; shell owns bind resolution
  (registry + ini overrides + palette capture/rebind
  rows) and dispatch. swap order: host drains old
  generation (unregisters all) before activating new;
  every re-register unregisters before registering --
  no 1409 self-collision. bundled artifact + last-good
  fallback; module absent = named hotkey failure in
  rebind result + diagnostics, never silent dead chords.
  own channel/version, snapshot-free module publishes.
- **la.irc extracted** (oz dec 20 17:55 cst "continue
  extractions"): `modules/la.irc`, windowed, contract
  v4 (shell lends window registration/topmost/
  ceremony/fullscreen + pin chrome, commands, settings
  rows, ini/log, toast sink, share upload, passkey
  login, vim shell, text selection, resolved config
  snapshot; v4 module on v3 shell refused by name at
  the manifest gate, last-good/bundled holds irc until
  the shell updates; MinSupported stays 1 so older
  generations remain last-good candidates). module owns
  slide-out/pop-out window, bouncer client (ws + rest,
  api.casuconsulto.click/bownser/*), ansi viewer,
  notifications/patterns, grouping/pin/layout, composer
  (readline/vim, slash, caret), share/slice export.
  markup ships as loose xaml embedded resource parsed
  by XamlReader, never compiled baml (baml roots module
  types in the default context and pins the
  generation). snapshot handoff: open window, scroll,
  draft+caret, selection, grouping/layout cache,
  collapsed groups, pop-out geometry; session/token
  never ride the snapshot or logs -- the client reads
  ini [bouncer] session at connect, a 401 parks in
  memory only, next generation retries the ini session
  like a hub reload. restart restore: module persists
  the same snapshot debounced to ini [bouncer]
  restore.json (honouring [hub] restore_state); the
  shell ui snapshot seeds it once on first boot after
  extraction, then stops carrying irc state. palette
  group owner is irc; command ids keep hub.irc*
  spelling (bar-button ini + keybind slugs point at
  them). bundled artifact + last-good fallback, no
  compiled duplicate in the shell; module absent =
  named dispatch failure, never a silent dead
  ctrl+alt+win+i. own channel/version (0.1 epoch,
  legacy window/client paths in the build count),
  snapshot-free module publishes after the extraction
  snapshot.
- **la.approvals extracted** (oz dec 20 17:55 cst
  "continue extractions", sequence after irc):
  `modules/la.approvals` (la.* namespace + the
  surface's own vocabulary -- queue, ini
  [approval], policy classes, hub.approvals all
  say approvals), windowed, contract v5 (shell
  lends daemon pending-dialogue feed + verb
  send/query, tray/bar badge, route-routed
  approval toast sink, fullscreen probe, bind
  display, window drag/tooltips, read-only text
  + dialogue field controls -- one renderer
  shared with agent views, never a module copy
  -- and the proposal passkey signing seam; v5
  module on v4 shell refused by name at the
  manifest gate, last-good/bundled holds
  approvals until the shell updates;
  MinSupported stays 1). module owns queue/card/
  history windows, proposal surfacing ui, and
  presentation: tiers queue|toast|card floors,
  escalation re-toasts, visible-only approve/
  veto/view (ctrl+alt+win+y/n/u, view-first,
  never a hidden item), universal approve any
  kind. daemon owns cards + policy ask/veto/
  always classes + timers; shell owns ceremony
  topmost drop (window registration) and native
  webauthn signing (rp approve.casuconsulto.click,
  user verification required): fetch canonical
  -> render in queue detail -> sign re-fetches
  and refuses on canonical-hash mismatch, so
  rendered bytes are signed bytes; nonce/
  assertion/secrets never cross the seam, ride
  a snapshot, or log. persistent toasts stay
  shell chrome until the toasts slice; the seam
  is route-routed (approval:<id>:queue|card) so
  toasts survive a generation swap without
  pinning it and visible-toast targets stay
  honest. markup loose xaml embedded resource
  parsed by XamlReader, never compiled baml.
  snapshot handoff: queue open/selected/tab/
  other-draft, card draft, seen/just-answered/
  escalation/toasted state -- pending cards
  persist across swap without re-toast/re-pop;
  drafts in-memory only. restart restore: ini
  [approval] restore.json (queue open/selected/
  tab); shell ui snapshot seeds once from legacy
  queue geometry, then stops carrying it. audit
  readout stays shell (views + audit tail span
  more than approvals; opens cards via module
  action). palette owner approvals, hub.*
  command ids preserved (bar-button ini +
  keybind slugs point at them). bundled artifact
  + last-good fallback, no compiled duplicate;
  module absent = named dispatch failure,
  approve chords never silent dead, badge still
  counts from the shell feed copy. own channel/
  version (0.1 epoch, legacy queue/card paths in
  the build count), snapshot-free module
  publishes after the extraction snapshot.
- **la.palette extracted** (oz dec 20 17:55 cst
  "continue extractions", sequence after
  approvals): `modules/la.palette`, windowed,
  contract v6 (shell lends the one composed
  command registry snapshot/dispatch -- module
  command aggregation incl. theme commands +
  pet.preview, core fuzzy tiers title/id/
  keywords/owner/description + keybind chord
  tiers shared, no duplicate registry -- bind
  table/rebind persistence + la.keys
  capture suspend/resume, window registration
  topmost/ceremony/fullscreen tracking + pin
  chrome, settings/ini/log; v6 module on v5
  shell refused by name at the manifest gate,
  last-good/bundled holds the palette until
  the shell updates; MinSupported stays 1).
  module owns the palette window/search
  surface (group-by-owner default on, ini
  [ui] palette_group_by_owner toggle,
  description wrap), keybind rows (right
  arrow expands, capture/rebind, duplicates
  block, overlaps warn), pet preview
  sub-mode, pinned presentation (default
  pinned, ini [windows] topmost.palette;
  pin-button toggle moves registry intent so
  the reassert poll cannot undo an unpin).
  markup loose xaml embedded resource parsed
  by XamlReader, never compiled baml.
  snapshot handoff: open/query/saved query/
  pet-preview mode/selection/expanded action/
  group toggle/pinned; capture state never
  rides it -- drain ends capture, resumes
  hotkeys, discards the half-captured chord
  unpersisted. no restart restore (transient
  surface, deliberately not reopened on
  boot). palette owner palette, hub.palette
  id + bar-button ini + sem-palette/
  router-palette slugs preserved (bar button
  survives module-down via declared commands,
  click names the dead module). bundled
  artifact + last-good fallback, no compiled
  duplicate; module absent = named dispatch
  failure, ctrl+alt+win+/ and ctrl+alt+win+c
  never silent dead. own channel/version
  (0.1 epoch, legacy window paths in the
  build count), snapshot-free module
  publishes after the extraction snapshot.
- **la.prompt extracted** (oz dec 20 17:55 cst
  "continue extractions", sequence after
  palette): `modules/la.prompt`, windowed,
  contract v7 (shell lends resolved prompt/
  editor config snapshot -- no [prompt] token,
  onboarding token, or [bouncer] session ever
  crosses -- manifest slot snapshot + change
  subscription with file watching/last-good
  shell-side, harness dispatch seam with
  bootstrap assembly/auth selection/http/
  history+outbox append shell-side and the
  provenance line + harness-agent title
  computed there from the core outcome, never
  tacitus, window registration topmost/
  ceremony/fullscreen tracking + pin chrome,
  transient focus with caret preserved, window
  drag, vim shell, command dispatch,
  settings/ini/log; v7 module on v6 shell
  refused by name at the manifest gate,
  last-good/bundled holds the prompt until the
  shell updates; MinSupported stays 1).
  module owns the prompt window, manifest
  renderer (its only consumer), composer
  (plain/readline/vim, autofocus with caret,
  click-outside dismiss, dispatch hold-open),
  dispatch presentation (idle/sending/
  answered/failed, cancel, carry-context
  toggle), and history presentation (reply
  title/provenance/body, copy). double-alt is
  la.keys dispatching action `prompt`
  through the shell registry to this module.
  no guide/voice surface exists on this window
  today, so no seam is invented for one.
  markup loose xaml embedded resource parsed
  by XamlReader, never compiled baml.
  snapshot handoff: open/draft+selection/
  history (last prompt+reply, reply title/
  provenance/body/visible, carry toggle,
  status line)/pinned/geometry; a dispatch in
  flight at drain is cancelled (logs cancelled
  shell-side, draft kept for re-dispatch),
  in-flight state never rides the snapshot.
  drafts ride snapshot + restart restore only,
  never the log. restart restore: ini
  [prompt] restore.json (open/draft/selection/
  geometry, honouring [hub] restore_state);
  shell ui snapshot seeds once from legacy
  prompt state, then stops carrying it;
  history does not restart-restore (it never
  did). prompt owner prompt, hub.prompt id +
  bar-button ini + router-prompt slug
  preserved (manifest still declares hub.prompt
  as a surface function; loaded module wins
  the registry slot, manifest entry serves
  while the module is down so dispatch names
  the failure). bundled artifact + last-good
  fallback, no compiled duplicate; module
  absent = named dispatch failure, double-alt
  never silent dead. own channel/version (0.1
  epoch, legacy window/renderer paths in the
  build count), snapshot-free module publishes
  after the extraction snapshot.
- **la.options extracted** (oz dec 20 17:55 cst
  "continue extractions", sequence after
  prompt): `modules/la.options`, windowed,
  contract v8 (shell lends settings-registry
  snapshot + apply/persist ini -- secrets
  write-only, presence only in the snapshot,
  never value/log/status, and la.options ini
  reads are redacted shell-side -- module list/
  reload/rollback actions, theme catalogue/
  apply seam with the picker shell-side until
  themes extraction, auth/passkey seam with
  passcode/token shell-side, window registration
  ceremony/fullscreen + pin, commands/settings/
  log; v8 module on v7 shell refused by name at
  the manifest gate, last-good/bundled holds
  options until the shell updates; MinSupported
  stays 1). module owns the options window:
  all-settings registry rendering (bool/int/
  double/enum/text/secret, ini.example parity,
  grouped expanders + search, SettingRow slider/
  value/reset badges, pattern rows, pet group +
  action-weights editor), bar buttons enabled/
  disabled expanders, fonts, theme combo +
  picker button, auth presentation, audio,
  daemon/debug (hidden unless requested, modules
  debug expandable reload/rollback), updates,
  keybinds double-tap, nested wheel. settings
  rows declared: none -- options renders the
  registry, row meanings stay owned by the
  declaring modules/shell. markup loose xaml
  embedded resource parsed by XamlReader, never
  compiled baml. snapshot handoff: open/focus
  target/section expanded (all-settings,
  disabled bar, daemon status, modules,
  keybinds, each settings group)/search
  (all-settings, bar filter, daemon)/scroll
  (outer + inner)/show-debug/main non-secret
  text fields/status/pinned/geometry; secret
  fields (passcode, secret rows) blank on swap
  by construction. restart restore: ini
  [options] restore.json, same shape, honouring
  [hub] restore_state; shell ui snapshot seeds
  open/geometry once, then stops carrying
  options. options owner options, hub.options/
  hub.fonts/hub.debug ids + actions preserved.
  bundled artifact + last-good fallback, no
  compiled duplicate; module absent = named
  dispatch failure, options chord/bar button
  survive module-down. own channel/version
  (0.1 epoch, legacy window/row paths in the
  build count), snapshot-free module publishes
  after the extraction snapshot.
- **la.library extracted** (oz dec 20 17:55 cst
  "continue extractions", sequence after
  options): `modules/la.library`, windowed,
  contract v9 (shell lends catalog seam --
  stale-while-revalidate memory/disk cache
  stale 10m shared with search/pond/bar, no
  module copy; daemon resync 15m daemon-side
  via [config] library_refresh_mins --
  playlists api fetch, typed queue/player
  verbs with atomic multi-select id blocks in
  display order and queue-only delete, daemon
  resolves ids and names unknown tracks +
  resyncs, cast action seam for right-click
  track/selection/playlist that the la.cast
  extraction reroutes later, queue-slideout
  request, window registration ceremony/
  fullscreen + pin, commands/settings/ini/
  log, toast; v9 module on v8 shell refused
  by name at the manifest gate, last-good/
  bundled holds library until the shell
  updates; MinSupported stays 1). module owns
  the library window: artists tab (term-based
  whole-catalog filter, artist-name match
  shows whole catalog, title terms filter
  tracks, slug/diacritic fold, counts),
  playlists tab (system + api merge/dedupe,
  load/shuffle/queue-next, save queue, build
  shuffled artist/search/all, open .m3u),
  multi-select sort/filter actions, recheck
  presentation (palette/button daemon resync
  + cache force-refresh, outcome toasted,
  open window repaints from the same
  recheck). settings row declared: [player]
  sort_default; library_refresh_mins/
  cache_hours stay daemon rows. markup loose
  xaml embedded resource parsed by
  XamlReader, never compiled baml. snapshot
  handoff: open/tab/query+caret/selection
  (artist, track ids display order, playlist
  id)/sort/scrolls (artist/track/playlist)/
  save+build text/status/count/cache version/
  pinned/geometry; catalog tracks never ride
  it -- shell cache re-serves, selection
  re-applies by id, cache version names a
  catalog change across the handoff. restart
  restore: ini [library] restore.json, same
  shape, honouring [hub] restore_state; shell
  ui snapshot seeds open/tab/geometry once,
  then stops carrying library. library owner
  library, player.library/
  player.library-refresh ids + sem-library
  slug preserved (playlists tab entry is the
  internal library-playlists action, as
  before). bundled artifact + last-good
  fallback, no compiled duplicate; module
  absent = named dispatch failure, library
  chord/bar/palette/tray/menu survive
  module-down, search/pond catalog cache
  unaffected. own channel/version (0.1 epoch,
  legacy window paths in the build count),
  snapshot-free module publishes after the
  extraction snapshot.
- **la.cast extracted** (oz dec 20 17:55 cst
  "continue extractions", sequence after
  library): `modules/la.cast`, windowed,
  contract v10 (shell lends resolved [cast]
  layout + restore switch, daemon cast-state
  feed off the status poll -- association/
  label/mode, subscribe replays last known,
  never discovers or casts -- typed daemon
  cast verbs: pair/status discovery ladder,
  youtube/launch/remote/text/input/volume/
  mute/power ecp control, send/stream/
  playlist/tracks dlna-or-media-assistant
  player path, cast mode; window
  registration ceremony/fullscreen + pin,
  commands/settings/ini/log, toast; v10
  module on a v9 shell refused by name at
  the manifest gate, last-good/bundled holds
  cast until the shell updates; MinSupported
  stays 1). module owns the cast window/
  client surface: association header (find
  tv + manual ip reveal), youtube omnibox
  (search/channel browse, lazy thumbnails +
  continuation, click casts), remote d-pad/
  transport + arrows/enter keyboard nav,
  type-on-tv keyboard, volume/mute, channel
  + hdmi dropdowns, live [cast] layout
  sections. discovery/ssdp-ecp ladder +
  association persist, dlna MediaServer
  fallback, pls/playlist chaining, cast-mode
  transport + mode persist stay daemon-side;
  agent cast cards daemon-side under
  policy.cast, oz-initiated direct; no
  channel installs ever (shared tv, dlna
  pull is the no-install fallback). settings
  row declared: [cast] layout; enabled/
  device/ip/media_assistant_id stay daemon
  rows. surface code-built, no xaml at all
  (loose-xaml rule by construction, no
  baml). always-on-top manual-close
  exception preserved: descriptor default-
  pinned (ini topmost.cast unpin wins),
  fullscreen does not hide, ceremony drop
  still clears. snapshot handoff: open/
  focus/query+caret/ip+reveal/type text/
  channel/results/scroll/status +
  association/mode + pinned/geometry;
  restoring never searches/pairs/casts, no
  auto-cast on swap/boot. restart restore:
  ini [cast] restore.json, same shape,
  honouring [hub] restore_state; shell ui
  snapshot never carried cast, no legacy
  seed. library cast seam rerouted through
  the generation, direct-verb fallback when
  down (queue/player-icon cast same), so
  library cast survives module-down; bar
  chip/button + palette cast.* named-fail.
  cast owner cast, cast.* ids + cast-*
  actions preserved. bundled artifact +
  last-good fallback, no compiled duplicate.
  own channel/version (0.1 epoch, legacy
  window/client paths in the build count),
  snapshot-free module publishes after the
  extraction snapshot.
- **la.screenshots extracted** (oz dec 20 2026
  17:55 cst "continue extractions", sequence
  after cast): `modules/la.screenshots`,
  headless watcher + windowed search in one
  module (they share the queue/mirror
  single-writer state; splitting them would
  put two generations on queue.json), contract
  v11 (shell lends resolved [screenshots]
  config snapshot -- watch/state dirs resolved
  shell-side, token/token_file/provisioning
  never cross, source + provisioned only --
  authenticated indexer http seam: shell
  attaches base_url + scoped bearer to a
  relative path, module owns form fields;
  toast + clipboard presentation: no-clobber
  url copy + clickable toast shell-owned so
  no module callback pins a generation;
  status balloon; share/slice pending
  pull/complete; window registration
  ceremony/fullscreen + pin, commands/
  settings/ini/log; v11 module on a v10 shell
  refused by name at the manifest gate,
  last-good/bundled holds screenshots until
  the shell updates; MinSupported stays 1).
  module owns watcher (Pictures\Screenshots +
  Videos\Captures), debounce/stability, sha
  dedupe, durable queue/mirror, upload
  pipeline (bmp->png, >10mb jpeg recompress,
  413/415 park, auth/network retry), search/
  recent + mirror fallback + merge, backfill
  report/recent enqueue, pause/denylist gates,
  search window (thumbnails, enter copies
  url), share/slice upload form (irc-share,
  same endpoint). box transcodes webp q90,
  ocr/describe/index async box-side; deck ocr
  omitted (no engine in this target).
  settings rows declared: pipeline rows;
  base_url/token/token_file/state_dir stay
  shell seam rows. token provisioning
  unchanged (ini paste -> dpapi + scrub,
  token_file, env runtime-only; choice
  pending, not reinvented) and shell-owned:
  the token never crosses the seam, rides a
  snapshot, or logs; la.screenshots ini reads
  of token/token_file are refused shell-side.
  surface code-built, no xaml at all
  (loose-xaml rule by construction, no baml).
  snapshot handoff: pause, pending queue ids,
  debounce candidates (duplicate toast
  suppressed), clipboard sequences, skip
  counters, last url, search window
  open/query+caret/selection/scroll, pinned/
  geometry; durable queue rides queue.json,
  drain stops watchers and waits for loops so
  generations never double-write/double-upload
  (in-flight row stays captured, retries,
  server sha dedupes to one url). restart
  restore: ini [screenshots] restore.json
  (window half only; pause persists in its
  own ini key, queue on disk), honouring
  [hub] restore_state; shell ui snapshot
  never carried screenshots, no legacy seed;
  restoring never uploads/copies. bundled
  artifact + last-good fallback, no compiled
  duplicate; module absent = named dispatch
  failure on bar/tray/palette hub.screenshots*
  (declared commands survive), watcher paused
  by absence -- shots accumulate in the
  folder, pause ini state stands, backfill
  reports the pile on return; share upload
  named-fails, irc caller keeps clipboard/
  save. screenshots owner screenshots, hub.*
  ids + screenshots* actions preserved. own
  channel/version (0.1 epoch, legacy watcher/
  window paths in the build count),
  snapshot-free module publishes after the
  extraction snapshot.
- **la.search extracted** (oz dec 20 2026
  17:55 cst "continue extractions", sequence
  after screenshots): `modules/la.search`,
  windowed, contract v12 (shell lends
  resolved search config -- catalog source
  url for the loading line + [hub]
  restore_state, endpoints/tokens never
  cross -- the shared catalog seam, same
  shell LibraryService stale-while-
  revalidate cache la.library reads so
  search/library/pond/bar never drift, the
  playlists api fetch with system lists
  derived module-side through core and
  merged/deduped as before, typed
  queue/player verbs with the compiled-in
  arg shapes -- single-track play/queue,
  playlist load play-or-append, queue-build
  unshuffled limit 200, deliberately not
  the v9 library verbs which shuffle and
  batch -- queue slideout request, window
  registration ceremony/fullscreen + pin,
  commands/ini/log, toast; v12 module on a
  v11 shell refused by name at the manifest
  gate, last-good/bundled holds search until
  the shell updates; MinSupported stays 1).
  module owns the find window: query,
  unified track+playlist results (core
  UnifiedSearch, cap 200, playlists first),
  enter/shift/ctrl+enter play/queue-next/
  queue-last, queue-all-results, refresh;
  stale-while-revalidate paint + playlists
  landing repaint, selection kept by
  track/playlist id across repaints. no
  settings rows: search has no ini knobs
  (restore.json is written state, options-
  registry excluded). surface code-built,
  no xaml at all (loose-xaml rule by
  construction, no baml). snapshot handoff:
  open/query+caret+selection/selected hit/
  results scroll, pinned/geometry;
  restoring never plays or queues, the query
  re-filters and the next explicit enter
  acts. restart restore: ini [search]
  restore.json, same shape, honouring [hub]
  restore_state; shell ui snapshot seeds
  open/query/geometry once, then stops
  carrying search. bundled artifact +
  last-good fallback, no compiled duplicate;
  module absent = named dispatch failure on
  search chord/bar/menu/tray/palette
  player.search (declared command survives),
  library/pond catalog cache unaffected.
  search owner search, player.search id +
  search action + sem-search slug preserved.
  own channel/version (0.1 epoch, legacy
  window paths in the build count),
  snapshot-free module publishes after the
  extraction snapshot.
- **la.themes extracted** (oz dec 20 2026
  23:55 cst process themes, sequence after
  search): `modules/la.themes`, windowed +
  cross-cutting (every window consumes the
  brushes), contract v13 (shell lends the
  Application brush dictionary mutation +
  texture slot -- Theme.xaml compiled defaults
  are the ground a module-down deck renders
  on -- open-window enumeration for texture
  attach + theme-enter, bundled-font
  application, the options manual font pick,
  ini, and the pet/options apply notification;
  v13 module on a v12 shell refused by name
  at the manifest gate, last-good/bundled
  holds themes until the shell updates;
  MinSupported stays 1). module owns
  catalogue interpretation (core
  ThemeCatalogue/ThemeMaterial, generated
  definitions + sync-themes drift gate
  unchanged), picker (24 themes, swatches,
  checkmark+bold never colour alone, palette
  row remembered per theme, partial label
  only for living effects), material
  (texture tile + ambient drift +
  theme-enter, motion/reduced-motion gated),
  palette memory, and font-chain decisions
  (manual pick > font_lock > theme bundled
  face). activate applies the configured (or
  snapshot-carried) theme silently; a pick
  (picker/palette hub.theme.set.<id>/options
  combo/ini edit) persists [ui]
  theme/palette/palettes + toasts + plays
  enter, compiled-in parity; options save
  re-applies fonts only (OnConfigChanged),
  accent apply stays shell brush lending.
  site preference sync remains the named
  not-yet (cookie shape in core, no transport
  exists to lend). settings rows declared:
  [ui] theme/palette/palettes/font_lock/
  motion/accent. surface code-built, no xaml
  at all (loose-xaml rule by construction, no
  baml); texture overlay + brush are
  framework types referencing the dictionary
  by key, so they survive generation swaps.
  snapshot handoff: picker open/pinned/
  geometry + current theme/palette (snapshot
  theme wins over ini on swap). no restart
  restore: picker is transient (la.palette
  precedent), theme persists in ini and
  activate re-applies it. bundled artifact +
  last-good fallback, no compiled duplicate
  picker/service in the shell; module absent
  = named dispatch failure on hub.theme/
  theme-set/options combo+picker/ini edit,
  current theme keeps rendering, never an
  unstyled deck. themes owner themes, hub.*
  ids preserved. own channel/version (0.1
  epoch, legacy picker/service/core catalogue
  paths in the build count), snapshot-free
  module publishes after the extraction
  snapshot.
- **la.toasts extracted** (oz dec 20 2026
  23:55 cst process toasts, final in
  sequence): `modules/la.toasts`, windowed +
  cross-cutting (every surface raises toasts),
  contract v14 (shell lends the raise entry
  points through one bridge -- approval/irc/
  screenshot/info/error sinks reroute into the
  generation -- click dispatch back to
  shell/modules by route string
  approval:<id>:queue|card,
  irc:<conversation>, screenshot:<url>,
  copy:<text>, legacy callback toasts riding a
  shell-held click token so pending toasts
  survive a generation swap unpinned, the
  visible-approval-target report the approve/
  veto keybinds read (queue > card > recent
  visible toast, core precedence), ini config
  as data, window registration (ceremony
  topmost drop + reassert; toasts deliberately
  not fullscreen-suppressed -- approval
  visibility wins), and the appbar subtitle
  flash fallback; v14 module on a v13 shell
  refused by name at the manifest gate,
  last-good/bundled holds toasts until the
  shell updates; MinSupported stays 1).
  module owns toast windows, bottom-right
  stack, routing, per-kind durations
  (persistent default, approval/proposal dwell
  and are never evicted, cap 8 default),
  drag-dismiss, hover pause, aggregate
  dwelling (irc messages one toast), restack,
  visible-target reporting (core ToastRouter/
  ToastDurations/ToastDrag/ToastText
  unchanged). snapshot handoff: pending
  toasts (title/body/route/kind/token/
  aggregate count/remaining secs) survive a
  generation swap, drain closes silently
  without settling so click tokens stay live;
  raises before Activate queue and flush after
  the restore. no restart restore: pending
  approvals re-surface via queue/badge.
  bundled artifact + last-good fallback, no
  compiled duplicate toast window in the
  shell (tray keeps icon/menu/badge); module
  absent = named raise failure in the log +
  subtitle flash, approval queue/badge/card
  untouched -- approval visibility never
  depends on the toast stack. toasts owner
  toasts, hub.toasts.dismiss-all declared
  (persistent stack earns it; unbound by
  default). settings rows declared: [hub]
  toast_* + balloon_throttle_secs +
  balloon_clickable_secs (balloon_secs legacy/
  dead, undeclared). own channel/version (0.1
  epoch, legacy toast window/tray sink/core
  paths in the build count), snapshot-free
  module publishes after the extraction
  snapshot.
- **inventory: sequence complete** (dec 20
  2026): pet + keybinds + irc + approvals +
  palette + prompt + options + library + cast
  + screenshots + search + themes + toasts
  (all done, 13/13 modules). each surface extracts behind the same host
  contract: own artifact, own per-artifact version +
  build counter + history (docs/module-feed.md), own
  generation/last-good/rollback, commands + settings
  rows declared by the module, state snapshot across
  generations where the surface has live state.
- **per-artifact version each**: no module rides the
  deck snapshot number; a module-only change ships as a
  module-only feed component and swaps without a shell
  restart, and the shared-identity pin above is what
  makes that safe across shell generations.


### declared module dependencies, host-supervised (oz dec 25 2026, contract v16)

ruling (oz dec 25 2026): modules declare dependencies
with lifecycle -- the host starts a declared
sidecar/daemon on module load, restarts it if it goes
down while the module runs, kills it when the module
unloads/goes down. dependency supervision is the host's
job, not each module hand-rolling spawn/attach. first
consumer: la.logos (go brain sidecar behind loopback
endpoints; the deck module declares the brain, the
host supervises it -- no attach-or-spawn in module
code, no ssh grant to install own software).

declaration, two carriers that must agree:

- code: `ICasuModule.Dependencies`
  (`ModuleDependencyDescriptor`: id, executable, sha256,
  args, required, restart policy, crash-loop cap,
  backoff, stop timeout).
- manifest: `module.json` `"dependencies"` with the
  same fields, so the host can hash-verify + name the
  sidecar before any module code runs and diagnostics
  can list it for a module that failed to load.

the host refuses a generation whose carriers disagree,
by name, before cutover. declaring dependencies
requires `contract_version >= 16` in both carriers: a
v16 module on a v15 shell is refused at the manifest
gate, because an older host would load the module and
silently never start its brain.

sidecar contract:

- executable is a plain file name beside the module
  assembly in the artifact dir -- never a path, never a
  system binary. the artifact ships the sidecar; the
  declared sha256 is verified before every (re)start,
  exactly like the assembly hash. unhashed code does
  not start.
- no shell: args verbatim. working directory is the
  generation-private artifact copy (ephemeral -- state
  lives in the sidecar's own data dir, e.g.
  `~/.la-logos`, never beside the exe). environment
  carries `CASU_DECK_MODULE_ID`,
  `CASU_DECK_DEPENDENCY_ID`, `CASU_DECK_GENERATION`.
- stdin is a pipe; EOF is the graceful stop request.
  the host waits `stop_timeout_ms`, then kills the
  process tree. stderr lines ride the deck log
  prefixed `module <id> dependency <dep>:` -- a sidecar
  must not log content to stderr. stdout is drained +
  discarded so a chatty sidecar never blocks on a full
  pipe.
- packaging: the sidecar file joins the module
  artifact zip like any payload file (the generation
  copy + stash rotation already copy the whole artifact
  dir); the module's manifest generation computes the
  sidecar sha256 into `module.json` the same way it
  computes the assembly hash. a module-channel publish
  carries the sidecar with the module; snapshot
  publishes carry it in the bundled tree.

lifecycle, host-owned (`ModuleDependencySupervisor`,
one per declared dependency per generation):

- start: after the old generation drains (its sidecars
  killed first, so two generations never fight over a
  sidecar port) and before `Activate()`, so the module
  attaches to a running brain in Activate. a required
  dependency that fails to start (missing, hash
  refusal, launch failure) fails the swap and rolls
  back like an Activate failure. an optional one loads
  the module degraded, state named.
- crash while the generation runs: restart per policy
  (`always` | `on-failure` | `never`), backoff doubling
  from `backoff_ms` capped at 30s, crash-loop cap
  `max_restarts` inside `restart_window_seconds`, then
  state `failed` until the module reloads. a run that
  survives the window resets the streak. a hash refusal
  on restart is permanent for that artifact.
- drain/unload/shutdown: module `Drain()` first (stop
  using the sidecar), then stdin EOF, bounded wait,
  kill tree. pending restarts cancel. sidecars never
  outlive their generation, including activate-failure
  and initialize-failure paths.
- state is data, text never colour alone:
  `starting | running | restarting | failed | stopped`
  + pid + restart count + last exit code + last error,
  in module diagnostics (`shell.modules[].dependencies`)
  and readable by the module itself through
  `IModuleHostContext.GetDependencyState(id)` -- the
  module shows brain-down/restarting instead of probing
  or spawning.

### la.keys: hold binds, capture suspend, rename (oz dec 25 2026)

la.keybinds renamed **la.keys** (oz dec 25 2026, own
official side chat owns module design, casu-deck chat
host integration). migration inventory: module id +
directory `modules/la.keys` + assembly
`CasuDeck.LaKeys` + entry `CasuDeck.LaKeys.KeysModule`;
commands `keys.status` / `keys.reregister`, actions
`keys-register|suspend|status`; ini `[keybinds]` ->
`[keys]` migrated on load ([keys] wins, legacy removed;
unmigrated files merge legacy under [keys] at resolve);
palette/options writers write [keys]; channel
`module-la.keys` replaces `module-la.keybinds` (old
channel orphaned, snapshot pointers enumerate the new
directory); bundled tree carries `modules/la.keys`;
host discovery skips a stale `la.keybinds` artifact by
name (retired-id table) so it cannot double-register
chords beside la.keys. contract version 16 (hold
descriptor + esc-arm seam): a pre-v16 shell refuses the
generation by name at the manifest gate.

press/release/suppress binds: oz go dec 25 2026 (caps
hold for la.logos), superseding the same-day
module-owned-hook framing. spec `hold-<key>` /
`ctrl+hold-<key>` in [keys] on any command slug.
la.keys hook lane: exact modifier gate at press
(mismatch passes through untracked), press dispatches
the action, release dispatches `action-release` (raw
edges; double-tap timing stays consumer-side),
auto-repeat swallowed silent, key never reaches the
foreground app. conditional esc: swallowed +
`action-esc` only while the hold key is down or the
consumer armed it (`IModuleHostContext.SetHoldEscArmed`
by slug; la.logos arms while a take runs). conditional
enter (contract v18): bare enter swallowed +
`action-enter` only while the consumer armed it
(`IModuleHostContext.SetHoldEnterArmed` by slug;
la.logos arms exactly while recording, enter = end +
send) -- hold key down alone never arms enter, and
modified enter always passes untouched. capture
suspend unregisters chords + hook with synthetic
releases first; rebind/drain/swap take the same path,
so no consumer sticks in a held state and no
generation fights its predecessor for the hook.
capture grammar: bare key held past the double-tap
window commits `hold-<key>`. duplicate hold specs
dropped + named at resolve; chord/double-tap on a
swallowed key named as will-not-fire. edge variants
route in the host to the module owning the press
command. module-owned hooks remain legal for other
gestures; capture-suspend broadcast
(`OnKeybindCaptureSuspendChanged` +
`KeybindCaptureSuspended`) still covers them.

### hub.update / hub.restart palette + tray (oz dec 25 2026)

palette search "hub update" matched only pet
click-through by subsequence: no hub update command
existed. `hub.update` (exact title "hub update") and
`hub.restart` are hub commands now; tray already had
"check for updates" (same flow) and gains "restart
casu-deck (finish update)". restart is a full restart
into the installed build: spawn the on-disk exe as a
`--restart-after <pid>` waiter, kill the daemon (holder
included), quit; the waiter launches the installed exe
once the old shell exits and the new shell autolaunches
a fresh daemon. that is the finish path for a
half-applied update (daemon files swapped, brain
handoff refused by a stale holder, old shell running).

## tier 3 -- go daemon handoff (holder/brain)

go has no windows plugin story worth having; the daemon swaps
as a process. the bownser holder/brain split is the pattern:
a small holder owns what must not drop, the brain is
replaceable.

shape (tacitus framing):

- **holder:** tiny, rarely updated, owns the local protocol
  listening socket, single-writer lock, pending approval
  cards + audit append, and the supervisor loop. state that
  must survive a brain swap lives in holder memory + durable
  files (audit jsonl, card store), never only in brain memory.
- **brain:** everything else -- command routing, dialogue
  rendering data, module sections, policy evaluation. brain
  talks to holder over a local pipe; holder forwards wire
  requests and owns the answer path for cards already parked.
- **handoff protocol:** stage new brain binary beside old
  (windows allows renaming a running exe aside; the staged
  name is never the live name until cutover), spawn, health
  handshake (version, config hash, state schema), holder
  flips routing to new brain, old brain drains in-flight
  requests and exits, holder keeps the socket throughout --
  clients (shell, casu-mcp) see at most a slow request, never
  a refused connection. failed health = old brain keeps
  routing, staged binary quarantined, rollback is "do nothing".
- **socket inheritance alternative:** `WSADuplicateSocket`
  can hand a listening socket directly brain-to-brain without
  a holder. rejected as primary shape: it solves the socket
  but not pending cards, audit, or supervision, and the
  holder is where those already want to live. noted so the
  choice is explicit, not accidental.
- **approval integrity across swap:** a card parked before
  swap is answerable after, hash pin unchanged, answered_via
  honest, expiry timers holder-owned so a brain swap cannot
  extend or resurrect a card. signing surface stays canonical
  and dumb (hub.md hard line); the holder never renders.
- acceptance: `hub_update` daemon-only change lands with
  music playing, a card pending, and irc connected -- card
  still answerable from phone + queue, no connection refusal
  in shell log, audit shows generation change as its own
  event. kill the new brain mid-handoff in test: old brain
  still routing, oz never notices.

## tier 4 -- shell process handoff (hooks/tray/hotkeys)

the wpf shell itself swaps. everything tier 2/3 couldn't
absorb eventually needs this, and it is the tier where oz
feels a mistake most, so it lands last and smallest.

registrations that must re-register, in order, with the gap
window measured and minimized:

1. **single-instance mutex + intent pipe:** new shell takes
   over only after old releases; forwarding intents queue in
   the pipe across the gap, never dropped, never double-run.
   legacy mutex/pipe names (rename transition) retire before
   or during this tier, explicitly.
2. **global hotkeys:** `RegisterHotKey` is per-process;
   old unregisters, new registers, same ids. a keypress in
   the gap is lost -- gap budget is milliseconds, measured
   in diagnostics, and palette/prompt binds re-register
   first (they're the recovery path if anything else fails).
3. **double-alt keyboard hook:** low-level hook re-installs
   in new shell; hook state (last alt timestamp) hands off
   via snapshot so a double-tap straddling the swap still
   counts, or honestly doesn't -- pick one, test it.
4. **tray icon + appbar:** icon re-created with same identity
   (aumid `casuconsulto.casu-deck`), tooltip pending count
   restored from holder state; appbar reservation re-claimed
   before old releases where windows allows, else gap is one
   frame of desktop reflow, measured.
5. **windows:** recreated from ui snapshot (geometry, pin,
   z-order, open set) -- already built for restart restore;
   tier 4 is that restore with the process swap hidden behind
   tier 3's holder keeping daemon + cards alive throughout.

- acceptance: full edge update lands while music plays, irc
  panel open, prompt draft half-typed, card pending. oz
  proof: track position continuous within a second, draft
  intact with caret, card answerable, hotkeys live
  immediately after, tray icon never duplicates. diagnostics
  reports each registration gap in ms.

## sequencing

slices in order; each ships behind config, each has a device
proof before the next starts. no slice blocks the ordinary
restart-shaped update path -- that stays the fallback forever.

1. **state externalization audit** (trivial, do first):
   inventory every piece of state that dies on restart today
   (shell, daemon, modules), classify snapshot / holder /
   socket / registration, close the cheap gaps (geometry,
   theme reload, tier 1 coverage of one more surface).
   acceptance: inventory in this doc's appendix, checked
   against diagnostics on device.
   status dec 16 2026: inventory in appendix; geometry +
   theme/token reload built; tier 1 one-more-surface NOT
   clean this slice (single-slot prompt manifest service,
   host wiring in MainWindow) -- named in appendix, next
   candidate cheatsheet. device check against diagnostics
   still owed.
2. **holder extraction:** split daemon holder/brain with the
   current binary as both; handoff protocol + health gate +
   drain, exercised by `hub_reload` before `hub_update`
   trusts it. acceptance: tier 3 proofs above.
3. **contracts + first collectible module:** contracts
   assembly, la.toys or another low-state module as the
   swap guinea pig (not la.playa, not la.irc first).
   acceptance: swap + verified unload, zombie path forced
   in test.
4. **la.irc, then la.playa module swap.** acceptance: tier 2
   proofs above, on device, mid-conversation/mid-track.
5. **shell handoff.** acceptance: tier 4 proofs above.
6. **module attach convergence:** attachable modules
   (own repos, manifest+hash approval) install through the
   tier 2 seam; signing/grant classes unchanged. gated on
   oz ratifying the attach shape (hub.md, still open).

### slice 3: holder process split (built dec 17 2026)

tacitus framing, following the tier 3 shape above; oz's
dec 16 direction is the provenance, the mechanism details
are tacitus's and unratified in detail. behind
`[hub] holder_enabled` + `[hub] holder_process_split`
(both default off; env `LAPLAYA_HOLDER_ENABLED` /
`LAPLAYA_HOLDER_PROCESS_SPLIT` win, invalid = off +
warning). default behavior is byte-for-byte the pre-holder
daemon.

- **holder process** (`go/internal/daemon/holder_process.go`):
  owns the control-port listener and the single-writer
  lock for its whole life, spawns the brain as a child
  (`LAPLAYA_BRAIN_CHILD=1`, args `daemon`, exe from
  `[hub] holder_brain_path` / env
  `LAPLAYA_HOLDER_BRAIN_PATH`, empty = own exe), forwards
  wire requests to the current brain generation
  (`holder.ServeForward` + coordinator dispatch), and
  audits generation changes into the same mcp audit jsonl.
- **brain child**: listens `127.0.0.1:0`, publishes
  `{"port":N,"pid":N}` atomically to
  `LAPLAYA_BRAIN_PORT_FILE` (unique per spawn, in
  cache_dir), skips the daemon lock and its own holder
  seam (no nested holder), reports status holder block
  `{enabled, role:"brain", process_split:true,
  generation, protocol, state_schema, config_hash}`.
  local-only verbs: `__holder-health` (version, protocol,
  config hash, state schema -- the coordinator's gate),
  `__holder-drain` (replies ok, then the ordinary shutdown
  path: playback snapshot flush, marked exit),
  `__holder-reload` (answered not-enabled +
  `fallback:"restart"` by any daemon it reaches; only the
  holder intercepts it).
- **handoff**: `hub_reload` now attempts `__holder-reload`
  after config reload (90s protocol timeout; the handoff
  spawns + health-gates a process). the holder spawns a
  candidate (staged exe from `args.brain_path` if given),
  health-gates version/protocol/config-hash/state-schema,
  flips routing, drains the old brain. success reports
  "brain hot-swapped (generation N)"; any failure keeps
  the old brain routing and reports "brain handoff
  unavailable, restart path stands: <error>" without
  failing the reload. rollback is do-nothing, as specced.
- **boot failure shapes**: duplicate spawn (port held)
  exits 1, no fallback. initial brain spawn/health failure
  releases listener+lock and falls through to the inline
  daemon -- the restart-shaped path. once serving, holder
  exit is final (signal or local `shutdown` verb: drain +
  stop brain, remove lock; the shutdown intercept exists
  because forwarding it would orphan the holder on the
  port).
- **honest gaps, not yet tier 3 acceptance**: audio lives
  in the brain, so a swap gaps music for the drain +
  restore window (position restores from snapshot); a
  brain crash mid-serve is not yet supervised/respawned
  by the holder (requests fail until restart).
  (cards + hub_update gaps closed by slice 4 below.)
- **device proof owed** (lenovo): enable both keys,
  restart daemon, confirm status holder block role brain +
  generation 1, `hub_reload` reports generation 2 with no
  connection refusal in shell log, music position
  continuous within the drain/restore gap, staged
  `holder_brain_path` swap, bad staged exe refused with
  old brain routing, shutdown verb stops holder+brain and
  frees the port.

### slice 4: hub_update trusts the handoff (built dec 17 2026)

oz dec 17 2026 15:42 cst: "it still ain't updating in
place" -- holder split was live and reload-proven, but
every update still restarted the whole deck. slice 4
makes `hub_update` (and tray/options update, same code
path) land in place when the split is live, behind
`[hub] update_in_place` (default true, env
`LAPLAYA_UPDATE_IN_PLACE`; options > all settings).

- **eligibility is proven, not assumed**: daemon status
  holder block must report `process_split` + role
  `brain` (core `UpdateHandoff.Decide`). inline/slice-2/
  older daemons and `update_in_place=false` take the
  restart-shaped staged updater exactly as before.
- **file swap by rename-aside**: staged package verified
  (sha256) and extracted as before; install files copy
  over, locked running exe/dll files rename to
  `<name>.old-<build>` first (windows allows renaming a
  running exe, never overwriting it). `.bak` rollback
  set kept; rename-asides swept next shell startup.
- **brain generation swap**: `__holder-reload` with
  `brain_path` = the new installed daemon exe. holder
  health-gates, flips routing, activates, drains old.
  listener/lock never drop; casu-mcp and the shell see
  at most a slow request.
- **cards survive**: pending dialogues/approvals/
  proposals + approved hub actions persist to
  `cache_dir/laplaya-pending-cards.json` on change and
  restore in the candidate brain -- hash pin, policy
  kind, pause remainder, phone hash, held command,
  absolute expiry (a swap neither extends nor
  resurrects; long-stale cards drop audited, never
  lapse-approve). candidate boots dormant for card
  expiry/persist until the holder's `__holder-activate`
  at routing flip (self-activates after 15s), so both
  generations can never expire/execute the same card;
  predecessor writes during candidate boot reconcile
  (resolved disappears, parked adopts) for 2 minutes.
  card-bus cards additionally survive server-side.
- **music continuity**: drain flushes the playback
  snapshot, new brain restores exact queue/index/
  position/mode (build 170 semantics); stream mode the
  station never stops server-side and the client
  re-syncs. direct mode gaps for drain+boot only --
  audio still lives in the brain (tier 3 gap stands).
- **shell handoff**: new `casu-deck.exe --shell-handoff
  <old-pid>` waits on the single-instance mutex (60s,
  abandoned-mutex counts as acquired); old shell quits
  after launch-verify, flushing the ui snapshot before
  mutex release, so windows/irc selection+draft/prompt
  draft restore from the latest state. irc ws
  reconnects with session preserved + backlog resync
  (socket itself does not survive the shell swap --
  tier 2 territory). hotkeys/tray re-register in the
  new shell; gap is the mutex handoff, not a restart.
- **overlap shell handoff (slice 5, oz dec 18 2026
  13:19 cst: "apply in place still ends up closing
  then reopening the window... stay entirely in
  place")**: honest limit first -- a wpf window
  belongs to its process, no hwnd crosses processes,
  and the shell is compiled xaml in the main
  assembly, so swapping shell code inside the same
  process is tier 2 collectible-module work, not a
  flag. what slice 5 makes entirely in place is the
  visible surface: `--shell-handoff <pid>
  --shell-handoff-ready <temp-flag>` starts the new
  shell BESIDE the old (no mutex wait), restores +
  shows windows at snapshot geometry, lets a render
  pass land, signals ready; only then does the old
  shell quit, into already-painted windows -- nothing
  visibly closes. old shell polls the flag (45s;
  core `UpdateHandoff.OverlapVerdict`): ready = quit,
  new-shell-exited = old stays, timeout = quit anyway
  (pre-overlap behavior). during overlap the old
  shell still owns hotkeys/tray/pipe (no gap); the
  new shell suppresses the expected hotkey-failure
  toast, then after the old pid exits takes the
  mutex on a holding thread and re-registers
  hotkeys, reporting real failures then. brief
  duplicate tray/appbar during the seconds of
  overlap is the named cost. device proof owed:
  update with bar + irc + queue open -- no visible
  close/reopen, hotkeys live after, log shows
  "windows painted beside old shell" + "overlap
  handoff complete".
- **fallback restart, honestly**: file-swap or brain-
  handoff failure before shell launch falls through to
  the staged-updater restart path with the same staged
  package. new shell dying within 3s of launch leaves
  the old shell running against the new brain and
  reports exactly that. the holder process itself
  stays the old build until a natural daemon restart
  (it is the thing that doesn't restart; a holder
  protocol change fails the health gate and falls back
  to restart by construction).
- **device proof owed** (lenovo, split live): trigger
  update mid-track + irc open + card pending -- brain
  generation increments in diagnostics, card still
  answerable, queue/position exact, irc draft intact,
  no whole-deck restart in log; set
  `update_in_place=false` and confirm restart path.

## open questions for oz

- tier order: holder (daemon) before collectible modules is
  tacitus's call -- daemon swaps are where cards/music
  continuity is won; modules are where iteration speed is
  won. flip if iteration speed matters more.
- is a zombie context (new code running, old assembly leaked
  until next restart) acceptable silently-with-log, or should
  it surface in the tray/queue as a degraded state?
- playback engine ownership: shell/core forever, or holder
  eventually (music survives even shell death)? holder-owned
  audio is a bigger daemon; shell-owned caps tier 4 at
  "position continuous", not "audio never gaps".
- update cadence once swaps are cheap: edge builds landing
  continuously under veto is the current rule; hot-swap makes
  that nearly invisible -- does the veto window still earn
  its 120s, or does it shrink for tier 1/2-only changes?

## appendix: state externalization audit (slice 1, dec 16 2026)

inventory of state that dies on restart today, grounded
in code at audit time. class = where it must live for a
swap oz can't feel:

- **snapshot**: serialize + restore is enough (drafts,
  geometry, selections). loss window = capture cadence.
- **holder**: must live in the layer that doesn't restart
  (pending cards, timers, audit append, supervision).
  snapshot/restore would change semantics (expiry,
  answerability, exactly-once).
- **socket**: a live connection/listener; either the
  holder owns it or the peer must resume/reconnect
  invisibly.
- **registration**: an OS registration re-claimed by the
  new generation; gap measured, order matters.

"today" = what actually happens on shell/daemon restart
now. durable-already rows are included where a swap tier
must not regress them.

### shell (wpf process)

| state | class | today | code |
|---|---|---|---|
| single-instance mutex + intent pipe | registration | dies; second launch forwards intent then exits; gap = intents dropped while no listener | `wpf/App.xaml.cs` OnStartup/PipeServerLoopAsync |
| global hotkeys (RegisterHotKey ids) | registration | dies; re-registered at startup, failures surfaced | `wpf/Services/Hub/HotkeyManager.cs`, shell-state hotkey counts `wpf/Laplaya.Core/Hub/ShellState.cs` |
| double-alt LL keyboard hook + detector state (last alt ts) | registration + snapshot | hook dies; detector state resets, a straddling double-tap is lost | `HotkeyManager.cs`, `wpf/Laplaya.Core/Hub/DoubleTap.cs` |
| tray icon + pending-approvals badge/tooltip | registration | icon dies/recreated; badge recomputed from daemon status poll | `wpf/Services/Hub/TrayService.cs` |
| appbar reservation | registration | released on hide/exit, re-claimed on show; desktop reflows in the gap | `wpf/Services/Hub/AppBarService.cs` |
| bar anchor/visibility, queue open + filter | snapshot | ui snapshot (bar_visible, queue_open/filter), restored at launch | `wpf/Laplaya.Core/Hub/UiSnapshot.cs`, `wpf/MainWindow.Restore.cs` |
| open-window set + geometry (search/library/pond/eq/viz/cheatsheet/logs/approvals/audit/irc) | snapshot | ui snapshot, clamped restore; only windows open at capture | `MainWindow.Restore.cs` CaptureUiSnapshot/ApplyGeometry |
| singleton window geometry when closed / first open | snapshot | **slice 1: ini `[windows] size.<key>`+`pos.<key>`** (search/library/pond/eq/cheatsheet/options/logs/approvals/audit/screenshots), clamped; snapshot overrides when both exist | `wpf/Laplaya.Core/Hub/WindowGeometry.cs`, `wpf/Hub/WindowPin.cs` |
| per-window pin/topmost | snapshot | ini `[windows] topmost.<key>`, durable | `WindowPin.cs` |
| z-order / focus / active window | snapshot | not captured; restore order is fixed code order, focus goes to bar/intent | `MainWindow.Restore.cs` (absence) |
| prompt draft + selection + open + geometry | snapshot | la.prompt generation snapshot handoff + ini [prompt] restore.json restart restore (legacy ui snapshot seeds once); draft never logs | `modules/la.prompt/PromptModule.cs` |
| options open/focus/expanded/search/scroll/geometry | snapshot | la.options generation snapshot handoff + ini [options] restore.json restart restore (legacy ui snapshot seeds once); secret fields blank, never in snapshot/log | `modules/la.options/OptionsModule.cs` |
| library open/tab/query/selection/sort/scroll/cache-version/geometry | snapshot | la.library generation snapshot handoff + ini [library] restore.json restart restore (legacy ui snapshot seeds open/tab/geometry once); catalog tracks re-served by shell cache, selection by id | `modules/la.library/LibraryModule.cs` |
| cast open/query/channel/results/scroll/association/mode/geometry | snapshot | la.cast generation snapshot handoff + ini [cast] restore.json restart restore; association/mode re-served by daemon status feed, restoring never casts | `modules/la.cast/CastModule.cs` |
| manifest slot: current manifest, generation, last error, per-object state (text/selection/scroll/focus by id) | snapshot | in-memory slot shell-side, lent to la.prompt over v7 seam; restart reloads from file/embedded, object state lost except prompt draft via restore.json | `wpf/Services/Hub/ManifestService.cs`, `wpf/Laplaya.Core/Hub/Manifest.cs` ManifestSlot/ManifestStateStore |
| manifest file watcher | registration | dies; re-created at startup, edits during gap picked up by initial load | `ManifestService.cs` StartWatching |
| command registry (code + manifest-generated) | snapshot | rebuilt from code + manifest at startup; deterministic | `wpf/Laplaya.Core/Hub/CommandRegistry.cs` |
| resolved keybinds | snapshot | rebuilt from ini `[keybinds]` at startup | `wpf/Laplaya.Core/Keybinds.cs` |
| ini config (Current) + accent/font tokens | snapshot | **slice 1: ini watched, external edit reloads Current + re-applies `[ui] accent`/`font`/`font_emphasis` live, last-good on invalid accent**; startup-cached values (anchor, appbar, poll ms, hotkey binds) still restart-only | `wpf/Services/IniStore.cs`, `wpf/App.xaml.cs`, core `ThemeTokens` |
| eq state | snapshot | ini `[audio] eq_json`, durable; daemon copy via protocol | `wpf/Services/AppServices.cs` Eq, `wpf/Player/EqWindow.xaml.cs` |
| volume/shuffle/repeat/mute/playing local-override gates, flash text, status snapshot | snapshot | in-memory gates die; daemon status re-poll is truth, brief stale paint possible | `wpf/MainWindow.xaml.cs` fields, `wpf/Laplaya.Core/Player/StatusGate.cs`/`VolumeGate.cs` |
| daemon child process handle + respawn backoff + expect-exit | holder | shell respawns daemon; backoff resets on shell restart (crash-loop protection weakens across shell swaps) | `wpf/Services/DaemonService.cs`, `wpf/Laplaya.Core/Hub/RespawnBackoff.cs` |
| update staging + busy flag + veto/approval in flight | holder | staged files in temp survive; in-flight check/apply state dies, rollback = old build kept | `wpf/Services/Hub/UpdateService.cs` |
| screenshot watchers + queue + paused flag + backfill plan | registration + snapshot | watchers die/re-created; queue/mirror/token files durable, paused flag + backfill plan in-memory (pause lost on restart) | `wpf/Services/Hub/ScreenshotService.cs` |
| library cache (shell copy) | snapshot | in-memory stale-while-revalidate (memory/disk, stale 10m), lent to la.library over v9 seam + shared search/pond/bar; reload from daemon/api, data-cache.json on daemon side | `wpf/Services/Player/LibraryService.cs` |
| analysis poller (viz/eq spectrum) | socket | polling loop dies; frames are ephemeral, restart resumes | `wpf/Services/Player/AnalysisPoller.cs` |
| shell-state file (pid/build/hotkeys) | snapshot | durable file, rewritten startup + ~60s; stale between death and next boot, diagnostics must age-check it | `ShellState.cs`, `MainWindow.xaml.cs` WriteShellState |
| dialogue cards / approvals queue / audit / agent views (shell rendering) | holder (daemon-owned) | shell windows die; daemon re-presents pending from status, shell re-renders. card-local state (typed other-text, pause interaction) is shell-only and dies | `wpf/MainWindow.Dialogues.cs`, `wpf/Hub/DialogueWindow.xaml.cs`, `ApprovalsWindow.xaml.cs`, `ViewWindow.xaml.cs` |
| toasts (click routing, expiry) | snapshot | la.toasts generation snapshot handoff (pending toasts + click tokens survive swap); transient across restart, pending approvals re-surface via queue/badge | `modules/la.toasts/ToastsModule.cs`, `wpf/Laplaya.Core/Hub/ToastRouter.cs` |
| palette query/selection | snapshot | la.palette generation snapshot handoff (open/query/selection/expanded/group/pinned); transient across restart, deliberately not restored; capture state never snapshots | `modules/la.palette/PaletteModule.cs` |

### daemon (go process)

| state | class | today | code |
|---|---|---|---|
| local protocol listener (127.0.0.1:control_port) | socket | dies; shell/casu-mcp get refused connections until new daemon binds; single-writer is port+lock file, not held across swap | `go/internal/daemon/daemon.go` Run/ServeLocal, daemonLockPath |
| playback state: queue/index/playing/stopped/volume/muted/shuffle/repeat/position/duration/listened/counted/queue name | snapshot | playback snapshot file, debounced + flush on shutdown; position continuous only to last write | `go/internal/daemon/restore.go`, `daemon.go` state |
| audio decks/mixer: two deck streams, crossfade in flight (activeDeck/fadeOut/fading), eq chain, pending seek, buffering | holder (or snapshot-degraded) | dies; restart reopens track at snapshot position, crossfade/buffer lost, music gaps. no-gap requires holder-owned audio (open question) | `go/internal/audio/audio.go` Mixer/Stream, `daemon.go` state |
| track stream http/cache reader in flight | socket | dies; cache file partial, reopen resumes from cache/network | `go/internal/daemon/stream.go` |
| pending dialogues/approvals: held cmd+args, policy, expiry deadline, paused remainder, phone hash, bus hash/scheduled answer | holder | **in-memory only: daemon restart drops pending cards**; audit jsonl records they existed, answerability does not survive. tier 3 holder's core job | `go/internal/daemon/dialogue.go` pendingDialogue/holdApproval/expireDialogues |
| hub actions awaiting wpf (approved lifecycle actions) | holder | in-memory; restart drops queued actions | `dialogue.go` hubAction/queueHubAction/expireHubActions |
| agent views (presented panels, blocks, expiry) | holder | in-memory; restart drops views, agent must re-present | `dialogue.go` agentView/presentView/expireViews |
| audit tail (in-memory) + audit jsonl | holder | jsonl durable append; tail reloaded at boot. append must stay single-writer across brain swap | `dialogue.go` audit/loadAuditTail |
| card bus client: surface registration, token, cached cards, poll loop | socket + registration | token file durable; registration/poll die, re-register on boot; bus-side card state survives server-side | `go/internal/daemon/bus.go` |
| phone relay cards (parked hash, resolved posts) | holder | hash pinned in pendingDialogue memory; restart orphans phone card | `go/internal/daemon/phone.go` |
| approval policy evaluation state | snapshot | derived from ini `[approval]` + cmd class each time; no durable state to lose | `go/internal/daemon/policy.go`, `presentation.go` |
| library map + data-cache.json | snapshot | cache file durable; in-memory map rebuilt | `daemon.go` LoadLibrary/libraryCachePath |
| status file + statusSeq/queueVersion/bootID epochs | snapshot | status json durable-ish (rewritten ~1/s); seq/version reset per boot, boot_id names the epoch so clients can tell | `daemon.go` writeStatus/statusSnapshot |
| boot record + history + verdict | snapshot | durable files; previous-boot verdict computed at startup | `go/internal/daemon/lifecycle.go` |
| config snapshot (atomic config pointer) + ini | snapshot | ini durable; reload-config re-reads; in-flight cmds use the snapshot they started with | `daemon.go` runtime.snap/publishSnap, `go/internal/config/config.go` |
| event/cmd channels, poll loops (health/library/heartbeat/playcount), in-flight api calls | socket | die; in-flight result posts can be lost (logged, never block card/playback today) | `daemon.go` runtime/pollLoop, `dialogue.go` postResult |
| idle detection, log throttle state | snapshot | resets; cosmetic | `go/internal/daemon/idle_windows.go`, `logthrottle.go` |

### modules (la.playa / la.irc / la.toys surfaces in shell)

| state | class | today | code |
|---|---|---|---|
| la.irc ws connection + session token + last seq | socket | dies with shell; reconnect + hello/resync, token re-minted/stored per ini; messages during gap come from backlog prefetch | `wpf/Services/Hub/BouncerClient.cs` |
| la.irc conversations/messages/users/unread/markers/pending sends | snapshot | in-memory IrcState; rebuilt from bouncer hello/backlog, unread recomputed; pending (unacked) sends die | `wpf/Laplaya.Core/Hub/Irc.cs` IrcState |
| la.irc selection + composer draft + pop-out + open | snapshot | ui snapshot (selection/draft/popout/open) | `UiSnapshot.cs` IrcSnapshot, `MainWindow.Restore.cs` |
| la.irc composer history (sent lines), kill ring, reverse-search state | snapshot | in-memory readline state; **history dies on restart** (draft survives, history doesn't) -- cheap-gap candidate, not slice 1 | `wpf/Laplaya.Core/Hub/Readline.cs`, `wpf/Hub/IrcWindow.Composer.cs` |
| la.irc layout doc + collapse set | snapshot | layout doc server-owned (daemon /state/layout) + ini `layout.json` cache + `layout_collapsed.json`; durable | `wpf/Hub/IrcWindow.Layout.cs`, `wpf/Laplaya.Core/Hub/IrcLayout.cs` |
| la.irc prefs (notify, ansi inline, describe images, staged uploads, search state, scroll stick) | snapshot | prefs in ini `[bouncer]` durable; staged/search/scroll in-memory, die | `wpf/Hub/IrcWindow.xaml.cs` fields |
| la.irc notify coalescer + hello watermark | snapshot | resets; possible re-toast or missed coalesce across restart | `wpf/Laplaya.Core/Hub/IrcNotify.cs`, `IrcWindow.xaml.cs` |
| la.playa queue panel/search query | snapshot | ui snapshot (queue filter, search query); library tab moved to la.library restore.json | `UiSnapshot.cs`, `modules/la.library/LibraryModule.cs` |
| la.playa viz windows per mode + viz343 options + spectrum mode | snapshot | viz open set+geometry in snapshot (`viz:<mode>`); options/spectrum ini durable; per-mode geometry not ini-persisted (shared `visualizer` pin key, fullscreen resize would poison it) | `MainWindow.Restore.cs`, `wpf/Player/VisualizerWindow.xaml.cs` |
| la.playa pond/eq/search window-local state beyond snapshot fields (scroll, selection, slider drag) | snapshot | dies; windows reopen at snapshot geometry with fresh content (library scroll/selection now la.library handoff above) | `wpf/Player/*.xaml.cs` |
| prompt dispatch in flight + outbox | holder | outbox file durable, never auto-resend; in-flight dispatch dies with shell, cancelled at la.prompt generation drain (draft kept) | `wpf/Services/Hub/PromptDispatchService.cs` |
| screenshots window selection/scroll | snapshot | dies; service queue durable (above) | `wpf/Hub/ScreenshotsWindow.cs` |

### slice 1 cheap gaps: closed

- **window geometry**: ini `[windows] size.<key>` +
  `pos.<key>` for search/library/pond/eq/cheatsheet/
  options/logs/approvals/audit/screenshots. applied synchronously at
  WindowPin.Attach (before Show, no center-then-jump),
  clamped to work area + window min/max (core
  `WindowGeometry.Clamp`), saved debounced 750ms on
  move/resize + on Closing, maximized/minimized save
  RestoreBounds. ui snapshot still wins for windows open
  at capture. excluded by name: bar (anchor/appbar),
  palette/prompt (transient; prompt geometry rides
  its restore.json/snapshot),
  dialogue/view/ansi (multi-instance, one key would stack
  them), irc (slide-out placement + snapshot pop-out),
  visualizer (shared key across modes + fullscreen).
- **theme/token ini reload**: IniStore watches the ini
  (400ms debounce, quiet reload, own writes no-op);
  App re-applies `[ui] accent` (core `ThemeTokens`:
  valid+changed only, invalid/removed keeps last good)
  and `[ui] font`/`font_emphasis` live. other ini values
  adopt into Ini.Current for dynamic readers.

### slice 1 cheap gaps: named, not closed

- **tier 1 one more manifest surface**: not clean this
  slice. ManifestService is single-slot and prompt-shaped
  (bundled `hub-prompt.manifest.json`, identity-pinned
  slot, registry generated from that one manifest) and
  the host wiring lives in MainWindow; a second surface
  needs multi-slot service + host work, not a manifest
  file drop. next candidate: cheatsheet (static-ish,
  changes often, compiled fallback trivial) -- then
  palette/approvals/options/logs per tier 1 order.
- **compiled theme brushes as ini tokens**: Theme.xaml
  Bg/Panel/Ink/Muted/Pink/Line etc. are compiled
  resources; only Accent + FontMono/FontEmphasis are
  runtime-swapped. tokenizing the rest is themes.md
  territory, not a slice-1 triviality.
- **startup-cached ini values** (anchor/appbar/strip,
  ui_poll_ms, keybinds, manifest_dir): adopted into
  Current on watcher reload but not re-applied live;
  each needs its own re-apply path (rebind exists for
  keybinds via options; anchor/appbar via ApplyAnchor/
  ApplyAppbar) -- wire on demand, not blanket.
- **irc composer history persistence**: snapshot-class,
  cheap, but history file format + privacy call (sent
  lines on disk) is oz's; not smuggled into slice 1.
- **device check owed**: inventory checked against
  diagnostics on the lenovo (geometry first-open landing,
  accent/font ini edit live, no restart in log) -- ci +
  core tests are the proof until then.
