# the hub

casu-deck is a desktop hub, and the media player is one thing it
does. approval cards, arbitrary dialogues, agent-presented views,
an audit trail, irc, dictation, a pet, an overlay — none of that
is music, and none of it should inherit music-player assumptions
by accident. this document draws the boundary: what the hub owns,
what a module owns, and how the two talk.

the daemon gates mcp requests, the shell renders the surfaces
agents scaffold, and playback is one tenant among many. if you
are adding a surface, start with the module boundaries and the
command registry below. how modules swap live is
[hot-swap.md](hot-swap.md); how they ship is
[module-feed.md](module-feed.md); the approval and dialogue
contracts are [mcp-dialogues.md](mcp-dialogues.md).

## the shape

one binary pair (go daemon + wpf shell), one install, one
self-update channel. inside it, two layers:

- **the hub** owns everything general: windows, keybinds, command
  palette, tray, anchors/appbar/strip, audit, approvals, dialogues,
  agent views, options, logs, updates, identity/auth. it also owns
  rendering: layouts are declared in interface manifests (below) and
  the hub renderer realizes them.
- **modules** own one property each. the player is module one. a
  module registers surfaces, commands, and status with the hub; it
  does not own windows or keybinds directly. modules are loadable
  generations the shell swaps live (hot-swap.md), and manifest
  surfaces migrate one at a time, no big-bang rewrite.

the hub is the local presentation layer for casu-mcp. the server
side stays per-property endpoints
(mcp.casuconsulto.click/<property>); the hub is the other side of
the glass for all of them, on your machine, where sign-offs and
scaffolding land.

## naming and identity

the product is **casu-deck**. "hub" remains the architecture word
for the shell layer in code and docs. `la.` is the module
namespace prefix (`la.<module>`); la.playa is specifically the
media player module and the default interface that starts with
the deck, not a generic suffix. "local agent" means the general
casu consulto agent, not just an ai agent.

the rename from laplaya is executed for the shell and daemon:
`casu-deck.exe` is the launcher, `casu-deck-shell.exe` the shell,
`casu-daemon.exe` the daemon, with app user model id
`casuconsulto.casu-deck` and the circular glitch-pet mark as the
tray, exe, and window icon (`wpf/casu-deck.ico`). tray left click
toggles the bar; right click is the menu.

aliases carry the transition, and each retires explicitly, never
by drift:

- the edge zip ships `laplaya-wpf.exe` as a transition alias that
  forwards to the launcher, plus an identical `laplaya-wpf.zip`
  asset; `version.json` points at `casu-deck.zip`. dropping the
  alias from the zip is a later explicit step.
- config, token, and state paths keep their names
  (`laplaya-remote.ini` beside the exe, shell state, manifests) —
  preserved, not migrated.
- the internal single-instance mutex and intent pipe keep legacy
  names through the transition, so old and new builds can never
  run side by side.
- the daemon's legacy name is still matched, spawned, and stopped
  so pre-rename installs migrate on update; update apply retires
  the legacy file.
- not renamed: mcp endpoint and hub channel names, the install
  dir, and ini/cache state names.

compiled-in `la.*` modules are lanes within the casu-deck
monorepo, not subrepos or submodules: they share shell, theme,
command registry, and core, cross-module changes land atomically,
and there is one ci, one edge release, one update channel.
independent-lifecycle services stay their own repos and integrate
by contract, and attachable modules live in their own repos and
install by manifest and hash approval (below).

## module boundaries

### hub shell (wpf)

owns, exclusively:

- window management: anchors, appbar reservation, strip mode,
  alt-drag, pin/position/size persistence, toggle semantics (repeat
  keybind closes), close buttons, esc.
- global keybind registry: modules request binds, hub resolves
  conflicts, renders the cheat sheet from the same table that
  registers. narrator-class conflicts rejected centrally.
- command registry + command palette (next section): one registry,
  keybinds/palette/cheatsheet are views of it.
- the declarative ui renderer: interface manifests, object catalog,
  manifest watching + hot reload (below). modules declare; the hub
  renders.
- tray, start-menu identity, single-instance forwarding,
  self-update, options window shell, logs window, audit window.
- dialogue, view, and approval rendering from the declarative
  catalog (`laplaya-dialogue/v1`; a rename to
  `casu-hub-dialogue/v1` happens only with a compat alias). an
  agent cannot move your windows; you pin, place, and size them.
- theme/accent/material application. modules consume tokens, never
  hardcode palette.

### hub daemon (go)

owns, exclusively:

- local protocol listener, single-writer lock, boot identity, status
  composition (module sections namespaced under status, e.g.
  `status.player`, `status.hub`), config/ini, token custody, audit
  jsonl, approval gate, dialogue/view state, result posting.
- origin tagging and gating policy: wire-origin requests gate, local
  control never gates. policy is hub-level; modules declare which of
  their commands are gateable and their plain-language card
  summaries.
- command routing: a wire command names a module (`player.pause`,
  later `tasks.create`); hub routes, gates, audits, returns the
  decision. unknown module = refused + audited, never dropped
  silently.

### player module

everything music: decks, mixer, crossfade, eq, library sync, queue,
playlists, pond panel data, streaming, session targeting,
heartbeat/play-count. its surfaces (bar/strip content, queue
slideout, library, eq, search, pond) render inside hub windows. its
keybinds (transport, queue, library, search, pond, eq) are
registrations, not ownership. its status is a section, not the
document.

### visualizers + eq spectrum

the eq background shows where the frequencies are hitting, the
way FL Parametric EQ 2's background animation does, which makes
visual eq editing easier. it is the actual output, post-eq not
pre, so node drags show their effect as they happen. around it:
the 343 embed, oscilloscope, eq visualizer, spectrogram,
waveform, and a trackist-style mixer readout, each its own window
or fullscreen, or one panel in fullscreen.

- daemon analysis tap (`go/internal/audio/analysis.go`): mixer
  captures stereo pre-eq (summed decks x master) and post-eq (what
  oto plays) into a 16384-frame ring; the local-protocol `analysis`
  verb computes on request -- 4096-point hann fft, log bands
  20hz-20khz (peak per band, sine-referenced db, floor -90),
  trigger-stabilized stereo scope, waveform min/max peaks, rms/peak
  levels, plus mixer readout fields (deck gains, volume,
  eq/crossfade state). fft never runs in the audio callback; capture
  is four float writes a frame. local protocol only: mcp origin is
  refused, audio-derived data stays on the machine. poll ~30fps,
  early return, no status churn.
- eq window background: live post-eq spectrum silhouette + peak-hold
  trace behind the parametric curve, same log freq x mapping as the
  nodes, fast-attack smoothing so a drag reads instantly. toggle
  chip, default on, polls only while parametric + visible. display
  modes: silhouette, or heat -- FL Parametric EQ 2 style, x still
  log freq, column full height, amplitude is color (red most energy,
  blue least; inverse of visible light, apt for db quoted negative).

  mode chip on eq and visualizer, persisted `[ui] spectrum_mode`,
  shared. the poller builds fresh args per poll (a reused
  JsonObject trips the JsonNode single-parent rule) and throttles
  error logs.
- hover tooltips: label left, shortcut right-aligned, shortcut
  derived from the resolved registry binds (`ShortcutDisplay`, same
  join as the palette) -- bar transport/actions, visualizer mode
  chips, dialogue yes/no/other, audit refresh. rebind in settings
  updates them; nothing hardcoded.
- visualizer windows (`wpf/Player/VisualizerWindow`): spectrum (post
  bars + pre outline + peak hold), scope (stereo, triggered),
  spectrogram (scrolling bitmap), waveform (peaks), mixer (deck
  gains/volume/rms/peak, trackist-style), panel
  (spectrum/scope/spectrogram/waveform quadrants). each mode its own
  window via palette (`player.viz-*`), `ctrl+alt+win+v` opens the
  panel, mode chips switch in place, f11/double-click fullscreen on
  the window's monitor, esc exits/closes, repeat command toggles
  closed like every popup.

