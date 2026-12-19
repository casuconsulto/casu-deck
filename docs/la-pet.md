# la.pet — desktop tacitus pet

status: slice 1 built 2026-12-19. oz 2026-12-19 ~13:42
cst (via dashboard chat): desktop version of the web
tacitus pet implementing all the same things the web
version does. full web parity is the target; this spec
sequences it.

web source of truth: `themes/pet.js` (2741 lines),
`themes/PET.md`, `themes/PET-BATTERY.md`,
`themes/COMPONENTS.md`, `themes/selector/components.mjs`
(settings schema), `themes/tests/test_pet.mjs` +
`components.test.mjs` (52 tests). inventory verified
against code 2026-12-19, not just docs; drift notes at
the end.

## model

- la.pet is a compiled-in `la.*` monorepo lane (oz
  ruling dec 16: modules compiled-in, not subrepos).
  core logic `wpf/Laplaya.Core/Pet/`, shell
  `wpf/Pet/` + `wpf/MainWindow.Pet.cs`, commands
  `pet.toggle` / `pet.settings` / `pet.poke` in the
  one command registry (palette, cheat sheet, bar
  button eligibility, bindable keybind rows all derive
  from that; no default chord shipped, rebindable in
  palette/options like every command).
- pure web logic is ported, not reimplemented from
  memory: battery normalize/behaviour, the 38-entry
  behaviour registry (generated from pet.js lines
  794-847 at port time to avoid transcription drift),
  sampling, palettes (exact ramps), settings
  normalize/migration, motion springs, emission rate.
  shell owns windows, timers, http, rendering.
- the pet is the sentient glyph smudge (tacitus), not
  the plushie. home = a docked spot on the desktop
  (drag to move, persisted `[pet] pos_x/pos_y`);
  out-of-cage = free-floating over the work area.

## overlay window (desktop specifics)

- transparent, borderless, `ShowActivated=false`,
  `ShowInTaskbar=false`, `Focusable=false`: never
  steals focus, never appears in alt-tab/taskbar.
- click-through everywhere except the pet body: the
  window is exactly the pet bounding box, per-pixel
  alpha passes clicks through transparent corners, a
  near-invisible body ellipse is the hit area. click
  on body = poke (click ladder); drag body = move
  home. glyphs alone would be too sparse a hit target,
  hence the ellipse.
- always-on-top: **explicit new exception** to oz's
  dec 18 rule (topmost not default except
  irc/prompt/palette/click-outside/cast), by oz's
  dec 19 request for a desktop pet. named in
  `WindowTopmost.DefaultPinned("pet")` with the reason.
  it must never cover the passkey ceremony: the
  ceremony topmost-drop (`UiThread.DropTopmostAsync`,
  build 255) enumerates `Application.Current.Windows`
  and clears `Topmost` on every topmost deck window,
  restoring after. verified by reading the code; the
  pet window is an ordinary shown `Window`, so it is
  included with zero registration. wpf test pins the
  overlay defaults + enumeration membership.
- multi-monitor + dpi: movement bounds = work area of
  the monitor containing the pet centre
  (`Screen.AllScreens` working areas, converted to
  dips); cursor read in physical px, converted by the
  window dpi scale. wander/follow/chase clamp inside
  that work area (taskbar excluded), the desktop
  equivalent of the web viewport clamp.
- fullscreen apps: `[pet] hide_on_fullscreen`
  (default true) steps aside when the foreground
  window covers its whole monitor and is not a deck
  window (same probe shape as approvals
  respect-fullscreen), restores when it ends. probe
  failure = not fullscreen (show, never silently
  swallow the pet).
- home position persists; size `[pet] size_px`
  (64-400, default 150), float size scales by
  `float_size` % while out.

## settings model + sync story

- web persistence (verified): cookie
  `casu-components` on `.casuconsulto.click` =
  `{v:1, settings:{pet:{...}}}`, localStorage mirror
  `casu-components-settings` read only if the cookie
  key is absent. **no server endpoint exists** for
  settings (components.json is a get-only manifest).
  clicks/scars/eggs are per-origin localStorage, not
  synced even across subdomains.
