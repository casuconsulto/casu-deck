# la.pet — desktop tacitus pet

status: slices 1-2 built 2026-12-19 (slice 2 oz
2026-12-19 13:57 cst "also slice 2", plus same-hour
addenda: toy chase + larger toy, idle liveliness,
act stacking, jet emphasis; keyboard pet captured
as slice 3 design, built same day 16:18 cst --
section below). toy follow-up built
2026-12-19 (oz 14:26 cst: pick up / carry / drop
near the mouse + shrink unused, expand on use;
section below). oz 2026-12-19 ~13:42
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

- la.pet is a monorepo lane (oz ruling dec 16: not a
  subrepo) and, since dec 19 2026 (oz go, hot-swap
  tier 2), the first loadable module: window/canvas/
  toy/particles in `modules/la.pet/`
  (`CasuDeck.LaPet.dll`, contracts + core only,
  code-only windows), hosted by the shell module host
  in a collectible load context with bundled-artifact
  fallback (`modules/la.pet/` in the deck zip, no
  compiled-in duplicate). core logic stays
  `wpf/Laplaya.Core/Pet/`; shell wiring is
  `wpf/MainWindow.Modules.cs`. commands
  `pet.toggle` / `pet.settings` / `pet.poke` in the
  one command registry (palette, cheat sheet, bar
  button eligibility, bindable keybind rows all derive
  from that; no default chord shipped, rebindable in
  palette/options like every command).
- pure web logic is ported, not reimplemented from
  memory: battery normalize/behaviour, the 39-entry
  behaviour registry (38 web entries generated from
  pet.js lines 794-847 at port time to avoid
  transcription drift, +1 desktop-invented
  toy-carry),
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
  near-invisible body-core ellipse is the hit area
  (0.50x0.44 body units, retuned dec 21 2026: the
  tail-to-ear ellipse ate clicks meant for the app
  below). click on body = poke (click ladder); drag
  body = move home; right-click body = menu. glyphs
  alone would be too sparse a hit target, hence the
  ellipse. `[pet] click_through=true` (palette
  `pet.click-through`, context menu, theme-window
  pet section) makes the whole body pass clicks
  through to the app below AND still count as
  pokes (dec 25 2026: a WH_MOUSE_LL observer
  pokes on body left-downs without consuming
  them; injected input ignored). drag/menu need
  click-through off; `pet.poke` always pokes.
  pet/toy/particle/bar windows carry explicit
  WS_EX_TOOLWINDOW with WS_EX_APPWINDOW cleared
  (dec 25 2026) so none of them appear in
  alt-tab -- `ShowInTaskbar=false` alone was
  not enough.
- always-on-top: **explicit new exception** to oz's
  dec 18 rule (topmost not default except
  irc/prompt/palette/click-outside/cast), by oz's
  dec 19 request for a desktop pet. named in
  `WindowTopmost.DefaultPinned("pet")` with the reason.
  shell-owned since hot-swap tier 2: the pet registers
  its windows (body/toy/particles, all
  `DefaultPinned=true`) with `ModuleWindowRegistry`,
  which tracks pin intent per window (descriptor
  default, moved only by explicit `SetPinned`) and
  reasserts z-order -- `SetWindowPos(HWND_TOPMOST,
  SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE)`, focus never
  moves -- on register/`SetPinned(true)` immediately
  (swap/handoff) and on the registry's existing 1s
  poll for every pinned visible window. topmost is
  not set-once (oz dec 20 2026 18:11 cst: pet hidden
  behind maximized Dia; a window that fell out of the
  topmost band stayed buried). decision is pure core
  (`WindowTopmost.Decide(pinned, visible, ceremony,
  fullscreenHidden)`, unit-tested transitions). it
  must never cover the passkey ceremony: the ceremony
  topmost-drop (`UiThread.DropTopmostAsync`)
  enumerates `Application.Current.Windows` plus the
  registry's registered windows and clears `Topmost`,
  restoring after; the poll reassert is gated off for
  the whole ceremony and resumes on the first poll
  after, which also rescues windows registered
  mid-ceremony or missed by the restore set (they
  start unpinned, intent intact). wpf test pins the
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
  window covers its whole monitor, is not maximized,
  and is not a deck window (same probe shape as
  approvals respect-fullscreen; both probes share the
  core verdict `WindowTopmost.IsFullscreenForeground`),
  restores when it ends. maximized is excluded via
  win32 `IsZoomed` (oz dec 20 2026: rect-only probe
  read maximized Dia as fullscreen and hid the pet;
  true fullscreen video/F11/games are not maximized
  and still hide it). while fullscreen-hidden the
  topmost reassert is gated off; the show on
  fullscreen end reasserts on the same poll tick.
  probe failure = not fullscreen (show, never
  silently swallow the pet).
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
  `always`). settings in app: the theme window's
  pet settings tab (oz dec 21 2026: pet settings
  belong in the theme window, not options;
  `pet.settings` and the pet context menu open it
  there, options carries only a pointer), every
  `[pet]` registry row searchable + live-applied.
  ini-only would be unfinished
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
- action probability editor (slice 2 built): nested
  expandable pane in the theme-window pet section, 51
  sliders 0-300% step 10 with % readout (`*` =
  changed, text not colour), filter field, reset-all,
  capped scroll, only changed values persist to
  `action_weights` (100 pruned, unknown dropped).
  0 disables everywhere except explicit manual
  `pet.poke` (palette/keybind; body clicks are not
  manual, web manual-api parity). slice 1 text-row
  stopgap removed, registry row kept for parity.
  home landed dec 21 2026 (oz dec 19 14:16 cst
  direction): theme window pet tab; the editor
  component (`PetActionWeightsEditor`) moved
  without a rewrite, link-compiled into la.themes.
- act stacking (oz dec 19 14:02 cst, desktop
  divergence from web single-act): clicking never
  interrupts a running act. concurrent acts compose
  (offsets/rotation sum, scale multiplies, droop/amp
  max, overlays layer, shape/glyph morph = last in
  stack), each own clock, expired drop out, same act
  refreshes. cap `[pet] act_stack_cap` default 5
  (tacitus inference, labeled). exclusive kinds run
  alone and clear the stack: explode (body is glyphs
  in flight), scatter (whole-cloud fling + scar),
  nap (sleep state), melt (whole-form reform).
  poke flinch is an impulse layered over anything.
  idle/wander sampling may add under the cap.
