# the hub: laplaya becomes the casuconsulto.click mcp harness

oz, dec 14 2026 ~14:48 cst: "so the player is becoming more
than just a player, it's the general casuconsulto.click mcp
harness hub as well. the player ui is just one thing it
does. i feel like it's okay if both of these are in the same
thing but it should become the hub ui and the player is just
one codepath it serves." ~14:49 cst: yes, spec it.

this spec names the thing that already happened. dec 14 the
desktop app gained approval cards, arbitrary dialogues,
agent-presented views, and an audit trail
(docs/mcp-dialogues.md). none of that is music. the daemon
gates mcp requests, the wpf renders surfaces agents
scaffold, and playback is one tenant. this document draws
the boundary before the next surface inherits music-player
assumptions by accident.

## ruling

one binary pair (go daemon + wpf shell), one install, one
self-update channel. inside it, two layers:

- **the hub** owns everything general: windows, keybinds,
  command palette, tray, anchors/appbar/strip, audit,
  approvals, dialogues, agent views, options, logs,
  updates, identity/auth. it also owns rendering: layouts
  are declared in interface manifests (below) and the hub
  renderer realizes them.
- **modules** own one property each. the player is module
  one. a module registers surfaces, commands, and status
  with the hub; it does not own windows or keybinds
  directly. eventually a module ships a manifest, not
  windows (below); phase 1 gets there one surface at a
  time, no big-bang rewrite.

the hub is the local presentation layer for casu-mcp. the
server side stays per-property endpoints
(mcp.casuconsulto.click/<property>); the hub is the other
side of the glass for all of them, on oz's machine, where
sign-offs and scaffolding land.

## naming

decided, oz dec 14 2026 ~15:08 cst: **casu-deck**.
("casu conshellto?" was considered, laughed at, and
preserved here for posterity. lol.) the app needs a hub
identity separate from la.playa, or every future surface
reads as a music feature. options considered:

| name | vibe | cost |
|---|---|---|
| casu hub | plain, says what it is | generic; "hub" already means projects-hub web |
| casu shell | accurate (shell owns windows, modules plug in) | shell implies terminal to some ears |
| casu-deck | control surface, strip/appbar native | new word to learn — **chosen** |
| casu console | operator console, audit/sign-off native | enterprise whiff |
| tacitus console | the agent's local face | ties hub to one agent; agent-agnostic direction says no |
| laplaya hub | zero rename cost | keeps music name on general thing; the problem restated |

casu-deck it is. "hub" remains the architecture word for
the shell layer in code and docs; casu-deck is the
product name. when phase 4 (identity) executes:
exe/shortcut/tray/title take casu-deck, la.playa keeps
its name inside the player module (bar title, icon can
stay until a hub mark exists), repo renames only when oz
says (github rename redirects; do it once, deliberately).
until then, "laplaya" stays the product as shipped. no
half-renames.

amended, oz dec 16 2026 ~01:50-02:17 cst (relayed from
the local-agent chat at his ask): reality outran the
phase plan -- casu-deck is the project and the overall
service/daemon, and the daemon and service rename to
casu-deck; it is no longer just la.playa. `la.` is the
module namespace prefix (`la.<module>`); la.playa is
specifically the local-agent media player module and the
default ui interface that always starts when casu-deck
starts. for now la.playa is the hub; eventually a hub
interface gets built up and la.playa is just part of
that (oz phrased the end state as a question, not a
commitment). "local agent" means the general casu
consulto agent, not just an ai agent. rename sequencing
is one migration with aliases during transition --
binary, service name, config paths, mcp endpoint names,
hub channel -- so chats' muscle memory does not break
at once. discussion/spec first: no rename implementation
until oz rules go. detail in "dec 16 rulings" below.

amended, oz dec 16 2026 ~15:16-15:19 cst (spec only, no
rename execution yet): the repo `laplaya-remote` renames
to `casu-deck`. compiled-in `la.*` modules (la.playa,
la.irc, la.toys, ...) are modules/lanes within the
casu-deck monorepo, NOT subrepos or submodules -- they
share shell, theme, command registry, and core; cross-
module changes land atomically; one ci, one edge release,
one update channel. carve-out: independent-lifecycle
services stay their own repos and integrate by contract
(bownser, local-agent, hardchats already do); attachable
modules, when module-attach lands, live in their own
repos and install by manifest+hash approval. the modules
approach is ruled yes; execution timing is oz's call.
migration shape, in order:

1. github repo rename first (`ozmos343/laplaya-remote` ->
   `casuconsulto/casu-deck`; github redirects old urls).
   same pass: updater edge-release url, local checkout
   dir, discord git-feed registry entry, projects-hub
   card, docs/memory references. verify an edge update
   still lands after the rename before proceeding --
   the updater is the strand-risk surface.
2. binary / install-dir / config paths / service name /
   mcp endpoint names / hub channel rename as ONE
   aliased migration after that (old names keep working
   through the transition, per dec 16 rulings).
3. alias retirement is explicit and sequenced: each
   alias gets a named retirement step, none silently
   dropped, none kept forever by default.

amended, oz dec 16 2026 22:38 cst: rename executed for
the wpf shell -- `laplaya-wpf` becomes `casu-deck`
(assembly/exe `casu-deck.exe`, window title, tray
tooltip, taskbar/notification identity via explicit
app user model id `casuconsulto.casu-deck`, log
`casu-deck.log`, user agents). la.playa is one part:
the player module keeps its name inside the bar.
tray/exe/window icon is the circular glitch-pet mark
(`wpf/casu-deck.ico`, generated by
`wpf/tools/make-casu-deck-icon.py`). tray icon single
left click toggles bar show/hide (oz dec 18 13:45 cst);
right click is the menu. transition alias:
the edge zip ships an identical `laplaya-wpf.exe`
(pre-rename updaters hardcode that staged name; old
shortcuts launch it and it forwards to `casu-deck.exe`
beside it) plus an identical `laplaya-wpf.zip` asset;
`version.json` points at `casu-deck.zip`. config/token/
state paths are unchanged (`laplaya-remote.ini` beside
the exe, shell state, manifests) -- preserved, not
migrated. internal single-instance mutex + intent pipe
keep legacy names through the transition so old and
new builds can never run side by side. daemon binary
renamed `laplaya.exe` -> `casu-daemon.exe` dec 26 2026
(oz: la.playa is one module among many, no special
treatment): new name wins resolution, legacy name
still matched/spawned/stopped so pre-rename installs
migrate on update, update apply retires the legacy
file. NOT renamed: repo, mcp endpoint/hub channel
names, install dir, ini/cache state names. alias
retirement (drop `laplaya-wpf.exe` from the zip) is a
later explicit step.

## module boundaries

### hub shell (wpf)

owns, exclusively:

- window management: anchors, appbar reservation, strip
  mode, alt-drag, pin/position/size persistence, toggle
  semantics (repeat keybind closes), close buttons, esc.
- global keybind registry: modules request binds, hub
  resolves conflicts, renders the cheat sheet from the
  same table that registers. narrator-class conflicts
  rejected centrally.
- command registry + command palette (next section):
  one registry, keybinds/palette/cheatsheet are views of
  it.
- the declarative ui renderer: interface manifests,
  object catalog, manifest watching + hot reload (below).
  modules declare; the hub renders.
- tray, start-menu identity, single-instance forwarding,
  self-update, options window shell, logs window, audit
  window.
- dialogue/view/approval rendering from the declarative
  catalog (`laplaya-dialogue/v1`, renamed
  `casu-hub-dialogue/v1` only with a compat alias — see
  migration). agent cannot move oz's windows; oz pins,
  places, sizes.
- theme/accent/material application. modules consume
  tokens, never hardcode palette.

### hub daemon (go)

owns, exclusively:

- local protocol listener, single-writer lock, boot
  identity, status composition (module sections namespaced
  under status, e.g. `status.player`, `status.hub`),
  config/ini, token custody, audit jsonl, approval gate,
  dialogue/view state, result posting.
- origin tagging and gating policy: wire-origin requests
  gate, local control never gates. policy is hub-level;
  modules declare which of their commands are gateable and
  their plain-language card summaries.
- command routing: a wire command names a module
  (`player.pause`, later `tasks.create`); hub routes,
  gates, audits, returns the decision. unknown module =
  refused + audited, never dropped silently.

### player module

everything music: decks, mixer, crossfade, eq, library
sync, queue, playlists, pond panel data, streaming,
session targeting, heartbeat/play-count. its surfaces
(bar/strip content, queue slideout, library, eq, search,
pond) render inside hub windows. its keybinds (transport,
queue, library, search, pond, eq) are registrations, not
ownership. its status is a section, not the document.

### visualizers + eq spectrum (oz dec 15 2026)

oz: FL Parametric EQ 2's background animation shows where
the frequencies are hitting, making visual eq editing
easier -- and desktop visualizers generally: 343 embed,
oscilloscope, eq visualizer, spectrogram, waveform, mixer
readout like trackist; each its own window or fullscreen,
one or a panel in fullscreen. clarified same day: the eq
background is the actual output, post-eq not pre, so node
drags show their effect as they happen.

built:

- daemon analysis tap (`go/internal/audio/analysis.go`):
  mixer captures stereo pre-eq (summed decks x master) and
  post-eq (what oto plays) into a 16384-frame ring; the
  local-protocol `analysis` verb computes on request --
  4096-point hann fft, log bands 20hz-20khz (peak per band,
  sine-referenced db, floor -90), trigger-stabilized stereo
  scope, waveform min/max peaks, rms/peak levels, plus
  mixer readout fields (deck gains, volume, eq/crossfade
  state). fft never runs in the audio callback; capture is
  four float writes a frame. local protocol only: mcp
  origin is refused, audio-derived data stays on the
  machine. poll ~30fps, early return, no status churn.