- desktop persistence: ini `[pet]` section, same keys
  in snake_case, same defaults, same ranges, same
  legacy migrations (`zoom_chase`, `probability`,
  `always`). options in app: the `pet` group in the
  all-settings expandable pane (registry-driven,
  searchable), every key live-applied through
  `MainWindow.RefreshFromConfig` ->
  `RefreshPetFromConfig`. ini-only would be unfinished
  (oz dec 16); nothing here is ini-only except written
  state (clicks/scars/pos), which is excluded from the
  options registry with reasons.
- sync verdict: **same keys/defaults/ranges, named
  gap.** no shared store exists to sync through.
  routes if oz wants real sync later, in preference
  order: (1) a small settings endpoint storing the
  `{v:1,settings:{pet}}` shape, web + desktop both
  read/write; (2) manual export/import of that json;
  (3) embedded webview cookie read (fragile, last).
  clicks/scars progression would need its own field in
  any of those; today progression is per-surface.
- action probability editor: web has a nested
  expandable pane, 38 sliders 0-300%, reset-all, only
  changed values persist. slice 1 ships the same data
  model (`action_weights` id=pct csv in options,
  0 disables, 100 pruned, unknown ids dropped) with a
  text row; the slider editor pane is slice 2. honest
  stopgap, named here so it does not fossilize.

## battery (privacy + behaviour)

- same public route as web:
  `https://api.casuconsulto.click/cads/latest.json`
  (`[pet] battery_url`), unauthenticated, opt-out
  `[pet] battery=false`. poll `[pet] battery_poll_mins`
  default 5 (web: mount + every 5 min visible).
  fetch off the ui thread, 10s timeout, failure keeps
  previous params (neutral if never loaded), never
  blocks ui, never fakes. pems freeform text is not
  wired, same as web.
- `batteryBehavior(vector, ages)` ported 1:1:
  deterministic, merge rule latest-per-dimension
  (server-side in latest.json; client
  `EffectiveState` ported + tested for hosts that feed
  partials), staleness desaturation
  (`exp(-ageH/40)` floor 0.15), fed-vs-numb pairs,
  depression caps energy/hop, mood ladder.
- privacy: battery state is oz's own, already public
  by url on the web pet's terms; the desktop pet adds
  no new exposure. it sends nothing anywhere: one get
  of a public json. foreground-app detection (slice 3)
  stays local: process name only by default, titles
  never logged or uploaded.

## per-app behaviours (design, slice 3)

desktop equivalent of web per-page entries
(`pages:[...]`, host declares `data-pet-page`):
foreground process -> scope + modifiers.

- detection: `GetForegroundWindow` +
  `GetWindowThreadProcessId` -> process name, polled
  on the slow tick (1s), cached. window title only if
  a rule explicitly matches on it, read in memory,
  never logged/uploaded/persisted.
- config-driven rules, no hardcoded app list as
  doctrine: `[pet] app_rules` csv of
  `process=scope` / `process=quiet|curious|normal`
  (exact grammar pinned in slice 3). defaults, if
  any, are labelled tacitus inference in ini.example,
  not oz doctrine.
- modifiers: quiet = no idle acts, no chase bursts,
  dimmer (fullscreen/game shape, beyond the slice 1
  fullscreen hide); curious = gaze tracks cursor
  harder, glance acts sampled from the app scope;
  scope = per-app registry entries (`pages` field
  already ported) become eligible, exactly like web
  page entries. registry entries with `pages` set are
  inert on desktop until this lands (sampled only
  when scope matches; slice 1 passes no scope).
- privacy: process names are not logged by default;
  debug logging of the current scope only behind
  `[ui] show_debug`.

## perf budget