the 343 embed serves chrome-less from
`343.casuconsulto.click/embed.html`, and the visualizer's 343 mode
hosts it in-window via webview2 (the
one nuget package in the build; native loader rides the single-file
self-extract, runtime is the machine's evergreen one). options match
the web player and the embed contract: reactivity mode (list from
the embed's ready event, fallback pulse/spectrum/beat/calm/off),
sensitivity 0.05-2.5, autovj, mouse mode, glitch burst.

options ride the url on first load, later changes post `set` --
never a reload. audio: daemon post-eq log bands resampled to 128
linear analyser-style byte bins, posted ~30fps over a bridge script
that translates host messages into same-origin window postMessages
(the embed's origin check accepts its own origin) and forwards
ready/error events back.

navigation is gated to the embed origin; anything else opens in the
browser. persisted in ini `[viz343]`. fallback: missing webview2
runtime, navigation failure, or an embed error shows retry +
open-in-browser with the same options in the url. webview2 user data
lives in `<cache_dir>/webview2-343`.

## command palette + command registry

keybinds are cool, but they are not the only way in. if every
action is a registered command, the palette is just a searchable
view of the registry, and keybinds stop being the only thing to
memorize.

- **one command registry, hub-shell-owned.** every invokable action
  in the app is a registry entry: `id` (namespaced, e.g.
  `player.pause`, `hub.options`), `module`, `title`, `description`,
  `action`, `keywords`. no parallel action lists. if it can be done
  from the ui, it is in the registry or it does not ship.
- **keybinds, palette, and cheatsheet are views of the registry**,
  not three systems. the bind table maps a key spec to a command
  `id`; the cheatsheet renders registry entries joined with their
  binds; the palette renders all entries, bound or not, showing the
  bind when one exists. a command with no bind is still fully
  reachable; a bind pointing at a missing id is a startup error, not
  a dead key. duplicate `id` registration is likewise rejected
  loudly at startup.
- **the palette**: hub-owned window, `ctrl+alt+win+/` (the router
  default; `ctrl+alt+win+c` also bound), toggle semantics like
  every hub window (repeat closes, esc closes). fuzzy match over
  title, description, keywords, and module, plus search by
  keybind: exact chord, chord suffix (win+p), bare key
  token (p, /), and `unbound` rank the owning command first,
  separators interchangeable, overrides searched as fired;
  keyboard-first (type, arrows, enter runs, esc dismisses);
  recent/frequent commands float when the query is empty. running a
  command from the palette is local control: never gated, same as a
  keybind. gating is for wire-origin requests, unchanged.
- **options focus entry points true-toggle**: daemon status
  (ctrl+alt+win+p), fonts, and auth open options focused on their
  section; repeating the same entry closes, a different entry
  refocuses the live window in place -- never kill+recreate a
  visible options window (core OptionsToggle decides).
- **daemon status viewer**: the status lives in its own
  collapsed-by-default "daemon status" expander inside options >
  daemon /debug. the daemon-status entry point expands it and
  explicitly scrolls the outer options pane so the expander sits at
  the top after layout and again after the async status fetch
  populates.

  inside: filter, expand-all/collapse, copy (pretty json), and a
  raw-json toggle swapping the graphical tree (kind glyph {} / [] /
  quotes / # / check-cross as a non-color cue, key column,
  value/count column, containers expandable, large ones start
  collapsed) for the exact raw status text in a selectable read-only
  box.
- **registration files**: hub commands register in
  `wpf/Laplaya.Core/Hub/HubCommands.cs`, player commands in
  `wpf/Laplaya.Core/Player/PlayerCommands.cs`. a future module gets
  its own `<Module>Commands.cs` in its folder. the registry record
  and registration interface are shared contract (the lanes,
  below);
  the contents of each registration file are that lane's own
  business, so adding a player command never edits a hub file.
- manifest-declared functions feed this same registry (next
  section). the palette does not care whether a command was
  registered in code or declared in a manifest; the entry shape is
  identical.

## declarative ui dsl: interface manifests

layouts and rendering get their own dsl. interface manifests
declare objects, function definitions, visual structure, and
couplings — the visual basic sense of the thing: you declare the
form, its controls, its handlers, and what is wired to what, and
the runtime realizes it. layout iteration is rapid and cheap:
edit the manifest, see it, no rebuild, no restart.

### what a manifest declares

- **objects**: named instances from the hub object catalog (window,
  strip, list, button, slider, text, field, toggle,...), each with a
  stable `id` unique within the module, plus declarative properties
  (label, icon, size hints, visibility). ids are identity: state
  preservation and couplings key off them.
- **functions/actions**: declarations — name, title, description,
  keywords, parameter shape. a declaration is not an implementation:
  it binds by name to an action the module registered in code (or a
  hub built-in verb like `hub.toggle-window`). an unbound function
  is a validation error at load, never a dead button.
- **layout tree**: the visual structure — containers, nesting,
  ordering, spacing/anchor hints. the hub renderer owns actual
  geometry, theme tokens, focus order, and window behavior; the
  manifest says what sits inside what, not pixel truth.
- **bindings/couplings**: object property ↔ state or status field
  (`label <- player.track.title`), event → function
  (`on-click -> player.pause`), and visibility/enablement predicates
  from a small safe set (`visible-when status.player.playing`).
  couplings are named references, resolved and checked at load.

the model is the contract; the spelling is json, schema
`casu-deck-manifest/v1`, files `*.manifest.json` under
`wpf/manifests/`, shipped beside the exe and embedded as
last-good fallback. a sketch of the model:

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

- **the hub renderer realizes manifests.** window management,
  anchors, theming, keyboard, and the object catalog are hub-owned;
  a module-specific object type is a registration into the catalog
  under the same validation, not a private window class.
- **modules ship manifests, not windows — eventually.** the
  renderer is proven on the prompt surface, and player surfaces
  migrate one at a time; existing player windows keep working
  until their manifest replacement is verified. the end state: a
  module is a manifest plus registered actions plus a status
  section, and "new surface" means "new manifest section", not
  "new window class".
- **palette commands come from manifest functions.** a function
  declaration becomes a registry entry
  (`id`/`module`/`title`/`description`/`keywords` from the manifest,
  `action` resolved to the registered implementation). declaring a
  function is how a module gets palette + cheatsheet presence; there
  is no second list to keep in sync.
- **dialogue blocks are the same catalog, restricted.**
  `laplaya-dialogue/v1` blocks are a manifest fragment: objects +
  layout only, couplings limited to answer fields, no functions. one
  catalog, one renderer, two trust levels — first-party module
  manifests (full model) and agent-supplied dialogue fragments (the
  subset). an agent composing a dialogue and a module declaring a
  surface speak the same language; the agent's dialect just cannot
  wire anything up.

### safety: declarative data, no arbitrary code

- a manifest is data. no script, no expression language, no
  reflection, no arbitrary type instantiation, no file/network
  access from a manifest. predicates are the allowlisted set; verbs
  are hub built-ins or module-registered actions; object types and
  properties are the catalog's.
- a manifest cannot grant itself anything: keybinds it requests
  still go through hub conflict resolution, wire-origin invocation
  of its functions still goes through the approval gate, and
  local-only functions stay local. declaring a function makes it
  reachable from the palette (local, ungated) — it does not make it
  wire-callable; that remains a daemon-side declaration with a card
  summary.
- bounded by construction: manifest size, object count, tree depth,
  and coupling count all have caps; ids are namespaced to the
  module; validation is whole-manifest — one bad coupling rejects
  the load, it does not half-render.
- manifests are first-party only. this is not a plugin surface and
  not a third-party format; agent input only ever arrives as the
  restricted dialogue subset.

### hot reload: edit, see it, keep your place

- **manifest files are watched.** a change re-renders the affected
  surface live: no restart, no rebuild. writes are debounced
  (editors save in bursts); the new manifest validates whole before
  anything swaps.
- **invalid manifest keeps last good.** a failed load never blanks
  or half-renders a surface: the last valid manifest stays up, and
  the error lands on an error surface you can see — a non-modal
  banner on the affected window plus the logs window — naming file,
  object id, and what failed. fixing the file clears it on the next
  successful load. in-flight dialogues are never mutated by a
  reload.
- **state is preserved by object id.** focus, scroll, selection,
  text input, expanded/collapsed, and slider position live in a
  state map keyed by module + object id, surviving reloads. same id
  = same object, state carries; a renamed id is a new object and
  starts fresh — the renderer does not guess. layout-only edits do
  not re-register commands; when functions change, the registry
  updates atomically with the render, so the palette never offers a
  command the surface no longer declares (or misses one it just
  gained).
- shipped manifests are bundled with the app; an override directory
  (ini-configured, pointing at a checkout) takes precedence for
  iteration, and the app shows when an override is active — a stale
  override silently shadowing the shipped ui is the failure mode
  this exists to prevent. self-update replaces bundled manifests
  with the rest of the install.

### manifest proof surface

the prompt window is the proof surface: the smallest real one,
and the manifest model's smallest surface.

- **model + validation** (`wpf/Laplaya.Core/Hub/Manifest.cs`, pure,
  unit-tested): objects/functions/layout/couplings, catalog types
  stack/text/button/field/toggle/slider/separator/spacer,
  allowlisted properties per type, allowlisted state paths + boolean
  predicates, function actions bound to registered dispatch actions
  or hub built-ins (`close-surface`, `prompt-dispatch`). unknown
  keys reject -- no script, no extra surface. caps: 64kb, 128
  objects, depth 12, 64 functions, 256 couplings. duplicate ids,
  dangling couplings, unbound functions, reserved command-id
  collisions all reject whole.
- **renderer** (`wpf/Hub/ManifestRenderer.cs`): realizes the tree
  with theme tokens, wires onClick/onSubmit to declared functions,
  bind/visibleWhen/enabledWhen read host-supplied state. state
  (text, selection, scroll, focus, toggle, slider) captures/restores
  by module + object id across reloads; renamed id starts fresh.
- **hot reload** (`wpf/Services/Hub/ManifestService.cs`): resolution
  override dir (`[hub] manifest_dir` ini / `LAPLAYA_MANIFEST_DIR`,
  shown on the surface when active) -> `manifests/` beside the exe
  -> embedded last-good. watcher debounces editor bursts (300ms),
  reads with lock retries, validates whole, swaps atomically.
  invalid edit keeps last good rendered + non-modal error banner on
  the surface + logs; fixing the file clears it. a slot only reloads
  its own module/surface identity.
- **commands generated**: `hub.prompt` is declared in
  `hub-prompt.manifest.json` (`palette: true`) and generated into
  the registry; surface-local handlers declare `palette: false`
  (they need surface context). registry rebuilds whole on swap --
  palette/cheatsheet/settings read the live registry, so a function
  edit is a palette edit with no restart. code-registered commands
  are untouched by a swap.
- **watcher invariant**: a file-change trigger only re-renders the
  affected surface and swaps its generated commands. it never
  updates or reloads the mcp connector in place, never restarts the
  daemon, never mutates in-flight dialogues. hot reload is a
  presentation swap, not a service lifecycle event; no auto-update
  trigger hangs off manifest changes.
- proof: core contract tests (`ManifestTests`: parse + generated
  command, unknown key, unbound action, dangling coupling, unknown
  type/state path, duplicate/reserved ids, caps, last-good swap,
  foreign identity, state by id, registry regeneration) in ci, and
  the wpf and xaml compile clean. checking on hardware: tray
  update, double-alt prompt, edit the manifest (override dir or
  beside the exe) and watch the surface change with text
  preserved; break it and watch last good plus banner; fix it and
  watch it clear.

### future modules (shape only, not commitments)

each casu-mcp property can grow a local face the same way: tasks
(sign-off on dispatch, view of what's waiting), pond (ingest
progress view — already half here), discord (approval cards for
destructive verbs), bouncer (send sign-off), gigglebitch (render
progress). a module needs: a command namespace, gateable-command
declarations with card summaries, optional status section, and — for
any local surface — an interface manifest plus registered actions.
if it needs none of those, it stays server-only; the hub is not a
tax every property pays.

la.irc is the worked example. it is a slide-out, right-edge panel
by default with a pop-out toggle, on `ctrl+alt+win+i`, palette
`hub.irc`, and the tray item. it is a direct client of
api.casuconsulto.click/bownser with no daemon involvement: rest
/conversations /recent/history /users /send /join /part plus ws
envelopes with last_seq resume, resync refetch, and reconnect
backoff. the bouncer lives on the api host, never vercel kv, and
its deck-facing contract is bownser go/API.md.

auth v1 is the passcode session like hardchats: login panel when no
valid session, POST /auth, session token persisted ini [bouncer]
session (24h ttl, expiry returns to login; passcode never stored);
ini [bouncer] token and base_url overrides are reserved for the
future dedicated deck token. conversations (ui list + dms, unread
badges from mark_read markers), live messages with system rows
compact, history paging, users list, composer (enter sends,
shift+enter newline, slash rides the message path -- daemon owns f32
semantics), send_state pending rows reconciled by echo, mark_read on
view, scroll never yanked. hide keeps connection + unread alive.
the view is user-only in v1.

la.irc holds feature parity with the web interface
(~/workspace/hardchats is the reference; the bownser/web copy is
older):

| hardchats feature | la.irc |
|---|---|
| irc colors/formatting everywhere (parseIrc) | built: core parser port, palette from style.css, live/history/search/art/summary/pending/topic, per-segment linkify |
| ansi viewer popout (fit-to-width, floor, scroll) | built: summary link opens viewer window, black ground, copy plain; window matched to art size (core AnsiViewerSize, font cap 20 floor 8 scaling to widest line, 95% work-area cap, scroll past floor/height, sized once, manual resize not fought); multiple viewers coexist cascaded, click outside closes all except clicks in la.irc chat panel or another viewer, esc focused / × own, alt+drag moves |
| ansi inline rows instead of collapse | built: header toggle, ini [bouncer] ansi_inline persisted |
| uploads picker/drag-drop/paste, staged preview, describe opt-in, preserve-filename | built: attach button + drop on panel + ctrl+v files/image, staged row w/ image preview + remove, toggles persisted ini, caps img 10mb / audio+video 50mb / txt+json 5mb enforced at staging |
| upload-token flow | deck mints at api.casuconsulto.click/api/bouncer/upload-token with its passcode session bearer (same secret family, relay requireUi accepts bearer; unauthed 401 verified); ini [bouncer] upload_token_url override; dedicated-token bearer is not a ui session and mint 401s honestly |
| slash popup/autocomplete | built: registry ported from SLASH_COMMANDS; grammar-driven completion: per-command arg schema in core (channel/nick/choice/freeform/rest, required/optional), only syntactically-valid offers at caret (channels for channel args, current-channel users + dm nicks for nick args, mode choices), popup only mid-edit partial token or explicit tab, never complete token/valid line or on caret movement, did-you-mean for close invalid commands (/jion -> join), glue accept inserts selected placeholder for next required arg (typing replaces, tab completes), signature strip with active arg marked rides popup/tab, enter accepts only while popup open else sends, esc dismiss-until-change; plain-message nick completion tab-only |
| slash semantics + dimmed » echo, /me, /join, /msg dm, /part close-dm, control cmds, // literal, bare /topic local | built: core classifier ported from web submit handler; control envelope w/ rest slash fallback |
| archive scrollback lazy paging | built: near-top scroll auto-loads older (disarm/re-arm 240px like web), archive bar button/loading/beginning/unavailable, position preserved, one fetch in flight, duplicate-page chaining capped |
| search scope current/all, snippet mark, more, jump-to-context, back-to-live | built |
| mention tap, msg ctx menu (mention/message/copy), conv ctx (part/close, copy name), users dblclick dm | built |
| mark-read/unread, users/topic, join/part, reconnect/resume | already had |
| link rendering | built (linkify); web does not inline image previews in log, neither does deck |
| themes/appearance selector | planned: the deck has its own theme system; the hardchats theme catalogue is web-css, and porting it is its own project |
| web push notifications | not-applicable-desktop as-is; desktop analog built (configurable per channel, all/notify-only/patterns): per-conversation mode off/mentions/all/patterns, channel default mentions, dm default all, global channel/dm defaults + per-conversation override; patterns substring case-insensitive, `/.../` slash-wrapped regex (no mode flag/prefix; legacy `re:` migrates to `/.../` on load, multiline entries split one-per-line, dupes collapse), timeout-guarded, global + per-conversation lists, patterns mode includes mentions unless toggled off, match nick + code-stripped text; tray balloon toast channel/nick/snippet, click opens conversation, mention badge `@n` distinct from unread; suppression own/focused/history/reconnect-replay (hello seq watermark + message-age), art summary at most one toast, coalesce max 1 toast/10s/conversation with flushed count; persisted ini [bouncer] notify.json (one json value: ids/patterns need no ini escaping); ui header notify button (click cycles, right-click menu), conversation context notify submenu, pattern editor chip lists (one pattern at a time, type+enter adds, x removes per pattern, validation at add time, un-added typed text folded in on save) with test field + invalid-pattern surfacing; palette hub.irc-notify / hub.irc-notify-patterns |
| tacitus read-only view switch (f31) | planned: the user-only view stands; a view switch needs cross-user read wiring in state |
| audio waveform staged preview | planned: chip only; waveform decode is web-audio specific |
| logout button | planned: session expiry and the login panel cover it; explicit logout is small |

window behavior that rides along:

- prompt placeholder and caret baseline: text origin is
  border+padding+2px editor inset = (10,6), and placeholder hints
  sit at that same origin on every DarkTextBox surface (prompt,
  palette, irc composer, manifest and dialogue fields). hints are
  12px, single-line hints centered without top margin. a headless
  layout test measures GetRectFromCharacterIndex(0) against
  border+padding, empty and with a first typed char.
- prompt + palette are transient: click outside dismisses via
  Deactivated (dismissing click not eaten, esc unchanged, owned
  child windows keep them alive).
- always-on-top: NOT default -- only the click-outside-close
  transient surfaces (irc, prompt, palette) default Topmost; bar,
  ansi popout, approvals, dialogue cards, agent views, audit, logs,
  options, cheatsheet, search, library, pond, eq, visualizer,
  screenshots, cast open unpinned (core
  WindowTopmost.DefaultPinned). reason: topmost deck windows bury
  the windows passkey picker, ceremony looked frozen.

  per-window pin/pinned toggle button in chrome, persisted ini
  [windows] topmost.<key> still overrides, palette hub.pin /bindable
  pin-toggle toggles the active window. ghost snap preview + toasts
  are plumbing, always topmost, no toggle. visualizer fullscreen is
  topmost while fullscreen, restores pin after. bar default comes
  from [ui] always_on_top / options checkbox, now default off.
  webauthn ceremony drops Topmost on every deck window, runs off the
  ui thread, restores pins after.

la.irc panel keybinds: panel-local only (focused window), never
global hotkeys -- ctrl+tab/alt+1..9 belong to the focused app
elsewhere; palette hub.irc-next/prev/unread/part/join/search/notify
commands open the panel and act, cheatsheet context keys list the
binds. map: ctrl+tab next / ctrl+shift+tab prev in flattened render
order (wrap), alt+up/alt+down prev/next in that same displayed order
incl.

dms (correction, the earlier build -- the visited-stack model
bounced between two visited channels and never reached
unvisited/dms; visited stack survives as palette
irc-back/irc-forward only; collapsed-group members are skipped, not
displayed), alt+u next unread mentions-first, alt+1..9 jump,
ctrl+shift+w part channel (rejoin hint) /close dm, alt+j join input,
ctrl+f search, alt+c / ctrl+l composer, alt+n cycle notify, alt+a
ansi inline, ctrl+shift+u users list, alt+m mark read, alt+end
latest, pgup/pgdn history scroll from composer. esc layers: slash
popup > search/notify panel > hide panel; slash popup navigation
wins while open, composer editing keys untouched.

slash popup fix: real overlay Popup anchored above composer growing
up (in-flow popup grew the composer row and hid the input),
suggestions left-aligned full-width, hover selects, wheel scrolls
the list, selection (mouse or keyboard) scrolls into view and stays,
click accepts, esc dismiss-until-change unchanged.

la.irc grouping: conversation list renders the shared layout doc
(GET/PUT api.casuconsulto.click/bownser/state/layout, rev-checked
409/422, ws state fan-out + hello/resync state, passcode session
acts as the user for the write). pinned section on top partitioned by
type with a divider that is itself a drop-to-pin target (slim
drop-to-pin zone while dragging with nothing pinned); below it typed
rooms/dms blocks that never intermingle, each with flat
named/colored groups + the derived $rooms/$dms bucket in order.

drag the row grip to reorder entries/groups/buckets, pin/unpin
across the divider, drop an entry on a group header to add it, drag
a bucket header across the other type block to swap type_order;
cross-type drops snap back unwritten. drag the row text to select it
(grip drags, text selects, click switches, header click
collapses).

every drag outcome has a context-menu equivalent (pin/unpin, move to
group, new group, rename, recolor, delete, collapse, type order).
collapse is local view state (ini layout_collapsed.json), headers
roll up unread/mention badges, next-unread scans collapsed members
and expands on select. offline cache ini [bouncer] layout.json {rev,
doc, pending_doc}: edits apply optimistically, queue as one pending
doc, PUT on reconnect/drop (debounced, serialized); 409 = server
wins, pending dropped, plain status note plus refetch; 422 = log,
refetch, and adopt; a future doc version renders buckets-only and
never writes.

render contract-tested against copies of bownser
go/state/fixtures/layout/*.json (daemon repo is source of truth --
sync copies when they change). inline ansi wheel: plain wheel over
the inline art block bubbles to the message list (shift+wheel keeps
the block's horizontal scroll); audit:
search/slash/notify/composer/conv/users surfaces are genuinely
scrollable own lists, the ansi popout is its own window -- inline
ansi was the only embedded block eating wheel.

checking on hardware, in one install: grouping drag, pin, and
menu plus the first real layout write from the deck session; art
colors in summary, inline, and popout; the ansi-inline toggle and
the next burst; upload drag-drop, paste, and picker (link lands,
describe and preserve toggles); slash popup, /msg, and /np echo;
search, jump, and back-to-live; scroll-up lazy older to the
beginning marker; prompt caret and placeholder alignment plus
click-outside dismiss; and the pin toggle on irc and one other
window surviving restart.

state restore and friends:

- state restore: two versioned snapshots in cache_dir, daemon owns
  playback
  (queue/order/index/position/playing/volume/shuffle/repeat,
  force-flushed before update restart so "was playing" survives,
  resumes at position; stream seek limits apply), shell owns ui
  (open windows + geometry, queue filter, irc conversation +
  composer draft, prompt draft). `[hub] restore_state` default on,
  env wins. corrupt/future-schema/>7d-stale snapshot = logged clean
  start, never a brick.
- la.screenshots watches Pictures\Screenshots and
  Videos\Captures: debounce, sha256 dedupe, durable queue, upload,
  url toast plus clipboard with no clobber, search with
  thumbnails, pause and denylist, backfill. the box transcodes
  webp and describes, ocrs, and indexes async. the clipboard
  source toggle exists; the clipboard source itself is planned.
  token provisioning is ini paste-once into dpapi with scrub. see
  [la-screenshots.md](la-screenshots.md).
- themed scrollbars deck-wide via implicit styles (thin, accent
  hover/drag, no arrows, stock behavior; text-editor hosts opt out
  of the ScrollViewer template, bars still theme). la.playa bar pin
  button removed (appbar; `[ui] always_on_top` is its authority),
  transient windows keep pin buttons.
- tacitus-instance conversations never toast or count unread for you
  unless `[bouncer] notify.tacitus=true` (default false).

## casu-mcp relationship

- endpoints stay per-property and unchanged. the hub adds no new
  server surface; it consumes command channels.
- today the player api command channel carries dialogues and views
  because it was there. generalized: each property that wants a
  local face gets a command channel with the same envelope (origin
  tag, result posting, dialogue/view entry kinds). the envelope is
  the hub protocol; player api is its first carrier, not its home. a
  dedicated hub channel (`api.casuconsulto.click/hub`) is the clean
  end state so dialogues/views stop riding a music api — migration
  below, not a day-one move.
- tool naming: `player_ask` and `player_view` are accurate today
  and wrong eventually. the end state is `hub_ask` and `hub_view`
  on a hub endpoint, with the player tools kept as aliases through
  one deprecation cycle. agents compose from the catalog either
  way; the catalog id is the contract.
- approval policy generalizes from per-command csv to per-kind
  ask-first policy (synapseorch lesson): read /playback / write /
  destructive, per module overrides. `auto_approve` csv remains
  valid input.

## migration, no breakage

the migration ran in phases, each shippable alone, with player
behavior identical at every step: vocabulary first (hub, module,
surface, with no renames on disk, wire, or ini), then internal
seams (shell split from player surfaces, daemon split hub core
from player module, status sections additive), command namespaces
(wire commands gain an optional module prefix; bare player
commands keep working forever), identity (the naming section
above), and the second module as the proof that the boundary was
right. the hub channel — `api.casuconsulto.click/hub` carrying
dialogues, views, and approvals across properties, with
`hub_ask` and `hub_view` tools and the player tools as aliases —
is the remaining phase.

the invariants across every phase: local control never gates;
timeout is a denial, never silence; audit is append-only and
complete; your window placement is yours; declarative catalog
only, no agent code on the desktop; an invalid manifest never
blanks a surface (last good stays up); one-click self-update
keeps working.

## lanes: parallel player and hub work

player work does not wait for hub work, and hub work does not
wait for player work. that only holds if file ownership is
explicit before anyone starts, so here it is; the working copy is
[ownership.md](ownership.md). the rule under the table: a lane
edits its own files freely, and a change that needs the other
lane's files is by definition a shared-contract change and goes
through the contract path, however small it looks.

### file ownership map

| lane | owns |
|---|---|
| hub | `wpf/Hub/**` (palette + dialogue/audit/logs/options/cheatsheet/view windows, field controls), `wpf/Laplaya.Core/Hub/**` (incl. `HubCommands.cs`, registry, manifest model/renderer core), hub services (`wpf/Services/Hub/**`), go dialogue/lifecycle (`go/internal/daemon/{dialogue,lifecycle}.go` + tests) |
| player | `wpf/Player/**` (eq/library/search/pond windows), `wpf/Laplaya.Core/Player/**` (incl. `PlayerCommands.cs`), `wpf/Services/Player/**`, `wpf/MainWindow.Queue.cs` (queue slideout surface), go audio/eq/player/queue/stream (`go/internal/{audio,eq,player}/**`, `go/internal/daemon/{queue,stream}.go` + tests) |
| shared contract | `MainWindow*` dispatch (`wpf/MainWindow.xaml*`, `wpf/MainWindow.Dialogues.cs` — shell hosting + action dispatch; adding a player action is one dispatch case here, everything else player-lane), core `Keybinds`/`Protocol`/`Models` (`wpf/Laplaya.Core/{Keybinds,Protocol,Models}.cs`), remaining `wpf/Services/*.cs`, `wpf/App.xaml*`, `wpf/Themes/**`, `go/internal/daemon/daemon.go`, `docs/{local-protocol,mcp-dialogues,hub}.md`, csproj files + workflows (`**/*.csproj`, `.github/workflows/**`) |

- tests follow the code under test: a lane's tests live with its
  lane. the command registry record, the registration interface, and
  the manifest model are shared contract; `HubCommands.cs` /
  `PlayerCommands.cs` contents and each lane's manifests are
  lane-owned.
- anything not listed is shared contract by default until this map
  assigns it. assigning it is a one-line spec edit, not a hallway
  decision; until then, treat it as contract and use the contract
  path.
- **contract changes need both-side contract tests** in the same
  change: a test on each side of the seam (hub registration + player
  registration against the registry record; wpf core + go against a
  protocol fixture; manifest model + renderer against a fixture
  manifest). a contract change with tests on one side only is not
  done, however green that side is.

### worktree / branch discipline

- **separate worktrees per agent.** two agents never share a
  checkout; each lane works in its own worktree off current main. no
  editing in the other lane's worktree to "just fix" something —
  that is how parallel work turns into merge archaeology.
- branches name their lane: `player-*`, `hub-*`, and `contract-*`
  for shared-contract changes. a lane branch that touches the other
  lane's files has mis-scoped: stop, extract the contract part, land
  that first.
- **merge contract first.** sequence: small standalone contract
  change (both-side tests included) merges to main, then lanes
  rebase onto it, then lane branches merge. the first contract merge
  is the command registry record + registration interface;
  `HubCommands` and `PlayerCommands` then fill in parallel against
  it. the manifest model lands the same way before either lane
  writes manifests against it.
- main stays buildable at every merge; merges are small and
  frequent. a lane blocked on contract says so in its branch/spec
  note the same session, not at merge time.

### done criteria for the seams

the seams are done when all of these hold:

- hub/player folder + namespace split landed per the ownership
  map; player behavior identical (transport, queue, library, eq,
  search, pond smoke-checked); existing go + core test suites green.
- command registry exists; `HubCommands` + `PlayerCommands`
  register every existing action; duplicate-id and dangling-bind
  rejection tested.
- palette ships: `ctrl+alt+win+c`, fuzzy over
  title/description/keywords/module, enter runs, esc /repeat-toggle
  closes; cheatsheet and keybinds render from the registry — no
  hand-maintained action list remains.
- keybind parity: every pre-existing bind resolves to the same
  action as before the split, pinned by test against the old table.
- manifest proof: the prompt surface renders from
  `hub-prompt.manifest.json` through the hub renderer; the watched
  file hot-reloads live with no restart; an invalid edit keeps
  last good plus an error banner; state is preserved by object id.
  model behaviors are pinned by `ManifestTests` in ci.
- daemon status sections are additive (flat fields intact);
  geometry/hotkey/audit regression checks pass.
- diff audit against the ownership map: no lane branch edited
  the other lane's files; every contract change carried both-side
  contract tests.

explicitly outside the seams work: the hub channel, migrating all
player windows to manifests (one proof surface, then
surface-by-surface), and any plugin or third-party manifest
loading.

## combined control surface: centralization, on purpose

casu-deck encompasses more over time — possibly a hypr-style
harness, a semantic screenshot engine on windows, all tied into
this project. that centralizes a lot of things, but the central
point is an executable: not a service background tasks depend on,
a foreground tool with a background process it depends on. a
combined control surface is by definition a place where several
tools aggregate.

the architecture, with the failure shape named:

- **one foreground executable is the aggregation point.** the wpf
  shell is what you touch; the go daemon is its background
  process. background tasks elsewhere do not depend on casu-deck
  being up -- casu-mcp, pond, and the apis keep working with the
  deck closed. the deck aggregates presentation, sign-off, and local
  control; it is not a load-bearing service for the fleet.
- **centralization of surface, not of implementation.** modules stay
  separate codepaths behind the seams (ownership map): a screenshot
  module crashing must not take the player down, a hypr module is a
  registration + manifest + status section, not surgery on the
  shell. the registry/palette/router is the aggregation; module
  internals are not.
- **failure isolation is the price of aggregation.** module errors
  surface in-module (error surface, logs, audit), never as a dead
  shell; the daemon supervises module work with timeouts; a wedged
  module is restartable without restarting the deck. if a module
  cannot meet that, it stays an external tool the deck launches, not
  a tenant.
- **the router is the front door.** `ctrl+alt+win+/` opens the
  palette as general command router: every module's commands, fuzzy,
  one chord. as modules land, the router is how the aggregate stays
  navigable -- keybinds per module do not scale, the registry does.

### super chords, and double-tap binds

win+p is windows project/display mode and win+space is
input-language switching; the shell wins both, so neither is a
deck default, and no keyboard hook swallows them before the
shell. ctrl+win+enter is narrator and is rejected outright. the
palette and router default is `ctrl+alt+win+/`, and the freeform
prompt is `double-alt`.

double-tap is a general bind type, not a prompt special case:
spec `double-<key>`bare (`double-alt`, `double-ctrl`, `double-f`) or with a held set
(`ctrl+double-f`), parseable anywhere a chord is (settings rows, ini
overrides, palette/cheat-sheet display derive from the same
registry).

a tap is down+up with no other key pressed in between (alt+f chord
use never counts) and the held set present; second press within the
window fires, on the press, not the release. window is
`[keys] double_tap_ms` (env `LAPLAYA_DOUBLE_TAP_MS`, default 350,
clamp 150-1000), editable in options beside the binds. double-tap
binds cannot RegisterHotKey, so they ride a **passive**
`WH_KEYBOARD_LL` hook: observe-only, every event passed through
untouched, nothing suppressed or swallowed, injected events ignored,
hook installed only while a double-tap bind is resolved.

that is a different thing from the declined hook, which would have
swallowed win+p/win+space before the shell. conflicts are named,
never silent: duplicate double-tap specs keep the first and
drop+name the rest; a chord overlapping a double-tap (ctrl+f beside
ctrl+double-f) is kept with a "both will fire" note. hook install
failure is a named hotkey failure like any registration refusal,
visible in options/logs and hub_diagnostics.

`router-palette` (`ctrl+alt+win+/`) and `router-prompt`
(`double-alt`) are default binds beside the `ctrl+alt+win+c`
palette bind. saved ini overrides keep their exact meaning across
default changes — an explicit `router-palette=win+p` stays win+p,
and a saved `router-prompt=win+alt` stays win+alt. settings save
drops overrides equal to the default, so a machine that never
rebound the palette picks up `ctrl+alt+win+/` with no ini
migration, and likewise picks up double-alt.

win+alt (override) is a modifier-only chord: RegisterHotKey takes
modifiers + one virtual key, so the bind is held-set win + terminal
VK_MENU, expanded at registration to every press order
(win-then-alt, alt-then-left-win, alt-then-right-win) firing the
same action; the logical bind counts as registered if any order
took, partial refusal is logged, total refusal is a named failure.

**keybind capture editor.** settings bind rows are text displays,
not textareas;
clicking one listens: press a chord, a modifier-only combo
(win+alt), or double-tap a key (double-alt, ctrl+double-f) and the
spec lands in the row. esc or click-outside cancels, backspace
clears the override.

global hotkeys and the double-tap hook are suspended while listening
(capturing a bound chord must not fire it) and re-register on
finish. ctrl+win+enter is rejected on the spot (narrator); known
windows chords capture with their note; exact duplicates against
other rows are named at capture time and block save,
chord/double-tap overlap warns ("both will fire").

the gesture state machine is pure core (`KeyCaptureSession`), fed vk
events by the options window; captured specs round-trip through the
same parser the registry uses. ini overrides remain the typed/manual
path.

**responsive rule: all ui flows properly — nothing hidden outside
the viewport or covered.**
button/chip rows wrap (WrapPanel), headers use grid columns so
right-side actions never overlap left content, status text wraps,
list items trim inside the viewport (no horizontal scroll). audited
across visualizer/eq/library/search/options/dialogue/view windows.

the mechanism: windows carry minimum sizes sized to content
(visualizer 880x440, eq 780x520,
options/library/search/pond/palette/cheatsheet at design size,
prompt 560x320, dialogue/view 440 wide, audit/logs 760 wide) and
refuse to shrink below them, so rows do not spill to the next
line; wrap remains only as extreme-dpi safety. RegisterHotKey may
be refused by the shell; refusal is surfaced by name (hotkey
failures in options and logs, known-combo note from
`Keybinds.KnownWindowsCombo`), never silent. checking on
hardware: tray update, `ctrl+alt+win+/` palette, double-alt
prompt, surfaces or named failures.

### the prompt element, and dispatch from the palette

the prompt is a freeform element interface on double-alt:
`hub.prompt` registry command plus the prompt window (freeform
multiline field, ctrl+enter dispatches, esc closes, toggle
semantics). dispatch goes to 343-harness (below); with dispatch
disabled or failed, entries append to
`casu-deck-prompt-outbox.jsonl` beside the ini — a plain queue,
no fake delivery claim.

dispatch lane, planned in order:

1. **palette freeform fallback**: palette query with no command
   match (or an explicit dispatch row) offers "dispatch as prompt:
   <query>" -- the router and the prompt become one surface with two
   chords. enter on that row dispatches the typed text verbatim.
2. **routed delivery**: the daemon prompt verb takes outbox
   entries and delivers to the agent lane (bidipoqo job, or the
   hub channel when it lands), with delivery state back in the
   audit window: queued, dispatched, answered, the answer rendered
   as a view or dialogue. local dispatch is local control;
   anything the agent then wants to do on the machine still gates
   as wire-origin, unchanged.
3. **element generalization**: done. the prompt window is a
   manifest surface (field + dispatch coupling declared in
   `hub-prompt.manifest.json`), so prompt variants (target picker,
   model picker, context attachments) are manifest edits, not new
   windows.

### prompt dispatch -> 343-harness

the spec and contract are [prompt-harness.md](prompt-harness.md).
the deck side is built against the live api route (`POST
api.casuconsulto.click/harness/v1/chat/completions`, caps
256KiB/4096-clamped/6-min/200-day, streaming 400):

- **dispatch**: ctrl+enter in the prompt window, stateless cold
  dispatch. bootstrap assembled deck-side fresh per dispatch from
  `agent.casuconsulto.click` (`WELCOME.md` + `packs/<pack>.md` +
  `state/current.md`, pack default medium); system = welcome + pack
  + current-state + framing (surface, stateless, text-only,
  grants/approval cards), user = prompt verbatim. stamps
  (generated-at, source-hash, sha256 per piece) in context,
  background, and log. bootstrap fetch failure =
  `bootstrap_unavailable`, never unbootstrapped dispatch.
- **auth/routing**: the `[bouncer]` passcode-session bearer,
  `[prompt] token` dedicated override;
  `routing_class=decision|chat|tool` (default decision) +
  `local_first=true` sent as `X-Prompt-*` headers, api forwards as
  `X-Harness-*`. `[prompt]` config table in ini.example; empty
  endpoint = outbox-only; invalid values = named config error,
  dispatch disabled, no silent fallback. timeout default 300s (local
  cold load).
- **ux**: states idle/sending (phase + elapsed)/answered/failed
  (error kind verbatim), cancel aborts + logs cancelled, prompt
  retained, reply panel titled `harness agent · <model>` with
  background + copy-whole + carry-context toggle (default off,
  recorded). history jsonl `casu-deck-prompt-log.jsonl` alongside
  the outbox:
  ts/prompt/stamps/pack/tier/model/provider/reply-or-error/latency/usage/routing/carry/auth,
  `score: null` until scored. failure appends to outbox when
  `outbox_fallback` (default on), never auto-resend.
- **la.irc tab completion**: bash semantics every context (slash
  command/channel/nick/choice, plain-message nick) -- one candidate
  completes fully with glue, multiple extend to longest common
  prefix with popup staying, prefix == typed shows popup only, zero
  does nothing; case-insensitive, candidate casing inserted.
  arrow/enter/click accept unchanged; tab no longer accepts/cycles.
- **error-log triage**: transient lifecycle guard
  (`TransientLifecycle`, core-tested): deactivated-dismiss never
  during closing (the 16:39 Close-inside-InternalClose throw) or the
  350ms opening grace, close idempotent, closing instance never
  reshown (toggle recreates fresh); prompt + palette + ansi viewer.
  TransientFocus: box must be loaded/visible before focus counts,
  keyboard focus on the element in its focus scope, focus state
  logged once per open (reopen-autofocus repro). pin button reserves
  layout space on prompt/palette instead of overlaying the
  `close (esc)` label.

  shell-state write tmp is unique per pid and guid, with tolerant
  retry and log-once on failure (update-overlap lock). daemon
  probe timeouts during a daemon restart are expected, not user
  errors.

### future module seams: hypr harness, semantic screenshots

planned seams, not built. both fit the module contract
(namespace, commands, gateable declarations, status section,
manifest surface) and get their own lanes when built:

- **hypr module** (`hypr.*`): window/workspace control in the
  hyprland sense on windows -- tiling/focus/workspace verbs as
  registry commands, router-first, keybinds requested through hub
  conflict resolution like every module. seam: `wpf/Hypr/**`,
  `Core/Hypr/**`, daemon side only if it needs persistent state. it
  must not fork the shell's window management; it registers verbs
  the hub dispatches.
- **semantic screenshot module** (`shot.*`): capture + semantic
  annotation/ocr/element readout on windows, tied into
  dialogues/views. privacy is the design center: capture is gateable
  by kind (destructive-class sign-off for wire-origin), local
  capture is local control, images stay on the machine unless you
  send them, and audit records every capture. seam: `wpf/Shot/**`,
  `Core/Shot/**`, daemon capture worker isolated so a hung capture
  cannot wedge playback.
- until either is built, the seams above are the whole
  commitment, so parallel work can assume the namespaces without
  colliding with player and hub lanes.

### dashboard translation and module homes

casu-deck modules are homes for properties, and the dashboard
translates. the web dashboard (Your Muse Dash:
days-sober, appointments, tasks, battery) becomes a deck surface,
and its pieces become modules: **tasks** (waiting/needs-you,
sign-off on dispatch), **battery** (cads/pems eight dimensions,
graphs, noon prompt surface), **calendar** (today, bus plans,
appointment cards), and a **tech aggregator** (deploy status,
service health, git feed, audit summary -- the operator readout).
each is a module by the standing contract: namespace, commands in
the registry/router, status section, manifest surface, gateable
declarations where wire-origin matters.

the deck dashboard is the customizable local dashboard and the
reference implementation for the web ui and ux: layout is a
manifest you edit (hot reload, state by object id), modules are
tiles and panels you arrange, and what proves good locally —
density, ordering, glance hierarchy — is what the web dashboard
then mirrors. local-first design proof; web follows, not the
reverse. the privacy boundary is unchanged: battery and recovery
data is a local surface only, never in agent views or wire
payloads beyond the existing cads endpoint rules.

### llm-built modules, approval-gated installs

an llm integrated into casu-deck builds its own new modules/pieces
in place, openui/a2ui style, with an approval gate on installs.

shape: the agent composes a module the same way it composes a
dialogue -- declarative manifest from the catalog, function
declarations bound to existing registered actions or hub built-ins,
no arbitrary code (the safety section is unchanged and load-bearing
here). the composed module arrives as an install proposal card:
name, namespace, manifest preview rendered inert, commands it would
register, status fields it would read, keybinds it requests.

you answer yes / no / other; only yes installs. installed llm-built
modules are first-party-by-approval: same validation, same caps,
same audit, listed in options with background (who proposed, when
approved) and a one-click uninstall that removes manifest +
registrations atomically. an llm module cannot grant itself wire
access, keybinds still resolve through hub conflict rules, and its
functions gate like everyone else's.

llm-built pieces are manifest-tier until a human promotes one
into the repo. code-bearing modules attach programmatically —
written, compiled, pulled down, launched — under the manifest and
hash approval shape below. the no-arbitrary-code rule above still
binds manifest-tier pieces; code modules are a separate,
explicitly approved tier, not a loophole in the manifest dsl.

## identity, module attach, wizards

identity and the wizard/approval split are settled rules. the
module-attach shape below is a defended design, not yet settled;
the wizard mechanics are design direction built on the rules.

### identity: casu-deck is the service, la. is the namespace

- casu-deck is the project and the overall service and daemon. it
  is no longer just la.playa.
- `la.` is the module namespace prefix: `la.<module>`. la.playa is
  specifically the local-agent media player module -- `.playa` is
  not a generic suffix -- and the default ui interface that always
  starts when casu-deck starts. for now la.playa is the hub face;
  eventually a hub interface gets built up and la.playa is just
  part of that.
- "local agent" means the general casu consulto agent, not just an
  ai agent.
- rename sequencing: one migration with aliases during transition --
  binary, service name, config paths, mcp endpoint names, hub
  channel — so muscle memory (tool names, paths, endpoint urls)
  does not break all at once. old names keep working through the
  transition and are retired deliberately, not by drift.

### programmatic module attach

casu-deck must be able to attach new modules at will, including
wiring in new functionality that means writing and compiling a
new module, pulling it down, and launching it. the proposed
shape, not yet settled:

- **module manifest first.** name, version, entry point, declared
  capabilities -- tools, paths, network, ui surfaces, commands --
  source/build background, and artifact hash. the manifest is the
  whole claim; what is not declared is not granted.
- **install is an approved act.** manifest+hash are shown
  canonically and you approve like a grant (phone passkey works).
  the artifact must match the approved hash or it does not launch. a
  rebuild is a new hash is a new approval, unless a signer has been
  granted.
- **launch is supervised.** spawn, health-check, restart with
  backoff, kill on revoke. the module talks over the hub channel
  with its declared identity; undeclared capabilities are not
  granted and the deck enforces that, it does not trust the module
  to self-limit.
- **hot attach.** commands and ui manifest register at runtime;
  palette and hub pick them up without restart. detach is unregister
  + kill + audit, atomically enough that no dead command stays
  reachable.
- **local-agent is itself a module** -- the gated one. modules
  wanting filesystem writes ask local-agent; no module gets raw
  paths of its own. this is the same gate as phase 2 grants, reached
  through the deck instead of around it.

this does not create a third-party plugin surface: attach is an
approved act by you, per artifact, every time the artifact
changes.

### wizards in the ui-manifest dsl

the declarative ui-manifest dsl carries wizards and multistep
input interactions — not approval rendering, which is the next
subsection. the design direction:

- steps, fields, validation, and branching are data in the manifest.
  the deck holds partial state, resumable across interruption, with
  expiry on stale partials so a half-finished wizard does not live
  forever.
- submit happens once, as a structured payload, feeding gated
  proposals or bidipoqo jobs. the wizard collects; it does not
  execute.
- no secret fields, ever. a wizard never asks for a password, token,
  or key; secrets enter through their own secure flows or not at
  all.
- path fields are canonicalized against allow roots before they can
  mean anything downstream.
- branching is show-if plus repeat-over-list, not turing-complete.
  real logic round-trips through a bidipoqo job that returns a new
  manifest; the dsl stays data.
- first wizards: grant proposal builder, diagnose triage, extension
  builder -- the last authors a module manifest, install goes
  through approval (above), and the deck renders the result.

### approval rendering: the hard line

the signing surface stays fixed, dumb, and canonical: the approve
page renders scope from canonical bytes, and what you sign is what
was shown. deck cards, wizards, and notifications are declarative
and custom -- they can explain, collect, and deep-link to approve,
but they are never the thing signed in. a custom ui must never be
able to show one scope and sign another; that is why the signing
surface does not get the dsl.

### bidipoqo realtime wake

a long-poll consumer responding on spool arrival plus re-arm is
near-realtime: the spool is durable, and the only latency gap is
restart, until a supervisor re-arms the consumer. paird
heartbeat and ensure ownership is still an open question. the ssh
ping from pair programming is the same pattern smaller: a dumb
wake channel, payload in a durable place. local-agent self-built
extensions and uis can submit bidipoqo jobs and ping through
this — wake is cheap and dumb, state is durable, and nothing
important rides the ping itself.

## approval policy and the approvals queue

the full contract is in [mcp-dialogues.md](mcp-dialogues.md),
under approval policy and queue. the shape:

- per-class policy, three kinds: `ask[:secs]` (queue entry, expiry
  denies), `veto:<secs>` (entry with visible countdown, silence
  auto-approves at lapse, no vetoes), `always` (no entry, executes,
  audited). config `[approval] policy.<cmd-or-class>=...`; exact
  command > most specific class > legacy `auto_approve` csv /
  `mode=auto` (playback only) > built-in default.

  classes are daemon-assigned (`hub.update`, `hub.lifecycle`,
  `player.transport`,...), never agent-supplied; invalid values fail
  closed to ask. defaults: hub-update and hub-reload `veto:120` —
  lifecycle is policy-governed, not exempt — everything else asks,
  and the ask lifetime is 180s now that approvals queue (the
  caller-wait tradeoff is documented in mcp-dialogues.md).
- audit/result honesty: veto lapse and always record
  `decision:"auto-approved"` with `answered_via: "veto-window"` /
  `"always"`, never a fake yes, including the final
  hub_update/hub_reload result. interacting (other-text
  focus/typing) pauses the timer with the paused state visible;
  hiding the queue does not. all veto timers run concurrently.
- approvals queue: a dedicated hub window, `ctrl+alt+win+s` plus
  palette `hub.approvals` plus tray count; the canonical
  list with class/policy/countdown and a detail pane. new approvals
  land there with toast + tray count instead of a focus-stealing
  card; dialogues still pop cards, approval cards open manually from
  queue/audit.
- hard rule: approve/veto/other keybinds act only on an item visible
  on screen -- queue selection in viewport, its card visible, or its
  notification toast on screen (most recent visible toast wins,
  queue/card outrank toast). never a hidden queue head or
  off-viewport entry; no visible target is a no-op, never
  fall-through.
- universal approve keybind: the one `ctrl+alt+win+y/n/u` set routes
  ANY deck thing that needs a decision -- hub approvals, local-agent
  proposals (grant/update/exec/ssh/future proposal kinds),
  dialogues, card-bus cards (approval/dialogue pending entries),
  future kinds -- view-first, matrix in core
  `ApprovalsQueue.RouteKeybind` (kind x surface x key tests).
  approval at queue/card surface answers; toast-only approval first
  press opens the queue detail and answers nothing (toast lacks
  body/args), second press answers.

  proposal any surface opens queue + canonical bytes, then passkey
  signing (n = signed denial), never a plain answer; u opens its
  queue detail. dialogue/unknown kind y/n opens its card, never
  blind-answered; u opens the card with other focused. in-queue
  plain y/n signs a selected proposal the same way. queue tier stays
  badge-only until the queue is open -- keybinds never act on it
  hidden.
- the double-alt prompt autofocuses with a real caret (focus after
  activation, keyboard focus, a visible focus ring);
  manifest fields declare `minLines`/`maxLines` (prompt 2 -> 8),
  renderer auto-grows top-aligned then scrolls, window height
  follows content; theme textbox template honors
  `VerticalContentAlignment` instead of hardcoding center, so no
  manifest/dialogue field inherits a giant center-aligned textarea.

## non-goals

- splitting into multiple apps/binaries. one install is the point;
  modules are codepaths, not products.
- a plugin system for third parties. modules are ours: compiled in,
  or attached programmatically through the manifest+hash approval
  shape. ui manifests are first-party data (llm-built pieces become
  first-party only through the approval-gated install above), not a
  third-party plugin format, and carry no arbitrary code; code lives
  in approved module artifacts, never in the dsl. bb's plugin lesson
  is direction, not mechanism (see mcp-dialogues.md).
- moving server logic local. casu-mcp stays the server; the hub
  presents, gates, and audits.
- renaming anything outside the identity migration. the name is
  casu-deck, `la.` is the module namespace, and la.playa is the
  default ui. renames happen once, whole, with aliases — no
  half-renames.

## open questions

1. hub channel timing: as written, or straight to the hub channel
   when the next property module lands?
2. the next property module: pond view, tasks sign-off, or other?
3. the next manifest surface migration: cheatsheet, options, or a
   dashboard tile?
4. module attach shape: manifest and hash approval, supervised
   launch, hot attach and detach, local-agent as the gated module.
   proposed, not settled; it wants a decision before any build.
5. paird heartbeat and ensure ownership for bidipoqo realtime
   re-arm.

### mcp-triggered update/reload in place

correction to the watcher invariant's scope: the watcher never
triggers lifecycle, but an explicit mcp command does. `hub_update` /
`hub_reload` tools (player endpoint, the channel that exists) post
`__hub {action, reason}`; the daemon resolves lifecycle through
approval policy (mode=auto alone never ungates it), queues the
approved action in status (`hub_actions`), and the shell executes in
place -- self-update to latest edge with rollback, or reload
(manifests/config/keybinds/daemon config) without restart --
reporting `hub-action-done` so the daemon audits and posts the
result (action/detail, phase `applying` for a staged update)
casu-mcp waits on. you never touch the tray.

the full contract is in [mcp-dialogues.md](mcp-dialogues.md),
under hub lifecycle. checking on hardware: a tray update, then
agent-triggered hub_reload and hub_update cards, answered yes,
landing in place.

## configuration: nothing hardcoded

nothing is hardcoded: everything instance-specific uses config
values, so someone else can replicate this pattern on their own
setup.

- one config layer owns every instance-specific literal: wpf
  `ConfigResolver` defaults + go `config` defaults (mirrored).
  author's hosts/repo appear only there, in
  `laplaya-remote.ini.example` (the full live key inventory),
  readme, and tests -- enforced by a grep test over go + wpf + ps1
  with an explicit shrinkable allowlist (retired ps1 defaults are
  the only non-config entries).
- precedence everywhere: env > ini > documented default. invalid
  values fall back to the default and are logged (shell log + daemon
  log), never silently accepted.
- endpoints/identity: player api/web bases, `[hub] update_url`
  (present-but-empty disables updates entirely — a replicator must
  never self-update into the author's build; ui and diagnostics say
  disabled plainly, `updates_enabled` in shell state),
  `[viz343] origin` (webview allowlist derives from its host),
  `[bouncer] base_url` (upload-token mint derives from its host, so
  setting base alone never mints at the default host),
  `[bouncer] user` nick fallback (empty = no fallback mention match;
  no baked nick anywhere).
- behavior knobs, defaults = historic values:
  `[approval] default_veto_secs`, `[bouncer]` notify coalesce / max
  messages / upload caps / reconnect cap / ansi font cap+floor,
  `[config]` api/stream timeouts, `[hub]` respawn ladder + balloon
  durations, `[state] volume` (daemon + bar), crossfade default
  unified go/wpf.
- dead keys removed/wired: `[ui] layout` and `x`/`y` gone (ps1-era /
  written-never-read; anchor is placement truth), `pipe_name`
  documented ps1-only (go daemon is tcp `control_port`),
  `[state] volume` wired both sides.
- prompt/palette autofocus: caret visible but typing went nowhere.
  root cause: double-alt is a passive hook, so the process never got
  last input and windows' foreground lock denied `Activate()` (false
  return ignored); logical focus rendered, keystrokes went to the
  foreground app. shared `TransientFocus`: Show + Activate + verify
  `IsActive`, AttachThreadInput + SetForegroundWindow fallback,
  FocusManager/Keyboard.Focus + caret at end, verify
  `IsKeyboardFocused`, short retry ladder, log if still unfocused.
  click-outside deactivation only dismisses a window that actually
  held foreground. dispatch behavior unchanged.

## customizable bar buttons

which buttons are on the main bar is customizable now; the entire
interface customizable eventually is the direction.

- `[bar] buttons` is a csv of registry command ids (env
  `LAPLAYA_BAR_BUTTONS`), rendered in order with registry
  labels/tooltips, click dispatches the command. every registry
  command eligible; unknown ids ignored + logged; absent = defaults
  (approvals, find, lib, list, eq, options, hide); `none`/empty = no
  buttons. options window checklist: enabled bubble to top in bar
  order, drag grip reorders (no arrows), disabled faded +
  alphabetical below, toggle moves a row between sections (enable
  appends to bar order). ctrl+drag on the bar itself also reorders.
- approvals button is always visible when in the set; pending count
  overlays its label (`⚠ N`), replacing the badge-only-when-pending
  shape.
- the buttons are allocator cells in the actions zone
  (surfaces slice 2): ctrl+drag reorders buttons, segments,
  and chips in one gesture; segment/chip order persists in
  `[bar] segment_order` (csv of surface ids, absent ids keep
  their slots), buttons keep `[bar] buttons`. a bar too
  narrow for every cell collapses lowest-priority cells
  through their steps into an overflow affordance that names
  what is hidden; approvals is pinned and collapses last.
  shell segments (grip/station/transport, now-playing,
  downloads, status, volume) and module appbar-segments
  declare through the same registry -- see
  [hot-swap.md](hot-swap.md) declared surfaces.

## shell watchdog and staging cleanup

a shell that dies silently — no tray icon, daemon alive — and
update staging dirs that accumulate forever are the failure
shapes here.

- start on login (`[hub] start_on_login`, env
  `LAPLAYA_START_ON_LOGIN`, default true): HKCU
  `...\CurrentVersion\Run` value `casu-deck` = quoted installed exe
  path, reconciled on every shell start and live on the options
  toggle. updates swap files in the same install dir and relaunch,
  so reconcile both preserves the entry across updates and repairs a
  moved install; staged updater copies never register. legacy
  `laplaya-remote.lnk` startup shortcut removed on reconcile (no
  double launch). off removes the value.
- shell heartbeat `casu-deck-shell.json` every ~15s with
  `state=running|exiting` + `exe_path`. clean exit (tray quit,
  update handoff, kill verb) writes `exiting` synchronously.
  diagnostics stale threshold 60s.
- daemon shell watchdog (default on, `[hub] shell_watchdog`, env
  `LAPLAYA_SHELL_WATCHDOG`): armed only after seeing a fresh
  heartbeat since daemon boot; stale past
  `[hub] shell_watchdog_stale_secs` (75) = crashed/hung. pid
  identity verified by exe path before any kill (pid reuse never
  killed), hung shell killed (its single-instance mutex would
  swallow a relaunch), installed exe relaunched detached. crash-loop
  cap 3 relaunches/10min, then stand down until a fresh heartbeat.
  sleep/wake check gap restarts the stale clock. `exiting` is never
  resurrected. status in `__diagnostics`  `shell.watchdog`.
- native crash evidence: `SetUnhandledExceptionFilter` appends the
  fault code/address to the wpf log synchronously, appends a fatal
  `shell.native-crash` entry to the la.logia spool (ingested by the
  daemon on next boot, surfaced by the crash banner), and writes
  `casu-deck-crash-<pid>-<ts>.dmp` beside the exe, then lets WER
  run. diagnostics lists crash dump names (newest first, never
  paths).
- staging sweep on shell startup: `%TEMP%\casu-deck-update-<build>`
  dirs deleted except newest `[hub] update_staging_keep` (0 default;
  rollback is the install `.bak` set, 1 keeps the last package). the
  staged updater cannot delete its own staging dir, so the
  relaunched shell owns the sweep; failed downloads clean their
  staging immediately (keep=0). crash dumps beside the exe keep the
  newest 3.
- toast durations: deck-owned toast windows are configurable per
  kind -- `[hub] toast_secs` generic plus `toast_approval_secs`,
  `toast_proposal_secs`, `toast_irc_secs`, `toast_screenshot_secs`,
  `toast_info_secs`, `toast_error_secs` (all in options > all
  settings). 0 = persistent (the default): the toast stays in the
  bottom-right stack until clicked or dismissed one by one, the rest
  moving up; per-kind -1 inherits `toast_secs`, >0 expires after
  that many seconds. legacy `balloon_clickable_secs`, when
  explicitly set and `toast_secs` absent, seeds the generic.

  max lifetime: `[hub] toast_max_secs` bounds any/all toasts,
  persistent kinds included, so nothing hovers forever over a game;
  0 = unlimited (the default, explicit value). the cap bounds the
  resolved duration -- hover pause is intentional and still freezes
  the countdown -- aggregate dwelling never extends past it, and
  snapshot-restored remaining respects it.

  hover pauses a timed toast's countdown (remaining preserved).
  drag: dragging a toast sideways dismisses that toast alone -- it
  follows the pointer and fades, release past the threshold (max of
  90px / 25% width) slides it out settled dismissed, release short
  snaps it back; the stack is anchored and never drags,
  vertical/diagonal drags move nothing, and no drag routes as a
  click (core ToastDrag).

  stack cap `[hub] toast_stack_max` (8) evicts oldest unprotected
  first -- approval/proposal toasts are never evicted. one toast per
  approval card (escalation replaces arrival), cleared when the card
  resolves/expires/is answered. toast expiry is presentation only:
  daemon approval countdowns/veto timers are untouched; a toast on
  screen counts as its approval being visible for y/n/u.

  plain info/error nudges are toast windows of their kind too, click
  dismisses. dwelling split: approval/proposal cards dwell
  individually and never inherit a generic `toast_secs` expiry (only
  an explicit per-kind duration expires one); irc message toasts
  aggregate into ONE dwelling toast -- latest message + notification
  count, click opens the latest conversation, expiry restarts per
  message when `toast_irc_secs` > 0.

  share-image toasts stay individual. opening irc (toggle, palette
  action, toast click, restore) clears the pending aggregate irc
  notification toast without firing its handler;
  share-image/approval toasts are untouched. irc passcode session
  preservation (same rule): a 401 parks the session in memory and
  logs its reason but never deletes the ini `[bouncer] session`; hub
  reload / panel reopen retries the stored session before asking for
  the passcode again. only clock expiry clears it.

- basic sort options: one spec vocabulary for library / queue /
  playlist -- `none|title|artist|album|duration|added|playcount`
  `:asc|desc`, stable, missing duration/added/album last either
  direction. `[player] sort_default` (env `LAPLAYA_SORT_DEFAULT`,
  options > all settings) seeds both selectors. library window sort
  combo + direction re-sorts the artist track list live and rides
  non-shuffle playlist/artist loads (`playlist-load`  `sort` arg,
  daemon sorts system + api playlists).

  queue slideout sort combo + direction + "sort queue" sends daemon
  `queue-sort`, which reorders in place with the current track
  preserved (index follows the playing entry, duplicates safe,
  playback untouched). `added` is data.json `created_at` (present on
  part of the library today); `playcount` reads `play_count` when
  the payload carries it (absent = 0, title tiebreak).
### queue multi-select delete

queue list is extended-selection: shift-click range, ctrl-click
toggle. delete key, context menu ("remove N selected"), and the
remove button all issue one atomic `queue-remove-many {indices}`.
the currently playing track is protected deck- and daemon-side
(kept, status says so); a paused current track is removable and the
index lands on the slid-in track without autoplaying. selection
survives filter edits and status rebuilds. right-click inside a
multi-selection keeps it; right-click elsewhere selects just that
row.

## remote config-set

`hub_config_set(settings, reason?)`: approval-gated ini writes
through the hub action queue (class `hub.config`, default veto:120).
settings = 1-16 `{section,key,value}`; secrets/auth/token keys
refuse daemon-side, unknown or secret registry keys refuse
shell-side. restart-tier keys restart the daemon once (result phase
`applying`, verify after); daemon-reload keys reload-config; live
keys refresh shell config. first use: `[hub] holder_enabled=true` +
`holder_process_split=true`.

## la.irc share image

right-click any irc message: share image (copy png) / (save png) /
(upload, copy url). themed 1200px-wide png card: nick in palette
color (emphasis font), channel + timestamp, wrapped body (irc codes
stripped), la.irc footer; deck panel/ink/accent + mono font from app
resources. upload reuses the screenshot indexer endpoint + token
(source `irc-share`); unprovisioned/failed upload still leaves the
png on the clipboard for facebook paste. core model
`ShareImageCard`, renderer `ShareImageRenderer`. hardchats web
parity relayed.

slice export: right-click a message -> slice image: start here (row
highlights, toast names next step); right-click another message ->
slice image to here (N msgs, copy/save/upload), either direction,
inclusive, cap 100 messages (truncation named on card). chat-log
card: channel + date range header, time muted, nick palette-colored,
wrapped body hanging indent, system rows muted, codes stripped.
restart/clear in same menu; anchor clears after export. core
`ShareImageSlice` (range + model), renderer `RenderSlice`, export
routes shared with single card.

## passkey everywhere

passkey is an alternative everywhere a passcode is required;
passcode stays as alternative on every surface. deck: options auth
(player api token) and la.irc login (bouncer session) each gain a
passkey button — server challenge
(`POST {base}/auth/passkey/options`), native webauthn.dll assertion
(uv required), assertion posted to `POST {base}/auth/passkey`, same
token/session minted as passcode path.

core `PasskeyLogin` refuses malformed options (short challenge, bad
rp_id, non-https origin) before any ceremony. enrollment is
web-side, passcode-gated bootstrap (approve pwa / hardchats / web
player); deck asserts only. local-agent proposals already sign with
passkey (approve rp); casu-mcp phone/dashboard, oauth consent,
token-minter, bownser/hardchats, and player api/web carry the same
contract server-side.

audit addendum: the allow_credentials list is now passed into the
native ceremony (wpf + go) — enrollment asks resident-key only as
"preferred", so a non-discoverable credential is offered only when
named. go clients gain the same alternative: driver verb
`auth-passkey`, tui auth screen tab = passkey (enter = passcode);
both mint the same player token, passcode verbs unchanged.

## keybinds in the palette

keybind settings consolidate into the command palette: every
registered command is exposed there and bindable. expand a command
(keybind toggle or right-arrow) to see one row per bind slug
(aliases included, unbound-by-default commands get a slug row),
click a spec to capture actual keys (chord / modifier-only /
double-tap, esc cancels, backspace clears), clear removes the
override.

exact duplicates and ctrl+win+enter block with a named error,
chord/double-tap overlap warns. saves persist immediately to ini
`[keys]` (default-equal clears the override; legacy `[keybinds]`
migrates on load) and rebind live; global hotkeys suspend while
capturing. options keeps only a pointer button, the double-tap
window, and reset-all — the full row list is gone.

## future: taskbar replacement

horizontal appbar mode (top/bottom full-width strip) is a step
toward casu-deck eventually replacing the windows taskbar: appbar
reservation on any edge, then start/launcher, running windows,
tray/clock surfaces as deck modules. spec only -- no build
authorized beyond the appbar strip itself.

relationship to what exists: the horizontal appbar strip is built
(top/bottom full-width, ABM reservation, bar buttons registry, tray
icon + menu, palette as launcher-shaped surface, module system for
new surfaces). taskbar replacement is therefore not a new app; it is
the strip growing the remaining taskbar jobs -- running-window
buttons, start/launcher, tray/clock -- as modules, plus deciding
what happens to the windows taskbar itself (hide it, coexist beside
it, or replace the shell). that last choice is yours and unmade.

easy / hard split below is a proposal, not settled (captured for
discussion, not a plan):

easy (existing seams carry it):
- clock/date, status chips, now-playing, approvals badge: already
  bar/tray surfaces, move into the strip.
- launcher: palette + command registry already is one; a start
  button is a bar button opening it.
- pinned/favorite apps: bar buttons registry + ini, launch via
  process start; icons from exe extraction.
- appbar reservation on any edge: built for top/bottom; side strips
  exist as anchors.
- themes/skins over the whole strip: la.themes already reskins deck
  surfaces.

hard (new os surface, each its own project):
- running-window enumeration + buttons: EnumWindows /shell hook
  (RegisterShellHookWindow) for create/destroy/activate, grouping,
  thumbnails (dwm), flash state, virtual-desktop filtering.
  uwp/store windows and cloaked windows are the swamp.
- tray icons of other apps: the notification area is explorer-owned;
  a replacement cannot host other apps' tray icons without
  implementing the shell tray protocol (Shell_NotifyIcon sink) --
  the known hard wall for every taskbar replacement.
- start menu proper: installed-app enumeration, search,
  recent/frequent, power/session actions. palette covers search; the
  rest is surface area.
- hiding/replacing explorer's taskbar: auto-hide + appbar
  coexistence is survivable; killing explorer or replacing the shell
  breaks tray, desktop icons, win+key chords, and update/recovery
  paths. recovery story (deck crashes, no taskbar, no tray) must be
  designed before any of it -- hub.restart + watchdog are pieces,
  not the whole answer.
- multi-monitor taskbars, per-monitor dpi, fullscreen suppression,
  peek/show-desktop, jump lists: each is small alone, together they
  are the long tail that makes a taskbar feel finished.

amendment: the windows taskbar is not deleted, it is hidden and
summoned as fallback; the deck strip is the primary launcher /
window surface. that settles the explorer question above in the
survivable direction: explorer keeps running (tray protocol,
desktop, win chords, recovery), its bar auto-hides / is hidden by
the deck, and a summon path (edge hover, keybind, deck crash
watchdog) brings it back.

deck crash therefore degrades to the windows bar, not to no bar --
the recovery story is the fallback itself, provided the summon path
does not depend on the deck being alive (watchdog in the
daemon/holder, which outlives shell swaps, or explorer auto-hide
reveal on edge hover, which needs no deck code at all). which summon
mechanism is unmade.

window-manager scope is open: how much window management the deck
takes on beyond buttons + launcher is undecided. tractable end:
running-window buttons, activate/minimize/close, alt-tab replacement
surface, snap-to-zone helpers via SetWindowPos, per-app grouping,
virtual-desktop awareness read-only. tiling end: a real tiling wm
(layout engine, focus follows, resize/reflow of other apps' windows,
rules per app/class) fights dwm, uwp cloaking, elevated windows, and
every app that resizes itself; existing windows tilers (komorebi,
glazeWM, FancyZones) show it is possible and also how much surface
it is. middle path if it ever goes there: zones/snap layouts owned
by the deck without continuous reflow. no scope rule yet; the
buttons/launcher slices do not depend on it.

backlog shape if you ever say go: slice 1 running-window buttons
module beside the real taskbar (coexist, no hiding); slice 2
launcher/start surface; slice 3 clock/tray-of-ours consolidation;
only then the explorer question, with recovery first. no build
authorized by this note.

## transport layout

prev/play/next one line with play smaller than prev/next;
shuffle/repeat sit underneath the transport controls as bare icons —
no chip/circle chrome, minimal padding. no checkmark on shuffle or repeat; color indicates state, with
the glyph and tooltip words beside it. repeat-all is accent,
repeat-one is cyan (blue/green split legible under protanomaly);
repeat-one glyph + tooltip words remain.

## selection contrast

selected rows are fixed teal-blue (`Selection` #155E75) with white
ink, never the runtime accent, because a selected row on a light
accent is unreadable. this applies to every list (palette,
queue, library, irc conversations/users, approvals, audit, logs,
cast/screenshot results), combo highlight, tree selection, and text
selection. ink/muted row children swap to
SelectionInk/SelectionMuted while selected and restore on deselect;
both contrast the selection ground > 4.5.

## library multi-select

library track list is extended-selection like queue: shift range /
ctrl toggle, selection survives sort/filter rebuilds by track id,
right-click inside a multi-selection keeps it. play / queue next /
queue last / cast act on the whole selection in display order as one
atomic `track_ids` block (queue-next never reverses; cast =
selection playlist; stream mode inserts the block and plays first,
cast mode casts the selection).

del / "remove from queue" removes selected tracks from the queue
(`queue-remove-tracks`, current playing occurrence protected) --
library tracks themselves are never deleted from the library view.
button/menu labels count the selection. library filter matches
soundcloud slugs beside display names, fold-matched
(spaces/punct/symbols/diacritics ignored), so typing `an-kal-x-bad`
or `ankal` finds "A N. K A L × B A D"; same fold in
find/queue/playlist filters and daemon search.

## library recheck

newly ingested tracks appear without restart: palette
`player.library-refresh` ("recheck library"), ↻ button in the
library window, shell library cache stale after 10 mins (force/stale
fetch data.json network-first, disk cache only as fallback stamped
by mtime), daemon loads the disk cache at startup then always syncs
async, and auto-resyncs every
`[config] library_refresh_mins` (default 15, 0=off). canonical
artist ożmøs: ingest renames ozmos -> ożmøs (888hgc -> hgc
likewise), search folds diacritics so both spellings match both
ways, legacy `sys:artist:ozmos` resolves to the canonical playlist.
diagnostics/status carry `library_synced_at` beside
`library_tracks`.