- eq window background: live post-eq spectrum silhouette +
  peak-hold trace behind the parametric curve, same log
  freq x mapping as the nodes, fast-attack smoothing so a
  drag reads instantly. toggle chip, default on, polls
  only while parametric + visible. display modes (oz dec
  16 2026): silhouette, or heat -- FL Parametric EQ 2
  style, x still log freq, column full height, amplitude
  is color (red most energy, blue least; inverse of
  visible light, apt for db quoted negative). mode chip
  on eq + visualizer, persisted `[ui] spectrum_mode`,
  shared. frozen-frame bug same day: poller reused one
  args JsonObject, JsonNode single-parent rule threw on
  every poll after the first ("the node already has a
  parent" x30/s in wpf log, found via hub_diagnostics);
  BuildRequest deep-clones args, poller builds fresh args
  and throttles error logs.
- hover tooltips (oz dec 16 2026): label left, shortcut
  right-aligned, shortcut derived from the resolved
  registry binds (`ShortcutDisplay`, same join as the
  palette) -- bar transport/actions, visualizer mode
  chips, dialogue yes/no/other, audit refresh. rebind in
  settings updates them; nothing hardcoded.
- visualizer windows (`wpf/Player/VisualizerWindow`):
  spectrum (post bars + pre outline + peak hold), scope
  (stereo, triggered), spectrogram (scrolling bitmap),
  waveform (peaks), mixer (deck gains/volume/rms/peak,
  trackist-style), panel (spectrum/scope/spectrogram/
  waveform quadrants). each mode its own window via
  palette (`player.viz-*`), `ctrl+alt+win+v` opens the
  panel, mode chips switch in place, f11/double-click
  fullscreen on the window's monitor, esc exits/closes,
  repeat command toggles closed like every popup.

343 embed, built (oz dec 15 2026, "how is hosting the
blocker? 343.casuconsulto.click? whatever makes sense"):
hosting was never the blocker -- the embed serves fine
chrome-less from `343.casuconsulto.click/embed.html`
(the file directly since oz dec 17 2026: `/embed/` was a
vercel.json rewrite a deploy-set omission dropped, 404 live
while embed.html stayed 200; same change as the web player);
wpf
simply had no webview to put it in. the visualizer's 343
mode now hosts it in-window via webview2 (the one nuget
package in the build; native loader rides the single-file
self-extract, runtime is the machine's evergreen one).
options match the web player and the embed contract:
reactivity mode (list from the embed's ready event,
fallback pulse/spectrum/beat/calm/off), sensitivity
0.05-2.5, autovj, mouse mode, glitch burst. options ride
the url on first load, later changes post `set` -- never
a reload. audio: daemon post-eq log bands resampled to
128 linear analyser-style byte bins, posted ~30fps over
a bridge script that translates host messages into
same-origin window postMessages (the embed's origin check
accepts its own origin) and forwards ready/error events
back. navigation is gated to the embed origin; anything
else opens in the browser. persisted in ini `[viz343]`.
fallback: missing webview2 runtime, navigation failure,
or an embed error shows retry + open-in-browser with the
same options in the url. webview2 user data lives in
`<cache_dir>/webview2-343`.

## command palette + command registry

oz, dec 15 2026: keybinds are cool, but this wants a
command palette type thing. agreed, and it falls out of
the registry the hub already needs: if every action is a
registered command, the palette is just a searchable view
of the registry, and keybinds stop being the only way in
(and the only thing to memorize).

- **one command registry, hub-shell-owned.** every
  invokable action in the app is a registry entry:
  `id` (namespaced, e.g. `player.pause`, `hub.options`),
  `module`, `title`, `description`, `action`, `keywords`.
  no parallel action lists. if it can be done from the
  ui, it is in the registry or it does not ship.
- **keybinds, palette, and cheatsheet are views of the
  registry**, not three systems. the bind table maps a
  key spec to a command `id`; the cheatsheet renders
  registry entries joined with their binds; the palette
  renders all entries, bound or not, showing the bind
  when one exists. a command with no bind is still fully
  reachable; a bind pointing at a missing id is a startup
  error, not a dead key. duplicate `id` registration is
  likewise rejected loudly at startup.
- **the palette**: hub-owned window, `ctrl+alt+win+/`
  (router default, oz dec 15 2026 ~19:27 cst;
  `ctrl+alt+win+c` also bound),
  toggle semantics like every hub window (repeat closes,
  esc closes). fuzzy match over title, description,
  keywords, and module, plus search by keybind (oz dec 18
  2026 14:56 cst: ctrl+alt+win+p kept popping daemon
  status in settings when he meant the palette): exact
  chord, chord suffix (win+p), bare key token (p, /), and
  `unbound` rank the owning command first, separators
  interchangeable, overrides searched as fired; keyboard-first (type, arrows,
  enter runs, esc dismisses); recent/frequent commands
  float when the query is empty. running a command from
  the palette is local control: never gated, same as a
  keybind. gating is for wire-origin requests, unchanged.
- **options focus entry points true-toggle** (same oz
  report): daemon status (ctrl+alt+win+p), fonts, and
  auth open options focused on their section; repeating
  the same entry closes, a different entry refocuses the
  live window in place -- never kill+recreate a visible
  options window (core OptionsToggle decides).
- **daemon status viewer** (oz dec 18 2026 15:04 cst:
  entry point "does not actually scroll down to where
  the daemon status is", and the status "should
  definitely also be in a thing that can be expanded"
  as a graphical json tree with a raw option): the
  status lives in its own collapsed-by-default
  "daemon status" expander inside options > daemon /
  debug. the daemon-status entry point expands it and
  explicitly scrolls the outer options pane so the
  expander sits at the top after layout and again
  after the async status fetch populates (minimal
  BringIntoView on the heading was the bug). inside:
  filter, expand-all/collapse, copy (pretty json), and
  a raw-json toggle swapping the graphical tree
  (kind glyph {} / [] / quotes / # / check-cross as a
  non-color cue, key column, value/count column,
  containers expandable, large ones start collapsed)
  for the exact raw status text in a selectable
  read-only box.
- **registration files**: hub commands register in
  `wpf/Laplaya.Core/Hub/HubCommands.cs`, player commands
  in `wpf/Laplaya.Core/Player/PlayerCommands.cs`. a future
  module gets its own `<Module>Commands.cs` in its folder.
  the
  registry record + registration interface are shared
  contract (phase 1 seams, below); the contents of each
  registration file are that lane's own business, so
  adding a player command never edits a hub file.
- manifest-declared functions feed this same registry
  (next section). the palette does not care whether a
  command was registered in code or declared in a
  manifest; the entry shape is identical.

## declarative ui dsl: interface manifests

oz, dec 15 2026 ~16:05 cst: layouts and rendering get
their own dsl, ship it. interface manifests declare
objects, function definitions, visual structure, and
couplings — the visual basic sense of the thing: you
declare the form, its controls, its handlers, and what
is wired to what, and the runtime realizes it. layout
iteration must be rapid and cheap: edit the manifest,
see it, no rebuild, no restart.

### what a manifest declares

- **objects**: named instances from the hub object
  catalog (window, strip, list, button, slider, text,
  field, toggle, ...), each with a stable `id` unique
  within the module, plus declarative properties (label,
  icon, size hints, visibility). ids are identity: state
  preservation and couplings key off them.
- **functions/actions**: declarations — name, title,
  description, keywords, parameter shape. a declaration
  is not an implementation: it binds by name to an action
  the module registered in code (or a hub built-in verb
  like `hub.toggle-window`). an unbound function is a
  validation error at load, never a dead button.
- **layout tree**: the visual structure — containers,
  nesting, ordering, spacing/anchor hints. the hub
  renderer owns actual geometry, theme tokens, focus
  order, and window behavior; the manifest says what
  sits inside what, not pixel truth.
- **bindings/couplings**: object property ↔ state or
  status field (`label <- player.track.title`), event →
  function (`on-click -> player.pause`), and
  visibility/enablement predicates from a small safe set
  (`visible-when status.player.playing`). couplings are
  named references, resolved and checked at load.

shape sketch (the model is the contract; surface syntax
pinned dec 15 2026 when the first manifest landed: json,
schema `casu-deck-manifest/v1`, files `*.manifest.json`
under `wpf/manifests/`, shipped beside the exe and embedded
as last-good fallback; the sketch below is the model, the
json is the spelling):

```
module player
  object bar: strip
    object play: button icon=play label="play/pause"
      on-click -> player.toggle
      visible-when status.player.loaded
    object title: text bind=status.player.track.title
  function player.toggle
    title "play / pause" keywords "transport resume"
```

### who renders, who ships what

- **the hub renderer realizes manifests.** window
  management, anchors, theming, keyboard, and the object
  catalog are hub-owned; a module-specific object type is
  a registration into the catalog under the same
  validation, not a private window class.
- **modules ship manifests, not windows — eventually.**
  phase 1 proves the renderer on one hub surface and
  migrates player surfaces one at a time after; existing
  player windows keep working until their manifest
  replacement is verified. end state: a module is a
  manifest + registered actions + status section, and
  "new surface" means "new manifest section", not "new
  window class".
- **palette commands come from manifest functions.** a
  function declaration becomes a registry entry
  (`id`/`module`/`title`/`description`/`keywords` from
  the manifest, `action` resolved to the registered
  implementation). declaring a function is how a module
  gets palette + cheatsheet presence; there is no second
  list to keep in sync.
- **dialogue blocks are the same catalog, restricted.**
  `laplaya-dialogue/v1` blocks are a manifest fragment:
  objects + layout only, couplings limited to answer
  fields, no functions. one catalog, one renderer, two
  trust levels — first-party module manifests (full
  model) and agent-supplied dialogue fragments (the
  subset). an agent composing a dialogue and a module
  declaring a surface speak the same language; the
  agent's dialect just cannot wire anything up.

### safety: declarative data, no arbitrary code

- a manifest is data. no script, no expression language,
  no reflection, no arbitrary type instantiation, no
  file/network access from a manifest. predicates are
  the allowlisted set; verbs are hub built-ins or
  module-registered actions; object types and properties
  are the catalog's.
- a manifest cannot grant itself anything: keybinds it
  requests still go through hub conflict resolution,
  wire-origin invocation of its functions still goes
  through the approval gate, and local-only functions
  stay local. declaring a function makes it reachable
  from the palette (local, ungated) — it does not make
  it wire-callable; that remains a daemon-side
  declaration with a card summary.
- bounded by construction: manifest size, object count,
  tree depth, and coupling count all have caps; ids are
  namespaced to the module; validation is whole-manifest
  — one bad coupling rejects the load, it does not
  half-render.
- manifests are first-party only (shipped with the app,
  or oz's own override below). this is not a plugin
  surface and not a third-party format; agent input only
  ever arrives as the restricted dialogue subset.

### hot reload: edit, see it, keep your place

- **manifest files are watched.** a change re-renders
  the affected surface live: no restart, no rebuild.
  writes are debounced (editors save in bursts); the new
  manifest validates whole before anything swaps.
- **invalid manifest keeps last good.** a failed load
  never blanks or half-renders a surface: the last valid
  manifest stays up, and the error lands on an error
  surface oz can see — a non-modal banner on the affected
  window plus the logs window — naming file, object id,
  and what failed. fixing the file clears it on the next
  successful load. in-flight dialogues are never mutated
  by a reload.
- **state is preserved by object id.** focus, scroll,
  selection, text input, expanded/collapsed, and slider
  position live in a state map keyed by module + object
  id, surviving reloads. same id = same object, state
  carries; a renamed id is a new object and starts
  fresh — the renderer does not guess. layout-only edits
  do not re-register commands; when functions change,
  the registry updates atomically with the render, so
  the palette never offers a command the surface no
  longer declares (or misses one it just gained).
- shipped manifests are bundled with the app; an
  override directory (ini-configured, pointing at a
  checkout) takes precedence for iteration, and the app
  shows when an override is active — a stale override
  silently shadowing the shipped ui is the failure mode
  this exists to prevent. self-update replaces bundled
  manifests with the rest of the install.

### built: manifest proof surface (oz dec 15 2026 ~17:07 cst)

oz tapped "manifest renderer + hot reload". the prompt
window is the proof surface -- smallest real one, already
named as the manifest model's smallest surface. built:

- **model + validation** (`wpf/Laplaya.Core/Hub/Manifest.cs`,
  pure, unit-tested): objects/functions/layout/couplings,
  catalog types stack/text/button/field/toggle/slider/
  separator/spacer, allowlisted properties per type,
  allowlisted state paths + boolean predicates, function
  actions bound to registered dispatch actions or hub
  built-ins (`close-surface`, `prompt-dispatch`). unknown
  keys reject -- no script, no extra surface. caps: 64kb,
  128 objects, depth 12, 64 functions, 256 couplings.
  duplicate ids, dangling couplings, unbound functions,
  reserved command-id collisions all reject whole.
- **renderer** (`wpf/Hub/ManifestRenderer.cs`): realizes
  the tree with theme tokens, wires onClick/onSubmit to
  declared functions, bind/visibleWhen/enabledWhen read
  host-supplied state. state (text, selection, scroll,
  focus, toggle, slider) captures/restores by module +
  object id across reloads; renamed id starts fresh.
- **hot reload** (`wpf/Services/Hub/ManifestService.cs`):
  resolution override dir (`[hub] manifest_dir` ini /
  `LAPLAYA_MANIFEST_DIR`, shown on the surface when active)
  -> `manifests/` beside the exe -> embedded last-good.
  watcher debounces editor bursts (300ms), reads with
  lock retries, validates whole, swaps atomically.
  invalid edit keeps last good rendered + non-modal error
  banner on the surface + logs; fixing the file clears it.
  a slot only reloads its own module/surface identity.
- **commands generated**: `hub.prompt` is declared in
  `hub-prompt.manifest.json` (`palette: true`) and
  generated into the registry; surface-local handlers
  declare `palette: false` (they need surface context).
  registry rebuilds whole on swap -- palette/cheatsheet/
  settings read the live registry, so a function edit is
  a palette edit with no restart. code-registered commands
  are untouched by a swap.
- **watcher invariant** (oz dec 15 2026 ~17:07 cst): a
  file-change trigger only re-renders the affected surface
  and swaps its generated commands. it never updates or
  reloads the mcp connector in place, never restarts the
  daemon, never mutates in-flight dialogues. hot reload is
  a presentation swap, not a service lifecycle event; no
  auto-update trigger hangs off manifest changes.
- proof: core contract tests (`ManifestTests`: parse +
  generated command, unknown key, unbound action, dangling
  coupling, unknown type/state path, duplicate/reserved
  ids, caps, last-good swap, foreign identity, state by
  id, registry regeneration) in ci; wpf + xaml compile
  clean. owed oz device check: tray update, double-alt prompt,
  edit the manifest (override dir or beside exe), watch
  the surface change with text preserved; break it, watch
  last good + banner; fix it, watch it clear.

### future modules (shape only, not commitments)

each casu-mcp property can grow a local face the same way:
tasks (sign-off on dispatch, view of what's waiting),
pond (ingest progress view — already half here), discord
(approval cards for destructive verbs), bouncer (send
sign-off), gigglebitch (render progress). a module needs:
a command namespace, gateable-command declarations with
card summaries, optional status section, and — for any
local surface — an interface manifest plus registered
actions. if it needs none of those, it stays server-only;
the hub is not a tax every property pays.

roadmap note, oz dec 16 2026 ~13:35 cst: the bouncer api
is moving to the api host (api.casuconsulto.click) as
step 1 of the vercel-exit migration, which oz explicitly
flagged as making bouncer integration into casu-deck
easy -- once the relay lands there, a deck bouncer module
is a clean api-host client instead of a vercel/kv polling
client. no build ask yet; recorded so the integration is
planned against the api-host shape, not the vercel one.
state then: tacitus identity / multi-user bownser live
(dec 16 ~04:11 cst), daemon on cloudzy, ec2 proxies
/bownser*. shape: api.casuconsulto.click/bownser/* --
go daemon on cloudzy behind ec2+cloudzy caddy, auth on
every endpoint including ws, hardchats ui already on ws
transport. remaining vercel/kv callers (casu-mcp bouncer
module, daemon kv loops) are being migrated by a
delegate, who also documents the deck-facing contract
(endpoint, auth shapes by name, ws + rest surfaces) in
bownser go/API.md / STATUS.md. future module is
irc/bouncer against that api-host endpoint, never vercel
kv. discussion/spec first: no build until oz says go
and the api contract doc lands.

built dec 16 2026 ~14:04 cst (oz: "start building a
slide out interface for irc... i would like it if we had
that bownser interface working now"; contract doc landed
in bownser go/API.md "casu-deck contract"): **la.irc**
slide-out, right-edge panel by default with pop-out
toggle, `ctrl+alt+win+i` / palette `hub.irc` / tray item.
wpf-direct client of api.casuconsulto.click/bownser (no
daemon involvement): rest /conversations /recent
/history /users /send /join /part + ws envelopes with
last_seq resume, resync refetch, reconnect backoff.
auth v1 is the passcode session like hardchats: login
panel when no valid session, POST /auth, session token
persisted ini [bouncer] session (24h ttl, expiry returns
to login; passcode never stored); ini [bouncer] token=
bearer + base_url= overrides reserved for the future
dedicated deck token. conversations (ui list + dms,
unread badges from mark_read markers), live messages
with system rows compact, history paging, users list,
composer (enter sends, shift+enter newline, slash rides
the message path -- daemon owns f32 semantics),
send_state pending rows reconciled by echo, mark_read on
view, scroll never yanked. hide keeps connection +
unread alive. oz-only view in v1 (f31 tacitus mirror
envelopes filtered out). device proof owed: install,
ctrl+alt+win+i, passcode, #tcpdirect history, live
arrival, send one himself.


parity pass dec 16 2026 ~14:37 cst (oz screenshot:
build 61 login/history/live/send proven, mirc codes
rendered as literal digits in art rows; "make sure
la.irc has feature parity with the web interface").
web reference is ~/workspace/hardchats (freshest,
dec 16 relay/f31 commits; bownser/web copy is older).

| hardchats feature | la.irc |
|---|---|
| irc colors/formatting everywhere (parseIrc) | built: core parser port, palette from style.css, live/history/search/art/summary/pending/topic, per-segment linkify |
| ansi viewer popout (fit-to-width, floor, scroll) | built: summary link opens viewer window, black ground, copy plain; window matched to art size (oz dec 16 15:14 cst: core AnsiViewerSize, font cap 20 floor 8 scaling to widest line, 95% work-area cap, scroll past floor/height, sized once, manual resize not fought); multiple viewers coexist cascaded, click outside closes all except clicks in la.irc chat panel or another viewer, esc focused / × own, alt+drag moves (oz dec 16 15:15 cst) |
| ansi inline rows instead of collapse | built: header toggle, ini [bouncer] ansi_inline persisted |
| uploads picker/drag-drop/paste, staged preview, describe opt-in, preserve-filename | built: attach button + drop on panel + ctrl+v files/image, staged row w/ image preview + remove, toggles persisted ini, caps img 10mb / audio+video 50mb / txt+json 5mb enforced at staging |
| upload-token flow | deck mints at api.casuconsulto.click/api/bouncer/upload-token with its passcode session bearer (same secret family, relay requireUi accepts bearer; unauthed 401 verified); ini [bouncer] upload_token_url override; dedicated-token bearer is not a ui session and mint 401s honestly |
| slash popup/autocomplete | built: registry ported from SLASH_COMMANDS; grammar-driven completion (oz dec 16 16:03 cst, dsl-ide rules): per-command arg schema in core (channel/nick/choice/freeform/rest, required/optional), only syntactically-valid offers at caret (channels for channel args, current-channel users + dm nicks for nick args, mode choices), popup only mid-edit partial token or explicit tab, never complete token/valid line or on caret movement, did-you-mean for close invalid commands (/jion -> join), glue accept inserts selected placeholder for next required arg (typing replaces, tab completes), signature strip with active arg marked rides popup/tab, enter accepts only while popup open else sends, esc dismiss-until-change; plain-message nick completion tab-only |
| slash semantics + dimmed » echo, /me, /join, /msg dm, /part close-dm, control cmds, // literal, bare /topic local | built: core classifier ported from web submit handler; control envelope w/ rest slash fallback |
| archive scrollback lazy paging | built: near-top scroll auto-loads older (disarm/re-arm 240px like web), archive bar button/loading/beginning/unavailable, position preserved, one fetch in flight, duplicate-page chaining capped |
| search scope current/all, snippet mark, more, jump-to-context, back-to-live | built |
| mention tap, msg ctx menu (mention/message/copy), conv ctx (part/close, copy name), users dblclick dm | built |
| mark-read/unread, users/topic, join/part, reconnect/resume | already had |
| link rendering | built (linkify); web does not inline image previews in log, neither does deck |
| themes/appearance selector | deferred: deck has its own theme system; hardchats theme catalogue is web-css, porting is its own project, oz call |
| web push notifications | not-applicable-desktop as-is; desktop analog built dec 16 15:32 cst (oz: configurable per channel, all/notify-only/patterns): per-conversation mode off/mentions/all/patterns, channel default mentions, dm default all, global channel/dm defaults + per-conversation override; patterns substring case-insensitive, `/.../` slash-wrapped regex (no mode flag/prefix; legacy `re:` migrates to `/.../` on load, multiline entries split one-per-line, dupes collapse), timeout-guarded, global + per-conversation lists, patterns mode includes mentions unless toggled off, match nick + code-stripped text; tray balloon toast channel/nick/snippet, click opens conversation, mention badge `@n` distinct from unread; suppression own/focused/history/reconnect-replay (hello seq watermark + message-age), art summary at most one toast, coalesce max 1 toast/10s/conversation with flushed count; persisted ini [bouncer] notify.json (one json value: ids/patterns need no ini escaping); ui header notify button (click cycles, right-click menu), conversation context notify submenu, pattern editor chip lists (one pattern at a time, type+enter adds, x removes per pattern, validation at add time, un-added typed text folded in on save) with test field + invalid-pattern surfacing; palette hub.irc-notify / hub.irc-notify-patterns |
| tacitus read-only view switch (f31) | deferred: oz-only view v1 stands; view switch needs cross-user read wiring in state, oz call |
| audio waveform staged preview | deferred: chip only; waveform decode is web-audio specific |
| logout button | deferred: session expiry/login panel covers it; explicit logout is small, next pass |

same build, oz addenda dec 16 ~14:40 cst:

- prompt placeholder/caret baseline: CORRECTED dec 16
  16:01 cst (oz screenshot, still misaligned build 73):
  root cause was padding double-counted in the
  DarkTextBox/DarkPasswordBox templates -- host
  Margin={TemplateBinding Padding} plus the editor's own
  Padding inset inside the host put caret/text origin
  (7,5) right/below the placeholder at border+padding
  (8,6). host margin removed; text origin is
  border+padding+2px editor inset = (10,6), where
  placeholder hints now sit on every DarkTextBox surface (prompt,
  palette, irc composer, manifest/dialogue fields);
  placeholder hints 12px at that origin, single-line
  hints centered without top margin. headless layout
  test measures GetRectFromCharacterIndex(0) vs
  border+padding, empty and first typed char.
- prompt + palette are transient: click outside
  dismisses via Deactivated (dismissing click not
  eaten, esc unchanged, owned child windows keep them
  alive).
- always-on-top (defaults reversed oz dec 18 2026
  13:00 cst): NOT default -- only the click-outside-close
  transient surfaces (irc, prompt, palette) default
  Topmost; bar, ansi popout, approvals, dialogue cards,
  agent views, audit, logs, options, cheatsheet, search,
  library, pond, eq, visualizer, screenshots, cast open
  unpinned (core WindowTopmost.DefaultPinned). reason:
  topmost deck windows bury the windows passkey picker,
  ceremony looked frozen. per-window pin/pinned toggle
  button in chrome, persisted ini [windows]
  topmost.<key> still overrides, palette hub.pin /
  bindable pin-toggle toggles the active window. ghost
  snap preview + toasts are plumbing, always topmost,
  no toggle. visualizer fullscreen is topmost while
  fullscreen, restores pin after. bar default comes
  from [ui] always_on_top / options checkbox, now
  default off. webauthn ceremony drops Topmost on
  every deck window, runs off the ui thread, restores
  pins after.

la.irc panel keybinds (oz dec 16 15:33 cst): panel-local
only (focused window), never global hotkeys -- ctrl+tab/
alt+1..9 belong to the focused app elsewhere; palette
hub.irc-next/prev/unread/part/join/search/notify commands
open the panel and act, cheatsheet context keys list the
binds. map: ctrl+tab next / ctrl+shift+tab prev in
flattened render order (wrap), alt+up/alt+down prev/next
in that same displayed order incl. dms (oz dec 16 22:15
cst correction, build 112 -- the visited-stack model
bounced between two visited channels and never reached
unvisited/dms; visited stack survives as palette
irc-back/irc-forward only; collapsed-group members are
skipped, not displayed), alt+u next
unread mentions-first,
alt+1..9 jump, ctrl+shift+w part channel (rejoin hint) /
close dm, alt+j join input, ctrl+f search, alt+c / ctrl+l
composer, alt+n cycle notify, alt+a ansi inline,
ctrl+shift+u users list, alt+m mark read, alt+end latest,
pgup/pgdn history scroll from composer. esc layers:
slash popup > search/notify panel > hide panel; slash
popup navigation wins while open, composer editing keys
untouched. slash popup fix (oz dec 16 15:34 cst): real
overlay Popup anchored above composer growing up (in-flow
popup grew the composer row and hid the input), suggestions
left-aligned full-width, hover selects, wheel scrolls the
list, selection (mouse or keyboard) scrolls into view and
stays, click accepts, esc dismiss-until-change unchanged.

la.irc grouping (oz dec 16 21:02 cst commitment, daemon
state store bownser go/STATE-STORE.md): conversation list
renders the shared layout doc (GET/PUT
api.casuconsulto.click/bownser/state/layout, rev-checked
409/422, ws state fan-out + hello/resync state, passcode
session acts as oz for the write). pinned section on top
partitioned by type with a divider that is itself a
drop-to-pin target (slim drop-to-pin zone while dragging
with nothing pinned); below it typed rooms/dms blocks
that never intermingle, each with flat named/colored
groups + the derived $rooms/$dms bucket in order.
drag the row grip to reorder entries/groups/buckets,
pin/unpin across the divider, drop an entry on a group
header to add it, drag a bucket header across the other
type block to swap type_order; cross-type drops snap
back unwritten. drag the row text to select it (21:15
ruling kept -- grip drags, text selects, click switches,
header click collapses). every drag outcome has a
context-menu equivalent (pin/unpin, move to group, new
group, rename, recolor, delete, collapse, type order).
collapse is local view state (ini layout_collapsed.json),
headers roll up unread/mention badges, next-unread scans
collapsed members and expands on select. offline cache
ini [bouncer] layout.json {rev, doc, pending_doc}: edits
apply optimistically, queue as one pending doc, PUT on
reconnect/drop (debounced, serialized); 409 = server
wins, pending dropped, honest status note + refetch;
422 = log + refetch + adopt; future doc version renders
buckets-only and never writes. render contract-tested
against copies of bownser go/state/fixtures/layout/*.json
(daemon repo is source of truth -- sync copies when they
change). inline ansi wheel (oz dec 16 21:49 cst): plain
wheel over the inline art block bubbles to the message
list (shift+wheel keeps the block's horizontal scroll);
audit: search/slash/notify/composer/conv/users surfaces
are genuinely scrollable own lists, the ansi popout is
its own window -- inline ansi was the only embedded
block eating wheel.

device proof owed (one install): grouping drag/pin/menu
on the lenovo + first real layout write from the deck
session, art colors in
summary/inline/popout, ansi-inline toggle + next burst,
upload drag-drop + paste + picker (link lands, describe
+ preserve toggles), slash popup + /msg + /np echo,
search + jump + back-to-live, scroll-up lazy older to
beginning marker, prompt caret/placeholder alignment +
click-outside dismiss (prompt + palette), pin toggle
on irc + one other window surviving restart.

built dec 16 2026 late (builds 111-112, core 405/405
wpf 15/15 ci log; 111 auto-triggered veto-lapsed, 112
oz yes; device proof = oz live use):

- state restore (oz dec 16 21:32 cst): two versioned
  snapshots in cache_dir, daemon owns playback (queue/
  order/index/position/playing/volume/shuffle/repeat,
  force-flushed before update restart so "was playing"
  survives, resumes at position; stream seek limits
  apply), shell owns ui (open windows + geometry, queue
  filter, irc conversation + composer draft, prompt
  draft). `[hub] restore_state` default on, env wins.
  corrupt/future-schema/>7d-stale snapshot = logged
  clean start, never a brick.
- screenshot indexer deck slice (oz dec 16 21:39-21:42
  cst, box contract cloud-box/screenshot-indexer-
  contract.md): watch Pictures\Screenshots +
  Videos\Captures -> debounce -> sha256 dedupe ->
  durable queue -> POST {base_url}/img bearer -> url
  toast + clipboard (no clobber), search palette with
  thumbnails, pause/denylist, backfill count-only
  (recent-only when configured). box transcodes webp,
  harness describes/ocr/indexes async. clipboard source
  toggle-only, unimplemented. token provisioning still
  open: ini paste-once -> dpapi + scrub is the built
  path; automate-vs-paste is oz's pending call, no
  token has been provisioned yet.
- themed scrollbars deck-wide via implicit styles
  (thin, accent hover/drag, no arrows, stock behavior;
  text-editor hosts opt out of the ScrollViewer template,
  bars still theme). la.playa bar pin button removed
  (appbar; `[ui] always_on_top` is its authority),
  transient windows keep pin buttons.
- tacitus-instance conversations never toast or count
  unread for oz unless `[bouncer] notify.tacitus=true`
  (default false; oz dec 16 21:54 cst, the [0] dm leak).

## casu-mcp relationship

- endpoints stay per-property and unchanged. the hub adds
  no new server surface; it consumes command channels.
- today the player api command channel carries dialogues
  and views because it was there. generalized: each
  property that wants a local face gets a command channel
  with the same envelope (origin tag, result posting,
  dialogue/view entry kinds). the envelope is the hub
  protocol; player api is its first carrier, not its home.
  a dedicated hub channel (`api.casuconsulto.click/hub`)
  is the clean end state so dialogues/views stop riding a
  music api — migration below, not a day-one move.
- tool naming: `player_ask`/`player_view` are honest today
  and wrong eventually. end state `hub_ask`/`hub_view` on
  a hub endpoint, player tools keep working as aliases
  through one deprecation cycle. agents compose from the
  catalog either way; catalog id is the contract.
- approval policy generalizes from per-command csv to
  per-kind ask-first policy (synapseorch lesson): read /
  playback / write / destructive, per module overrides.
  `auto_approve` csv remains valid input.

## migration, no breakage

phases, each shippable alone, player behavior identical
at every step:

0. **vocabulary** (this spec): docs and new code say hub /
   module / surface. no renames on disk, wire, or ini.
1. **internal seams**: wpf splits hub shell vs player
   surfaces (folders/namespaces, command registry +
   palette, window manager, manifest renderer proof);
   daemon splits hub core vs player module (packages,
   status sections additive — flat fields stay until wpf
   reads sections). tests pin behavior;
   geometry/hotkey/audit regressions gate merge. oz,
   dec 15 2026 ~16:04 cst: "someone can work on the media
   player part while someone else works on the other
   parts and it doesn't produce conflict. i don't want
   you to have to wait to add a button to the media
   player because there is one monolithic file that
   implement all the things and the media player happens
   to be in it." the ownership map, branch discipline,
   and bounded done criteria are the next section
   (working copy: docs/ownership.md).
2. **command namespaces**: wire commands gain optional
   module prefix; bare player commands keep working
   forever (compat shim, additive). audit lines gain
   module field, old lines remain readable.
3. **hub channel**: `api.casuconsulto.click/hub` command
   channel for dialogues/views/approvals across
   properties; daemon polls it beside the player channel;
   player channel keeps carrying player commands.
   `hub_ask`/`hub_view` tools land; `player_ask`/
   `player_view` alias to them.
4. **identity**: name is casu-deck (oz, dec 14 ~15:08
   cst); exe/shortcut/tray/title/ini section names
   migrate with old-name aliases
   (ini keys read old, write new; shortcut replaced;
   self-update handles the rename swap and rollback).
   repo rename sequencing superseded dec 16 ~15:16 cst:
   github repo rename FIRST (redirects; updater
   edge-release url, checkout dir, discord git-feed
   registry, hub card, docs refs in the same pass;
   verify edge update lands), then binary/install-dir/
   config/service/mcp-endpoint/hub-channel as one
   aliased migration, alias retirement explicit.
   compiled-in la.* modules are monorepo lanes, not
   subrepos/submodules; independent services and
   future attachable modules keep own repos (contract /
   manifest+hash). see "naming" amendment.
5. **second module**: the proof. smallest real one wins
   (pond progress view is nearly free; tasks sign-off is
   the most valuable). if module two needs hub changes
   beyond registration, the boundary was wrong and gets
   fixed then, in the open.

invariants across all phases: local control never gates;
timeout is a denial, never silence; audit append-only and
complete; oz's window placement is his; declarative
catalog only, no agent code on the desktop; an invalid
manifest never blanks a surface (last good stays up);
one-click self-update keeps working (a rename that breaks
update strands the installed base of one, who is oz,
which is worse).

## phase 1 seams: parallel player / hub work

phase 1 is built by (at least) two lanes at once: player
work does not wait for hub work, hub work does not wait
for player work. that only holds if file ownership is
explicit before anyone starts, so here it is. the rule
under the table: a lane edits its own files freely; a
change that needs the other lane's files is by definition
a shared-contract change and goes through the contract
path, however small it looks.

### file ownership map

| lane | owns |
|---|---|
| hub | `wpf/Hub/**` (palette + dialogue/audit/logs/options/cheatsheet/view windows, field controls), `wpf/Laplaya.Core/Hub/**` (incl. `HubCommands.cs`, registry, manifest model/renderer core), hub services (`wpf/Services/Hub/**`), go dialogue/lifecycle (`go/internal/daemon/{dialogue,lifecycle}.go` + tests) |
| player | `wpf/Player/**` (eq/library/search/pond windows), `wpf/Laplaya.Core/Player/**` (incl. `PlayerCommands.cs`), `wpf/Services/Player/**`, `wpf/MainWindow.Queue.cs` (queue slideout surface), go audio/eq/player/queue/stream (`go/internal/{audio,eq,player}/**`, `go/internal/daemon/{queue,stream}.go` + tests) |
| shared contract | `MainWindow*` dispatch (`wpf/MainWindow.xaml*`, `wpf/MainWindow.Dialogues.cs` — shell hosting + action dispatch; adding a player action is one dispatch case here, everything else player-lane), core `Keybinds`/`Protocol`/`Models` (`wpf/Laplaya.Core/{Keybinds,Protocol,Models}.cs`), remaining `wpf/Services/*.cs`, `wpf/App.xaml*`, `wpf/Themes/**`, `go/internal/daemon/daemon.go`, `docs/{local-protocol,mcp-dialogues,hub}.md`, csproj files + workflows (`**/*.csproj`, `.github/workflows/**`) |

- tests follow the code under test: a lane's tests live
  with its lane. the command registry record, the
  registration interface, and the manifest model are
  shared contract; `HubCommands.cs` / `PlayerCommands.cs`
  contents and each lane's manifests are lane-owned.
- anything not listed is shared contract by default until
  this map assigns it. assigning it is a one-line spec
  edit, not a hallway decision; until then, treat it as
  contract and use the contract path.
- **contract changes need both-side contract tests** in
  the same change: a test on each side of the seam
  (hub registration + player registration against the
  registry record; wpf core + go against a protocol
  fixture; manifest model + renderer against a fixture
  manifest). a contract change with tests on one side
  only is not done, however green that side is.

### worktree / branch discipline

- **separate worktrees per agent.** two agents never
  share a checkout; each lane works in its own worktree
  off current main. no editing in the other lane's
  worktree to "just fix" something — that is how parallel
  work turns into merge archaeology.
- branches name their lane: `player-*`, `hub-*`, and
  `contract-*` for shared-contract changes. a lane branch
  that touches the other lane's files has mis-scoped:
  stop, extract the contract part, land that first.
- **merge contract first.** sequence: small standalone
  contract change (both-side tests included) merges to
  main, then lanes rebase onto it, then lane branches
  merge. the first contract merge is the command registry
  record + registration interface; `HubCommands` and
  `PlayerCommands` then fill in parallel against it. the
  manifest model lands the same way before either lane
  writes manifests against it.
- main stays buildable at every merge; merges are small
  and frequent. a lane blocked on contract says so in
  its branch/spec note the same session, not at merge
  time.

### bounded done criteria

phase 1 is done when all of these hold, and not before;
anything beyond this list is a later phase, however
tempting:

- [ ] hub/player folder + namespace split landed per the
      ownership map; player behavior identical (transport,
      queue, library, eq, search, pond smoke-checked);
      existing go + core test suites green.
- [ ] command registry exists; `HubCommands` +
      `PlayerCommands` register every existing action;
      duplicate-id and dangling-bind rejection tested.
- [ ] palette ships: `ctrl+alt+win+c`, fuzzy over
      title/description/keywords/module, enter runs, esc /
      repeat-toggle closes; cheatsheet and keybinds render
      from the registry — no hand-maintained action list
      remains.
- [ ] keybind parity: every pre-existing bind resolves to
      the same action as before the split, pinned by test
      against the old table.
- [x] manifest proof: prompt surface renders from
      `hub-prompt.manifest.json` through the hub renderer;
      watched file hot-reloads live with no restart;
      invalid edit keeps last good + error banner; state
      preserved by object id. model behaviors pinned by
      `ManifestTests` in ci; device check owed oz (edit /
      break / fix the manifest on the lenovo).
- [ ] daemon status sections are additive (flat fields
      intact); geometry/hotkey/audit regression checks
      pass.
- [ ] diff audit against the ownership map: no lane
      branch edited the other lane's files; every contract
      change carried both-side contract tests.

explicitly not phase 1: the casu-deck rename (phase 4),
the hub channel (phase 3), module two (phase 5),
migrating all player windows to manifests (one proof
surface, then surface-by-surface after), any plugin or
third-party manifest loading.

## combined control surface: centralization, on purpose

oz, dec 15 2026 ~16:59 cst: casu-deck will encompass
more over time -- possibly integrating a hypr-style
harness, a semantic screenshot engine on windows, all
tied into this project. "i know this is conceptually
centralizing a lot of things but the central point is an
executable. it's not a service background tasks depend
on, it's a foreground tool that has a background process
it depends on... a combined control surface is by
definition meant to be a place where you aggregate
several tools."

ratified as architecture, with the failure shape named:

- **one foreground executable is the aggregation point.**
  the wpf shell is what oz touches; the go daemon is its
  background process. background tasks elsewhere do not
  depend on casu-deck being up -- casu-mcp, pond, and
  the apis keep working with the deck closed. the deck
  aggregates presentation, sign-off, and local control;
  it is not a load-bearing service for the fleet.
- **centralization of surface, not of implementation.**
  modules stay separate codepaths behind the seams
  (ownership map): a screenshot module crashing must not
  take the player down, a hypr module is a registration +
  manifest + status section, not surgery on the shell.
  the registry/palette/router is the aggregation; module
  internals are not.
- **failure isolation is the price of aggregation.**
  module errors surface in-module (error surface, logs,
  audit), never as a dead shell; the daemon supervises
  module work with timeouts; a wedged module is
  restartable without restarting the deck. if a module
  cannot meet that, it stays an external tool the deck
  launches, not a tenant.
- **the router is the front door.** `ctrl+alt+win+/`
  opens the palette as general command router: every
  module's commands, fuzzy, one chord. as modules land,
  the router is how the aggregate stays navigable --
  keybinds per module do not scale, the registry does.

### super chords: researched, attempt + fallback

oz asked whether super+p is windows-predefined, and
named super+space as the perfect palette/router chord.
researched dec 15 2026: both are predefined --
**win+p is project/display mode**, **win+space is
input-language/layout switching** (win+shift+space
previous, win+ctrl+space prior input). ctrl+win+enter
(narrator) remains rejected outright.

oz, dec 15 2026 ~17:01 cst: he uses neither language
nor display switching, so both chords are usable, and
they are ordinary presets -- changeable in settings
like every other bind, overrides in ini, nothing
special-cased. first assignment was win+p palette /
win+space prompt. **superseded oz dec 15 2026 ~18:06
cst: no keyboard hook; win+space = command palette /
router, win+alt = prompt** (freeform dispatch element,
below). win+p returns to windows untouched.
**superseded again oz dec 15 2026 ~19:27 cst:
win+space does not work on oz's machine** (the shell
wins input-language switching), **so the palette/router
default is `ctrl+alt+win+/`**; win+alt prompt stands.
**superseded oz dec 16 2026 ~00:47 cst: prompt is
`double-alt`** -- "why is the freeform prompt win+alt
and that's it? can we do something like double tapping
alt... double tapping keys is a cool way of doing
things". double-tap is a general bind type, not a
prompt special case: spec `double-<key>` bare
(`double-alt`, `double-ctrl`, `double-f`) or with a
held set (`ctrl+double-f`), parseable anywhere a chord
is (settings rows, ini overrides, palette/cheat-sheet
display derive from the same registry). a tap is
down+up with no other key pressed in between (alt+f
chord use never counts) and the held set present;
second press within the window fires, on the press,
not the release. window is `[keys] double_tap_ms`
(env `LAPLAYA_DOUBLE_TAP_MS`, default 350, clamp
150-1000), editable in options beside the binds.
double-tap binds cannot RegisterHotKey, so they ride a
**passive** `WH_KEYBOARD_LL` hook: observe-only, every
event passed through untouched, nothing suppressed or
swallowed, injected events ignored, hook installed
only while a double-tap bind is resolved. that is a
different thing from the dec 15 declined hook, which
would have swallowed win+p/win+space before the shell.
conflicts are named, never silent: duplicate
double-tap specs keep the first and drop+name the
rest; a chord overlapping a double-tap (ctrl+f beside
ctrl+double-f) is kept with a "both will fire" note.
hook install failure is a named hotkey failure like
any registration refusal, visible in options/logs and
hub_diagnostics. saved `router-prompt=win+alt`
overrides keep their exact meaning.
built: `router-palette` (`ctrl+alt+win+/`) and
`router-prompt` (`double-alt`) default binds beside the
`ctrl+alt+win+c` palette bind. saved ini overrides keep
their exact meaning across default changes -- an
explicit `router-palette=win+p` stays win+p; settings
save drops overrides equal to the default, so a machine
that never rebound the palette picks up
`ctrl+alt+win+/` with no ini migration, and likewise
picks up double-alt. win+alt (override) is a modifier-only chord:
RegisterHotKey takes modifiers + one virtual key, so
the bind is held-set win + terminal VK_MENU, expanded
at registration to every press order (win-then-alt,
alt-then-left-win, alt-then-right-win) firing the same
action; the logical bind counts as registered if any
order took, partial refusal is logged, total refusal is
a named failure.

**keybind capture editor (oz dec 16 2026 ~01:29 cst:
"capture actual key presses rather than me having to
type in the things"; ~01:33 cst: click the bind to
capture, text displays not textareas).** settings bind
rows are text displays; clicking one listens: press a
chord, a modifier-only combo (win+alt), or double-tap
a key (double-alt, ctrl+double-f) and the spec lands
in the row. esc or click-outside cancels, backspace
clears the override. global hotkeys and the double-tap
hook are suspended while listening (capturing a bound
chord must not fire it) and re-register on finish.
ctrl+win+enter is rejected on the spot (narrator);
known windows chords capture with their note; exact
duplicates against other rows are named at capture
time and block save, chord/double-tap overlap warns
("both will fire"). the gesture state machine is pure
core (`KeyCaptureSession`), fed vk events by the
options window; captured specs round-trip through the
same parser the registry uses. ini overrides remain
the typed/manual path.

**responsive rule (oz dec 16 2026 ~01:33 cst,
screenshot: 343 button clipped in the visualizer top
row, burst/browser clipped bottom-right): all ui
flows properly -- nothing hidden outside the viewport
or covered.** button/chip rows wrap (WrapPanel),
headers use grid columns so right-side actions never
overlap left content, status text wraps, list items
trim inside the viewport (no horizontal scroll).
audited across visualizer/eq/library/search/options/
dialogue/view windows. superseded in mechanism
(oz dec 16 ~01:51 cst): windows carry minimum sizes
sized to content (visualizer 880x440, eq 780x520,
options/library/search/pond/palette/cheatsheet at
design size, prompt 560x320, dialogue/view 440 wide,
audit/logs 760 wide) and refuse to shrink below
them, so rows do not spill to the next line; wrap
remains only as extreme-dpi safety. RegisterHotKey may be refused by the
shell; refusal is surfaced by name (hotkey failures in
options/logs, known-combo note from
`Keybinds.KnownWindowsCombo`), never silent. a
low-level keyboard hook swallowing either chord before
the shell is explicitly declined (oz ~18:06 cst), not
merely non-default. proof is on oz's machine: tray
update, ctrl+alt+win+/ palette / double-alt prompt,
surfaces or named failures.

### prompt element + dispatch from the palette (planning)

oz, dec 15 2026 ~17:01 cst: the prompt is a freeform
element interface, and dispatching a prompt from the
palette is part of the plan. chord reassigned ~18:06
cst: double-alt since dec 16 2026 ~00:47 cst
(palette/router is ctrl+alt+win+/ since ~19:27 cst;
win+space did not work, win+alt was awkward).

built now: `hub.prompt` registry command + prompt
window (freeform multiline field, ctrl+enter
dispatches, esc closes, toggle semantics). interim
dispatch appends to `casu-deck-prompt-outbox.jsonl`
beside the ini and flashes -- honest queue, no fake
delivery claim.

dispatch lane, planned in order:

1. **palette freeform fallback**: palette query with
   no command match (or an explicit dispatch row)
   offers "dispatch as prompt: <query>" -- the router
   and the prompt become one surface with two chords.
   enter on that row dispatches the typed text verbatim.
2. **routed delivery**: daemon prompt verb takes the
   outbox entries and delivers to the agent lane
   (bidipoqo job / hub channel when phase 3 lands),
   with delivery state back in the audit window:
   queued -> dispatched -> answered, answer rendered
   as a view/dialogue. local dispatch is local control
   (never gated -- oz typing is oz acting); anything
   the agent then wants to do on the machine still
   gates as wire-origin, unchanged.
3. **element generalization**: done dec 15 2026 -- the
   prompt window is a manifest surface (field + dispatch
   coupling declared in `hub-prompt.manifest.json`), so
   prompt variants (target picker, model picker, context
   attachments) are manifest edits, not new windows.

### built: prompt dispatch -> 343-harness (oz go dec 16 2026 16:28 cst)

spec + contract: `docs/prompt-harness.md` (byte-identical
twin in specs repo). deck side built against the live api
route (`POST api.casuconsulto.click/harness/v1/chat/completions`,
caps 256KiB/4096-clamped/6-min/200-day, streaming 400):

- **dispatch**: ctrl+enter in the prompt window, stateless
  cold dispatch. bootstrap assembled deck-side fresh per
  dispatch from `agent.casuconsulto.click` (`WELCOME.md` +
  `packs/<pack>.md` + `state/current.md`, pack default
  medium); system = welcome + pack + current-state +
  framing (surface, stateless, text-only, grants/approval
  cards), user = prompt verbatim. stamps (generated-at,
  source-hash, sha256 per piece) in context, provenance,
  and log. bootstrap fetch failure =
  `bootstrap_unavailable`, never unbootstrapped dispatch.
- **auth/routing**: `[bouncer]` passcode-session bearer
  reuse, `[prompt] token` dedicated override;
  `routing_class=decision|chat|tool` (default decision) +
  `local_first=true` sent as `X-Prompt-*` headers, api
  forwards as `X-Harness-*`. `[prompt]` config table in
  ini.example; empty endpoint = outbox-only; invalid
  values = named config error, dispatch disabled, no
  silent fallback. timeout default 300s (local cold load).
- **ux**: states idle/sending (phase + elapsed)/answered/
  failed (error kind verbatim), cancel aborts + logs
  cancelled, prompt retained, reply panel titled
  `harness agent · <model>` (never tacitus) with
  provenance + copy-whole + carry-context toggle (default
  off, recorded). history jsonl
  `casu-deck-prompt-log.jsonl` alongside the outbox:
  ts/prompt/stamps/pack/tier/model/provider/reply-or-error/
  latency/usage/routing/carry/auth, `score: null` until
  scored. failure appends to outbox when
  `outbox_fallback` (default on), never auto-resend.
- **la.irc tab completion** (oz dec 16 ~16:28 cst, via
  la.irc chat): bash semantics every context (slash
  command/channel/nick/choice, plain-message nick) -- one
  candidate completes fully with glue, multiple extend to
  longest common prefix with popup staying, prefix ==
  typed shows popup only, zero does nothing;
  case-insensitive, candidate casing inserted.
  arrow/enter/click accept unchanged; tab no longer
  accepts/cycles.
- **error-log triage** (oz dec 16 16:38-16:40 cst):
  transient lifecycle guard (`TransientLifecycle`, core-
  tested): deactivated-dismiss never during closing
  (the 16:39 Close-inside-InternalClose throw) or the
  350ms opening grace, close idempotent, closing
  instance never reshown (toggle recreates fresh);
  prompt + palette + ansi viewer. TransientFocus: box
  must be loaded/visible before focus counts, keyboard
  focus on the element in its focus scope, focus state
  logged once per open (reopen-autofocus repro).
  pin button reserves layout space on prompt/palette
  instead of overlaying the `close (esc)` label.
  shell-state write tmp unique per pid+guid, tolerant
  retry, log-once on failure (update-overlap lock).
  daemon probe quiet: timeouts during daemon restart
  are expected, not user errors. stream 403
  (issues/trust instrumental, 01:04) noted only.

### future module seams: hypr harness, semantic screenshots

spec only, no build authorized by this section. both
fit the module contract (namespace, commands,
gateable declarations, status section, manifest
surface) and get their own lanes when built:

- **hypr module** (`hypr.*`): window/workspace control
  in the hyprland sense on windows -- tiling/focus/
  workspace verbs as registry commands, router-first,
  keybinds requested through hub conflict resolution
  like every module. seam: `wpf/Hypr/**`,
  `Core/Hypr/**`, daemon side only if it needs
  persistent state. it must not fork the shell's window
  management; it registers verbs the hub dispatches.
- **semantic screenshot module** (`shot.*`): capture +
  semantic annotation/ocr/element readout on windows,
  tied into dialogues/views (an agent asks, oz approves
  the capture scope on a card, result returns as a
  view). privacy is the design center: capture is
  gateable by kind (destructive-class sign-off for
  wire-origin), local capture is local control, images
  stay on the machine unless oz sends them, audit
  records every capture. seam: `wpf/Shot/**`,
  `Core/Shot/**`, daemon capture worker isolated so a
  hung capture cannot wedge playback.
- both land as phase 5-style second-module proofs when
  oz calls them; until then the seams above are the
  whole commitment, so parallel work can assume the
  namespaces without colliding with player/hub lanes.


### dashboard translation + module homes (oz dec 15 ~17:05 cst)

oz: casu-deck modules are homes for properties, and
the dashboard definitely translates. the web dashboard
(Your Muse Dash: days-sober, appointments, tasks,
battery) becomes a deck surface, and its pieces become
modules: **tasks** (waiting/needs-you, sign-off on
dispatch), **battery** (cads/pems eight dimensions,
graphs, noon prompt surface), **calendar** (today,
bus plans, appointment cards), and a **tech aggregator**
(deploy status, service health, git feed, audit
summary -- the operator readout). each is a module by
the standing contract: namespace, commands in the
registry/router, status section, manifest surface,
gateable declarations where wire-origin matters.

the deck dashboard is the customizable local dashboard
and the reference implementation for the web ui/ux:
layout is a manifest oz edits (hot reload, state by
object id), modules are tiles/panels he arranges, and
what proves good locally -- density, ordering, glance
hierarchy -- is what the web dashboard then mirrors.
local-first design proof, web follows, not the reverse.
privacy boundary unchanged: battery/recovery data is
local surface only, never in agent views or wire
payloads beyond the existing cads endpoint rules.

### llm-built modules, approval-gated installs

oz, dec 15 2026 ~17:05 cst: an llm integrated into
casu-deck builds its own new modules/pieces in place,
openui/a2ui style, with an approval gate on installs.

shape: the agent composes a module the same way it
composes a dialogue -- declarative manifest from the
catalog, function declarations bound to existing
registered actions or hub built-ins, no arbitrary code
(the safety section is unchanged and load-bearing
here). the composed module arrives as an install
proposal card: name, namespace, manifest preview
rendered inert, commands it would register, status
fields it would read, keybinds it requests. oz answers
yes / no / other; only yes installs. installed
llm-built modules are first-party-by-approval: same
validation, same caps, same audit, listed in options
with provenance (who proposed, when approved) and a
one-click uninstall that removes manifest +
registrations atomically. an llm module cannot grant
itself wire access, keybinds still resolve through hub
conflict rules, and its functions gate like everyone
else's. code-bearing modules remain compiled-in and
ours; llm-built pieces are manifest-tier until a human
promotes one into the repo. superseded in part dec 16
2026: code-bearing modules can also attach
programmatically -- written/compiled, pulled down,
launched -- under the manifest+hash approval shape in
"dec 16 rulings" below. the no-arbitrary-code rule above
still binds manifest-tier pieces; code modules are a
separate, explicitly approved tier, not a loophole in
the manifest dsl.


## dec 16 rulings: identity, module attach, wizards

oz, dec 16 2026 ~01:50-02:17 cst, in the local-agent
chat, relayed here at his explicit ask. provenance
matters in this section: identity and the wizard/
approval split are oz rulings; the module-attach shape
is tacitus's defended design, which oz has not overruled
and has not yet ratified; the wizard mechanics are
design direction built on oz's ruling. discussion/spec
first -- nothing here authorizes implementation until
oz rules go, rename included.

context: local-agent phase 2b live-proven dec 16
~00:49 cst (iphone passkey enrolled, phone-approved
grant, delete to trash, outside refused); 2b.1 built
same night (web push pwa, cooldown ladder, proposal
re-post, enroll re-prompt, terminal qr, page errors),
relay+approve deployed, agent v0.3.2-phase2b1 awaiting
oz install.

### identity: casu-deck is the service, la. is the namespace

- casu-deck is the project and the overall
  service/daemon. rename daemon and service to
  casu-deck; it is no longer just la.playa.
- `la.` is the module namespace prefix: `la.<module>`.
  la.playa is specifically the local-agent media player
  module -- `.playa` is not a generic suffix -- and the
  default ui interface that always starts when casu-deck
  starts. for now la.playa is the hub; eventually a hub
  interface gets built up and la.playa is just part of
  that (end state phrased by oz as a question).
- "local agent" means the general casu consulto agent,
  not just an ai agent.
- rename sequencing: one migration with aliases during
  transition -- binary, service name, config paths, mcp
  endpoint names, hub channel -- so chats' muscle memory
  (tool names, paths, endpoint urls) does not break all
  at once. old names keep working through the transition
  and are retired deliberately, not by drift. this pulls
  phase 4 (identity) forward in intent; it does not
  execute it. no rename implementation until oz rules go.

### programmatic module attach

oz: casu-deck must be able to attach new modules at
will, including wiring in new functionality that is
writing and compiling a new module, pulling it down,
and launching it.

tacitus's defended shape (not overruled, not ratified):

- **module manifest first.** name, version, entry point,
  declared capabilities -- tools, paths, network, ui
  surfaces, commands -- source/build provenance, and
  artifact hash. the manifest is the whole claim; what
  is not declared is not granted.
- **install is an approved act.** manifest+hash are shown
  canonically and oz approves like a grant (phone
  passkey works). the artifact must match the approved
  hash or it does not launch. a rebuild is a new hash is
  a new approval, unless a signer has been granted.
- **launch is supervised.** spawn, health-check, restart
  with backoff, kill on revoke. the module talks over
  the hub channel with its declared identity; undeclared
  capabilities are not granted and the deck enforces
  that, it does not trust the module to self-limit.
- **hot attach.** commands and ui manifest register at
  runtime; palette and hub pick them up without restart.
  detach is unregister + kill + audit, atomically enough
  that no dead command stays reachable.
- **local-agent is itself a module** -- the gated one.
  modules wanting filesystem writes ask local-agent;
  no module gets raw paths of its own. this is the same
  gate as phase 2 grants, reached through the deck
  instead of around it.

this supersedes the earlier "code-bearing modules remain
compiled-in" line for approved first-party modules. it
does not create a third-party plugin surface: attach is
an approved act by oz, per artifact, every time the
artifact changes.

### wizards in the ui-manifest dsl

oz, explicit: the declarative ui-manifest dsl carries
wizards and multistep input interactions -- not approval
rendering (next subsection). design direction:

- steps, fields, validation, and branching are data in
  the manifest. the deck holds partial state, resumable
  across interruption, with expiry on stale partials so
  a half-finished wizard does not live forever.
- submit happens once, as a structured payload, feeding
  gated proposals or bidipoqo jobs. the wizard collects;
  it does not execute.
- no secret fields, ever. a wizard never asks for a
  password, token, or key; secrets enter through their
  own secure flows or not at all.
- path fields are canonicalized against allow roots
  before they can mean anything downstream.
- branching is show-if plus repeat-over-list, not
  turing-complete. real logic round-trips through a
  bidipoqo job that returns a new manifest; the dsl
  stays data.
- first wizards: grant proposal builder, diagnose
  triage, extension builder -- the last authors a module
  manifest, install goes through approval (above), and
  the deck renders the result.

### approval rendering: the hard line

the signing surface stays fixed, dumb, and canonical:
the approve page renders scope from canonical bytes, and
what oz signs is what was shown. deck cards, wizards,
and notifications are declarative and custom -- they can
explain, collect, and deep-link to approve, but they are
never the thing signed in. a custom ui must never be
able to show one scope and sign another; that is why
the signing surface does not get the dsl.

### bidipoqo realtime wake

long-poll consumer chat/worker responding on spool
arrival plus re-arm is near-realtime: the spool is
durable, and the only latency gap is restart, until a
supervisor re-arms the consumer. paird heartbeat/ensure
ownership is still the open phase-2 question. the ssh
ping from pair programming is the same pattern smaller:
a dumb wake channel, payload in a durable place.
local-agent self-built extensions/uis can submit
bidipoqo jobs and ping tacitus through this -- wake is
cheap and dumb, state is durable, nothing important
rides the ping itself.

## approval policy + approvals queue (oz dec 16 2026 ~02:21 cst)

built same night. full contract: docs/mcp-dialogues.md
"approval policy + queue". shape:

- per-class policy, three kinds: `ask[:secs]` (queue
  entry, expiry denies), `veto:<secs>` (entry with visible
  countdown, silence auto-approves at lapse, no vetoes),
  `always` (no entry, executes, audited). config
  `[approval] policy.<cmd-or-class>=...`; exact command >
  most specific class > legacy `auto_approve` csv /
  `mode=auto` (playback only) > built-in default. classes
  are daemon-assigned (`hub.update`, `hub.lifecycle`,
  `player.transport`, ...), never agent-supplied; invalid
  values fail closed to ask. defaults: hub-update and
  hub-reload `veto:120` -- lifecycle is policy-governed,
  no longer exempt -- everything else asks, ask lifetime
  45s -> 180s now that approvals queue (caller-wait
  tradeoff documented in mcp-dialogues.md).
- audit/result honesty: veto lapse and always record
  `decision:"auto-approved"` with `answered_via:
  "veto-window"` / `"always"`, never a fake yes, including
  the final hub_update/hub_reload result. interacting
  (other-text focus/typing) pauses the timer with the
  paused state visible; hiding the queue does not. all
  veto timers run concurrently.
- approvals queue: dedicated hub window (meta's approvals
  idea), `ctrl+alt+win+s` + palette `hub.approvals` + tray
  count; canonical list with class/policy/countdown and a
  detail pane. new approvals land there with toast + tray
  count instead of a focus-stealing card; dialogues still
  pop cards, approval cards open manually from queue/audit.
- hard rule (oz explicit): approve/veto/other keybinds act
  only on an item visible on screen -- queue selection
  in viewport, its card visible, or its notification toast
  on screen (oz dec 17 14:08 cst; most recent visible toast
  wins, queue/card outrank toast). never a hidden queue
  head or off-viewport entry; no visible target is a
  no-op, never fall-through.
- universal approve keybind (oz dec 18 15:25 cst): the one
  `ctrl+alt+win+y/n/u` set routes ANY deck thing that
  needs a decision -- hub approvals, local-agent proposals
  (grant/update/exec/ssh/future proposal kinds), dialogues,
  card-bus cards (approval/dialogue pending entries),
  future kinds -- view-first, matrix in core
  `ApprovalsQueue.RouteKeybind` (kind x surface x key
  tests). approval at queue/card surface answers; toast-
  only approval first press opens the queue detail and
  answers nothing (toast lacks body/args), second press
  answers. proposal any surface opens queue + canonical
  bytes, then passkey signing (n = signed denial), never a
  plain answer; u opens its queue detail. dialogue/unknown
  kind y/n opens its card, never blind-answered; u opens
  the card with other focused. in-queue plain y/n signs a
  selected proposal the same way. queue tier stays
  badge-only until the queue is open -- keybinds never act
  on it hidden.
- prompt field fix (oz dec 16 ~02:24 cst, same build):
  double-alt prompt autofocuses with a real caret (focus
  after activation, keyboard focus, honest focus ring);
  manifest fields declare `minLines`/`maxLines` (prompt
  2 -> 8), renderer auto-grows top-aligned then scrolls,
  window height follows content; theme textbox template
  honors `VerticalContentAlignment` instead of hardcoding
  center, so no manifest/dialogue field inherits a giant
  center-aligned textarea.

## non-goals

- splitting into multiple apps/binaries. one install is
  the point; modules are codepaths, not products.
- a plugin system for third parties. modules are ours:
  compiled in, or attached programmatically through the
  dec 16 manifest+hash approval shape (first-party,
  per-artifact, oz-approved -- not a marketplace and not
  self-installing). ui manifests are first-party data
  (llm-built pieces become first-party only through the
  approval-gated install above), not a third-party
  plugin format, and carry no arbitrary code; code lives
  in approved module artifacts, never in the dsl. bb's
  plugin lesson is direction, not mechanism (see
  mcp-dialogues.md).
- moving server logic local. casu-mcp stays the server;
  the hub presents, gates, and audits.
- renaming anything outside the identity migration.
  the name is picked (casu-deck) and dec 16 oz ruled the
  daemon/service take it, with `la.` as module namespace
  and la.playa as default ui; the rename still happens
  once, whole, with aliases -- no half-renames in the
  meantime, and no implementation until oz rules go.

## open calls for oz

(hub name closed dec 14 ~15:08 cst: casu-deck.)

1. hub channel timing: phase 3 as written, or straight to
   hub channel when module two lands.
2. second module: pond view vs tasks sign-off vs other.
3. icon: la.playa touch icon stays hub-wide until a hub
   mark, or player-only with a neutral hub glyph.
4. manifest surface syntax: closed dec 15 2026 -- json,
   `casu-deck-manifest/v1`, `*.manifest.json`, prompt
   window as proof surface. next surface migration
   (cheatsheet vs options vs a dashboard tile) is oz's
   call.
5. identity migration go/no-go (dec 16): partially
   answered dec 16 ~15:16-15:19 cst -- modules approach
   yes (monorepo lanes, repo renames to casu-deck,
   sequencing in "naming"), execution timing remains
   oz's call; implementation waits on his go, alias
   retirement detail is part of that call.
6. module attach shape ratification (dec 16): manifest+
   hash approval, supervised launch, hot attach/detach,
   local-agent as gated module. tacitus's defended shape,
   not overruled, not ratified -- oz's call before any
   build.
7. paird heartbeat/ensure ownership for bidipoqo
   realtime re-arm (phase-2 question, still open).

### built: mcp-triggered update/reload in place (oz dec 15 2026 ~17:07 cst)

correction to the watcher invariant's scope: the watcher
never triggers lifecycle, but an explicit mcp command does.
`hub_update` / `hub_reload` tools (player endpoint, the
channel that exists) post `__hub {action, reason}`; the
daemon resolves lifecycle through approval policy
(default veto:120 since dec 16 2026; mode=auto alone
never ungates it), queues the approved action in
status (`hub_actions`), and the shell executes in place --
self-update to latest edge with rollback, or reload
(manifests/config/keybinds/daemon config) without restart
-- reporting `hub-action-done` so the daemon audits and
posts the result (action/detail, phase `applying` for a
staged update) casu-mcp waits on. oz never touches the
tray. full contract: docs/mcp-dialogues.md "hub lifecycle".
owed oz device check: tray update once to a build with
this in it, then agent-triggered hub_reload + hub_update
cards, yes, watch it happen in place.

## configuration: nothing hardcoded (oz dec 16 2026 ~16:11 cst)

ruling: "make sure that nothing is hardcoded in it and
everything uses config values just in case, again, someone
else wants to replicate this sort of pattern on their own
setup." built same day (sets 1-3 + prompt autofocus fix).

- one config layer owns every instance-specific literal:
  wpf `ConfigResolver` defaults + go `config` defaults
  (mirrored). author's hosts/repo appear only there, in
  `laplaya-remote.ini.example` (the full live key
  inventory), readme, and tests -- enforced by a grep test
  over go + wpf + ps1 with an explicit shrinkable allowlist
  (retired ps1 defaults are the only non-config entries).
- precedence everywhere: env > ini > documented default.
  invalid values fall back to the default and are logged
  (shell log + daemon log), never silently accepted.
- endpoints/identity: player api/web bases, `[hub]
  update_url` (present-but-empty disables updates entirely
  -- a replicator must never self-update into the author's
  build; ui + diagnostics say disabled honestly,
  `updates_enabled` in shell state), `[viz343] origin`
  (webview allowlist derives from its host), `[bouncer]
  base_url` (upload-token mint derives from its host, so
  setting base alone never mints at the default host),
  `[bouncer] user` nick fallback (empty = no fallback
  mention match; no baked nick anywhere).
- behavior knobs, defaults = historic values: `[approval]
  default_veto_secs`, `[bouncer]` notify coalesce / max
  messages / upload caps / reconnect cap / ansi font
  cap+floor, `[config]` api/stream timeouts, `[hub]`
  respawn ladder + balloon durations, `[state] volume`
  (daemon + bar), crossfade default unified go/wpf.
- dead keys removed/wired: `[ui] layout` and `x`/`y` gone
  (ps1-era / written-never-read; anchor is placement
  truth), `pipe_name` documented ps1-only (go daemon is
  tcp `control_port`), `[state] volume` wired both sides.
- prompt/palette autofocus (oz dec 16 ~16:16 cst, build
  77): caret visible but typing went nowhere. root cause:
  double-alt is a passive hook, so the process never got
  last input and windows' foreground lock denied
  `Activate()` (false return ignored); logical focus
  rendered, keystrokes went to the foreground app. shared
  `TransientFocus`: Show + Activate + verify `IsActive`,
  AttachThreadInput + SetForegroundWindow fallback,
  FocusManager/Keyboard.Focus + caret at end, verify
  `IsKeyboardFocused`, short retry ladder, log if still
  unfocused. click-outside deactivation only dismisses a
  window that actually held foreground. dispatch behavior
  unchanged.

## customizable bar buttons (oz dec 16 2026 22:53 cst)

oz: approvals queue button on the main bar; which buttons
are present customizable now; entire interface customizable
eventually.

- built: `[bar] buttons` csv of registry command ids
  (env `LAPLAYA_BAR_BUTTONS`), rendered in order with
  registry labels/tooltips, click dispatches the command.
  every registry command eligible; unknown ids ignored +
  logged; absent = defaults (approvals, find, lib, list,
  eq, options, hide); `none`/empty = no buttons. options
  window checklist: enabled bubble to top in bar order,
  drag grip reorders (no arrows; oz dec 16 23:36 cst),
  disabled faded + alphabetical below, toggle moves a row
  between sections (enable appends to bar order). ctrl+drag
  on the bar itself also reorders.
- approvals button is always visible when in the set;
  pending count overlays its label (`⚠ N`), replacing the
  badge-only-when-pending shape.
- direction (eventual, not built): full interface
  customization via manifest-described surfaces -- layout,
  panels, and controls as data over the command registry,
  hot-reloaded validate-then-swap like the prompt surface.
  bar buttons are the first surface whose contents became
  data; transport/info/volume clusters and window chrome
  follow the same pattern, never a second registry.

## shell watchdog + staging cleanup (oz dec 16 2026 23:40/23:43 cst)

oz: shell died, no tray icon, daemon alive (build 143
heartbeat froze, wpf log just stopped, crash dump in
temp); update staging dirs 120-143 all kept.

- start on login (oz 2026-12-17 13:35 cst, `[hub]
  start_on_login`, env `LAPLAYA_START_ON_LOGIN`, default
  true): HKCU `...\CurrentVersion\Run` value `casu-deck`
  = quoted installed exe path, reconciled on every shell
  start and live on the options toggle. updates swap files
  in the same install dir and relaunch, so reconcile both
  preserves the entry across updates and repairs a moved
  install; staged updater copies never register. legacy
  `laplaya-remote.lnk` startup shortcut removed on
  reconcile (no double launch). off removes the value.
- shell heartbeat `casu-deck-shell.json` every ~15s with
  `state=running|exiting` + `exe_path`. clean exit (tray
  quit, update handoff, kill verb) writes `exiting`
  synchronously. diagnostics stale threshold 60s.
- daemon shell watchdog (default on, `[hub]
  shell_watchdog`, env `LAPLAYA_SHELL_WATCHDOG`): armed
  only after seeing a fresh heartbeat since daemon boot;
  stale past `[hub] shell_watchdog_stale_secs` (75) =
  crashed/hung. pid identity verified by exe path before
  any kill (pid reuse never killed), hung shell killed
  (its single-instance mutex would swallow a relaunch),
  installed exe relaunched detached. crash-loop cap 3
  relaunches/10min, then stand down until a fresh
  heartbeat. sleep/wake check gap restarts the stale
  clock. `exiting` is never resurrected. status in
  `__diagnostics` `shell.watchdog`.
- native crash evidence: `SetUnhandledExceptionFilter`
  appends the fault code/address to the wpf log
  synchronously and writes `casu-deck-crash-<pid>-<ts>.dmp`
  beside the exe, then lets WER run. diagnostics lists
  crash dump names (newest first, never paths).
- staging sweep on shell startup: `%TEMP%\casu-deck-
  update-<build>` dirs deleted except newest `[hub]
  update_staging_keep` (0 default; rollback is the
  install `.bak` set, 1 keeps the last package). the
  staged updater cannot delete its own staging dir, so
  the relaunched shell owns the sweep; failed downloads
  clean their staging immediately (keep=0). crash dumps
  beside the exe keep the newest 3.
- toast durations (oz 2026-12-17 13:52 cst): deck-owned
  toast windows are configurable per kind -- `[hub]
  toast_secs` generic plus `toast_approval_secs`,
  `toast_proposal_secs`, `toast_irc_secs`,
  `toast_screenshot_secs`, `toast_info_secs`,
  `toast_error_secs` (all in options > all settings).
  0 = persistent (the default): the toast stays in the
  bottom-right stack until clicked or dismissed one by
  one, the rest moving up; per-kind -1 inherits
  `toast_secs`, >0 expires after that many seconds.
  legacy `balloon_clickable_secs`, when explicitly set
  and `toast_secs` absent, seeds the generic. max
  lifetime (oz 2026-12-25 23:50 cst): `[hub]
  toast_max_secs` bounds any/all toasts, persistent
  kinds included, so nothing hovers forever over a
  game; 0 = unlimited (the default, explicit value).
  the cap bounds the resolved duration -- hover pause
  is intentional and still freezes the countdown --
  aggregate dwelling never extends past it, and
  snapshot-restored remaining respects it. hover
  pauses a timed toast's countdown (remaining preserved).
  drag (oz dec 18 13:08 cst + correction): dragging a
  toast sideways dismisses that toast alone -- it follows
  the pointer and fades, release past the threshold
  (max of 90px / 25% width) slides it out settled
  dismissed, release short snaps it back; the stack is
  anchored and never drags, vertical/diagonal drags move
  nothing, and no drag routes as a click (core ToastDrag). stack cap `[hub] toast_stack_max`
  (8) evicts oldest unprotected first -- approval/
  proposal toasts are never evicted. one toast per
  approval card (escalation replaces arrival), cleared
  when the card resolves/expires/is answered. toast
  expiry is presentation only: daemon approval
  countdowns/veto timers are untouched; a toast on screen
  counts as its approval being visible for y/n/u (oz dec 17
  14:08 cst, most recent toast, hidden queue still
  no-op). plain info/error nudges are toast windows
  of their kind too, click dismisses. dwelling split
  (oz dec 17 14:36 cst): approval/proposal cards dwell
  individually and never inherit a generic `toast_secs`
  expiry (only an explicit per-kind duration expires
  one); irc message toasts aggregate into ONE dwelling
  toast -- latest message + notification count, click
  opens the latest conversation, expiry restarts per
  message when `toast_irc_secs` > 0. share-image toasts
  stay individual. opening irc (toggle, palette action,
  toast click, restore) clears the pending aggregate
  irc notification toast without firing its handler
  (oz dec 18 14:01 cst); share-image/approval toasts
  are untouched. irc passcode session preservation
  (same ruling): a 401 parks the session in memory and
  logs its reason but never deletes the ini
  `[bouncer] session`; hub reload / panel reopen
  retries the stored session before asking for the
  passcode again. only clock expiry clears it.

- basic sort options (oz dec 17 14:01 cst): one spec
  vocabulary for library / queue / playlist --
  `none|title|artist|album|duration|added|playcount`
  `:asc|desc`, stable, missing duration/added/album
  last either direction. `[player] sort_default`
  (env `LAPLAYA_SORT_DEFAULT`, options > all settings)
  seeds both selectors. library window sort combo +
  direction re-sorts the artist track list live and
  rides non-shuffle playlist/artist loads
  (`playlist-load` `sort` arg, daemon sorts system +
  api playlists). queue slideout sort combo +
  direction + "sort queue" sends daemon `queue-sort`,
  which reorders in place with the current track
  preserved (index follows the playing entry,
  duplicates safe, playback untouched). `added` is
  data.json `created_at` (present on part of the
  library today); `playcount` reads `play_count` when
  the payload carries it (absent = 0, title tiebreak).
### queue multi-select delete (oz dec 17 2026 14:05 cst)

queue list is extended-selection: shift-click range,
ctrl-click toggle. delete key, context menu ("remove N
selected"), and the remove button all issue one atomic
`queue-remove-many {indices}`. the currently playing
track is protected deck- and daemon-side (kept, status
says so); a paused current track is removable and the
index lands on the slid-in track without autoplaying.
selection survives filter edits and status rebuilds.
right-click inside a multi-selection keeps it;
right-click elsewhere selects just that row.


## remote config-set (oz dec 17 2026)

`hub_config_set(settings, reason?)`: approval-gated ini
writes through the hub action queue (class `hub.config`,
default veto:120). settings = 1-16 `{section,key,value}`;
secrets/auth/token keys refuse daemon-side, unknown or
secret registry keys refuse shell-side. restart-tier keys
restart the daemon once (result phase `applying`, verify
after); daemon-reload keys reload-config; live keys refresh
shell config. first use: `[hub] holder_enabled=true` +
`holder_process_split=true`.

## la.irc share image (oz dec 17 14:31 cst)

right-click any irc message: share image (copy png) /
(save png) / (upload, copy url). themed 1200px-wide png
card: nick in palette color (emphasis font), channel +
timestamp, wrapped body (irc codes stripped), la.irc
footer; deck panel/ink/accent + mono font from app
resources. upload reuses the screenshot indexer endpoint
+ token (source `irc-share`); unprovisioned/failed upload
still leaves the png on the clipboard for facebook paste.
core model `ShareImageCard`, renderer
`ShareImageRenderer`. hardchats web parity relayed.

slice export (oz dec 18 14:04 cst): right-click a
message -> slice image: start here (row highlights,
toast names next step); right-click another message ->
slice image to here (N msgs, copy/save/upload), either
direction, inclusive, cap 100 messages (truncation
named on card). chat-log card: channel + date range
header, time muted, nick palette-colored, wrapped body
hanging indent, system rows muted, codes stripped.
restart/clear in same menu; anchor clears after export.
core `ShareImageSlice` (range + model), renderer
`RenderSlice`, export routes shared with single card.

## passkey everywhere (oz dec 17 17:17 cst)

passkey is an alternative everywhere a passcode is
required; passcode stays as alternative on every surface.
deck: options auth (player api token) and la.irc login
(bouncer session) each gain a passkey button — server
challenge (`POST {base}/auth/passkey/options`), native
webauthn.dll assertion (uv required), assertion posted
to `POST {base}/auth/passkey`, same token/session minted
as passcode path. core `PasskeyLogin` refuses malformed
options (short challenge, bad rp_id, non-https origin)
before any ceremony. enrollment is web-side, passcode-
gated bootstrap (approve pwa / hardchats / web player);
deck asserts only. local-agent proposals already sign
with passkey (approve rp); casu-mcp phone/dashboard,
oauth consent, token-minter, bownser/hardchats, and
player api/web carry the same contract server-side.

audit addendum (dec 18 2026): the allow_credentials list
is now passed into the native ceremony (wpf + go) —
enrollment asks resident-key only as "preferred", so a
non-discoverable credential is offered only when named.
go clients gain the same alternative: driver verb
`auth-passkey`, tui auth screen tab = passkey (enter =
passcode); both mint the same player token, passcode
verbs unchanged.

## keybinds in the palette (oz dec 18 2026 13:06 cst)

keybind settings consolidate into the command palette:
every registered command is exposed there and bindable.
expand a command (keybind toggle or right-arrow) to see
one row per bind slug (aliases included, unbound-by-default
commands get a slug row), click a spec to capture actual
keys (chord / modifier-only / double-tap, esc cancels,
backspace clears), clear removes the override. exact
duplicates and ctrl+win+enter block with a named error,
chord/double-tap overlap warns. saves persist immediately
to ini `[keys]` (default-equal clears the override; legacy `[keybinds]` migrates on load)
and rebind live; global hotkeys suspend while capturing.
options keeps only a pointer button, the double-tap
window, and reset-all — the full row list is gone.


## future: taskbar replacement (note only, oz dec 18 2026; discussion captured dec 25 2026)

horizontal appbar mode (top/bottom full-width strip) is a step
toward casu-deck eventually replacing the windows taskbar:
appbar reservation on any edge, then start/launcher, running
windows, tray/clock surfaces as deck modules. spec only --
no build authorized beyond the appbar strip itself.

relationship to what exists (verified dec 25 2026): the
horizontal appbar strip is built (top/bottom full-width,
ABM reservation, bar buttons registry, tray icon + menu,
palette as launcher-shaped surface, module system for new
surfaces). taskbar replacement is therefore not a new app;
it is the strip growing the remaining taskbar jobs --
running-window buttons, start/launcher, tray/clock --
as modules, plus deciding what happens to the windows
taskbar itself (hide it, coexist beside it, or replace
the shell). that last choice is oz's and unmade.

easy / hard split below is tacitus framing, unratified
(oz has not ruled on any of it; captured for discussion,
not a plan):

easy (existing seams carry it):
- clock/date, status chips, now-playing, approvals badge:
  already bar/tray surfaces, move into the strip.
- launcher: palette + command registry already is one;
  a start button is a bar button opening it.
- pinned/favorite apps: bar buttons registry + ini,
  launch via process start; icons from exe extraction.
- appbar reservation on any edge: built for top/bottom;
  side strips exist as anchors.
- themes/skins over the whole strip: la.themes already
  reskins deck surfaces.

hard (new os surface, each its own project):
- running-window enumeration + buttons: EnumWindows /
  shell hook (RegisterShellHookWindow) for create/
  destroy/activate, grouping, thumbnails (dwm), flash
  state, virtual-desktop filtering. uwp/store windows
  and cloaked windows are the swamp.
- tray icons of other apps: the notification area is
  explorer-owned; a replacement cannot host other apps'
  tray icons without implementing the shell tray
  protocol (Shell_NotifyIcon sink) -- the known hard
  wall for every taskbar replacement.
- start menu proper: installed-app enumeration, search,
  recent/frequent, power/session actions. palette
  covers search; the rest is surface area.
- hiding/replacing explorer's taskbar: auto-hide +
  appbar coexistence is survivable; killing explorer or
  replacing the shell breaks tray, desktop icons,
  win+key chords, and update/recovery paths. recovery
  story (deck crashes, no taskbar, no tray) must be
  designed before any of it -- hub.restart + watchdog
  are pieces, not the whole answer.
- multi-monitor taskbars, per-monitor dpi, fullscreen
  suppression, peek/show-desktop, jump lists: each is
  small alone, together they are the long tail that
  makes a taskbar feel finished.

amendment (oz dec 25 2026): the windows taskbar is not
deleted, it is hidden and summoned as fallback; the deck
strip is the primary launcher / window surface. that
settles the explorer question above in the survivable
direction: explorer keeps running (tray protocol, desktop,
win chords, recovery), its bar auto-hides / is hidden by
the deck, and a summon path (edge hover, keybind, deck
crash watchdog) brings it back. deck crash therefore
degrades to the windows bar, not to no bar -- the recovery
story is the fallback itself, provided the summon path
does not depend on the deck being alive (watchdog in the
daemon/holder, which outlives shell swaps, or explorer
auto-hide reveal on edge hover, which needs no deck code
at all). which summon mechanism is unmade.

window-manager scope is open (oz dec 25 2026): how much
window management the deck takes on beyond buttons +
launcher is undecided. tractable end (tacitus framing):
running-window buttons, activate/minimize/close, alt-tab
replacement surface, snap-to-zone helpers via SetWindowPos,
per-app grouping, virtual-desktop awareness read-only.
tiling end: a real tiling wm (layout engine, focus
follows, resize/reflow of other apps' windows, rules per
app/class) fights dwm, uwp cloaking, elevated windows,
and every app that resizes itself; existing windows
tilers (komorebi, glazeWM, FancyZones) show it is
possible and also how much surface it is. middle path if
it ever goes there: zones/snap layouts owned by the deck
without continuous reflow. no scope ruling yet; the
buttons/launcher slices do not depend on it.

backlog shape if oz ever says go (tacitus framing):
slice 1 running-window buttons module beside the real
taskbar (coexist, no hiding); slice 2 launcher/start
surface; slice 3 clock/tray-of-ours consolidation;
only then the explorer question, with recovery first.
no build authorized by this note.

## transport layout (oz dec 18 2026 13:29 cst)

prev/play/next one line with play smaller than prev/next;
shuffle/repeat sit underneath the transport controls as
bare icons — no chip/circle chrome, minimal padding.
amended oz dec 18 13:40 cst: no checkmark on shuffle/
repeat — color indicates state. repeat-all is accent,
repeat-one is cyan (blue/green split legible under
protanomaly); repeat-one glyph + tooltip words remain.

## selection contrast (oz dec 18 2026 13:41 cst)

selected rows are fixed teal-blue (`Selection`
#155E75) with white ink, never the runtime accent —
palette selected row was white on light-yellow accent,
unreadable. applies to every list (palette, queue,
library, irc conversations/users, approvals, audit,
logs, cast/screenshot results), combo highlight,
tree selection, and text selection. ink/muted row
children swap to SelectionInk/SelectionMuted while
selected and restore on deselect; both contrast the
selection ground > 4.5.

## library multi-select (oz dec 18 2026 14:51 cst)

library track list is extended-selection like queue:
shift range / ctrl toggle, selection survives sort/filter
rebuilds by track id, right-click inside a multi-selection
keeps it. play / queue next / queue last / cast act on the
whole selection in display order as one atomic `track_ids`
block (queue-next never reverses; cast = selection playlist;
stream mode inserts the block and plays first, cast mode
casts the selection). del / "remove from queue" removes
selected tracks from the queue (`queue-remove-tracks`,
current playing occurrence protected) -- library tracks
themselves are never deleted from the library view.
button/menu labels count the selection. library filter
matches soundcloud slugs beside display names, fold-matched
(spaces/punct/symbols/diacritics ignored), so typing
`an-kal-x-bad` or `ankal` finds "A N . K A L × B A D"
(oz dec 18 14:58 cst); same fold in find/queue/playlist
filters and daemon search.

## library recheck (oz dec 18 2026)

newly ingested tracks appear without restart: palette
`player.library-refresh` ("recheck library"), ↻ button in the
library window, shell library cache stale after 10 mins
(force/stale fetch data.json network-first, disk cache only
as fallback stamped by mtime), daemon loads the disk cache
at startup then always syncs async (dec 18: cache_hours=24
+ stale=false previously meant no startup sync and the
periodic resync never armed -- 2218 cached vs 2355 api, new
tracks invisible) and auto-resyncs every
`[config] library_refresh_mins` (default 15, 0=off).
canonical artist ożmøs: ingest renames ozmos -> ożmøs
(888hgc -> hgc likewise), search folds diacritics so both
spellings match both ways, legacy `sys:artist:ozmos`
resolves to the canonical playlist. diagnostics/status
carry `library_synced_at` beside `library_tracks`.