- render: 30fps dispatcher timer (web is uncapped
  raf; desktop overlay does not need it), 28x28 glyph
  grid cap regardless of size, void cells skipped,
  brush cache quantized by hue/sat/light/alpha,
  formatted-text cache per glyph+brush, blocks
  palette drawn as alpha rects (web perf lesson:
  block glyph text is the slow path). frame work is
  bounded ~400 glyph draws worst case.
- jet trail (slice 2): cap 90 particles, rate cap
  80/s, adaptive shedding on frame time (>25ms half,
  >40ms quarter) ported in core `EmissionRate`;
  renderer must batch, no per-particle layout.
- idle cost: hidden pet = timers stopped. shown but
  still (reduced motion) = no frame timer work beyond
  redraw on poke/settings/battery. battery poll is
  one small get per 5 min.
- reduced motion: `[pet] reduced_motion` = still
  frame, no float/wander/idle acts, redraw on
  poke/settings/battery; battery still modulates the
  still frame. (web reads prefers-reduced-motion;
  desktop has no equivalent signal casu-deck reads
  today, so it is an explicit setting; wiring the
  windows animation setting is an open question.)
- protanomaly: state is never colour-only. mood/acts
  read through shape, motion, glyphs, droop, sparkle
  presence; colour is decoration. no status colour
  coding exists in the pet to fix.

## parity inventory

web feature -> desktop equivalent -> slice.
1 = this build, 2 = next, 3 = after, - = n/a desktop.