- idle ungating (oz dec 19 14:00-14:01 cst:
  "click gating serves a different purpose on the
  desktop version"): idle/wander/autonomous pools
  ignore `minClicks` entirely; battery, cooldowns,
  and the probability editor still govern. click
  ladder remains for click-triggered acts. purpose
  detail pending oz, no doctrine invented here.
  mechanism verified: fresh desktop idle pool was 4
  effective acts (shape-moon/nap/zoom-chase/
  constellation; explode + hub inert in slice 1),
  chase-weighted, so he read as sitting +
  occasionally chasing. after: 21-act idle pool at
  clicks=0, idle chance retuned in core
  (`IdleChance`, neutral ~0.32 per 4s check),
  simulated mean act gap in the 12-45s band at
  defaults (test-pinned), chase no longer majority.
  spin is a full turn now (slice 1 envelope read as
  sitting), hop/wave amplitudes raised.

## toy carry + shrink (oz dec 19 14:26 cst)

"maybe the pet should be able to pick up the ball
and carry it around too. i like how the ball is a
thing that is jut a bunch of characters switching
around. maybe it should shrink if it isn't used
for a while and then expand if it is used again.
but yeah, one of the pets things can be picking it
up and carrying it around, dropping it near the
mouse, etc." built same day; core state machines
in `PetToyCarry.cs`, shell wiring in `PetWindow`.

- entry points: (1) sampled act `toy-carry` — new
  registry entry (39th, desktop-invented), not a
  toy-fling extension, so the probability editor
  weights/disables carry separately from flinging
  (slider appears automatically; 0 disables carry
  everywhere, fling untouched). idle+click pool,
  minClicks 13 for the click ladder (autonomous
  pools ignore it, oz ruling), weight 1.1,
  cooldown 90s, affinity energy/pace/calm.
  wander mode force-includes it in the wander-play
  pool (idle check is skipped there); follow mode
  gets carry via catch only. sampled = he goes and
  fetches the toy (seek,
  `toy_carry_seek_secs` 20 hunt limit), picks it
  up on arrival. (2) after a thrown-toy catch,
  pickup instead of the re-fling with probability
  `toy_carry_chance` 45%, battery-tilted
  (energy/pace up, droop down), scaled by the
  toy-carry editor weight; editor 0 = never.
- carry is state, not an act-stack slot: it rides
  under stacked acts (hop while carrying composes),
  never hogs the cap. exclusive kinds
  (explode/scatter/nap/melt) drop the toy first.
  toy-fling sampled mid-carry flings it out of his
  mouth. user grab/throw wins instantly (release
  on drag start, no tug-of-war); `pet.toy` recall
  cancels a carry/seek; click poke while carrying
  drops it with `toy_carry_poke_drop_probability`
  50%. reduced-motion toggle / toy disable drop it
  in place; fullscreen hide pauses carry + shrink
  timers (frame does not run), resume continues.
- carried shape: toy rides at the lower-front
  mouth/edge anchor on the facing side, damped
  spring so it lags/swings while he moves, wanders,
  or chases. glyph churn denser while carried
  (the character-switching ball, oz) + double ring
  as the carried cue — shape, never colour-only.
  click-through unchanged: only the toy body is
  grabbable, exactly as before.
- drop outcomes sampled at pickup from relative
  config weights: near mouse 45 (fetch delivery —
  he carries it to the cursor), at home 25,
  mid-wander 30 (roam target picked at pickup);
  all-zero weights fall back to wander. carry
  duration sampled `toy_carry_min_secs` 8 ..
  `toy_carry_max_secs` 22; arrival drops arm only
  after a quarter of the carry (a catch that starts
  near the mouse still gets carried a while), the
  clock drops it wherever he is. drop keeps a
  little swing velocity, then ordinary toy physics
  settles it.
- shrink/expand: unused toy shrinks after
  `toy_shrink_after_secs` 90 grace, over
  `toy_shrink_secs` 180, to `toy_shrink_floor_pct`
  40% of `toy_size_px` (smoothstep easing; ring +
  sparkle remain at the floor, never lost, still
  grabbable). any use expands back over
  `toy_expand_ms` 800: grab, throw, chase, seek,
  carry, catch, toy acts (pet attention), recall.
  floor 100 disables shrinking. reduced motion =
  instant both ways, no pulse. shrink timers pause
  while hidden/fullscreen.
- all values above are `[pet]` config + options
  rows, live-applied, nothing hardcoded; every
  default in this section is tacitus inference
  (oz gave the behaviour, not the numbers), labeled
  as such in options help + ini.example.
- acceptance (oz device checks owed): idle/click
  carry act fetches + carries + drops near mouse /
  home / mid-wander over a few carries; thrown toy
  catch sometimes becomes a carry; grabbing the
  carried toy releases instantly; poke sometimes
  drops it; explode/nap drop it first; toy left
  alone ~5 min sits at floor size with ring +
  sparkle, grab/recall expands it; editor toy-carry
  0 = never carries (fling still works); fullscreen
  hides pet + toy mid-carry and resumes sane.

## toy mid-flight catch (oz dec 19 14:44 cst)

"maybe have it so the pet can catch the ball too
if thrown directly at it instead of waiting for it
to settle? not sure if that's a thing it can do."
it is now. verified mechanism before this: thrown
toy (speed > 260, drag moved > 24) rolled
`toy_chase_probability` 65% battery-tilted to chase;
the catch itself only landed once he reached a
slowed toy (dist < 0.75 x size, speed < 320), so a
ball thrown straight at him at speed passed through
the cloud and the play beat waited for the floor.
built same day; core in `PetToyCatch.cs`, shell
wiring in `PetWindow`, outcome shared with the
settled catch (one `CatchOutcome`, not a copy).

- arm + read: every real user throw arms the catch
  (3s); per frame the trajectory is read
  ballistically (same gravity constant the toy
  physics integrates, segment-wise) up to
  `toy_catch_window_ms` 450 ahead. only a path
  crossing within `toy_catch_radius_pct` 55% of pet
  size of his centre counts as thrown directly at
  him, and only above `toy_catch_min_speed` 320
  dip/s (slower = the settled catch owns it, as
  before). a throw aimed elsewhere never rolls.
- verdict: one roll per throw at the first crossing
  read, `toy_catch_probability` 70%, battery-tilted
  like the chase (energy/pace up, droop down),
  scaled by the new `toy-catch` registry act's
  editor weight, harder past 900 dip/s (penalty
  capped -0.35). never guaranteed. catch = he
  lunges to meet the ball (movement target = toy,
  `toy-catch` act transform stacked), contact
  inside the radius resolves into the existing
  catch paths: hop + sparkle, carry chance
  (`toy_carry_chance`, editor-scaled), else re-fling
  sometimes, else the ball drops at his feet (a
  caught ball does not fly through him). miss =
  the ball bonks off the cloud (velocity reflected
  about the surface normal, restitution 0.55),
  flinch + sparkle, then the ordinary chase/fetch
  roll may still follow the bounced ball.
- registry: `toy-catch` is the 40th entry
  (desktop-invented, like toy-carry), reactive
  trigger `toy` matching no sampling pool — never
  sampled idle/click, it exists so the probability
  editor weights/disables the catch separately from
  fling/carry. editor 0 = act off entirely, ball
  passes through exactly as before this feature (no
  bonk either), live-applied mid-flight too.
  probability 0 is different: he always misses and
  the ball bonks off — a readable setting.
- guards: user grab wins instantly (drag start
  disarms, no tug-of-war), `pet.toy` recall
  disarms, exclusive acts (explode/scatter/nap/
  melt) and carrying never arm, reduced motion
  gets no catch lunge (throws do not fly there),
  expiry or slowing under the min speed hands the
  ball back to the settled catch untouched. debug
  line carries `+catch:<verdict>` while armed.
- all values `[pet]` config + options rows,
  live-applied, nothing hardcoded; every default
  here is tacitus inference (oz gave the behaviour,
  not the numbers), labeled in options help +
  ini.example.
- acceptance (oz device check): throw the ball
  straight at him a few times — mostly caught
  mid-flight with hop/sparkle (sometimes carry,
  sometimes re-fling), sometimes a bonk-off miss
  he may then chase; throw it past him and nothing
  changes; editor toy-catch 0 = ball passes through
  him again.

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
- glyph trail (slice 2 jet trail; oz dec 20
  21:04 walking = paw-contact puffs at footfalls,
  jet acts keep jetstream): cap `[pet]
  particle_cap` 90, jet rate cap 80/s, adaptive shedding
  on frame time (>25ms half, >40ms quarter) in core
  `EmissionRate`; one batched OnRender in the shared
  particle window, no per-particle layout, blocks
  palette alpha rects. explode glyphs (~frame size)
  draw in the same window; particle window hidden
  when nothing lives.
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
| gaze toy priority (toy moving) | toy wins gaze while dragging/moving, cursor otherwise | 2 built |
| blink (battery blink rate) | blink period 240/blink | 1 |
| poke flinch, click ladder 3/5/8/13/21/34 | poke + persisted clicks, minclicks gates | 1 |
| 5 quick pokes scatter + scars (cap 12, orbiting) | same, persisted scars; orbiting glyphs differ per slot (theme-ramp glyphs, reshuffled on acts + slow time bucket, per-slot palette/battery hues retained; oz dec 20 18:19) | 1 |
| 5 quick pokes floating = explode-teleport | guaranteed explode (editor 0 blocks, manual wins) | 2 built |
| 38-entry registry, affinity-weighted sampling | ported registry + sampler, multiplicative affinity; +13 desktop toy-carry/toy-catch/cat = 51 | 1, toy follow-ups |
| act rendering: hop/wave/spin/nap/yawn/hiccup/scatter/echo/melt/shrink/loop/dive/flinch | transform/density approximations per kind | 1 |
| glyph acts ♥/★/♪, shape masks heart/star/moon/spiral | glyph overlay + shape mask morph | 1 |
| sparkle burst, constellation, glyph-rain, nap z | overlays | 1 |
| toy-fling / hub-toy-showoff (toy acts) | real toy fling; hub-toy-showoff eligible on desktop (scope=hub, tacitus call) | 2 built |
| chase/comet float acts | chase burst movement | 1 |
| idle acts (4s check, 20s quiet, energy/pace chance) | timings kept, chance retuned + pool ungated by clicks (oz dec 19, above); cursor motion does not reset idle on desktop | 1, retuned 2 |
| follow modes off/sometimes/wander("always")/follow("always follow") | same values + labels in options | 1 |
| chase probability/speed/cooldown, float size sliders | same keys/ranges, live | 1 |
| wander decisions chase/play/rest/roam, battery-tilted | ported decision + targets, work-area bounds | 1 |
| scroll-follow + scroll intensity | no page scroll on desktop; candidate: wheel-over-pet / foreground scroll detection. settings keys kept for parity, act disabled until designed | 3 |
| explode actual frame glyphs, radial scatter, reassemble elsewhere, no fade | core plan/step ported slice 2 (slice 1 spec wrongly claimed already ported; only EmissionRate was) + fullscreen click-through particle window, frame snapshot from petcanvas, body hidden whole act, final reassembled frame then same-tick restore | 2 built |
| explode-idle spontaneous | idle pool (weight 0.25, cooldown 0) + wander pool force-included, teleport excluded there (web) | 2 built |
| jet-stream trail: gravity, bounce viewport/panes, density + speed threshold | shared particle window, density 100 / threshold 3 defaults (desktop retune from web 5, inference: ordinary chase/wander must visibly shed), cap `[pet] particle_cap` 90, 80/s, shedding >25ms half >40ms quarter; oz dec 20 21:04 walking trail = paw-contact puffs at footfalls, jetstream only for jet (dart) acts | 2 built, trail reworked dec 20 |
| glyph physics off/bounce/full, page-element rects, wobble | desktop panes = visible top-level window rects via EnumWindows (rects+hwnd only, titles never read), innermost-wins, pass-through pane under pet; full = bounce + impact sparkle (cannot wobble other apps) | 2 built |
| glyph palettes: theme/ascii/blocks/braille/binary/hex/katakana/runes/symbols/custom + 16 gigglebitch exact | all 26 options, exact ramps, custom sanitize | 1 |
| theme palette = per-theme ramp (24 themes) | theme resolves to full-ascii until deck themes land (themes spec); named gap | 3 |
| glyph rotation 0-200% | band rotation ported | 1 |
| action probability editor 0-300%, reset, only-changed persist | 51-slider expandable pane (incl toy + cat acts) + filter + reset-all, only-changed persist | 2 built |
| settings pane (schema-driven, expandable) | options pet group expandable, registry rows | 1 |
| settings persistence cookie/localstorage | ini [pet], same keys/defaults; no shared store (named gap) | 1 |
| battery behaviour, staleness, mood, failure neutral | ported 1:1, same url, 5 min poll | 1 |
| per-page entries (6) | per-app scope design above | 3 |
| page click triggers (22% page pool), empty-click tap pool | desktop: click on pet only; global click hooks are invasive, not planned without oz ask | - |
| theme-responsive features (24 themes: toy/glyphs/motion/accessory) | deck themes spec owns palettes; pet consumes when it lands | 3 |
| toys per theme, drag/throw physics | one desktop stray-glyph toy, larger (`toy_size_px` 56 default, oz: never gets lost), own grabbable overlay window (particles stay click-through), drag/throw in work area, present whenever pet is out, idle sparkle, `pet.toy` recall + auto-recover if it leaves the work area; thrown toy may be chased (`toy_chase_probability` 65 default, battery-tilted, catch = play beat then return) | 2 built |
| toy carry + shrink (desktop, oz dec 19 14:26 cst; no web equivalent) | sampled `toy-carry` act + after-catch pickup (`toy_carry_chance` 45), carry state under the act stack, spring lag/swing at mouth anchor, denser glyph churn + double ring, drops near mouse/home/mid-wander (weights 45/25/30), user grab wins, poke may drop, exclusive acts drop first; unused shrinks to `toy_shrink_floor_pct` 40 after 90s grace over 180s, expands on use over 800ms (defaults tacitus inference, all config) | follow-up built |
| guide states setstate idle/listening/thinking/speaking/error/builder + caption | deck prompt/voice surfaces could drive it; no desktop host yet | 3 |
| keyboard poke (enter/space focused) | pet never takes focus; palette pet.poke + bindable keybind instead | 1 |
| reduced motion still frame | [pet] reduced_motion setting | 1 |
| hidden tab pause | hidden pet stops timers; fullscreen hide | 1 |
| placeholder holding home layout while floating | home spot is just a position; no layout to hold | - |
| egg (trackist konami/clicks), theme-selector easter egg | web-host specific | - |
| single running act (web) | desktop acts stack/compose, cap `act_stack_cap` 5, exclusive explode/scatter/nap/melt (oz dec 19 divergence) | 2 built |
| minClicks gates idle pool (web) | desktop autonomous pools ungated, click ladder kept for click acts (oz dec 19 ruling) | 2 built |
| keyboard transform while typing (oz dec 19 idea) | opt-in glyph keyboard, raw-input observer in shell, keycaps via contracts, app-bar chip + ceremony/fullscreen auto-off; section below | built |
| toy mid-flight catch (desktop, oz dec 19 14:44 cst; no web equivalent yet) | direct throw read ballistically (`toy_catch_window_ms` 450, radius 55% of size, min speed 320); verdict `toy_catch_probability` 70 battery-tilted + toy-catch editor weight (0 = act off, pass-through); catch lunges into the shared catch outcome (hop/sparkle/carry/re-fling), miss bonks off + flinch then chase may follow; user grab wins, reduced motion no lunge (defaults tacitus inference, all config) | follow-up built |
| limbs / hands / arms (oz dec 19 14:44 cst) | design only, later iteration below; no code | later |
| cat behaviours (oz dec 19 14:46 cst) | pet mostly cat (glitch cat), dog toy features stay; cat act set in registry, section below; web relayed separately, shared ids mirror | follow-up built |
| audio reactivity (oz dec 19 16:16 cst) | la.playa post-eq analysis bands via host contracts seam; bass bob, mids churn/density, highs sparkle, beat hop, level brightness; pause decays; web parity relayed, shared names audioReactive/audioIntensity | follow-up built |
| visualizer forms (oz dec 19 16:17 cst) | viz-spectrum/scope/spectrogram/waveform glyph-field acts mirroring la.playa modes, eye holes + palette + battery persist, editor-weighted, audio pool only | follow-up built |
| dataset debug attrs | [ui] show_debug-gated log lines only (act/mode/battery/particles/toy), hidden default, no titles ever | 2 built |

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

### slice 2 (built 2026-12-19)

explode renderer (fullscreen virtual-screen-union
particle window, click-through always via
WS_EX_TRANSPARENT, topmost named exception, ceremony
drop + fullscreen-hide cover it, reduced motion =
no explode; actual frame glyphs radial-scatter and
reassemble elsewhere in the work area, ~3400ms
registry duration, no fade seam), jet trail +
window-rect panes + full-physics impact sparkle,
toy + toy gaze + thrown-toy chase, action
probability slider editor, debug attrs behind
show_debug, act stacking, idle ungating/retune.
acceptance (oz device checks owed): 5 quick pokes
floating explode-teleports with no fade seam and
reassembles elsewhere; explode-idle fires on its
own occasionally; trail visibly sheds on ordinary
chase/wander at defaults and bounces off windows;
toy drag/throw/chase/catch, recall finds it; editor
0 disables an act everywhere except manual pet.poke;
clicking during an act stacks instead of
interrupting; idle acts land every ~15-40s at
clicks=0; passkey picker uncovered with particles
out; fullscreen hides pet + particles + toy.

### slice 3

per-app scopes/modifiers, scroll-follow desktop
design, theme palette from deck themes, guide states
from prompt/voice, settings sync endpoint if oz
wants it. keyboard pet built ahead of the rest of
slice 3 (oz 16:18 cst, below). acceptance per
design above; privacy: titles never
logged/uploaded, verified by log audit.

## audio reactivity + visualizer forms (built)

oz 2026-12-19 16:16 cst: "having audio reactivity
be a mode in the pet, so when im listening to music
the bobbing and the colors and other things can
animate based off of what sounds being played are
doing"; source ruling 16:17: "system wide
eventually, but la.playa for now is fine". 16:17
addendum: "maybe one of the behaviors you can do
can have him turn into different audio visualizers
like the different visualizers in la.playa, but as a
glyph field and with his own flair to it".

- data path, no second fft: daemon analysis tap
  (go/internal/audio, post-eq actual output,
  direct + stream both ride the mixer tap) ->
  shell AnalysisPoller (existing, eq/visualizer) ->
  AudioBandPublisher (refcounted, ~20fps cap,
  bands 64 scope 128, polling only while a module
  subscribes) -> contracts AudioBandsFrame via
  IModuleHostContext.SubscribeAudio -> la.pet
  PetAudioMapper (core, pure). module boundary is
  the seam: system-wide later swaps the publisher
  source (wasapi loopback, local analysis only,
  nothing stored/transmitted, opt-in) behind the
  same frame shape; pet code does not change.
- bands: bass <250hz, mids 250-4k, highs >4k mean
  spectrum ratio; level from rms. smoothing fast
  attack / slower decay; beat = bass onset impulse
  decaying. pause/silence/mute: frames keep
  arriving playing=false, params decay to normal
  pet, never snap; stale frames (>0.6s) decay too.
- mapping (defaults tacitus inference, labeled
  options/ini): bass -> bob amplitude, mids ->
  glyph churn + density, highs -> sparkle rate,
  beat -> hop impulse, level -> brightness.
  motion/density carry the read; colour is never
  the only channel (protanomaly). battery mood
  composes underneath, audio modulates on top.
- settings: `[pet] audio_reactive` default true,
  `audio_intensity` 0-200 default 100, live rows
  with slider/current/default. shared web names
  audioReactive / audioIntensity (bidirectional
  parity relayed to dashboard).
- reduced motion: no bob/hop (vestibular part),
  churn/density/sparkle at reduced strength --
  texture, not travel. justify-or-change on oz
  device feel.
- visualizer forms: registry acts viz-spectrum /
  viz-scope / viz-spectrogram / viz-waveform
  (modes mirror VisualizerWindow.Modes; mixer /
  panel / 343 are window layouts, not forms).
  sampled only from the audio pool while music
  plays (10s check, 30% roll, cooldowns 90-120s,
  editor-weighted, 0 disables). durations (oz
  dec 21 00:44 cst: "viz behaviors stay longer,
  likes seeing them"): module sampled ranges
  25-60s (spectrogram 35-90s, history needs time
  to fill), defaults tacitus inference labelled
  in the behaviour registry window, editable per
  act as `viz-*.duration_min` / `duration_max`
  seconds (5-180) in `behavior_params`; generic
  duration % scales on top. core registry dur
  8-9s is superseded module-side (cat-perch
  precedent, module channel, no snapshot bump);
  preview shows the sampled range and synthetic
  preview bands cover the whole stay. glyph
  field density from PetVizField (core, pure):
  spectrum silhouette bars + peak cap, scope trace,
  waveform envelope, spectrogram history columns.
- waveform readability (oz dec 21 00:44 cst:
  "waveform doesn't read, bunch of blocks not
  waveform"). root causes: canvas fed field-span
  coords (+-0.8) into a density fn documented
  for +-0.5, so u clamped and outer columns
  repeated edge amplitude as solid slabs; fill
  was flat 0.5-1.0 with no contour or zero line;
  blocks/meat_printer palettes drew alpha rects.
  fix module-side (`PetViz.cs`): body-sized viz
  viewport (half-extent 0.46 field units, outside
  = void, no clamp slabs) for every viz mode;
  waveform = mirrored peak-envelope area (fill
  fades toward the edge) + bright connected
  contour at +-height (neighbour-bridged
  envelope) + always-visible zero line, rendered
  as glyph-weight ramp forced over palette
  blocks. fixture test: rendered column heights
  correlate >0.95 with the input envelope, zero
  line present in silence, contour brighter than
  fill, outside viewport void.
  eye holes persist over the field, palette +
  battery + scars still apply, then re-forms.
  stacking: shape-class morph, last morph wins,
  transforms compose; exclusive acts clear it.
- spectrogram encoding (oz dec 19 16:30 cst,
  "reads odd in ascii... it is color coded"):
  magnitude reads as glyph weight, colour is
  secondary reinforcement only (protanomaly,
  nothing by colour alone). canonical ramp
  " .:+#%@" (void..hottest, widening thresholds
  0.03/0.12/0.28/0.45/0.65/0.85), palette-
  independent so short ramps can't collapse
  classes; hue/light reinforce class cool->hot.
  viz forms past morph midpoint render
  deterministically -- no hash cull, no glyph
  rotation noise -- spectrum/scope/waveform are
  shape-carried and get the same deterministic
  treatment. history left(old)->right(new),
  top = high freq (log bands). monochrome
  fixture test pins distinct bands -> distinct
  glyphs; eye holes persist over the field.
- viz anchor (oz dec 19 16:31 cst): viz form
  active = locomotion suspended in place
  (follow/wander/chase/toy/cursor targets don't
  drag the form; internal bob/churn stays).
  user drag moves the anchor, form continues
  there. re-form resumes movement.
- acceptance (oz device): play music, bob/sparkle/
  churn track it; pause decays to normal; viz form
  occasionally morphs and re-forms; editor viz-*
  0 disables forms; audio_reactive off = still.

## keyboard pet (built, oz dec 19 14:01 cst idea, 16:18 cst go)

"occasionally while typing the pet would transform
into a representation of a keyboard and animate
which keys you are pressing." oz 16:18 cst wants to
see it happen; built same day. la.pet epoch 0.4.

- shape: a typing burst (default 6 fresh key-downs
  in 2500ms, timing/count only) rolls
  `keyboard_probability` (default 50%, battery-
  tilted energy/pace up droop down, scaled by the
  keyboard-transform action-probability editor
  weight, 0 = never exactly). a failed roll needs
  a fresh burst after the window, never a re-roll
  per keystroke. morph `keyboard_morph_ms` 450
  into a glyph keyboard: caps are glyph-density
  clusters (oz dec 19 19:58 cst "keyboard should
  be a glyph cloud as well") -- soft-edged density
  per cap, gaps near void, board rim dissolves,
  no slab/outlined cells; labels ride the clusters
  dark for legibility. generic 15-unit board,
  61 caps, layout labels from `[pet]
  keyboard_layout` (qwerty default; dvorak /
  colemak / qwertz / azerty data, nothing hardcoded
  as doctrine). pressed cap that frame: press
  depth travel + denser fill + underline bar +
  label shift -- shape/motion/density, never
  colour-only (protanomaly). eye holes persist
  above the board. typing idle
  `keyboard_idle_sec` 4 returns him to cat;
  `keyboard_max_sec` 60 caps one transform even
  while typing; `keyboard_cooldown_sec` 75 between
  transforms. defaults tacitus inference, labeled
  options/ini; every value config with a live
  slider/stepper row (current + default shown,
  registry range/step).
- stacking: state under the act stack like
  toy-carry, registry act `keyboard-transform`
  (56 entries; trigger typing matches no sampling
  pool, entry exists for the editor). non-exclusive
  acts compose over the board; exclusive acts
  (explode/scatter/nap/melt/cat-curl) end it first;
  viz/shape/glyph morphs yield while typing;
  carrying/seeking blocks it. reduced motion:
  instant form, no morph, no press travel (fill +
  bar only).
- mechanism, decided: raw input (WM_INPUT +
  RIDEV_INPUTSINK) in the shell
  (`KeycapObserver`, the keybinds-module-to-be
  seam), NOT extending the double-tap
  WH_KEYBOARD_LL hook. justification: an ll hook
  sits synchronously in the system input chain --
  every keystroke waits for our callback, a slow
  callback delays typing everywhere, windows
  silently removes hooks past LowLevelHooksTimeout,
  and the shape can suppress keys (highest
  keylogger resemblance, av/edr bait). raw input
  is a post-dispatch copy on our own window queue:
  it cannot delay, alter, or swallow input; worst
  failure is missed events, typing untouched.
  registration is explicit and removed the moment
  the last subscriber leaves. perf: one wm_input
  per key event only while subscribed, fixed-struct
  parse into a reused buffer, no per-key
  allocation in the observer. still global key
  identity -- said plainly; the privacy shape is
  in what never happens with it.
- contracts: `KeycapEvent` (scan + extended +
  virtual key + down) via
  `IModuleHostContext.SubscribeKeycaps` +
  `CeremonyActive`, generation-scoped like audio.
  contract v2 (audio + keycap subscriptions);
  v1 modules still load, a v2 module on a v1 shell
  is refused by name at the manifest gate and the
  last-good generation keeps running. module
  settings rows now carry step as well as range.
- privacy hard lines, binding as designed:
  opt-in `[pet] keyboard_transform` default OFF;
  off = pet never subscribes = shell observer
  unregistered = no key observation anywhere.
  local render state only: no buffer, history,
  log, persistence, or transmission of key data
  ever; identity lights that keycap that frame
  and is dropped on key-up, press tail
  (`keyboard_press_ms` 350), transform end, or
  reset -- morph-out shows an unlit board, never
  the last keys. burst detection is timestamps/
  count only, cleared when the burst resolves.
  snapshot schema carries no keyboard state.
  visible indicator: app-bar chip while
  observing (oz dec 19 20:23 cst: on the app
  bar, not attached to the pet), always-on,
  no disable, click opens pet settings.
  auto-off: passkey ceremony (shell ceremony gate
  flips before the picker opens, forwarding stops,
  form ends, chip dies; secure desktop never
  reaches raw input), fullscreen (unsubscribes
  even when hide_on_fullscreen is off), pet
  hidden/disabled, editor 0. injected/synthetic
  events dropped best-effort (no device handle).
  password fields: classic win32 password edits
  (es_password / password class) excluded
  best-effort; browser/custom-rendered fields
  expose no reliable cross-app signal and are NOT
  reliably excluded -- imperfect, named in the
  settings help, ini example, and here.
- audit, part of acceptance: core tests feed a
  known sequence and assert none of it appears in
  transitions, the machine audit description, or
  pressed state after end; source scan asserts no
  key-identity-to-log/ini/file/network shape in
  observer, machine, or consumer, and no keyboard
  state in the snapshot schema. log lines are
  subscribe/unsubscribe/gate/phase only.
- preview: palette pet.preview.keyboard-transform
  forces the board by explicit trigger with no key
  observation (opt-in still owns typing); ceremony/
  fullscreen refuse by name. form affinity
  PetForms.Keyboard alongside viz.
- acceptance (oz device): options > pet >
  keyboard transform (opt-in) on -- app-bar chip appears
  on the cat; type a burst in any app -- he
  occasionally becomes the keyboard, pressed caps
  dip/fill/bar; stop typing ~4s -- back to cat;
  open a passkey ceremony -- chip/form die before
  the picker; fullscreen app -- same; turn the
  setting off -- chip gone, observer
  unregistered (log line). layout row switches
  cap labels live.

## limbs / hands / arms (design only, later iteration, oz dec 19 14:44 cst)

"i think the pet should also be able to form hands
or arms or limbs sometimes potentially, because it
can shape itself in a billion other ways. ... the
limbs thing is just for a later iteration." spec
only, no code this slice. he is a density-field
cloud that already morphs (heart/star/moon/spiral
shape masks, glyph forms, explode/reassemble), so
limbs are one more shape he can take, not a
separate character rig bolted on.

- form: glyph limbs extending from the cloud body —
  an arm is a tapered density tendril ending in a
  denser paw/hand blob (fingers = 3-4 short density
  prongs at full extension, only readable at larger
  sizes; at small sizes the paw blob alone reads).
  limbs grow out of the body edge and retract back
  into it (density ramps up/down over ~300-600ms),
  never pop. one limb at a time by default, two for
  shrug/stretch/knead. side follows gaze/facing;
  a limb never crosses the eye holes (eyes stay
  carved and readable, they are his face).
- rendering approach (decided here so the build
  slice does not re-litigate): density-field
  extension, not overlay glyphs. the body is a
  28x28 density grid sampled from a field function;
  a limb is an extra field term (capsule distance
  field from shoulder anchor to paw target, radius
  tapering along its length, smooth-min union with
  the body field) evaluated into the same grid, so
  limbs inherit palette ramp, glyph rotation,
  battery droop/brightness, act transforms, and
  explode snapshot for free, and read as the same
  substance as the body. overlay glyphs (drawing
  arm-shaped text runs on top) were rejected: they
  would sit at a different visual layer than the
  cloud, break under palette/block rendering, need
  their own transform composition with stacked acts,
  and read as a sticker, not as him shaping himself.
  cost: field evaluation per cell grows by the limb
  count (cap 2), inside the existing ~400-glyph
  frame budget; grid stays 28x28 over a bounding box
  that grows to include the paw (cell size shrinks
  slightly at full reach — acceptable, or grid
  resolution scales with reach; build slice picks by
  looking at it). paw target is animated in pet-
  local space (reach curve with overshoot/settle,
  same envelope family as act transforms).
- acts (registry entries, editor-weighted 0-300%,
  0 disables, battery affinity + cooldowns like
  every act; all desktop-invented, ids chosen to
  mirror on web if/when it adopts them):
  `limb-wave` (arm up, wave at cursor/oz; calm/
  sparkle affinity, click+idle), `limb-reach-toy`
  (reach out and grab the toy with the paw —
  visual front-end for toy-carry pickup and the
  mid-flight catch: paw meets the ball, then the
  existing carry/catch outcome runs unchanged),
  `limb-point` (point at the cursor, gaze locked
  the same way; curious, short), `limb-shrug` (two
  stub arms up + body squash; agitation/glitch),
  `limb-stretch` (both arms out/up, long slow
  extension, pairs with yawn; droop), `limb-knead`
  (alternating paw presses, see cat section —
  shared act, limb rendering when limbs land,
  transform approximation before). limb acts are
  ordinary stackable acts (cap + exclusive rules
  unchanged: explode/scatter/nap/melt clear them,
  a limb never survives an explode — it is part of
  the frame glyphs that scatter). one limb act at a
  time (second limb act refreshes/replaces, same
  rule as same-act stacking).
- carry integration: while carrying, the paw holds
  the ball — carried anchor moves from mouth/edge
  to paw tip, spring lag/swing unchanged, double-
  ring carried cue unchanged. if limbs are disabled
  (editor 0 on the limb acts, or a future
  `limbs_enabled` switch if oz wants one) carry
  falls back to today's mouth anchor exactly; carry
  must never depend on limbs existing. mid-flight
  catch with limbs: paw extends toward the
  intercept, contact at paw tip instead of body
  radius (catch radius config still governs the
  trajectory read; paw reach is visual + contact
  point only, probability unchanged).
- config (all `[pet]` + options rows when built,
  nothing hardcoded; defaults tacitus inference,
  labeled): `limb_reach_pct` (max reach as % of pet
  size), `limb_grow_ms` / `limb_retract_ms`,
  `limb_max` (1 or 2), per-act editor weights as
  usual. no new probability knob — the editor +
  registry weights/cooldowns are the probability
  system, same as every act.
- reduced motion: no limb growth animation; limb
  acts are skipped like other motion acts (still
  frame unchanged). if a limb is out when reduced
  motion toggles on, it retracts instantly with the
  frame freeze, same as carry drop-in-place.
- protanomaly: limbs read by shape/motion/density,
  never colour. paw blob is denser than the arm
  (density cue), wave/point/shrug are silhouette
  changes; no colour coding anywhere in the design.
- perf caps: max 2 limbs, field terms evaluated
  only while a limb act runs or carry-with-paw is
  active, grid cap unchanged, no extra window (the
  pet window grows only if reach exceeds it — build
  slice decides window growth vs reach clamp;
  click-through must stay per-pixel alpha so a
  grown window never eats clicks outside the body +
  limb silhouette, and the passkey ceremony drop
  already covers the whole window either way).
- acceptance sketch (build slice): wave/point/shrug
  readable at default size on oz's device; reach-
  grab pickup + paw-held carry read as holding, not
  glued; editor 0 on limb acts = today's pet
  exactly; explode mid-wave scatters limb glyphs
  with the body; reduced motion = no limbs.

## cat behaviours (oz dec 19 14:46 cst)

"occasionally sometimes when he runs up to the
mouse he should sorta like rub up against it (think
like a cat) or poke at it or be curious about it...
ideally i think of the pet mostly as a cat because
of how tacitus is a glitch cat. but it obviously
has dog like features with the toy and everything.
though some cats do fetch... a lot of the pet's
behaviors can be inspired by cat type behaviors."
direction ruling: the pet is mostly a cat; the dog
toy features (chase/fetch/carry/catch) stay. built
same day on desktop; web parity relayed separately
to the dashboard chat — web registry has no cat
acts yet (verified `themes/pet.js` dec 19), so the
ids below are the mirror names both surfaces
converge on.

- registry: 13 desktop-invented cat acts (58
  entries total with viz/keyboard/ear), editor-weighted 0-300% (0
  disables each), battery affinity, long cooldowns
  (60-240s) + modest weights (0.7-1.0) so the idle
  pool gains cat flavour without becoming a
  cat-only show; idle pool ungated by clicks as
  ruled, act stacking/exclusive rules unchanged.
  - `cat-rub-cursor` (idle, 3.4s, cd 120s,
    calm/sparkle): runs up to the mouse and cheek-
    rubs in an arc around the cursor, sway + purr
    shiver + small sparkle.
  - `cat-poke-cursor` (idle, 2s, cd 90s,
    energy/pace): stops a paw's length short and
    bats at the cursor, three tap dips, sparkle at
    the cursor per tap. visual only — oz's actual
    cursor is never moved, ever.
  - `cat-curious` (idle, 3.8s, cd 100s,
    calm/sparkle): approaches, inspects from a
    distance (head tilt + sniff bob, gaze locked),
    retreats home.
  - `cat-knead` (idle+click, 3.2s, cd 140s,
    calm/softness): biscuit paws, alternating
    press squash. (limb rendering later, see limbs
    section; transform approximation now.)
  - `cat-loaf` (idle, 6.5s, cd 180s, calm/droop):
    settles compact, slow blink, slight droop.
  - `cat-stretch` (idle+click, 2.6s, cd 120s,
    droop/energy): long elongate + rise, pairs
    naturally after loaf/curl by affinity, not by
    sequencing machinery.
  - `cat-tail-flick` (idle+click, 1.3s, cd 60s,
    agitation): tail-flick equivalent, quick side
    flicks of the whole cloud.
  - `cat-zoomies` (idle, cd 150s, energy/pace):
    desktop-wide cat zoomies (oz dec 20 18:18
    cst, replacing short spot + little jumpy
    close darts): planned multi-leg path across
    the union of monitor work areas, leg length
    0.40-0.75x desktop diagonal at distance
    100%, sharp turns (>=~60deg), wall endpoints
    where he runs up the wall (vertical climb
    pose), backflips off (full rotation, heading
    reversal) and lands running into the next
    leg (oz 18:19 wall bounces). duration
    derives from path length + flips at the
    speed parameter, not the registry 2.8s.
    registry parameters in the behaviour window
    expandable settings (beside enabled/
    probability/cooldown/duration): distance
    25-250% default 100, legs 2-12 default 6,
    speed 40-200% default 100 (= 1750 dip/s
    dart cap kept; ordinary locomotion stays
    slow), persisted `behavior_params`
    `cat-zoomies.distance/legs/speed`, only
    non-defaults. directional gait follows
    heading through legs; climb/flip pose owns
    heading; ends settle, 45% loaf chance on an
    empty stage (editor-gated). module-local
    planner/runner (`PetZoomies.cs`), comet
    keeps the old short dart.
  - `cat-stare` (idle, 4.2s, cd 160s, calm/glitch):
    sits and stares at the cursor, stillness is
    the act.
  - `cat-knock-toy` (idle, 2.2s, cd 110s,
    energy/agitation): runs to the toy and bats it
    off whatever it was sitting on, once, on
    arrival. sampled only when the toy exists and
    nobody is holding it; user grab still wins.
  - `cat-ear-twitch` (idle, 1.6s, cd 45s,
    calm/sparkle; oz dec 19 20:17 cst "ears
    having general movement would be cool, just
    idle movement every now and then, like how
    a cat might"): one ear swivels out, holds,
    flicks back with a small second twitch;
    the other answers late and smaller.
    primary ear alternates per instance.
    per-ear tilt/scale pose fields compose with
    gait/breathing/stacked poses; bounded,
    settles to rest. frequency config
    `[pet] ear_twitch_cooldown_secs` default
    45 (tacitus inference), editor weight
    still scales sampling. reduced motion:
    not sampled.
  - ambient ear layer (oz dec 20 01:32 cst
    "i wanted the cats ears to also be a thing
    that animates in an ambient manner too, not
    just one that is a behavior"): continuous
    per-ear micro-movement in cat/quad forms,
    always on under acts/gait/poses -- slow
    independent swivel drift (incommensurate
    periods, never metronome-synced), a brief
    flick pulse alternating ears ~every 9s, and
    a slight lean toward gaze/cursor direction.
    act ear poses damp the ambient layer toward
    zero as they strengthen, so the twitch
    behaviour reads on top. config
    `[pet] ambient_ears` default on,
    `ambient_ear_intensity` 0-200 default 100
    (tacitus inference; shared web names
    `ambientEars`/`ambientEarIntensity`).
    reduced motion or intensity 0: still.
  - no wall clipping (oz dec 20 01:35 cst):
    act offsets (barrel-roll +0.45, loop
    +-0.30 size units) plus form extent ~0.68
    overflowed the +-0.8 field; render now
    scale-to-fits so offset+extent always fits
    the window, travel preserved. jet/sparkle
    particles excluded (own fullscreen window).
    keyboard cloud brightness floor + config
    `[pet] keyboard_brightness` 50-200 default
    130 (oz dec 20 01:34 cst kinda dark).
  - ranged durations (oz dec 20 01:42 cst):
    every act samples duration from a range
    (default 0.7-1.4x registry dur; loaf
    12-45s, sleep-curl 20-60s, nap 15-40s);
    preview rows show the range. keyboard form
    stationary like viz (locomotion suspended,
    drag moves anchor). nkro: held keys stay
    lit until key-up (press tail from key-up;
    no artificial simultaneous cap -- hardware
    rollover is the only limit). tail longer
    sitting + quad. idle escalation: loaf after
    `[pet] loaf_after_secs` (180), sleep-curl
    after `sleep_after_secs` (420); cursor
    near/poke/typing/music wakes. ambient ears
    continue subtle while loafing.
  - transition table (oz dec 20 01:45 cst):
    acts declare entry/exit state classes
    (form/pose/locomotion from registry
    form/movement/kind); resolver generates
    blend path between any two (direct blend,
    via arrive/sit, via morph-cat/viz) with
    interrupt/blend policy -- generated from
    declarations, never hand 60x60. preview
    rows show via-path + policy. motivating
    case cat-bat-cursor: travel -> arrive ->
    sit -> cat-bat, locomotion interrupted so
    the bat pose actually performs.
  - `cat-bat-cursor` (idle, 2.4s, cd 100s,
    energy/sparkle; oz dec 19 20:19 cst): runs
    up, raises one paw, double-bats at the
    cursor, ears alert, slight arch. visual
    only by default -- cursor never moved.
    optional cursor wobble (oz dec 19 20:20):
    `[pet] cursor_wobble` OPT-IN default off,
    `cursor_wobble_px` default 10; bat connect
    staggers cursor away from paw, spring
    returns to exact origin; never during
    mouse-button/drag, typing form, passkey
    ceremony, fullscreen; user mouse movement
    cancels instantly and wins.
  - `cat-sleep-curl` (idle, 7.5s, cd 240s,
    droop/calm): curls compact with nap z, eyes
    closed. exclusive kind like nap (sleep state):
    clears the stack, drops a carried toy first.
- movement: cat acts float him out (sometimes/off
  modes drift home after), cursor/toy acts run up
  at chase-ish speeds, in-place acts sit where he
  is (loaf pauses follow/wander — cat). toy chase/
  carry movement outranks cat movement while it is
  in progress; cat transforms still compose over
  it. reduced motion: cursor/toy/zoomies cat acts
  are not sampled; in-place ones render through
  the still frame rules like other acts.
- protanomaly: every cat act reads by shape,
  motion, silhouette, sparkle presence — no colour
  coding. acceptance (oz device check): rub/poke/
  curious read as cat at the cursor; loaf slow-
  blinks; zoomies startle appropriately; knock
  bats the toy; editor 0 on a cat act removes just
  that act.

## unclipped field + quadruped locomotion (oz dec 19 20:18-20:19)

- bounds: density field spans +-0.8
  (`FieldSpan` 1.6), window grows by the same
  factor, body px unchanged, click-through
  ellipse stays body-sized. root clipping
  numbers: ear tip -0.525, tail tip ~0.60,
  hop offset -0.22 size, all outside the old
  +-0.5 field. extents tests pin every
  form/pose (sitting, quad, star) inside
  +-0.72. paws/tail separated from body mass
  by density gaps (paws out at +-0.165, thin
  legs) so knead/poke/knock/bat read.
- quadruped: travelling = standing/walking
  cat (horizontal body, head front, four
  legs, tail up balancing), idle = sitting
  avatar form; ~0.45s density-blend
  transition both ways. gait walk four-beat
  -> trot diagonal pairs by speed band,
  spine flex, head bob, tail sway, per-ear
  pose composes. stalk/pounce approach
  behaviours: next slice (pounce-cursor
  movement exists; crouch pose not yet).
  body-language states (alert/relaxed/
  playful/annoyed) compose from ear/tail/
  arch pose fields per act today; a named
  mood-state layer is next slice.

## directional locomotion (oz dec 20 13:48;
## 8-direction oz dec 20 21:03)

- walking animation for the 8 main directions
  N NE E SE S SW W NW, interpolating smoothly
  between the two nearest while moving: heading
  is a continuous angle tracking velocity
  (turn-rate limited shortest arc, 8+error-scaled
  rad/s after oz dec 20 14:28 facing-lag fix),
  quad density = smoothstep-weighted blend of
  only the two nearest authored direction fields
  (weights sum 1, exact direction = that field
  pure, zero slope at each direction so the morph
  eases into it), no snap flips. gait phase is
  distance-driven and untouched by heading:
  legs keep their cycle through a turn.
- east/west: profile quad (mirrored). south
  (toward viewer): head big/front, ears up,
  front legs step toward viewer alternating
  (paw drops+grows on beat), hind paws peek
  at sides, tail curls out one side. north
  (away): rump toward viewer, back tapers to
  small far head, tail up center swaying,
  hind legs step, front paws peek past
  shoulders. leg beat offsets match profile
  walk so blends agree.
- diagonals are distinct authored fields, not
  cardinal blends: body axis runs diagonal in a
  projected frame (x full, y foreshortened --
  screen y is depth), head at the travel corner
  (bigger/lower toward viewer SE/SW, smaller/
  higher away NE/NW), four legs placed along
  the axis with near/far side separation and
  split ground lines, tail curves out of the
  rear corner and up. trot diagonal pairs stay
  diagonal in every direction. fixtures pin
  diagonal-vs-cardinal-blend field difference,
  centroid/head/tail/leg placement per diagonal.
- eye anchors per direction, nearest-pair
  blended the same way, sitting and standing
  alike; idle keeps last heading, sitting faces
  it by the same blend (mirror weight east 1 ->
  south/north symmetric 0.5 -> west 0;
  asymmetric paw acts take the nearest mirror
  whole so the paw never ghosts). eye holes
  guaranteed (oz dec 20 21:19 cst screenshot:
  sitting glyph cat, no eye holes): anchors sit
  on the authored heads -- the sitting head is
  centred at every heading (mirror blend flips
  tail/paw asymmetry only), so sitting anchors
  lean at most 0.045 and never leave it, and
  diagonal quad anchors sit on the diagonal
  head. only true north hides the holes (back
  of head); NE/NW keep visibility 0.75-0.8.
  visibility scales the clearance ellipse,
  never hash-gates cells inside it -- the old
  hash<visibility carve glyph-filled most of
  the hole at NE/NW and reseeded with glyph
  rotation/audio churn. inside the ellipse
  nothing draws regardless of density/audio/
  battery/palette/hash; the ring around it
  force-draws at a level floor with rotation/
  glyph-act/spectrogram bypassed and battery
  glitch-tear suppressed within reach, so the
  void reads against dense ink. cloud eyes
  keep the wide pair at any heading.
  blink/nap/curl/loaf remain the intentional
  closed-eye states.
  size calibrated (oz dec 20 21:45 cst
  screenshot, eyes HUGE in la.pet 0.4.72): the
  guarantee fix had overshot to clearance
  radius 0.052 + 0.06-wide ring at level floor
  0.95 -- hole 1-4 cells by anchor phase, ring
  8-12 top-glyph cells; the ring mass read
  huge. hole is now a vertical ellipse rx
  0.032 x ry 0.044 (area-equivalent radius
  0.0375, under the pre-8-direction disc
  0.04), ring is the 2x-scaled ellipse at
  floor 0.85. guarantee kept without size: at
  visibility >= 0.25 the cell centre nearest
  each anchor always clears (snap), so hole
  area is bounded 1-2 cells and ring 2-6 at
  every anchor phase (visible >= 0.75). the
  eyes keep their phase asymmetry -- one may
  clear a vertical pair, the other a single/
  horizontal-ish cell -- and the eyeR sep 0.88
  asymmetry; nothing symmetrizes them.
  fixture phase-sweeps anchor position and
  replays the canvas cell rules across
  headings x stand-blend x form-blend
  (cloud/sitting/quad) with hole/ring area
  bounds min/max, plus every theme x palette
  at battery floors.
  module-local math (`PetDirectional`) so
  pet-only publishes stay on the module
  channel, no snapshot.
- walking glyph trail (oz dec 20 21:04): glyphs
  issue from step/paw contact points timed to
  gait footfalls (four per cycle, leg beats
  above), a small puff/settle at each step --
  no rear jetstream while walking ("looks
  pooping glyphs"). jet acts (dart movement:
  comet, cat-zoomies) keep the jetstream.
  emission setting scales puffs per step
  (100 -> 3, 0 -> none); paw anchors per
  direction/leg match the authored fields.
- velocity caps per mode (oz dec 20 14:28,
  defaults inference, module-local
  `PetLocomotion`): ordinary 430 dip/s,
  chase/toy 640, catch lunge 950, zoomies
  dart 1750 (really fast, oz confirmed);
  chase_speed scales ordinary/chase. root
  was core spring cap 1800 dip/s all modes.
- keyboard events coalesce latest-state per
  scan code, drained once per frame (oz dec
  20 14:28 pause): raw-input path never
  renders; burst cannot starve frame timer.
- locomotion state from actual translation
  (oz dec 20 14:43: moving down stayed
  sitting): stand target keys on per-frame
  displacement with hysteresis (enter
  sustained >14 dip/s, exit <7 held 0.35s),
  sampled after the move step; sustained
  movement any direction (slow drift,
  wander-rest, carry, return-home) = quad
  gait, sit only stationary. gait amplitude
  floors while moving so slow travel still
  steps. root was instantaneous spring
  velocity >55 gate sampled pre-move.
- keyboard residual stall (oz dec 20 14:43,
  less often, tolerable): unpressed board
  density grid cached per layout in canvas;
  per frame only cells near pressed caps
  recompute (was 56x19 cells x ~60 caps
  BoxSdf+Exp per frame on ui thread).
- cursor contact geometry (oz dec 20 14:46:
  bat way far from cursor): contact acts
  (bat/poke/knock/rub/curious) position
  centre so paw/head endpoint lands on the
  target at contact frames; perform only
  on arrival at paw-reach position
  (hysteresis), cursor motion re-targets
  with velocity lead, facing toward target.
  bat is two-phase: exploratory slow reach
  + gentle touch, pull back, then playful
  smacks x3. root was perform freezing at
  216 dip / 35% progress with paw reach
  ~0.4 body.
- tail longer again (oz dec 20 14:43):
  module-local extension density continues
  core tip sitting (ground-curl + loaf wrap
  morph, persistence kept), quad east/west,
  south curl, north center; tips inside
  field half 0.8, wall extents test-pinned.

## behaviour preview dispatch (oz dec 19 16:19/16:21)

- dispatch window (`pet.preview.window`, right-click
  pet -> preview behaviour) AND palette surfaces,
  both: `pet.preview` enters a palette sub-mode,
  and every act is its own main-palette command
  `pet.preview.<act-id>`, generated from the live
  registry. new acts (keyboard/visualizer/cat)
  appear everywhere with zero preview code.
- rows: id, category/kind/triggers/minClicks/
  cooldown/weight/exclusive, editor multiplier or
  `disabled (editor 0%)` label. fuzzy search reuses
  the palette subsequence scorer.
- enter/click previews, shift+enter stacks, esc
  backs out (sub-mode) or closes (window). preview
  is a manual trigger: editor 0, cooldown,
  minClicks, probability bypassed and labelled;
  reduced-motion/toy-disabled guards refuse by name.
  toy acts recall the toy, cursor acts target the
  live cursor, visualizer forms get synthetic bands
  when no music plays.
- thought, not spec item (oz dec 19 16:21): command
  palette pattern extracted as a reusable
  fuzzy-finding-over-dataset component. not built;
  preview code keeps the seam visible -- core
  `PetPreview` entries/search + shared
  `CommandRegistry.FuzzyScore`, window and palette
  sub-mode are thin surfaces over it.

## behaviour registry/settings window (oz dec 20 14:52 cst)

- the preview dispatch window is also the registry
  interface: every behaviour row carries an
  enable/disable checkbox and a ▶/▼ expand arrow;
  expanding shows its settings in place --
  probability (the existing `action_weights` editor
  value, 0-300%, 100% default), cooldown extension
  (100-500% of registry cooldown, only ever holds
  an act back longer), duration scale (25-300% of
  sampled range) -- plus per-behaviour reset and
  reset-all. options probability pane remains as
  fallback; both write the same `action_weights`.
- double-clicking a behaviour still only triggers
  it; checkbox/arrow/slider/button clicks never
  trigger. fuzzy search returns behaviours AND
  individual settings (`explode-idle.probability`,
  or a setting label like `probability`); a bare
  act-id query does not flood its settings.
  enter/double-click on a setting row expands its
  behaviour row instead of triggering.
- persistence ini `[pet]`: `action_weights`
  (existing), `behavior_disabled` (comma ids),
  `behavior_params` (`id.cooldown=pct`,
  `id.duration=pct`, plus per-act parameters
  where declared -- `cat-zoomies.distance/legs/
  speed`); only non-defaults persist,
  unknown ids/params dropped, values clamped.
  disabled = never sampled and non-manual start
  refused; manual preview still works and is
  labelled. model is module-local
  (`PetBehaviorRegistry.cs`) so a pet window change
  stays a module-channel publish, no snapshot bump.
- explode-idle registry weight 0.25 stays the
  default (oz wants to change it himself); the
  window surfaces the current value in the row
  meta, the probability setting help, and the
  footer hint.

## forms + movement components (oz dec 19 16:35 cst)

"aren't barrel roll and spin the same things? ...
maybe having movement, either absolute or relative,
being as component parts of behaviors might make
them more expressive. the cat ones don't really
read as what they are. cat kneading doesn't have
anything to indicate it is kneading. the loaf is
just shrinking. maybe we can add the notion of
giving the pet a more catlike body. or maybe it can
have different forms it can take, and different
forms prefer different types of animations. some
animations can be universal, etc. but cat-ish form
would be the first one so the cat behaviors can
visibly register"

- barrel/spin verdict: yes, they were the same
  motion -- barrel-roll was registered kind "spin"
  (in-place full turn). now differentiated, neither
  retired (editor weights are per-id and stay
  meaningful): spin = in-place rotation, stay
  movement; barrel-roll = own kind, rotation +
  lateral travel arc (arc-relative movement),
  landing back at the anchor.
- forms: a form is a glyph density silhouette on
  the 28x28 field; eye holes persist across forms
  (they ride the cat head). cloud = universal base.
  cat = first body form, avatar-shaped (oz dec 19
  19:58 cst "more like the cat shape in your
  avatar"): sitting upright felid -- tall ears
  (left taller, right shorter/folded), round head,
  tapered chest, wide haunch base, straight front
  legs to paws, tail curled along the ground
  scattering into glyphs. silhouette emergent from
  density (soft SDF edge + ear/tail-tip extremity
  fade), never a hard filled outline; eye holes
  ride the head. core PetForms.CatDensity. viz-*/keyboard are transform forms in the
  same affinity slot with their own field
  generators. morph = ~0.8s density blend
  cloud<->cat, no pop.
- form affinity: every registry act declares
  form any|cat|viz. cat acts prefer cat form:
  sampling weight x1.6 in cat form, x0.7 in cloud
  (still sampled -- starting a cat act morphs him
  into cat form first, so readability never depends
  on luck); universal acts weight-neutral. preview
  dispatch rows show form + movement, searchable.
- form state: [pet] form_preference auto|cat|cloud
  (default cat, oz dec 19 20:03 cst "the cat form
  can be the default one... have the default cloud
  form available too but contextually"; explicit
  ini preference respected, only unset/invalid
  falls to cat) + form_linger_secs (default 25,
  inference). cat = home form: transforms (star
  shape, viz, keyboard, explode/scatter) depart
  from the cat silhouette and return to it; cloud
  appears contextually (morph fields, explode
  reassembly). auto = cat for cat acts + linger +
  occasional sampled cat stretches; cloud = mostly
  cloud, cat acts still morph briefly so they read.
- animation quality (oz dec 19 20:01 cst: acts felt
  like geometric transforms, tail-flick shook the
  whole body, loaf tail disappeared; "smooth
  animations like it was an actual living being"):
  eased pose envelopes (smoothstep sine:
  anticipation + settle), secondary motion (ears/
  tail lag the body ~6% of act), tail persistence
  (wrap is a continuous morph of the same tail
  mass, legs tuck by shrinking radius, curl blends
  fields -- nothing switches/vanishes), body
  stabilization (cat act transforms are leans, not
  shakes: flick counter-lean <=1.5deg, rub/poke/
  knead/stretch/knock/curl transforms halved,
  density poses + movement components carry the
  act), breathing idle baseline, stacked acts
  blend poses by envelope and stacked form-changing
  acts interpolate density fields by envelope
  (base+shape+viz weighted, no snap/cut). fixtures:
  tail mass every loaf frame, flick centroid +
  transform bounded.
- movement components: acts declare movement in
  the registry instead of bespoke shell motion;
  core PetMovement.Evaluate owns geometry, shell
  feeds live points + work-area clamp + spring.
  ids: stay, arc-cursor (rub), pounce-cursor
  (poke: stalk + lunge on tap beats),
  approach-retreat-cursor (curious),
  approach-cursor (zoom-chase), approach-toy
  (knock/carry), approach-home, dart (zoomies/
  comet; shell re-rolls dart targets), arc-relative
  (barrel-roll/orbit-loop transform travel, anchor
  stays). absolute = world target point, relative =
  geometry around pet/cursor.
- cat readability poses (density, never colour):
  knead = alternating paw blobs lifting/pressing +
  body squash per press; loaf = paws tucked away,
  wide flat body, tail wrapped across the front,
  ears softened, slow blink (no longer just
  shrinking); stretch = elongated body, head reach,
  one paw extended; rub = arched back + head-side
  press; curious = ears forward/up + head tilt;
  tail-flick = tail tip oscillation; zoomies =
  sprint stretch, ears back, speed-line streaks;
  stare = ears up, stillness; poke/knock = raised
  paw batting/swinging; sleep-curl = curled ring
  silhouette, tail over the nose line. poses are
  pure functions (PetForms.PoseFor) with silhouette
  fixtures in tests.
- cat locomotion (oz dec 19 19:58 cst: flying cat
  "should have a moving animation in cat form
  too"): bounding paddle gait -- front legs
  alternate paddling, body bobs/squashes per
  bound, tail sways counter-phase, ears settle on
  the downbeat; phase advances by distance
  travelled (stride ~0.9 body lengths), amplitude
  by speed (full at 240 dip/sec, inference),
  facing flips with hysteresis so the tail trails
  opposite travel; idle = slow breathing. gait
  composes additively under cat act poses; reduced
  motion = still. core PetGait.
- web parity: shared ids -- forms cloud/cat,
  act form affinity any|cat|viz, movement component
  ids above, settings formPreference/formLingerSecs.
  dashboard relay separately by parent; web cat
  acts + forms converge on these names.

## surface perching (oz dec 20 21:47/21:48 cst, built)

oz, screenshot of the cat perched over text: the cat
notices screen content, preference is to sit on
actual surfaces -- lines of text, bubble edges,
screenshot edges, anything represented as an edge --
tail hanging off the edge. generalized model: every
source produces horizontal edge segments (geometry
only), one scorer picks a seat, one tail-drape
geometry renders the hang. sources in shipped order:

- window/taskbar rects (default): the existing
  EnumWindows geometry the jet trail already probes
  (rects + hwnd only; titles were never read and
  still are not). top edge = titlebar perch, bottom
  edge = bubble shape at window scale (scores lower,
  body covers lower window), taskbar top, work-area
  bottom fallback ledge.
- uia bounds (opt-in, `surface_perching=uia`):
  foreground window only, content-view walk, element
  bounding rects + control types from a cache request
  that asks for exactly those two properties (never
  Name); text/edit/document elements contribute
  visible-range bounding rectangles -- the line boxes,
  bottom of each is a text-line edge -- plus
  selection rect as caret geometry. `GetText` is never
  called; there is no code path that can return text.
  bubble/card = element bottom edge, image = image
  top/bottom edges. budgets: 700 nodes, depth 16,
  140ms cooperative deadline, 24 text-pattern probes,
  48 line rects; runs on a background thread with a
  350ms wait -- a slow or hung accessibility tree
  means perch on window edges this time, 30-60s
  backoff, at most 2 abandoned probes, never a frozen
  pet. probe cost (ms + nodes) lands in the debug
  diagnostics line so the default can be revisited on
  evidence from oz's actual apps.
- pixel edge detection (evaluated, capture NOT
  shipped): the only source that sees edges with no
  representation -- image/screenshot content, canvas
  apps, games. pure detector is built and tested
  (`PetPerch.SegmentsFromLuminance`: horizontal
  luminance-step runs, merged), measured on the vm
  (release, synthetic grids): flat 960x540 grid
  ~2.5ms, flat 1920x1080 ~32ms, worst-case noise
  several times that -- so a shipped version must
  downscale to <=540p before detecting, where the
  detector is a few ms. the real cost is capture:
  ~8MB/frame copy at 1080p plus gpu->cpu sync, and
  the privacy shape is the worst of the three --
  pixels in memory are screen content even if
  discarded, screenshot-shaped. verdict: opt-in only
  ever, region-limited (foreground window / around
  the pet), 0.5-2hz, buffer reused and zeroed, no
  storage/transmission, pet's own window excluded,
  and only if uia coverage on oz's apps proves
  insufficient. not in this slice.

config: `[pet] surface_perching = off | window |
uia`, default `window`, labelled in the behaviour
registry window under cat-perch with the privacy
shape spelled out. default justification: window
edges reuse already-shipped geometry-only probing, so
perching is on with zero new observation of other
apps; uia text lines are oz's stated preference but
probing another process's accessibility tree is a new
kind of observation with perf/hang risk, so it is one
explicit step up (keyboard-transform precedent).
unknown values fall back to window, never to uia -- a
typo must not opt anyone in. manual preview with
`off` still previews on window edges (explicit ask);
uia probing never starts without the opt-in.

behaviour: `cat-perch`, module-declared and merged
into the registry window (no core/contracts/shell
seam needed -- window rects, caret and uia are all
module-reachable -- so this publishes on the la.pet
module channel, snapshot does not bump; ids/params
stable for a later core move). probability persists
in `behavior_params` (`cat-perch.probability`)
because core `action_weights` parsing drops ids core
does not know; cooldown/duration params as usual,
plus `cat-perch.loaf` (loaf share %, default 35) and
`cat-perch.tail` (hang length scale %). registry
weight 1.1, cooldown 120s, duration 18-60s sampled
(defaults tacitus inference). idle sampler rolls on
its own 4s gate so follow/wander modes perch too;
reduced motion / ceremony / fullscreen / exclusive
act / carry / drag all stand it down, poke/drag/
explode/cursor-arrival end it.

seat + avoidance: seat centre = edge y minus seat
offset (0.44 body sitting, 0.40 loaf, from the core
silhouette base), sitting/loaf aligned on the edge,
facing the viewer. scorer hard-rejects seats covering
the cursor (inflated body + centre radius), covering
the typing caret (`GetGUIThreadInfo` rect, geometry
only; uia selection rect when opted in), uia seats
inside the focused element (active input -- where oz
is typing), and seats occluded by a front window;
then preference: text line > element bottom > image
edges > window top > taskbar > element top > window
bottom > work-area, foreground bonus, end-adjacent
bonus (tail hangs off the end into open space),
travel cost, cursor comfort, jitter. while perched,
revalidation every 1.5s follows small window
movement, leaves on surface-lost, and vacates if the
caret arrives under the body; cursor reaching the
body hops him off away from it.

tail drape: capsule chain from the sitting tail root
out to the edge side, over the lip, hanging below
the edge line under gravity -- sway grows toward the
tip, tip curls in and dissolves into glyphs. blend
grows/shrinks the hang on arrival/leaving; the
ground-curl tail fades under a mask on the drape side
so he never grows a second tail.

privacy: geometry only, local only. segments live in
memory for the decision and are dropped; nothing
perch-shaped enters ini (except the config key),
snapshot, logs or network. diagnostics/debug line is
fixed vocabulary -- mode, state, edge kind, candidate
count, probe ms/nodes -- no coordinates, source keys,
titles or text; tests feed distinctive geometry and
assert none of it appears (`DescribeForAudit`, same
shape as the keyboard transform audit).

owed on device: perch feel (seat alignment, tail
drape read, end-seat preference), uia cost/coverage
on oz's real apps (diagnostics probe_ms/nodes;
dia/electron trees are the risk), whether default
should flip to uia once cost is proven, pixel-edge
capture go/no-go.

## examine-content (oz dec 21 00:45 cst idea, built)

the cat finds a block/chunk of content on screen
and examines it like a mouse: approach the block
edge, stare/curious, paw tap/bat the edge, rub
against it, knock attempt, settle. module-declared
behaviour `examine-content` merged into the
registry window (cat-perch shape: probability in
`behavior_params`, no core/contracts/shell seam,
module channel). registry weight 0.9, cooldown
150s, duration 10-20s sampled (defaults tacitus
inference); params `examine-content.taps` (1-5,
default 3), `.rub` (phase inclusion %, default
60), `.knock` (default 35), plus enable/
probability/cooldown/duration and the shared
`[pet] surface_perching` source switch surfaced
in its settings.

targets reuse surface-perching edge segments
exactly: window edges by default, uia text-line/
bubble/image block edges only under
`surface_perching=uia`. geometry only, local only:
bounding rects + control types, text and names
never requested, segments in memory for the act
then dropped, nothing logged/persisted/transmitted
(audit line is fixed vocabulary: mode/state/edge/
phase/counts/probe cost). taskbar/work-area are
furniture, never content. scorer prefers text
lines > element bottom > image edges > window
edges, corner contacts over mid-edge; hard-rejects
targets covering/near the cursor (body, centre and
paw-point radii), covering the typing caret, any
paw point or body overlap with the focused element
(active input -- stricter than perch), and occluded
seats. contact geometry is PetContact: centre is
placed so the cat-poke paw endpoint lands on the
block edge point; gaze locks the edge while
examining; heading faces the block (SE/SW sitting)
so the paw side is toward it. sequence over act
progress: approach (staging off the block) ->
stare (cat-curious pose) -> taps (cat-poke cycles,
one per tap) -> rub (cat-rub) -> knock (cat-knock
swing) -> settle; rub/knock at 0% skip their phase.
the knock is visual only -- it never clicks, drags
or moves anything on screen, and the cursor is
never touched. cursor arriving at body/paw point,
caret/focus arriving at the block, surface loss,
poke/drag/explode/ceremony/fullscreen/reduced-
motion/editor-off all end it; perch and examine
never run together. idle sampler on its own 4s
gate like perch; manual preview previews on window
edges when `surface_perching=off`, uia only under
the opt-in.

owed on device: examine feel (approach/stare/tap
timing, paw-on-edge read, rub/knock share), block
choice quality on oz's real apps in window vs uia
mode, whether weight/cooldown defaults are right.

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
- click gating purpose on desktop beyond the dec 19
  ungating ruling (oz detail pending)?
- keyboard pet defaults (probability/cooldown/
  burst) + chip feel on device? mechanism decided
  raw input, opt-in default off (built, above).
- toy present whenever pet is out: right default,
  or acts-only? (shipped present + toy_enabled)
- limbs: window growth vs reach clamp at full
  extension (build slice, above)? paw-held carry
  default once limbs land, or mouth anchor stays?

## inventory drift notes (web, 2026-12-19)

- PET-BATTERY.md says floating pet pointer-events
  none; code sets auto (out-of-cage clicking).
- affinity is multiplicative per key in code, not
  the doc's additive formula. port follows code.
- guide states include builder (6), doc lists 5.
- any scatter increments scars, not only 5-poke.
- some theme motion labels have no draw branch.

## dnd/tray churn (oz dec 21 2026)

windows dnd rapid-toggled while music played, stayed on while
the pet chased the toy (paused), turned off when the pet
stopped; tray clock doubling, dnd/speaker icon bursts. no
smtc/toast/focus-assist posting exists in the deck. root
candidate: the particle window covered the whole virtual
screen, topmost, for as long as any trail/sparkle lived
(footfall puffs chasing, audio sparkles playing) -- a
monitor-covering topmost window is what windows automatic
dnd's fullscreen-app rule looks for. fix: particle window is
the live-particle bounding box (core PetParticleBounds,
quantized), hidden the frame empty, WS_EX_TOOLWINDOW.
same-class churn guards: module-window topmost reassert only
on bit-lost/foreground-change/60s heartbeat (was every pinned
window every second; reasons + count log), appbar ABM_SETPOS
only when the approved rect changed (breaks the
SETPOS -> ABN_POSCHANGED -> reposition self-loop; suppressions
counted), tray approvals text change-only. device check owed:
dnd steady while playing/chasing, tray clock single.