| web feature | desktop equivalent | slice |
|---|---|---|
| glyph-cloud body, density field, hash cells | petcanvas 28x28 grid, same field shape | 1 |
| eye holes carved, gaze cursor | eye holes + global cursor gaze, smoothed | 1 |
| gaze toy priority (toy moving) | toy is slice 2, gaze cursor-only until then | 2 |
| blink (battery blink rate) | blink period 240/blink | 1 |
| poke flinch, click ladder 3/5/8/13/21/34 | poke + persisted clicks, minclicks gates | 1 |
| 5 quick pokes scatter + scars (cap 12, orbiting) | same, persisted scars | 1 |
| 5 quick pokes floating = explode-teleport | sample outclick until explode renderer | 2 |
| 38-entry registry, affinity-weighted sampling | ported registry + sampler, multiplicative affinity | 1 |
| act rendering: hop/wave/spin/nap/yawn/hiccup/scatter/echo/melt/shrink/loop/dive/flinch | transform/density approximations per kind | 1 |
| glyph acts ♥/★/♪, shape masks heart/star/moon/spiral | glyph overlay + shape mask morph | 1 |
| sparkle burst, constellation, glyph-rain, nap z | overlays | 1 |
| toy-fling / hub-toy-showoff (toy acts) | sampled, renders as hop-class motion; real toy slice 2 | 2 |
| chase/comet float acts | chase burst movement | 1 |
| idle acts (4s check, 20s quiet, energy/pace chance) | same timings/chance; cursor motion does not reset idle on desktop (global cursor moves constantly; web mousemove is page-scoped) | 1 |
| follow modes off/sometimes/wander("always")/follow("always follow") | same values + labels in options | 1 |
| chase probability/speed/cooldown, float size sliders | same keys/ranges, live | 1 |
| wander decisions chase/play/rest/roam, battery-tilted | ported decision + targets, work-area bounds | 1 |
| scroll-follow + scroll intensity | no page scroll on desktop; candidate: wheel-over-pet / foreground scroll detection. settings keys kept for parity, act disabled until designed | 3 |
| explode actual frame glyphs, radial scatter, reassemble elsewhere, no fade | core plan/step ported from web pure functions; renderer needs fullscreen glyph-particle window | 2 |
| explode-idle spontaneous | same, with explode renderer | 2 |
| jet-stream trail: gravity, bounce viewport/panes, density + speed threshold | core emission rate ported; renderer + window-rect panes slice 2 | 2 |
| glyph physics off/bounce/full, page-element rects, wobble | desktop panes = visible window rects (foreground + deck windows), innermost-wins; full = wobble is web-dom only, desktop full = bounce + impact sparkle (cannot bend other apps' windows) | 2 |
| glyph palettes: theme/ascii/blocks/braille/binary/hex/katakana/runes/symbols/custom + 16 gigglebitch exact | all 26 options, exact ramps, custom sanitize | 1 |
| theme palette = per-theme ramp (24 themes) | theme resolves to full-ascii until deck themes land (themes spec); named gap | 3 |
| glyph rotation 0-200% | band rotation ported | 1 |
| action probability editor 0-300%, reset, only-changed persist | data model + text row slice 1, slider pane slice 2 | 2 |
| settings pane (schema-driven, expandable) | options pet group expandable, registry rows | 1 |
| settings persistence cookie/localstorage | ini [pet], same keys/defaults; no shared store (named gap) | 1 |
| battery behaviour, staleness, mood, failure neutral | ported 1:1, same url, 5 min poll | 1 |
| per-page entries (6) | per-app scope design above | 3 |
| page click triggers (22% page pool), empty-click tap pool | desktop: click on pet only; global click hooks are invasive, not planned without oz ask | - |
| theme-responsive features (24 themes: toy/glyphs/motion/accessory) | deck themes spec owns palettes; pet consumes when it lands | 3 |
| toys per theme, drag/throw physics | one desktop toy (stray glyph) with drag/throw in pet window bounds | 2 |
| guide states setstate idle/listening/thinking/speaking/error/builder + caption | deck prompt/voice surfaces could drive it; no desktop host yet | 3 |
| keyboard poke (enter/space focused) | pet never takes focus; palette pet.poke + bindable keybind instead | 1 |
| reduced motion still frame | [pet] reduced_motion setting | 1 |
| hidden tab pause | hidden pet stops timers; fullscreen hide | 1 |
| placeholder holding home layout while floating | home spot is just a position; no layout to hold | - |
| egg (trackist konami/clicks), theme-selector easter egg | web-host specific | - |
| dataset debug attrs | [ui] show_debug-gated log lines only, debug hidden by default | 2 |

## slices + acceptance

### slice 1 (built 2026-12-19)

overlay + glyph cloud + eyes/gaze + follow modes +
click ladder + idle acts + battery + palettes +
options pane + tray/palette toggle + persistence.
acceptance (oz device checks owed): pet visible at
home; clicks pass through corners, body click pokes;
drag moves home and persists; ladder acts unlock;
sometimes/wander/follow move as labelled; palette
change applies live; passkey picker opens uncovered
with pet out; fullscreen app hides pet; tray check
state matches.

### slice 2

explode renderer (fullscreen particle window, actual
frame glyphs), jet trail + window-rect panes, toy +
toy gaze, action probability slider editor, debug
attrs behind show_debug. acceptance: explode has no
fade seam and reassembles elsewhere; trail sheds
under load; editor 0 disables an act everywhere
except explicit manual trigger.

### slice 3

per-app scopes/modifiers, scroll-follow desktop
design, theme palette from deck themes, guide states
from prompt/voice, settings sync endpoint if oz
wants it. acceptance per design above; privacy:
titles never logged/uploaded, verified by log audit.

## open questions

- settings sync endpoint: build it, or per-surface
  settings are fine? (oz call)
- reduced motion from windows animation setting vs
  explicit toggle only?
- scroll-follow desktop equivalent worth building?
- default home corner + size feel right on device?
- bar button for pet.toggle in defaults, or palette/
  tray enough? (eligible either way; not in defaults
  slice 1)

## inventory drift notes (web, 2026-12-19)

- PET-BATTERY.md says floating pet pointer-events
  none; code sets auto (out-of-cage clicking).
- affinity is multiplicative per key in code, not
  the doc's additive formula. port follows code.
- guide states include builder (6), doc lists 5.
- any scatter increments scars, not only 5-poke.
- some theme motion labels have no draw branch.
