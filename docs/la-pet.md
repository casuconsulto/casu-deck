# la.pet

la.pet is tacitus on the desktop: a sentient glyph smudge, mostly
cat, with dog-like toy features, living in a transparent overlay
that never steals focus. click the body to poke him, drag him to
move his home, right-click for the menu. throw the toy and he may
chase it, catch it mid-flight, carry it around, and drop it near
your mouse. poke him enough and the click ladder unlocks acts;
leave him alone and he idles, loafs, perches on window edges, and
examines blocks of screen content like they might be mice.

he is the desktop version of the web tacitus pet, and full web
parity is the target. the web source of truth is `themes/pet.js`,
`themes/PET.md`, `themes/PET-BATTERY.md`, `themes/COMPONENTS.md`,
`themes/selector/components.mjs` (the settings schema), and the
pet tests; the parity inventory below tracks feature by feature
what has crossed over, and drift notes at the end record where
the web docs and web code disagree. settings live in the theme
window's pet tab, and every behaviour's probability is editable
in the behaviour registry window.

built: the overlay, glyph cloud, eyes and gaze, follow modes,
click ladder, idle acts, battery, palettes, toy with chase,
carry, shrink, and mid-flight catch, explode, jet trail, act
stacking, audio reactivity, visualizer forms, the keyboard pet,
cat behaviours, forms and movement components, directional
locomotion, surface perching, and examine-content. planned:
per-app behaviours, scroll-follow, guide states, limbs, and a
settings sync endpoint. each section below says which it is.

## model

- la.pet is a monorepo lane and, since, the first loadable module:
  window/canvas/toy/particles in `modules/la.pet/`
  (`CasuDeck.LaPet.dll`, contracts + core only, code-only windows),
  hosted by the shell module host in a collectible load context with
  bundled-artifact fallback (`modules/la.pet/` in the deck zip, no
  compiled-in duplicate). the pet domain lives in the module whole
  since core-extraction step 2 (dec 27 2026): behaviours, forms,
  settings resolver, preview, and the parametric act schema moved
  out of `wpf/Laplaya.Core/Pet/` into `modules/la.pet/`, so a
  pet-domain change publishes on the module channel without a
  snapshot. la.palette's preview sub-mode and la.themes'
  action-probability editor read pet data through la.broker
  capabilities (`pet.preview`, `pet.action-weights`; contracts
  `PetContracts.cs`), never a reference; pet generation down names
  absence in both surfaces. `[pet]` settings rows still render from
  the core options registry until row registration moves (spec
  step 8), and pet commands are module-declared only until
  declared-descriptor persistence lands (spec step 3), so pet.*
  palette/bar/keybind rows exist while la.pet loads. shell wiring
  is `wpf/MainWindow.Modules.cs`. commands `pet.toggle`
  / `pet.settings` / `pet.poke` in the one command registry
  (palette, cheat sheet, bar button eligibility, bindable keybind
  rows all derive from that; no default chord shipped, rebindable in
  palette/options like every command).
- pure web logic is ported, not reimplemented from memory: battery
  normalize/behaviour, the 39-entry behaviour registry (38 web
  entries generated from pet.js lines 794-847 at port time to avoid
  transcription drift, +1 desktop-invented toy-carry), sampling,
  palettes (exact ramps), settings normalize/migration, motion
  springs, emission rate. shell owns windows, timers, http,
  rendering.
- the pet is the sentient glyph smudge, not the plushie. home = a
  docked spot on the desktop (drag to move, persisted
  `[pet] pos_x/pos_y`); out-of-cage = free-floating over the work
  area.

## overlay window (desktop specifics)

- transparent, borderless, `ShowActivated=false`,
  `ShowInTaskbar=false`, `Focusable=false`: never steals focus,
  never appears in alt-tab/taskbar.
- click-through everywhere except the pet body: a near-invisible
  body-core ellipse is the hit area (0.50x0.44 body units, retuned:
  the tail-to-ear ellipse ate clicks meant for the app below).
  WM_NCHITTEST answers HTTRANSPARENT outside the ellipse (body,
  wrap mirror, toy disc), so clicks pass to the app below even
  where glyph/orbit pixels are painted -- per-pixel alpha alone
  ate those clicks (oz dec 30 2026). particle window and toy
  mirror pass everything (WS_EX_TRANSPARENT). click on body =
  poke (click ladder); right-click body = menu. a quick
  click+drag starting on the body drag-selects in the app
  beneath him (oz dec 30 2026: "i definitely can't start a
  click+drag to select if he is over text"): the press is
  withheld until movement crosses 12dip, then replayed at the
  original point via SendInput with every pet window
  HTTRANSPARENT, so selection starts where the press started
  and the cat is untouched. to carry him home instead: hold
  the body still 180ms (squash ramps over the hold, move
  cursor on engage) then drag, grab the top of him (scruff
  band, immediate), or alt+drag; inside the room, drag
  carries immediately. the wrap mirror copy carries too.
  named limits: a drag-select starting on the top of him
  carries him instead;
  a drag-select slower than the hold time under the threshold
  reads as a hold and grabs him; replayed input is flagged
  injected, so elevated (UIPI) windows and apps rejecting
  injected input won't see it. toy grab is unchanged
  (immediate).
- wrap split-body keys on the body extent (0.62 body units),
  not the 1.6x field-margin window: mirroring on the window half
  rendered the orbit/cloud margin opposite as a second partial
  cat while the body was ~fully onscreen (oz dec 30 2026,
  "100% left, 75% right"). mirror rendering clips to the body
  extent; visible body fractions across both copies sum to 1.

  glyphs alone would be too sparse a hit target, hence the ellipse.
  `[pet] click_through=true` (palette `pet.click-through`, context
  menu, theme-window pet section) makes the whole body pass clicks
  through to the app below AND still count as pokes (: a WH_MOUSE_LL
  observer pokes on body left-downs without consuming them; injected
  input ignored). drag/menu need click-through off; `pet.poke`
  always pokes. pet/toy/particle/bar windows carry explicit
  WS_EX_TOOLWINDOW with WS_EX_APPWINDOW cleared so none of them
  appear in alt-tab -- `ShowInTaskbar=false` alone was not enough.
- always-on-top: **explicit new exception** to your rule (topmost
  not default except irc/prompt/palette/click-outside/cast), by your
  request for a desktop pet. named in
  `WindowTopmost.DefaultPinned("pet")` with the reason. shell-owned
  since hot-swap tier 2: the pet registers its windows
  (body/toy/particles, all `DefaultPinned=true`) with
  `ModuleWindowRegistry`, which tracks pin intent per window
  (descriptor default, moved only by explicit `SetPinned`) and
  reasserts z-order -- `SetWindowPos(HWND_TOPMOST,
  SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE)`, focus never moves -- on register/`SetPinned(true)`
  immediately (swap/handoff) and on the registry's existing 1s poll
  for every pinned visible window.

  topmost is not set-once (pet hidden behind maximized Dia; a window
  that fell out of the topmost band stayed buried). decision is pure
  core (`WindowTopmost.Decide(pinned, visible, ceremony,
  fullscreenHidden)`, unit-tested transitions). it must never cover
  the passkey ceremony: the ceremony topmost-drop
  (`UiThread.DropTopmostAsync`) enumerates
  `Application.Current.Windows` plus the registry's registered
  windows and clears `Topmost`, restoring after; the poll reassert
  is gated off for the whole ceremony and resumes on the first poll
  after, which also rescues windows registered mid-ceremony or
  missed by the restore set (they start unpinned, intent intact).
  wpf test pins the overlay defaults + enumeration membership.
- multi-monitor + dpi: movement bounds = work area of the monitor
  containing the pet centre (`Screen.AllScreens` working areas,
  converted to dips); cursor read in physical px, converted by the
  window dpi scale. wander/follow/chase clamp inside that work area
  (taskbar excluded), the desktop equivalent of the web viewport
  clamp.
- fullscreen apps: `[pet] hide_on_fullscreen` (default true) steps
  aside when the foreground window covers its whole monitor, is not
  maximized, and is not a deck window (same probe shape as approvals
  respect-fullscreen; both probes share the core verdict
  `WindowTopmost.IsFullscreenForeground`), restores when it ends.
  maximized is excluded via win32 `IsZoomed` (rect-only probe read
  maximized Dia as fullscreen and hid the pet; true fullscreen
  video/F11/games are not maximized and still hide it). while
  fullscreen-hidden the topmost reassert is gated off; the show on
  fullscreen end reasserts on the same poll tick. probe failure =
  not fullscreen (show, never silently swallow the pet).
- home position persists; size `[pet] size_px` (64-400, default
  150), float size scales by `float_size` % while out.

## settings model, and the sync gap

- web persistence (verified): cookie `casu-components` on
  `.casuconsulto.click` = `{v:1, settings:{pet:{...}}}`,
  localStorage mirror `casu-components-settings` read only if the
  cookie key is absent. **no server endpoint exists** for settings
  (components.json is a get-only manifest). clicks/scars/eggs are
  per-origin localStorage, not synced even across subdomains.
- desktop persistence: ini `[pet]` section, same keys in snake_case,
  same defaults, same ranges, same legacy migrations (`zoom_chase`,
  `probability`, `always`). settings in app: the theme window's pet
  settings tab (pet settings belong in the theme window, not
  options; `pet.settings` and the pet context menu open it there,
  options carries only a pointer), every `[pet]` registry row
  searchable + live-applied. ini-only would be unfinished; nothing
  here is ini-only except written state (clicks/scars/pos), which is
  excluded from the options registry with reasons.
- sync: **same keys, defaults, and ranges; no shared store.** no
  store exists to sync through, so progression is per-surface
  today. routes to real sync, in preference order: (1) a small
  settings endpoint storing the `{v:1,settings:{pet}}` shape, web
  and desktop both read/write; (2) manual export and import of
  that json; (3) embedded webview cookie read, fragile and last.
  clicks and scars progression would need its own field in any of
  those.
- action probability editor: nested expandable pane
  in the theme-window pet section, 51 sliders 0-300% step 10 with %
  readout (`*` = changed, text not colour), filter field, reset-all,
  capped scroll, only changed values persist to `action_weights`
  (100 pruned, unknown dropped). 0 disables everywhere except
  explicit manual `pet.poke` (palette/keybind; body clicks are not
  manual, web manual-api parity). its home is the theme window pet
  tab; the editor component (`PetActionWeightsEditor`) is
  la.themes' own surface over the `pet.action-weights` broker
  capability (the old la.options link-compile is gone).
- act stacking: clicking never interrupts a running act. concurrent
  acts compose (offsets/rotation sum, scale multiplies, droop/amp
  max, overlays layer, shape/glyph morph = last in stack), each own
  clock, expired drop out, same act refreshes. cap
  `[pet] act_stack_cap` default 5. exclusive kinds run alone and
  clear the stack: explode (body is glyphs in flight), scatter
  (whole-cloud fling + scar), nap (sleep state), melt (whole-form
  reform). poke flinch is an impulse layered over anything.
  idle/wander sampling may add under the cap.
- idle ungating: click gating serves a different purpose on the
  desktop, so idle, wander, and autonomous pools ignore
  `minClicks` entirely; battery, cooldowns, and the probability
  editor still govern. the click ladder remains for
  click-triggered acts. the idle pool is 21 acts at clicks=0,
  idle chance in the module (`IdleChance`, neutral ~0.32 per 4s check),
  simulated mean act gap in the 12-45s band at defaults
  (test-pinned), and chase is not the majority. spin is a full
  turn; hop and wave amplitudes are raised.

## toy carry and shrink

the pet picks the ball up and carries it around. the ball is a
bunch of characters switching around; unused, it shrinks, and
used again, it expands. core state machines in `PetToyCarry.cs`,
shell wiring in `PetWindow`.

- entry points: (1) sampled act `toy-carry` — new registry entry
  (39th, desktop-invented), not a toy-fling extension, so the
  probability editor weights/disables carry separately from flinging
  (slider appears automatically; 0 disables carry everywhere, fling
  untouched). idle+click pool, minClicks 13 for the click ladder,
  weight 1.1, cooldown 90s, affinity energy/pace/calm.

  wander mode force-includes it in the wander-play pool (idle check
  is skipped there); follow mode gets carry via catch only. sampled
  = he goes and fetches the toy (seek, `toy_carry_seek_secs` 20 hunt
  limit), picks it up on arrival. (2) after a thrown-toy catch,
  pickup instead of the re-fling with probability `toy_carry_chance`
  45%, battery-tilted (energy/pace up, droop down), scaled by the
  toy-carry editor weight; editor 0 = never.
- carry is state, not an act-stack slot: it rides under stacked acts
  (hop while carrying composes), never hogs the cap. exclusive kinds
  (explode/scatter/nap/melt) drop the toy first. toy-fling sampled
  mid-carry flings it out of his mouth. user grab/throw wins
  instantly (release on drag start, no tug-of-war); `pet.toy` recall
  cancels a carry/seek; click poke while carrying drops it with
  `toy_carry_poke_drop_probability` 50%. reduced-motion toggle / toy
  disable drop it in place; fullscreen hide pauses carry + shrink
  timers (frame does not run), resume continues.
- carried shape: toy rides at the lower-front mouth/edge anchor on
  the facing side, damped spring so it lags/swings while he moves,
  wanders, or chases. glyph churn denser while carried + double ring
  as the carried cue — shape, never colour-only. click-through
  unchanged: only the toy body is grabbable, exactly as before.
- drop outcomes sampled at pickup from relative config weights: near
  mouse 45 (fetch delivery — he carries it to the cursor), at home
  25, mid-wander 30 (roam target picked at pickup); all-zero weights
  fall back to wander. carry duration sampled `toy_carry_min_secs`
  8.. `toy_carry_max_secs` 22; arrival drops arm only after a
  quarter of the carry (a catch that starts near the mouse still
  gets carried a while), the clock drops it wherever he is. drop
  keeps a little swing velocity, then ordinary toy physics settles
  it.
- shrink/expand: unused toy shrinks after `toy_shrink_after_secs` 90
  grace, over `toy_shrink_secs` 180, to `toy_shrink_floor_pct` 40%
  of `toy_size_px` (smoothstep easing; ring + sparkle remain at the
  floor, never lost, still grabbable). any use expands back over
  `toy_expand_ms` 800: grab, throw, chase, seek, carry, catch, toy
  acts (pet attention), recall. floor 100 disables shrinking.
  reduced motion = instant both ways, no pulse. shrink timers pause
  while hidden/fullscreen.
- all values above are `[pet]` config + options rows, live-applied,
  nothing hardcoded; every default in this section is an inferred
  default, labeled as such in options help + ini.example.
- acceptance: idle/click carry act fetches + carries + drops near
  mouse /home / mid-wander over a few carries; thrown toy catch
  sometimes becomes a carry; grabbing the carried toy releases
  instantly; poke sometimes drops it; explode/nap drop it first; toy
  left alone ~5 min sits at floor size with ring + sparkle,
  grab/recall expands it; editor toy-carry 0 = never carries (fling
  still works); fullscreen hides pet + toy mid-carry and resumes
  sane.

## toy mid-flight catch

the pet catches the ball mid-flight when it is thrown directly
at him, instead of waiting for it to settle. a thrown toy (speed
> 260, drag moved > 24) rolls `toy_chase_probability` 65%,
battery-tilted, to chase; the settled catch lands once he
reaches a slowed toy (dist < 0.75 x size, speed < 320). the
mid-flight catch shares that outcome: one `CatchOutcome`, not a
copy. core in `PetToyCatch.cs`, shell wiring in `PetWindow`.

- arm + read: every real user throw arms the catch (3s); per frame
  the trajectory is read ballistically (same gravity constant the
  toy physics integrates, segment-wise) up to `toy_catch_window_ms`
  450 ahead. only a path crossing within `toy_catch_radius_pct` 55%
  of pet size of his centre counts as thrown directly at him, and
  only above `toy_catch_min_speed` 320 dip/s (slower = the settled
  catch owns it, as before). a throw aimed elsewhere never rolls.
- verdict: one roll per throw at the first crossing read,
  `toy_catch_probability` 70%, battery-tilted like the chase
  (energy/pace up, droop down), scaled by the new `toy-catch`
  registry act's editor weight, harder past 900 dip/s (penalty
  capped -0.35). never guaranteed. catch = he lunges to meet the
  ball (movement target = toy, `toy-catch` act transform stacked),
  contact inside the radius resolves into the existing catch paths:
  hop + sparkle, carry chance (`toy_carry_chance`, editor-scaled),
  else re-fling sometimes, else the ball drops at his feet (a caught
  ball does not fly through him). miss = the ball bonks off the
  cloud (velocity reflected about the surface normal, restitution
  0.55), flinch + sparkle, then the ordinary chase/fetch roll may
  still follow the bounced ball.
- registry: `toy-catch` is the 40th entry (desktop-invented, like
  toy-carry), reactive trigger `toy` matching no sampling pool —
  never sampled idle/click, it exists so the probability editor
  weights/disables the catch separately from fling/carry. editor 0 =
  act off entirely, ball passes through exactly as before this
  feature (no bonk either), live-applied mid-flight too. probability
  0 is different: he always misses and the ball bonks off — a
  readable setting.
- guards: user grab wins instantly (drag start disarms, no
  tug-of-war), `pet.toy` recall disarms, exclusive acts
  (explode/scatter/nap/melt) and carrying never arm, reduced motion
  gets no catch lunge (throws do not fly there), expiry or slowing
  under the min speed hands the ball back to the settled catch
  untouched. debug line carries `+catch:<verdict>` while armed.
- all values `[pet]` config + options rows, live-applied, nothing
  hardcoded; every default here is an inferred default, labeled in
  options help + ini.example.
- acceptance: throw the ball straight at him a few times — mostly
  caught mid-flight with hop/sparkle (sometimes carry, sometimes
  re-fling), sometimes a bonk-off miss he may then chase; throw it
  past him and nothing changes; editor toy-catch 0 = ball passes
  through him again.

## battery: privacy and behaviour

- same public route as web:
  `https://api.casuconsulto.click/cads/latest.json`
  (`[pet] battery_url`), unauthenticated, opt-out
  `[pet] battery=false`. poll `[pet] battery_poll_mins` default 5
  (web: mount + every 5 min visible). fetch off the ui thread, 10s
  timeout, failure keeps previous params (neutral if never loaded),
  never blocks ui, never fakes. pems freeform text is planned,
  not built, same as web.
- `batteryBehavior(vector, ages)` ported 1:1: deterministic, merge
  rule latest-per-dimension (server-side in latest.json; client
  `EffectiveState` ported + tested for hosts that feed partials),
  staleness desaturation (`exp(-ageH/40)` floor 0.15), fed-vs-numb
  pairs, depression caps energy/hop, mood ladder.
- privacy: battery state is your own, already public by url on
  the web pet's terms; the desktop pet adds no new exposure. it
  sends nothing anywhere: one get of a public json. foreground-app
  detection (planned, below) stays local: process name only by
  default, titles never logged or uploaded.

## per-app behaviours (planned)

desktop equivalent of web per-page entries (`pages:[...]`, host
declares `data-pet-page`): foreground process -> scope + modifiers.

- detection: `GetForegroundWindow` + `GetWindowThreadProcessId` ->
  process name, polled on the slow tick (1s), cached. window title
  only if a rule explicitly matches on it, read in memory, never
  logged/uploaded/persisted.
- config-driven rules, no hardcoded app list as doctrine:
  `[pet] app_rules` csv of `process=scope` /
  `process=quiet|curious|normal` (exact grammar pinned when
  built). defaults, if any, are labelled inferred in ini.example.
- modifiers: quiet = no idle acts, no chase bursts, dimmer
  (fullscreen and game shape, beyond the fullscreen hide);
  curious = gaze tracks cursor harder, glance acts sampled from
  the app scope; scope = per-app registry entries (the `pages`
  field is already ported) become eligible, exactly like web page
  entries. registry entries with `pages` set are inert on desktop
  until this lands: sampled only when scope matches, and nothing
  passes a scope yet.
- privacy: process names are not logged by default; debug logging of
  the current scope only behind `[ui] show_debug`.

## perf budget

- render: vsync loop (`CompositionTarget.Rendering` +
  `PetFrameClock`; dec 28 2026 skippy walking -- the 33ms
  dispatcher timer was a 30fps ceiling with jitter, and 16ms
  beats against vsync). active (moving/acting/exploding/
  dragging) = every vsync, idle sitting = half rate (~30fps,
  no new idle cost), hidden = unsubscribed. dt capped 50ms,
  no floor; locomotion spring substeps <=1 frame and
  gaze/cursor smoothing is dt-scaled, so trajectory is
  frame-rate-independent. 28x28 glyph grid cap regardless of
  size, void cells skipped, brush cache quantized by
  hue/sat/light/alpha, formatted-text cache per glyph+brush, blocks
  palette drawn as alpha rects (web perf lesson: block glyph text is
  the slow path). frame work is bounded ~400 glyph draws worst case.
- glyph trail (walking and zoomies = paw-contact puffs at
  footfalls, comet keeps the jetstream; dec 30 2026 zoomies
  jetstream glyphs landed 340-1060dip from the step and bounced
  into past/future steps): cap `[pet] particle_cap` 90,
  jet rate cap 80/s, adaptive shedding on frame time (>25ms half,
  >40ms quarter) in core `EmissionRate`; one batched OnRender in the
  shared particle window, no per-particle layout, blocks palette
  alpha rects. explode glyphs (~frame size) draw in the same window;
  particle window hidden when nothing lives. explode counts as
  active (every vsync), spring substepped <=1/240s
  frame-rate-independently, and particle-window bounds are grow-only
  during the act (converge never resizes/origin-shifts the layered
  window per frame; dec 28 2026 rebuild shake/lag). trail/sparkle
  bounds use hysteresis (`PetParticleBounds.Hold`) for the same
  reason. footfall puffs backdate to where the paw landed inside
  the frame interval (centre/heading interpolated by footfall
  fraction, catch-up capped at the last 80ms after a hitch), and
  gait phase advances by actual ground distance, not smoothed
  speed (dec 28 2026 puffs desynced from footsteps).
- idle cost: hidden pet = rendering unsubscribed, timers stopped.
  shown but still = half-rate vsync frames (breathing/blink/gaze
  still animate). battery poll is one small get per 5 min.
- reduced motion: `[pet] reduced_motion` = still frame, no
  float/wander/idle acts, redraw on poke/settings/battery; battery
  still modulates the still frame. (web reads
  prefers-reduced-motion; desktop has no equivalent signal casu-deck
  reads today, so it is an explicit setting; wiring the windows
  animation setting is an open question.)
- protanomaly: state is never colour-only. mood/acts read through
  shape, motion, glyphs, droop, sparkle presence; colour is
  decoration. no status colour coding exists in the pet to fix.

## parity inventory

web feature, desktop equivalent, and state. built rows say so;
numbered rows are the original build order, kept as inventory;
planned rows are planned, and `-` is not applicable on desktop.

| web feature | desktop equivalent | state |
|---|---|---|
| glyph-cloud body, density field, hash cells | petcanvas 28x28 grid, same field shape | 1 |
| eye holes carved, gaze cursor | eye holes + global cursor gaze, smoothed | 1 |
| gaze toy priority (toy moving) | toy wins gaze while dragging/moving, cursor otherwise | 2 built |
| blink (battery blink rate) | blink period 240/blink | 1 |
| poke flinch, click ladder 3/5/8/13/21/34 | poke + persisted clicks, minclicks gates | 1 |
| 5 quick pokes scatter + scars (cap 12, orbiting) | same, persisted scars; orbiting glyphs differ per slot (theme-ramp glyphs, reshuffled on acts + slow time bucket, per-slot palette/battery hues retained) | 1 |
| 5 quick pokes floating = explode-teleport | guaranteed explode (editor 0 blocks, manual wins) | 2 built |
| 38-entry registry, affinity-weighted sampling | ported registry + sampler, multiplicative affinity; +13 desktop toy-carry/toy-catch/cat = 51 | 1, toy follow-ups |
| act rendering: hop/wave/spin/nap/yawn/hiccup/scatter/echo/melt/shrink/loop/dive/flinch | transform/density approximations per kind | 1 |
| glyph acts ♥/★/♪, shape masks heart/star/moon/spiral | glyph overlay + shape mask morph | 1 |
| sparkle burst, constellation, glyph-rain, nap z | overlays | 1 |
| toy-fling / hub-toy-showoff (toy acts) | real toy fling; hub-toy-showoff eligible on desktop | 2 built |
| chase/comet float acts | chase burst movement | 1 |
| idle acts (4s check, 20s quiet, energy/pace chance) | timings kept, chance retuned + pool ungated by clicks; cursor motion does not reset idle on desktop | 1, retuned 2 |
| follow modes off/sometimes/wander("always")/follow("always follow") | same values + labels in options | 1 |
| chase probability/speed/cooldown, float size sliders | same keys/ranges, live | 1 |
| wander decisions chase/play/rest/roam, battery-tilted | ported decision + targets, work-area bounds | 1 |
| scroll-follow + scroll intensity | no page scroll on desktop; candidate: wheel-over-pet / foreground scroll detection. settings keys kept for parity, act disabled until designed | 3 |
| explode actual frame glyphs, radial scatter, reassemble elsewhere, no fade | core plan/step ported slice 2 (slice 1 spec wrongly claimed already ported; only EmissionRate was) + fullscreen click-through particle window, frame snapshot from petcanvas, body hidden whole act, final reassembled frame then same-tick restore | 2 built |
| explode-idle spontaneous | idle pool (weight 0.25, cooldown 0) + wander pool force-included, teleport excluded there (web) | 2 built |
| jet-stream trail: gravity, bounce viewport/panes, density + speed threshold | shared particle window, density 100 / threshold 3 defaults (desktop retune from web 5, inference: ordinary chase/wander must visibly shed), cap `[pet] particle_cap` 90, 80/s, shedding >25ms half >40ms quarter; walking trail = paw-contact puffs at footfalls, jetstream only for comet | 2 built, trail reworked |
| glyph physics off/bounce/full, page-element rects, wobble | desktop panes = visible top-level window rects via EnumWindows (rects+hwnd only, titles never read), innermost-wins, pass-through pane under pet; full = bounce + impact sparkle (cannot wobble other apps) | 2 built |
| glyph palettes: theme/ascii/blocks/braille/binary/hex/katakana/runes/symbols/custom + 16 gigglebitch exact | all 26 options, exact ramps, custom sanitize | 1 |
| theme palette = per-theme ramp (24 themes) | theme resolves to full-ascii until deck themes land (themes spec); named gap | 3 |
| glyph rotation 0-200% | band rotation ported | 1 |
| action probability editor 0-300%, reset, only-changed persist | 51-slider expandable pane (incl toy + cat acts) + filter + reset-all, only-changed persist | 2 built |
| settings pane (schema-driven, expandable) | options pet group expandable, registry rows | 1 |
| settings persistence cookie/localstorage | ini [pet], same keys/defaults; no shared store (named gap) | 1 |
| battery behaviour, staleness, mood, failure neutral | ported 1:1, same url, 5 min poll | 1 |
| per-page entries (6) | per-app scope design above | 3 |
| page click triggers (22% page pool), empty-click tap pool | desktop: click on pet only; global click hooks are invasive, not planned | - |
| theme-responsive features (24 themes: toy/glyphs/motion/accessory) | deck themes spec owns palettes; pet consumes when it lands | 3 |
| toys per theme, drag/throw physics | one desktop stray-glyph toy, larger (`toy_size_px` 56 default, big enough to never get lost), own grabbable overlay window (particles stay click-through), drag/throw in work area, present whenever pet is out, idle sparkle, `pet.toy` recall + auto-recover if it leaves the work area; thrown toy may be chased (`toy_chase_probability` 65 default, battery-tilted, catch = play beat then return) | 2 built |
| toy carry + shrink (no web equivalent) | sampled `toy-carry` act + after-catch pickup (`toy_carry_chance` 45), carry state under the act stack, spring lag/swing at mouth anchor, denser glyph churn + double ring, drops near mouse/home/mid-wander (weights 45/25/30), user grab wins, poke may drop, exclusive acts drop first; unused shrinks to `toy_shrink_floor_pct` 40 after 90s grace over 180s, expands on use over 800ms | follow-up built |
| guide states setstate idle/listening/thinking/speaking/error/builder + caption | deck prompt/voice surfaces could drive it; no desktop host yet | 3 |
| keyboard poke (enter/space focused) | pet never takes focus; palette pet.poke + bindable keybind instead | 1 |
| reduced motion still frame | [pet] reduced_motion setting | 1 |
| hidden tab pause | hidden pet stops timers; fullscreen hide | 1 |
| home-layout holder while floating | home spot is just a position; no layout to hold | - |
| egg (trackist konami/clicks), theme-selector easter egg | web-host specific | - |
| single running act (web) | desktop acts stack/compose, cap `act_stack_cap` 5, exclusive explode/scatter/nap/melt | 2 built |
| minClicks gates idle pool (web) | desktop autonomous pools ungated, click ladder kept for click acts | 2 built |
| keyboard transform while typing | opt-in glyph keyboard, raw-input observer in shell, keycaps via contracts, app-bar chip + ceremony/fullscreen auto-off; section below | built |
| toy mid-flight catch (no web equivalent yet) | direct throw read ballistically (`toy_catch_window_ms` 450, radius 55% of size, min speed 320); verdict `toy_catch_probability` 70 battery-tilted + toy-catch editor weight (0 = act off, pass-through); catch lunges into the shared catch outcome (hop/sparkle/carry/re-fling), miss bonks off + flinch then chase may follow; user grab wins, reduced motion no lunge | follow-up built |
| limbs / hands / arms | design only, later iteration below; no code | later |
| cat behaviours | pet mostly cat (glitch cat), dog toy features stay; cat act set in registry, section below; web relayed separately, shared ids mirror | follow-up built |
| audio reactivity | la.playa post-eq analysis bands via host contracts seam; bass bob, mids churn/density, highs sparkle, beat hop, level brightness; pause decays; web parity relayed, shared names audioReactive/audioIntensity | follow-up built |
| visualizer forms | viz-spectrum/scope/spectrogram/waveform glyph-field acts mirroring la.playa modes, eye holes + palette + battery persist, editor-weighted, audio pool only | follow-up built |
| dataset debug attrs | [ui] show_debug-gated log lines only (act/mode/battery/particles/toy), hidden default, no titles ever | 2 built |

## acceptance

### the base pet

overlay + glyph cloud + eyes/gaze + follow modes + click ladder +
idle acts + battery + palettes + options pane + tray/palette toggle
+ persistence. acceptance: pet visible at home; clicks pass through
corners, body click pokes; drag moves home and persists; ladder acts
unlock; sometimes/wander/follow move as labelled; palette change
applies live; passkey picker opens uncovered with pet out;
fullscreen app hides pet; tray check state matches.

### explode, trail, toy, stacking

explode renderer (fullscreen virtual-screen-union particle window,
click-through always via WS_EX_TRANSPARENT, topmost named exception,
ceremony drop + fullscreen-hide cover it, reduced motion = no
explode; actual frame glyphs radial-scatter and reassemble elsewhere
in the work area, ~3400ms registry duration, no fade seam), jet
trail + window-rect panes + full-physics impact sparkle, toy + toy
gaze + thrown-toy chase, action probability slider editor, debug
attrs behind show_debug, act stacking, idle ungating/retune.
acceptance: 5 quick pokes floating explode-teleports with no fade
seam and reassembles elsewhere; explode-idle fires on its own
occasionally; trail visibly sheds on ordinary chase/wander at
defaults and bounces off windows; toy drag/throw/chase/catch, recall
finds it; editor 0 disables an act everywhere except manual
pet.poke; clicking during an act stacks instead of interrupting;
idle acts land every ~15-40s at clicks=0; passkey picker uncovered
with particles out; fullscreen hides pet + particles + toy.

### planned

per-app scopes and modifiers, scroll-follow desktop design, theme
palette from deck themes, guide states from prompt and voice, and
a settings sync endpoint. the keyboard pet is built. acceptance
per the designs above; privacy: titles never logged or uploaded,
verified by log audit.

## audio reactivity and visualizer forms

audio reactivity is a mode in the pet: bobbing, colours, and
churn animate from what the music is doing. the source is la.playa
for now; system-wide is the later swap. behaviours can also turn
him into the la.playa visualizers as a glyph field, with his own
flair.

- data path, no second fft: daemon analysis tap (go/internal/audio,
  post-eq actual output, direct + stream both ride the mixer tap) ->
  shell AnalysisPoller (existing, eq/visualizer) ->
  AudioBandPublisher (refcounted, ~20fps cap, bands 64 scope 128,
  polling only while a module subscribes) -> contracts
  AudioBandsFrame via IModuleHostContext.SubscribeAudio -> la.pet
  PetAudioMapper (core, pure). module boundary is the seam:
  system-wide later swaps the publisher source (wasapi loopback,
  local analysis only, nothing stored/transmitted, opt-in) behind
  the same frame shape; pet code does not change.
- bands: bass <250hz, mids 250-4k, highs >4k mean spectrum ratio;
  level from rms. smoothing fast attack / slower decay; beat = bass
  onset impulse decaying. pause/silence/mute: frames keep arriving
  playing=false, params decay to normal pet, never snap; stale
  frames (>0.6s) decay too.
- mapping: bass -> bob amplitude, mids -> glyph churn + density,
  highs -> sparkle rate, beat -> hop impulse, level -> brightness.
  motion/density carry the read; colour is never the only channel
  (protanomaly). battery mood composes underneath, audio modulates
  on top.
- settings: `[pet] audio_reactive` default true, `audio_intensity`
  0-200 default 100, live rows with slider/current/default. shared
  web names audioReactive / audioIntensity, shared both ways.
- reduced motion: no bob or hop (the vestibular part);
  churn, density, and sparkle at reduced strength — texture, not
  travel.
- visualizer forms: registry acts viz-spectrum /viz-scope /
  viz-spectrogram / viz-waveform (modes mirror
  VisualizerWindow.Modes; mixer /panel / 343 are window layouts, not
  forms). sampled only from the audio pool while music plays (10s
  check, 30% roll, cooldowns 90-120s, editor-weighted, 0 disables).
  durations stay longer, because they are good to watch: module
  sampled ranges 25-60s (spectrogram 35-90s, history needs time
  to fill), inferred defaults labelled in the behaviour registry
  window, editable per act as `viz-*.duration_min` /
  `duration_max` seconds (5-180) in `behavior_params`; generic
  duration % scales on top. the core registry duration of 8-9s is
  superseded module-side (the cat-perch precedent, module channel,
  no snapshot bump); preview shows the sampled range and synthetic
  preview bands cover the whole stay.
  glyph field density from PetVizField (core, pure): spectrum
  silhouette bars + peak cap, scope trace, waveform envelope,
  spectrogram history columns.
- waveform readability: the waveform reads as a waveform, not a
  bunch of blocks. the viz viewport is body-sized and module-side
  (`PetViz.cs`):
  (half-extent 0.46 field units, outside = void, no clamp slabs) for
  every viz mode; waveform = mirrored peak-envelope area (fill fades
  toward the edge) + bright connected contour at +-height
  (neighbour-bridged envelope) + always-visible zero line, rendered
  as a glyph-weight ramp forced over palette blocks. a fixture
  test pins it:
  rendered column heights correlate >0.95 with the input envelope,
  zero line present in silence, contour brighter than fill, outside
  viewport void. eye holes persist over the field, palette + battery
  + scars still apply, then re-forms. stacking: shape-class morph,
  last morph wins, transforms compose; exclusive acts clear it.
- spectrogram encoding: magnitude reads as glyph weight, colour is
  secondary reinforcement only (protanomaly, nothing by colour
  alone). canonical ramp ".:+#%@" (void..hottest, widening
  thresholds 0.03/0.12/0.28/0.45/0.65/0.85), palette-independent so
  short ramps can't collapse classes; hue/light reinforce class
  cool->hot. viz forms past morph midpoint render deterministically
  -- no hash cull, no glyph rotation noise --
  spectrum/scope/waveform are shape-carried and get the same
  deterministic treatment. history left(old)->right(new), top = high
  freq (log bands). monochrome fixture test pins distinct bands ->
  distinct glyphs; eye holes persist over the field.
- viz anchor: viz form active = locomotion suspended in place
  (follow/wander/chase/toy/cursor targets don't drag the form;
  internal bob/churn stays). user drag moves the anchor, form
  continues there. re-form resumes movement.
- acceptance: play music, bob/sparkle/churn track it; pause decays
  to normal; viz form occasionally morphs and re-forms; editor viz-*
  0 disables forms; audio_reactive off = still.

## keyboard pet

occasionally while typing, the pet transforms into a
representation of a keyboard and animates which keys you are
pressing.

- shape: a typing burst (default 6 fresh key-downs in 2500ms,
  timing/count only) rolls `keyboard_probability` (default 50%,
  battery-tilted energy/pace up droop down, scaled by the
  keyboard-transform action-probability editor weight, 0 = never
  exactly). a failed roll needs a fresh burst after the window,
  never a re-roll per keystroke.

  morph `keyboard_morph_ms` 450 into a glyph keyboard: caps are
  glyph-density clusters -- soft-edged density per cap, gaps near
  void, board rim dissolves, no slab/outlined cells; labels ride the
  clusters dark for legibility. generic 15-unit board, 61 caps,
  layout labels from `[pet] keyboard_layout` (qwerty default; dvorak
  /colemak / qwertz / azerty data, nothing hardcoded as doctrine).

  pressed cap that frame: press depth travel + denser fill +
  underline bar + label shift -- shape/motion/density, never
  colour-only (protanomaly). eye holes persist above the board.
  typing idle `keyboard_idle_sec` 4 returns him to cat;
  `keyboard_max_sec` 60 caps one transform even while typing;
  `keyboard_cooldown_sec` 75 between transforms. inferred defaults,
  labeled options/ini; every value config with a live slider/stepper
  row (current + default shown, registry range/step).
- stacking: state under the act stack like toy-carry, registry act
  `keyboard-transform` (56 entries; trigger typing matches no
  sampling pool, entry exists for the editor). non-exclusive acts
  compose over the board; exclusive acts
  (explode/scatter/nap/melt/cat-curl) end it first; viz/shape/glyph
  morphs yield while typing; carrying/seeking blocks it. reduced
  motion: instant form, no morph, no press travel (fill + bar only).
- mechanism: raw input (WM_INPUT + RIDEV_INPUTSINK) in the
  shell (`KeycapObserver`, the keybinds-module-to-be seam), NOT
  extending the double-tap WH_KEYBOARD_LL hook. justification: an ll
  hook sits synchronously in the system input chain -- every
  keystroke waits for our callback, a slow callback delays typing
  everywhere, windows silently removes hooks past
  LowLevelHooksTimeout, and the shape can suppress keys (highest
  keylogger resemblance, av/edr bait).

  raw input is a post-dispatch copy on our own window queue: it
  cannot delay, alter, or swallow input; worst failure is missed
  events, typing untouched. registration is explicit and removed the
  moment the last subscriber leaves. perf: one wm_input per key
  event only while subscribed, fixed-struct parse into a reused
  buffer, no per-key allocation in the observer. still global key
  identity -- said plainly; the privacy shape is in what never
  happens with it.
- contracts: `KeycapEvent` (scan + extended + virtual key + down)
  via `IModuleHostContext.SubscribeKeycaps` + `CeremonyActive`,
  generation-scoped like audio. contract v2 (audio + keycap
  subscriptions); v1 modules still load, a v2 module on a v1 shell
  is refused by name at the manifest gate and the last-good
  generation keeps running. module settings rows now carry step as
  well as range.
- privacy hard lines, binding as designed: opt-in
  `[pet] keyboard_transform` default OFF; off = pet never subscribes
  = shell observer unregistered = no key observation anywhere. local
  render state only: no buffer, history, log, persistence, or
  transmission of key data ever; identity lights that keycap that
  frame and is dropped on key-up, press tail (`keyboard_press_ms`
  350), transform end, or reset -- morph-out shows an unlit board,
  never the last keys.

  burst detection is timestamps/count only, cleared when the burst
  resolves. snapshot schema carries no keyboard state. visible
  indicator: app-bar chip while observing (on the app bar, not
  attached to the pet), always-on, no disable, click opens pet
  settings. auto-off: passkey ceremony (shell ceremony gate flips
  before the picker opens, forwarding stops, form ends, chip dies;
  secure desktop never reaches raw input), fullscreen (unsubscribes
  even when hide_on_fullscreen is off), pet hidden/disabled, editor
  0.

  injected/synthetic events dropped best-effort (no device handle).
  password fields: classic win32 password edits (es_password /
  password class) excluded best-effort; browser/custom-rendered
  fields expose no reliable cross-app signal and are NOT reliably
  excluded -- imperfect, named in the settings help, ini example,
  and here.
- audit, part of acceptance: core tests feed a known sequence and
  assert none of it appears in transitions, the machine audit
  description, or pressed state after end; source scan asserts no
  key-identity-to-log/ini/file/network shape in observer, machine,
  or consumer, and no keyboard state in the snapshot schema. log
  lines are subscribe/unsubscribe/gate/phase only.
- preview: palette pet.preview.keyboard-transform forces the board
  by explicit trigger with no key observation (opt-in still owns
  typing); ceremony/fullscreen refuse by name. form affinity
  PetForms.Keyboard alongside viz.
- acceptance: options, pet, keyboard transform (opt-in) on — the
  app-bar chip appears; type a burst in any app and he
  occasionally becomes the keyboard, pressed caps dip/fill/bar; stop
  typing ~4s -- back to cat; open a passkey ceremony -- chip/form
  die before the picker; fullscreen app -- same; turn the setting
  off -- chip gone, observer unregistered (log line). layout row
  switches cap labels live.

## limbs, hands, arms (planned)

the pet can form hands, arms, or limbs sometimes, because he can
shape himself in a billion other ways. limbs are a later
iteration, planned and not built. he is a density-field cloud
that already morphs (heart, star, moon, and spiral shape masks,
glyph forms, explode and reassemble), so limbs are one more shape
he can take, not a separate character rig bolted on.

- form: glyph limbs extending from the cloud body — an arm is a
  tapered density tendril ending in a denser paw/hand blob (fingers
  = 3-4 short density prongs at full extension, only readable at
  larger sizes; at small sizes the paw blob alone reads). limbs grow
  out of the body edge and retract back into it (density ramps
  up/down over ~300-600ms), never pop. one limb at a time by
  default, two for shrug/stretch/knead. side follows gaze/facing; a
  limb never crosses the eye holes (eyes stay carved and readable,
  they are his face).
- rendering approach: density-field extension, not overlay
  glyphs. the
  body is a 28x28 density grid sampled from a field function; a limb
  is an extra field term (capsule distance field from shoulder
  anchor to paw target, radius tapering along its length, smooth-min
  union with the body field) evaluated into the same grid, so limbs
  inherit palette ramp, glyph rotation, battery droop/brightness,
  act transforms, and explode snapshot for free, and read as the
  same substance as the body.

  overlay glyphs (drawing arm-shaped text runs on top) were
  rejected: they would sit at a different visual layer than the
  cloud, break under palette/block rendering, need their own
  transform composition with stacked acts, and read as a sticker,
  not as him shaping himself. cost: field evaluation per cell grows
  by the limb count (cap 2), inside the existing ~400-glyph frame
  budget; grid stays 28x28 over a bounding box that grows to include
  the paw (cell size shrinks slightly at full reach — acceptable, or
  grid resolution scales with reach; the build picks by looking
  at it). paw target is animated in pet-local space (reach curve
  with
  overshoot/settle, same envelope family as act transforms).
- acts (registry entries, editor-weighted 0-300%, 0 disables,
  battery affinity + cooldowns like every act; all desktop-invented,
  ids chosen to mirror on web if/when it adopts them): `limb-wave`
  (calm/sparkle affinity, click+idle), `limb-reach-toy` (reach out
  and grab the toy with the paw — visual front-end for toy-carry
  pickup and the mid-flight catch: paw meets the ball, then the
  existing carry/catch outcome runs unchanged), `limb-point` (point
  at the cursor, gaze locked the same way; curious, short),
  `limb-shrug` (two stub arms up + body squash; agitation/glitch),
  `limb-stretch` (both arms out/up, long slow extension, pairs with
  yawn; droop), `limb-knead` (alternating paw presses, see cat
  section — shared act, limb rendering when limbs land, transform
  approximation before). limb acts are ordinary stackable acts (cap
  + exclusive rules unchanged: explode/scatter/nap/melt clear them,
  a limb never survives an explode — it is part of the frame glyphs
  that scatter). one limb act at a time (second limb act
  refreshes/replaces, same rule as same-act stacking).
- carry integration: while carrying, the paw holds the ball —
  carried anchor moves from mouth/edge to paw tip, spring lag/swing
  unchanged, double-ring carried cue unchanged. if limbs are
  disabled (editor 0 on the limb acts, or a future `limbs_enabled`
  switch) carry falls back to today's mouth anchor
  exactly; carry must never depend on limbs existing. mid-flight
  catch with limbs: paw extends toward the intercept, contact at paw
  tip instead of body radius (catch radius config still governs the
  trajectory read; paw reach is visual + contact point only,
  probability unchanged).
- config (all `[pet]` + options rows when built, nothing hardcoded;
  inferred defaults, labeled): `limb_reach_pct` (max reach as % of
  pet size), `limb_grow_ms` / `limb_retract_ms`, `limb_max` (1 or
  2), per-act editor weights as usual. no new probability knob — the
  editor + registry weights/cooldowns are the probability system,
  same as every act.
- reduced motion: no limb growth animation; limb acts are skipped
  like other motion acts (still frame unchanged). if a limb is out
  when reduced motion toggles on, it retracts instantly with the
  frame freeze, same as carry drop-in-place.
- protanomaly: limbs read by shape/motion/density, never colour. paw
  blob is denser than the arm (density cue), wave/point/shrug are
  silhouette changes; no colour coding anywhere in the design.
- perf caps: max 2 limbs, field terms evaluated only while a limb
  act runs or carry-with-paw is active, grid cap unchanged, no extra
  window (the pet window grows only if reach exceeds it — build
  slice decides window growth vs reach clamp; click-through must
  stay per-pixel alpha so a grown window never eats clicks outside
  the body + limb silhouette, and the passkey ceremony drop already
  covers the whole window either way).
- acceptance sketch: wave, point, and shrug readable at default
  size on hardware; reach-grab pickup and paw-held carry
  read as holding, not glued; editor 0 on limb acts = today's pet
  exactly; explode mid-wave scatters limb glyphs with the body;
  reduced motion = no limbs.

## cat behaviours

when he runs up to the mouse he rubs up against it like a cat,
pokes at it, or gets curious about it. the pet is mostly a cat —
tacitus is a glitch cat — with dog-like toy features, though some
cats do fetch. a lot of the behaviours are cat behaviours. the
toy features (chase, fetch, carry, catch) stay. the web registry
has no cat acts yet, so the ids below are the mirror names both
surfaces converge on.

- registry: 13 desktop-invented cat acts (58 entries total with
  viz/keyboard/ear), editor-weighted 0-300% (0 disables each),
  battery affinity, long cooldowns (60-240s) + modest weights
  (0.7-1.0) so the idle pool gains cat flavour without becoming a
  cat-only show; idle pool ungated by clicks as settled, act
  stacking/exclusive rules unchanged.
  - `cat-rub-cursor` (idle, 3.4s, cd 120s, calm/sparkle): runs up to
    the mouse and cheek-rubs in an arc around the cursor, sway +
    purr shiver + small sparkle.
  - `cat-poke-cursor` (idle, 2s, cd 90s, energy/pace): stops a paw's
    length short and bats at the cursor, three tap dips, sparkle at
    the cursor per tap. visual only — your actual cursor is never
    moved, ever.
  - `cat-curious` (idle, 3.8s, cd 100s, calm/sparkle): approaches,
    inspects from a distance (head tilt + sniff bob, gaze locked),
    retreats home.
  - `cat-knead` (idle+click, 3.2s, cd 140s, calm/softness): biscuit
    paws, alternating press squash. (limb rendering later, see limbs
    section; transform approximation now.)
  - `cat-loaf` (idle, 6.5s, cd 180s, calm/droop): settles compact,
    slow blink, slight droop.
  - `cat-stretch` (idle+click, 2.6s, cd 120s, droop/energy): long
    elongate + rise, pairs naturally after loaf/curl by affinity,
    not by sequencing machinery.
  - `cat-tail-flick` (idle+click, 1.3s, cd 60s, agitation):
    tail-flick equivalent, quick side flicks of the whole cloud.
  - `cat-zoomies` (idle, cd 150s, energy/pace): desktop-wide cat
    zoomies: planned multi-leg path across the union of monitor work
    areas, leg length 0.40-0.75x desktop diagonal at distance 100%,
    sharp turns (>=~60deg), wall endpoints where he runs up the wall
    (vertical climb pose), backflips off (full rotation, heading
    reversal) and lands running into the next leg. duration derives
    from path length + flips at the speed parameter, not the
    registry 2.8s.

    registry parameters in the behaviour window expandable settings
    (beside enabled/probability/cooldown/duration): distance 25-250%
    default 100, legs 2-12 default 6, speed 40-200% default 100 (=
    1750 dip/s dart cap kept; ordinary locomotion stays slow),
    persisted `behavior_params`  `cat-zoomies.distance/legs/speed`,
    only non-defaults. directional gait follows heading through
    legs; climb/flip pose owns heading; ends settle, 45% loaf chance
    on an empty stage (editor-gated). module-local planner/runner
    (`PetZoomies.cs`), comet keeps the old short dart.
  - `cat-stare` (idle, 4.2s, cd 160s, calm/glitch): sits and stares
    at the cursor, stillness is the act.
  - `bat-toy(strength, angle)` (idle, 2.2s, cd 110s,
    energy/agitation; parametric slice 1, oz dec 27 2026, subsumes
    cat-knock-toy, legacy ids alias): runs to the toy and bats it
    off whatever it was sitting on, once, on arrival. strength
    0..100 scales impulse and paw windup pose together (barely-
    touch to full send), angle is launch degrees above horizontal.
    sampled 5..100 / 5..50 per instance; editor sliders pin,
    preview dispatch sets explicitly
    (`pet-preview-act:bat-toy?strength=90,angle=35`). sampled only
    when the toy exists and nobody is holding it; user grab wins.
  - `cat-ear-twitch` (idle, 1.6s, cd 45s, calm/sparkle): ears
    move idly, the way a cat's do. one ear swivels out, holds,
    flicks
    back with a small second twitch; the other answers late and
    smaller. primary ear alternates per instance. per-ear tilt/scale
    pose fields compose with gait/breathing/stacked poses; bounded,
    settles to rest. frequency config
    `[pet] ear_twitch_cooldown_secs` default 45, editor weight still
    scales sampling. reduced motion: not sampled.
  - ambient ear layer: the ears animate ambiently too, not only as
    a behaviour. continuous per-ear micro-movement in cat and quad
    forms,
    always on under acts/gait/poses -- slow independent swivel drift
    (incommensurate periods, never metronome-synced), a brief flick
    pulse alternating ears ~every 9s, and a slight lean toward
    gaze/cursor direction. act ear poses damp the ambient layer
    toward zero as they strengthen, so the twitch behaviour reads on
    top. config `[pet] ambient_ears` default on,
    `ambient_ear_intensity` 0-200 default 100 (an inferred default;
    shared web names `ambientEars`/`ambientEarIntensity`). reduced
    motion or intensity 0: still.
  - no wall clipping: act offsets (barrel-roll +0.45, loop +-0.30
    size units) plus form extent ~0.68 overflowed the +-0.8 field;
    render now scale-to-fits so offset+extent always fits the
    window, travel preserved. jet/sparkle particles excluded (own
    fullscreen window). keyboard cloud brightness floor + config
    `[pet] keyboard_brightness` 50-200 default 130.
  - ranged durations: every act samples duration from a range
    (default 0.7-1.4x registry dur; loaf 12-45s, sleep-curl 20-60s,
    nap 15-40s); preview rows show the range. keyboard form
    stationary like viz (locomotion suspended, drag moves anchor).
    nkro: held keys stay lit until key-up (press tail from key-up;
    no artificial simultaneous cap -- hardware rollover is the only
    limit). tail longer sitting + quad. idle escalation: loaf after
    `[pet] loaf_after_secs` (180), sleep-curl after
    `sleep_after_secs` (420); cursor near/poke/typing/music wakes.
    ambient ears continue subtle while loafing.
  - transition table: acts declare entry/exit state classes
    (form/pose/locomotion from registry form/movement/kind);
    resolver generates blend path between any two (direct blend, via
    arrive/sit, via morph-cat/viz) with interrupt/blend policy --
    generated from declarations, never hand 60x60. preview rows show
    via-path + policy. motivating case cat-bat-cursor: travel ->
    arrive -> sit -> cat-bat, locomotion interrupted so the bat pose
    actually performs.
  - `cat-bat-cursor` (idle, 2.4s, cd 45s, weight 2.2,
    energy/sparkle; oz dec 27: cats bat a lot): runs up,
    raises one paw, double-bats at the cursor, ears alert, slight
    arch. visual only by default -- cursor never moved. optional
    cursor wobble: `[pet] cursor_wobble` OPT-IN default off,
    `cursor_wobble_px` default 10; bat connect staggers cursor away
    from paw, spring returns to exact origin; never during
    mouse-button/drag, typing form, passkey ceremony, fullscreen;
    user mouse movement cancels instantly and wins.
  - `cat-sleep-curl` (idle, 7.5s, cd 240s, droop/calm): curls
    compact with nap z, eyes closed. exclusive kind like nap (sleep
    state): clears the stack, drops a carried toy first.
- movement: cat acts float him out (sometimes/off modes drift home
  after), cursor/toy acts run up at chase-ish speeds, in-place acts
  sit where he is (loaf pauses follow/wander — cat). toy chase/carry
  movement outranks cat movement while it is in progress; cat
  transforms still compose over it. reduced motion:
  cursor/toy/zoomies cat acts are not sampled; in-place ones render
  through the still frame rules like other acts.
- protanomaly: every cat act reads by shape, motion, silhouette,
  sparkle presence — no colour coding. acceptance: rub/poke/curious
  read as cat at the cursor; loaf slow-blinks; zoomies startle
  appropriately; knock bats the toy; editor 0 on a cat act removes
  just that act.

## unclipped field and quadruped locomotion

- bounds: density field spans +-0.8 (`FieldSpan` 1.6), window grows
  by the same factor, body px unchanged, click-through ellipse stays
  body-sized. root clipping numbers: ear tip -0.525, tail tip ~0.60,
  hop offset -0.22 size, all outside the old +-0.5 field. extents
  tests pin every form/pose (sitting, quad, star) inside +-0.72.
  paws/tail separated from body mass by density gaps (paws out at
  +-0.165, thin legs) so knead/poke/knock/bat read.
- quadruped: travelling = standing/walking cat (horizontal body,
  head front, four legs, tail up balancing), idle = sitting avatar
  form; ~0.45s density-blend transition both ways. gait walk
  four-beat -> trot diagonal pairs by speed band, spine flex, head
  bob, tail sway, per-ear pose composes. stalk/pounce approach
  behaviours are planned (pounce-cursor movement exists; the
  crouch pose is planned). body-language states (alert, relaxed,
  playful, annoyed) compose from ear, tail, and arch pose fields
  per act today; a named mood-state layer is planned.

## directional locomotion: eight directions

- walking animation for the 8 main directions N NE E SE S SW W NW,
  interpolating smoothly between the two nearest while moving:
  heading is a continuous angle tracking velocity, quad density =
  smoothstep-weighted blend of only the two nearest authored
  direction fields (weights sum 1, exact direction = that field
  pure, zero slope at each direction so the morph eases into it), no
  snap flips. gait phase is distance-driven and untouched by
  heading: legs keep their cycle through a turn.
- east/west: profile quad (mirrored). south (toward viewer): head
  big/front, ears up, front legs step toward viewer alternating (paw
  drops+grows on beat), hind paws peek at sides, tail curls out one
  side. north (away): rump toward viewer, back tapers to small far
  head, tail up center swaying, hind legs step, front paws peek past
  shoulders. leg beat offsets match profile walk so blends agree.
- diagonals are distinct authored fields, not cardinal blends: body
  axis runs diagonal in a projected frame (x full, y foreshortened
  -- screen y is depth), head at the travel corner (bigger/lower
  toward viewer SE/SW, smaller/higher away NE/NW), four legs placed
  along the axis with near/far side separation and split ground
  lines, tail curves out of the rear corner and up. trot diagonal
  pairs stay diagonal in every direction. fixtures pin
  diagonal-vs-cardinal-blend field difference,
  centroid/head/tail/leg placement per diagonal.
- eye anchors per direction, nearest-pair blended the same way,
  sitting and standing alike; idle keeps last heading, sitting faces
  it by the same blend (mirror weight east 1 -> south/north
  symmetric 0.5 -> west 0; asymmetric paw acts take the nearest
  mirror whole so the paw never ghosts). eye holes guaranteed
  (sitting glyph cat, no eye holes): anchors sit on the authored
  heads -- the sitting head is centred at every heading (mirror
  blend flips tail/paw asymmetry only), so sitting anchors lean at
  most 0.045 and never leave it, and diagonal quad anchors sit on
  the diagonal head.

  only true north hides the holes (back of head); NE/NW keep
  visibility 0.75-0.8. visibility scales the clearance ellipse,
  never hash-gates cells inside it -- the old hash<visibility carve
  glyph-filled most of the hole at NE/NW and reseeded with glyph
  rotation/audio churn. inside the ellipse nothing draws regardless
  of density/audio/battery/palette/hash; the ring around it
  force-draws at a level floor with rotation/glyph-act/spectrogram
  bypassed and battery glitch-tear suppressed within reach, so the
  void reads against dense ink.

  cloud eyes keep the wide pair at any heading. blink/nap/curl/loaf
  remain the intentional closed-eye states. size calibrated: the
  guarantee fix had overshot to clearance radius 0.052 + 0.06-wide
  ring at level floor 0.95 -- hole 1-4 cells by anchor phase, ring
  8-12 top-glyph cells; the ring mass read huge. hole is now a
  vertical ellipse rx 0.032 x ry 0.044 (area-equivalent radius
  0.0375, under the pre-8-direction disc 0.04), ring is the
  2x-scaled ellipse at floor 0.85.

  guarantee kept without size: at visibility >= 0.25 the cell centre
  nearest each anchor always clears (snap), so hole area is bounded
  1-2 cells and ring 2-6 at every anchor phase (visible >= 0.75).
  the eyes keep their phase asymmetry -- one may clear a vertical
  pair, the other a single/horizontal-ish cell -- and the eyeR.88
  asymmetry; nothing symmetrizes them.

  fixture phase-sweeps anchor position and replays the canvas cell
  rules across headings x stand-blend x form-blend
  (cloud/sitting/quad) with hole/ring area bounds min/max, plus
  every theme x palette at battery floors. module-local math
  (`PetDirectional`) so pet-only publishes stay on the module
  channel, no snapshot.
- walking glyph trail: glyphs issue from step/paw contact points
  timed to gait footfalls (four per cycle, leg beats above), a small
  puff/settle at each step -- no rear jetstream while walking
  ("looks pooping glyphs") or zooming (dec 30 2026). comet
  keeps the jetstream. emission setting scales puffs per
  step (100 -> 3, 0 -> none); paw anchors per direction and leg
  match the authored fields.
- velocity caps per mode (inferred defaults, module-local
  `PetLocomotion`): ordinary 430 dip/s, chase and toy 640, catch
  lunge 950, zoomies dart 1750; chase_speed scales ordinary and
  chase.
- keyboard events coalesce latest-state per scan code, drained once
  per frame: raw-input path never renders; burst cannot starve frame
  timer.
- locomotion state comes from actual translation: the stand
  target keys on per-frame displacement with hysteresis (enter
  sustained >14 dip/s, exit <7 held 0.35s), sampled after the move
  step. sustained movement in any direction (slow drift,
  wander-rest, carry, return-home) is quad gait; he sits only
  when stationary. gait amplitude floors while moving so slow
  travel still steps.
- the unpressed keyboard board density grid is cached per layout
  in canvas; per frame only cells near pressed caps recompute.
- cursor contact geometry: contact acts (bat, poke, knock, rub,
  curious) position the centre so the paw or head endpoint lands
  on the target at contact frames. they perform only on arrival at
  paw-reach position (with hysteresis); cursor motion re-targets
  with velocity lead, facing toward the target. bat is two-phase:
  exploratory slow reach and gentle touch, pull back, then playful
  smacks x3.
- tail longer again: module-local extension density continues core
  tip sitting (ground-curl + loaf wrap morph, persistence kept),
  quad east/west, south curl, north center; tips inside field half
  0.8, wall extents test-pinned.

## behaviour preview dispatch

- dispatch window (`pet.preview.window`, right-click pet -> preview
  behaviour) AND palette surfaces, both: `pet.preview` enters a
  palette sub-mode, and every act is its own main-palette command
  `pet.preview.<act-id>`, generated from the live registry. new acts
  (keyboard/visualizer/cat) appear everywhere with zero preview
  code.
- rows: id,
  category/kind/triggers/minClicks/cooldown/weight/exclusive, editor
  multiplier or `disabled (editor 0%)` label. fuzzy search reuses
  the palette subsequence scorer.
- enter/click previews, shift+enter stacks, esc backs out (sub-mode)
  or closes (window). preview is a manual trigger: editor 0,
  cooldown, minClicks, probability bypassed and labelled;
  reduced-motion/toy-disabled guards refuse by name. toy acts recall
  the toy, cursor acts target the live cursor, visualizer forms get
  synthetic bands when no music plays.
- thought, not spec item: command palette pattern extracted as a
  reusable fuzzy-finding-over-dataset component. not built; preview
  code keeps the seam visible -- core `PetPreview` entries/search +
  shared `CommandRegistry.FuzzyScore`, window and palette sub-mode
  are thin surfaces over it.

## behaviour registry and settings window

- the preview dispatch window is also the registry interface: every
  behaviour row carries an enable/disable checkbox and a ▶/▼ expand
  arrow; expanding shows its settings in place -- probability (the
  existing `action_weights` editor value, 0-300%, 100% default),
  cooldown extension (100-500% of registry cooldown, only ever holds
  an act back longer), duration scale (25-300% of sampled range) --
  plus per-behaviour reset and reset-all. options probability pane
  remains as fallback; both write the same `action_weights`.
- double-clicking a behaviour still only triggers it;
  checkbox/arrow/slider/button clicks never trigger. fuzzy search
  returns behaviours AND individual settings
  (`explode-idle.probability`, or a setting label like
  `probability`); a bare act-id query does not flood its settings.
  enter/double-click on a setting row expands its behaviour row
  instead of triggering.
- persistence ini `[pet]`: `action_weights` (existing),
  `behavior_disabled` (comma ids), `behavior_params`
  (`id.cooldown=pct`, `id.duration=pct`, plus per-act parameters
  where declared -- `cat-zoomies.distance/legs/speed`); only
  non-defaults persist, unknown ids/params dropped, values clamped.
  disabled = never sampled and non-manual start refused; manual
  preview still works and is labelled. model is module-local
  (`PetBehaviorRegistry.cs`) so a pet window change stays a
  module-channel publish, no snapshot bump.
- explode-idle registry weight 0.25 stays the default; the window
  surfaces the current value in the row meta, the probability
  setting help, and the footer hint.

## forms and movement components

barrel roll and spin were the same motion. movement, absolute or
relative, is a component part of behaviours, which makes them
more expressive. the cat acts read as what they are because the
pet has a catlike body: different forms prefer different
animations, some animations are universal, and the cat form is
the first body form.

- barrel roll and spin are differentiated, neither retired
  (editor weights are per-id and stay meaningful): spin is
  in-place rotation with stay movement; barrel-roll is its own
  kind, rotation plus a lateral travel arc (arc-relative
  movement), landing back at the anchor.
- forms: a form is a glyph density silhouette on the 28x28 field;
  eye holes persist across forms (they ride the cat head). cloud =
  universal base. cat = first body form, avatar-shaped: sitting
  upright felid -- tall ears (left taller, right shorter/folded),
  round head, tapered chest, wide haunch base, straight front legs
  to paws, tail curled along the ground scattering into glyphs.
  silhouette emergent from density (soft SDF edge + ear/tail-tip
  extremity fade), never a hard filled outline; eye holes ride the
  head. core PetForms.CatDensity. viz-*/keyboard are transform forms
  in the same affinity slot with their own field generators. morph =
  ~0.8s density blend cloud<->cat, no pop.
- form affinity: every registry act declares form any|cat|viz. cat
  acts prefer cat form: sampling weight x1.6 in cat form, x0.7 in
  cloud (still sampled -- starting a cat act morphs him into cat
  form first, so readability never depends on luck); universal acts
  weight-neutral. preview dispatch rows show form + movement,
  searchable.
- form state: `[pet] form_preference` auto|cat|cloud, default
  cat, with the cloud form available contextually; an explicit ini
  preference is respected and only unset or invalid falls to cat.
  `form_linger_secs` defaults to 25, an inferred default. cat = home form: transforms (star shape,
  viz, keyboard, explode/scatter) depart from the cat silhouette and
  return to it; cloud appears contextually (morph fields, explode
  reassembly). auto = cat for cat acts + linger + occasional sampled
  cat stretches; cloud = mostly cloud, cat acts still morph briefly
  so they read.
- animation quality, smooth like an actual living being: eased
  pose envelopes
  (smoothstep sine: anticipation + settle), secondary motion
  (ears/tail lag the body ~6% of act), tail persistence (wrap is a
  continuous morph of the same tail mass, legs tuck by shrinking
  radius, curl blends fields -- nothing switches/vanishes), body
  stabilization (cat act transforms are leans, not shakes: flick
  counter-lean <=1.5deg, rub/poke/knead/stretch/knock/curl
  transforms halved, density poses + movement components carry the
  act), breathing idle baseline, stacked acts blend poses by
  envelope and stacked form-changing acts interpolate density fields
  by envelope (base+shape+viz weighted, no snap/cut). fixtures: tail
  mass every loaf frame, flick centroid + transform bounded.
- movement components: acts declare movement in the registry instead
  of bespoke shell motion; core PetMovement.Evaluate owns geometry,
  shell feeds live points + work-area clamp + spring. ids: stay,
  arc-cursor (rub), pounce-cursor (poke: stalk + lunge on tap
  beats), approach-retreat-cursor (curious), approach-cursor
  (zoom-chase), approach-toy (knock/carry), approach-home, dart
  (zoomies/comet; shell re-rolls dart targets), arc-relative
  (barrel-roll/orbit-loop transform travel, anchor stays). absolute
  = world target point, relative = geometry around pet/cursor.
- cat readability poses (density, never colour): knead = alternating
  paw blobs lifting/pressing + body squash per press; loaf = paws
  tucked away, wide flat body, tail wrapped across the front, ears
  softened, slow blink (no longer just shrinking); stretch =
  elongated body, head reach, one paw extended; rub = arched back +
  head-side press; curious = ears forward/up + head tilt; tail-flick
  = tail tip oscillation; zoomies = sprint stretch, ears back,
  speed-line streaks; stare = ears up, stillness; poke/knock =
  raised paw batting/swinging; sleep-curl = curled ring silhouette,
  tail over the nose line. poses are pure functions
  (PetForms.PoseFor) with silhouette fixtures in tests.
- cat locomotion: a bounding paddle gait — front legs alternate
  paddling,
  body bobs/squashes per bound, tail sways counter-phase, ears
  settle on the downbeat; phase advances by distance travelled
  (stride ~0.9 body lengths), amplitude by speed (full at 240
  dip/sec, inference), facing flips with hysteresis so the tail
  trails opposite travel; idle = slow breathing. gait composes
  additively under cat act poses; reduced motion = still. core
  PetGait.
- web parity: shared ids — forms cloud and cat, act form affinity
  any|cat|viz, the movement component ids above, and settings
  formPreference and formLingerSecs. web cat acts and forms
  converge on these names.

## surface perching

the cat notices screen content and prefers to sit on actual
surfaces: lines of text, bubble edges, screenshot edges, anything
represented as an edge, tail hanging off the edge. the model:
every source produces horizontal edge segments, geometry only;
one scorer picks a seat; one tail-drape geometry renders the
hang. sources, in order:

- window/taskbar rects (default): the existing EnumWindows geometry
  the jet trail already probes (rects + hwnd only; titles were never
  read and still are not). top edge = titlebar perch, bottom edge =
  bubble shape at window scale (scores lower, body covers lower
  window), taskbar top, work-area bottom fallback ledge.
- uia bounds (opt-in, `surface_perching=uia`): foreground window
  only, content-view walk, element bounding rects + control types
  from a cache request that asks for exactly those two properties
  (never Name); text/edit/document elements contribute visible-range
  bounding rectangles -- the line boxes, bottom of each is a
  text-line edge -- plus selection rect as caret geometry. `GetText`
  is never called; there is no code path that can return text.
  bubble/card = element bottom edge, image = image top/bottom edges.

  budgets: 700 nodes, depth 16, 140ms cooperative deadline, 24
  text-pattern probes, 48 line rects; runs on a background thread
  with a 350ms wait -- a slow or hung accessibility tree means perch
  on window edges this time, 30-60s backoff, at most 2 abandoned
  probes, never a frozen pet. probe cost (ms + nodes) lands in the
  debug diagnostics line so the default can be revisited on evidence
  from your actual apps.
- pixel edge detection (evaluated; capture is planned, not
  built): the only
  source that sees edges with no representation -- image/screenshot
  content, canvas apps, games. pure detector is built and tested
  (`PetPerch.SegmentsFromLuminance`: horizontal luminance-step runs,
  merged), measured on the vm (release, synthetic grids): flat
  960x540 grid ~2.5ms, flat 1920x1080 ~32ms, worst-case noise
  several times that -- so a shipped version must downscale to
  <=540p before detecting, where the detector is a few ms.

  the real cost is capture: ~8MB/frame copy at 1080p plus gpu->cpu
  sync, and the privacy shape is the worst of the three -- pixels in
  memory are screen content even if discarded, screenshot-shaped.
  the shape if it ever ships: opt-in only, region-limited
  (foreground window or around the pet), 0.5-2hz, buffer reused
  and zeroed, no storage or transmission, the pet's own window
  excluded, and only if uia coverage proves insufficient.

config: `[pet] surface_perching = off | window | uia`, default
`window`, labelled in the behaviour registry window under
cat-perch with the privacy shape spelled out. window edges reuse
geometry-only probing that already exists, so perching is on with
zero new observation of other apps. uia text lines are the
preference, but probing another process's accessibility tree is a
new kind of observation with perf and hang risk, so it is one
explicit step up, the keyboard-transform precedent.

unknown values fall back to window, never to uia -- a typo must not
opt anyone in. manual preview with `off` still previews on window
edges (explicit ask); uia probing never starts without the opt-in.

behaviour: `cat-perch`, module-declared and merged into the registry
window (no core/contracts/shell seam needed -- window rects, caret
and uia are all module-reachable -- so this publishes on the la.pet
module channel, snapshot does not bump; ids/params stable for a
later core move). probability persists in `behavior_params`
(`cat-perch.probability`) because core `action_weights` parsing
drops ids core does not know; cooldown/duration params as usual,
plus `cat-perch.loaf` (loaf share %, default 35) and
`cat-perch.tail` (hang length scale %).

registry weight 1.1, cooldown 120s, duration 18-60s sampled. idle
sampler rolls on its own 4s gate so follow/wander modes perch too;
reduced motion / ceremony / fullscreen / exclusive act / carry /
drag all stand it down, poke/drag/explode/cursor-arrival end it.

seat + avoidance: seat centre = edge y minus seat offset (0.44 body
sitting, 0.40 loaf, from the core silhouette base), sitting/loaf
aligned on the edge, facing the viewer. scorer hard-rejects seats
covering the cursor (inflated body + centre radius), covering the
typing caret (`GetGUIThreadInfo` rect, geometry only; uia selection
rect when opted in), uia seats inside the focused element, and seats
occluded by a front window; then preference: text line > element
bottom > image edges > window top > taskbar > element top > window
bottom > work-area, foreground bonus, end-adjacent bonus (tail hangs
off the end into open space), travel cost, cursor comfort, jitter.
while perched, revalidation every 1.5s follows small window
movement, leaves on surface-lost, and vacates if the caret arrives
under the body; cursor reaching the body hops him off away from it.

tail drape: capsule chain from the sitting tail root out to the edge
side, over the lip, hanging below the edge line under gravity --
sway grows toward the tip, tip curls in and dissolves into glyphs.
blend grows/shrinks the hang on arrival/leaving; the ground-curl
tail fades under a mask on the drape side so he never grows a second
tail.

privacy: geometry only, local only. segments live in memory for the
decision and are dropped; nothing perch-shaped enters ini (except
the config key), snapshot, logs or network. diagnostics/debug line
is fixed vocabulary -- mode, state, edge kind, candidate count,
probe ms/nodes -- no coordinates, source keys, titles or text; tests
feed distinctive geometry and assert none of it appears
(`DescribeForAudit`, same shape as the keyboard transform audit).

checking on hardware: perch feel (seat alignment, tail drape
read, end-seat preference), uia cost and coverage on real apps
(diagnostics probe_ms and nodes; dia and electron trees are the
risk), whether the default should flip to uia once cost is
proven, and the pixel-edge capture decision.

## examine-content

the cat finds a block/chunk of content on screen and examines it
like a mouse: approach the block edge, stare/curious, paw tap/bat
the edge, rub against it, knock attempt, settle. module-declared
behaviour `examine-content` merged into the registry window
(cat-perch shape: probability in `behavior_params`, no
core/contracts/shell seam, module channel). registry weight 0.9,
cooldown 150s, duration 10-20s sampled; params
`examine-content.taps` (1-5, default 3), `.rub` (phase inclusion %,
default 60), `.knock` (default 35), plus
enable/probability/cooldown/duration and the shared
`[pet] surface_perching` source switch surfaced in its settings.

targets reuse surface-perching edge segments exactly: window edges
by default, uia text-line/bubble/image block edges only under
`surface_perching=uia`. geometry only, local only: bounding rects +
control types, text and names never requested, segments in memory
for the act then dropped, nothing logged/persisted/transmitted
(audit line is fixed vocabulary: mode/state/edge/phase/counts/probe
cost).

taskbar/work-area are furniture, never content. scorer prefers text
lines > element bottom > image edges > window edges, corner contacts
over mid-edge; hard-rejects targets covering/near the cursor (body,
centre and paw-point radii), covering the typing caret, any paw
point or body overlap with the focused element (active input --
stricter than perch), and occluded seats.

contact geometry is PetContact: centre is placed so the cat-poke paw
endpoint lands on the block edge point; gaze locks the edge while
examining; heading faces the block (SE/SW sitting) so the paw side
is toward it. sequence over act progress: approach (staging off the
block) -> stare (cat-curious pose) -> taps (cat-poke cycles, one per
tap) -> rub (cat-rub) -> knock (cat-knock swing) -> settle;
rub/knock at 0% skip their phase.

the knock is visual only -- it never clicks, drags or moves anything
on screen, and the cursor is never touched. cursor arriving at
body/paw point, caret/focus arriving at the block, surface loss,
poke/drag/explode/ceremony/fullscreen/reduced-motion/editor-off all
end it; perch and examine never run together. idle sampler on its
own 4s gate like perch; manual preview previews on window edges when
`surface_perching=off`, uia only under the opt-in.

checking on hardware: examine feel (approach, stare, and tap
timing, paw-on-edge read, rub and knock share), block choice
quality on real apps in window versus uia mode, and whether the
weight and cooldown defaults are right.

## parametric acts (slice 1, oz dec 27 2026)

spec: specs/la-pet-parametric-modalities.md. registry acts may
declare `params` ({key, kind, min, max, default, sampleMin?,
sampleMax?}); kind is an open set dispatched in core
PetActParams (number/integer/angle), unknown kind/key or
out-of-range value refuses loudly at registry load / resolve.
an act instance is (act, params): sampling fills from the
sample range, behaviour-editor sliders pin (behavior_params,
at-default = sampled), preview/dispatch explicit values beat
both. first parametric act bat-toy above.

cursor-reactive bat: cursor near (3.2 pet widths) + moving
(>=90 dip/s) gives cat-bat-cursor a chance outside the idle
pool (follow/wander included), checked on the frame loop at
100ms cadence, 12s rate limit, suppressed while a mouse
button is down, passkey ceremony, fullscreen-hide, window
hidden (overlay-summon hide), reduced motion, or editor-
disabled. click pass-through unchanged.

## chains + contact batting + visibility (slice 2, oz dec 28)

registry `chains` section: a chain is steps (act, params as
sampled ranges, wait-condition: act-complete / timer /
toy-at-intercept / cursor-near / landed), sampled in the
idle pool like an act (weight, cooldown, battery affinity,
editor enable/weight, preview dispatch
`pet-preview-act:self-rally?exchanges=4`). shipped chains:
self-rally (bat-toy hard, travel to predicted intercept,
stalk, bat back; exchanges sampled 2-4), wind-down
(knead, loaf, sleep-curl, ear-twitch; battery droop picks
entry), zoomie-lap. cooldowns gate sampling entry only:
chain steps never check or consume individual act
cooldowns, the chain cooldown stamps on completion.
user wins: toy grab cancels immediately, poke/drag at the
next step boundary, fullscreen/ceremony/reduced-motion
cancel cleanly. travel=intercept is the named seam wrap
(slice 3) substitutes; trajectory prediction simulates the
exact PetToy.Step physics on a clone.

contact batting: bat-toy impulse lands when the paw
collides with the toy during the swing arc, never on a
timer. aim: facing and heading turn to the contact
target for the whole act (dec 29: heading kept the
approach direction and the rendered paw mirrored away
from the mouse). reach: the contact centre clamps by
body margin, not window half (dec 29: window-half held
him out of paw range of a floor-resting toy, every
bat-toy whiffed and the toy never moved; field margin
may sit offscreen during contact, wrap split-body
precedent). bat-toy's depth param is the toy impulse
z only; the cat matches the toy plane to swing. contact quality scales and deflects the impulse
(centre full, glancing partial); no contact by swing end
is a whiff, toy untouched, rally re-approaches. the swing
clock pauses while travelling to paw range (capped), so
acts no longer expire mid-approach. cursor wobble likewise
only on paw-cursor contact.

visibility budget: rarity by relative weight, cooldowns
anti-repeat only (pool capped 45s, long settled/viz 60s),
bat-toy weight 3.0 and cat-bat-cursor 3.0 (dec 29 retune:
bat-toy 2.0 -> 3.0, self-rally 1.2 -> 1.8; ~28 and ~17
sightings/hour sometimes-mode at ~284 rolls/hour, was
~20 and ~12). idle pool now
rolls in follow/wander too (6s cadence, 0.55 chance) --
excluding it made batting invisible in roaming modes.
expected sightings/hour at defaults are computable from
the registry (idle check 4s, IdleChance ~0.315 neutral
battery, ~284 rolls/hour in sometimes mode; roaming
~104/hour, previously 0). dec 30, still never seen:
sampled bats were being eaten after sampling -- perch/
examine held movement roughly half the session and
contact acts sampled into them whiffed in place,
keyboard/viz anchors froze approaches, carry-seek/toy-
chase/exclusive states wasted rolls. contact acts now
end perch/examine and yield the anchor, bat-toy/chains
do not sample into carry/chase, idle does not roll into
an exclusive act, and a due-ness floor bounds the gap:
no bat contact for 10 minutes with every gate green
makes the next successful idle roll bat-toy (editor and
cooldown still gate). sampled/contact/whiff/due counts
ride the debug state line (`bat[s= c= w= due=]`).

## wrap / wall modality (slice 3, oz dec 28)

wrap is a movement modality, not an act: x coordinates are
toroidal, so any travel (locomotion, zoomies/dart,
follow/chase, chain intercept) crosses the edge and re-enters
opposite with momentum/velocity/heading preserved. targets
(home, perch, examine, toy, cursor, intercept) are unwrapped
to the copy nearest the pet, so travel takes the shortest
toroidal path -- cursor near one edge, cat near the other, he
cuts through the wall. self-rally intercept prediction wraps
the toy and scores travel toroidally; the chain definition is
unchanged.

split-body rendering: while the body straddles an edge, the
primary window sits partially offscreen and a mirror window
(particle-window pattern: transparent, toolwindow, topmost pet
exception, host-registered so ceremony/fullscreen/overlay hide
covers it) draws the same glyphs offset by exactly one domain
width on the opposite edge, alive only for the crossing, fixed
size/position (no per-frame resize). this is the scoped
exception to the no-clipping rule; everywhere else the full
body stays inside its field. poke/menu work on both copies;
click-through pass-click tests both ellipses; drag starts
from the primary only. trail puffs spawn canonicalized to the
on-screen copy; bat contact reads the toy copy nearest the
pet; explode destination logic is unaffected (mirror hides
while exploding).

edge resolution: each contact rolls wrap / wall-bounce-parkour
(rebound at an angle; roll omitted, it was optional) /
wall-run (turn 90deg, travel along the edge) / wall-cling
(stick a beat, launch inward). the act declares a preference
(registry `edgePreference`: cat-zoomies/comet parkour,
zoom-chase/bat-toy/toy-fling/cat-bat-cursor wrap; follow/
chase/intercept travel leans wrap, default balanced);
preference biases the dispatch table and never zeroes an
outcome -- whim floor 0.5 on every weight. forced wrap only
for explicit preview/dispatch of cat-wrap. corners:
horizontal resolution owns x, y clamp still applies; a
wall-run at a corner runs away from the corner.

explicit cat-wrap act: deliberate step off through the
nearest edge and back in, invocable away from edges.
visibility budget: weight 1.0, cooldown 45s, ~2% of the idle
pool (~5.8 sightings/hour sometimes-mode at defaults).

toy wraps too: crossing re-enters opposite with velocity
kept exactly, rally through the wall works, toy mirror copy
renders the entering sliver (click-through; grab the
primary). carried toy crosses with the pet.

defaults (tacitus inference, oz can flip): horizontal axis
only; wrap domain = union of every monitor's work area (the
field zoomies already cross monitors in -- per-monitor wrap
would put a wall at the seam; single monitor identical to
the work area); `[pet] wrap_enabled` default on (settings
row + right-click menu + `pet.wrap` command), `[pet]
toy_wrap` default on; reduced motion = no wrap, clamp/bounce
as before, cat-wrap not sampled. web pet has no wrap
modality yet: cat-wrap is desktop-only in the registry and
web ignores `edgePreference` -- named gap in themes
PET-REGISTRY.md, not faked.

device check owed: split-body read, parkour feel, follow
through the wall, rally through the wall, toy wrap.

## room mode + gravity modality (slice 4, oz dec 28)

room mode is a dedicated window, the cat's own space:
platforms, shelves, a perch, the toy, and things to knock
off shelves (mug, book, plant). it is a domain swap, not a
second cat -- the same pet overlay and toy windows live over
the room window constrained to its client rect, running the
same acts, chains, and modalities: wrap within the room
(split-body at the room walls), self-rally, contact batting
(impulse only on paw collision, whiffs possible). poke,
drag, and toy-grab work inside the room because they are the
same windows. open/close via `pet.room` command, right-click
menu, or closing the window; the room window itself is a
normal window (taskbar, alt-tab, resizable) registered with
the host so ceremony drop covers it, while pet/toy keep
their toolwindow conventions. clicking the room attracts him
to that point for a few seconds; right-clicking it offers
gravity, shelf reset, close. moving/resizing the room
carries everything inside delta-for-delta. perch/examine
sampling stands down in the room (the furniture is the
surfaces); closing the room returns him home on the desktop.

knocked-off things stay knocked off for the session and
reset on reopen (tacitus inference default; oz open
question in the spec -- a fresh room is a fresh terrarium).
cat contact while moving, a paw bat, or a fast toy knocks
them; standing still beside the mug is innocent.

gravity is a modality, proven in the room first: ground is
the room floor, shelves/perch tops standable, sides
climbable, landing squashes by impact, idle acts happen on
whatever surface he is grounded on. ascent only by effort --
jump arcs, side climbs, pounce parabolas; no flying. the
planner routes platform to platform (jump / climb / drop /
walk hops); the bare room edge is reluctant-climb only when
it is the only way up, and the plan names it. acts
reinterpret rather than disable: zoomies sprint the floor,
bat-toy rally becomes juggling (bat grounded, intercept on a
surface), loaf happens on a shelf when wander rest picks
one, follow climbs toward the cursor's height. new acts:
`cat-fall(bounces)` performed drop (weight 1.2, cooldown
30s) and `cat-climb` deliberate ascent (weight 1.0, cooldown
45s) -- rarity by weight per the visibility budget, sampled
only while gravity is on, explicit preview forces gravity
for the act (cat-wrap precedent). flipping gravity on
mid-air drops him from wherever he is: that is a feature.

gravity graduates to the desktop behind its toggle
(`[pet] gravity_desktop`, default off; `[pet] gravity_room`
default on; `pet.gravity` toggles whichever surface he is
on, menu + settings rows match): ground is the work-area
bottom, window tops are platforms, window sides climbable,
a window closing under him drops him. pane geometry is the
trail-physics window-rect sample, so an occluded window top
can still read as a platform -- named limitation, perch
probe z-order is not reused here. reduced motion = no
gravity modality, like wrap.

toy soft gravity (oz dec 28): gravity off is not zero-g for
the toy. batted hard it travels ballistically; left alone
it drifts down slowly and comes to rest on an outline --
window edge, perch surface, room shelf -- at that surface's
height. gravity on, normal toy physics over platform tops
(bounce, rest). surface anchoring v1: grounded cat and
resting toy anchor to their platform/window rect and ride
its movement delta-for-delta (the anchored window's rect
refreshes every frame, not at the pane-sample cadence); the
surface vanishing breaks the anchor and he/it falls per
gravity rules. content-level (message/element) anchoring is
not this slice -- window/platform level only, named. the
existing perch already surface-follows by revalidation
probe; gravity grounding is the delta-exact path.

defaults flagged (tacitus inference, oz can flip):
gravity_room on, gravity_desktop off, room persistence
session-only with reset on reopen, reduced motion disables
gravity. web pet has no room/gravity yet: cat-fall/cat-climb
are desktop-only in the registry -- named gap in themes
PET-REGISTRY.md, not faked.

device check owed: room feel (shelf spacing vs jump/climb),
gravity traversal room + desktop, toy settling on outlines,
anchor riding a dragged window, knockables, landing squash
read.

## z modality (slice 5, oz dec 28)

position is (x, y, z) for cat and toy; scale is how z
renders, and the couplings are the modality (scale alone
reads as growing): screen-speed scales with z (same
world-speed), y drifts toward a horizon as z recedes
(render offset, locomotion owns real y), glyph density
shifts (near larger/sparser, far finer). depth is never
colour alone -- scale, density, and horizon-y are the
channels. z in [-1, 1], scale clamped 0.55..1.65
(readability floor, screen-eating ceiling); hit ellipse
and click pass-through follow the scaled window. acts
declare depth opinions: zoomies toward the viewer,
loaf at max near scale, shrink-peek far/tiny; bat-toy /
cat-zoomies / cat-loaf carry a registry `depth` param
(editor slider, dispatch `?depth=-80`), sampled depth
overrides the kind target. no act opinion = whim drift
to a new plane every ~12-24s, amplitude 0.9 out / 0.55
docked (dec 29: docked-neutral made z invisible in
sometimes mode; docked scale excursion 0.76..1.32 at
intensity 100). `[pet] depth_enabled` default on,
`depth_intensity` scales the read, `pet.depth` command
+ menu toggle; reduced motion locks z neutral.

the toy tracks z with the same couplings: bat impulse
has a z component (depth param, default away/shrinking),
contact batting tests paw and toy in the same depth
plane (paw nearer than the toy whiffs past it), rally
intercept matches the toy plane, resting surfaces carry
their z (room shelves/perch at distinct depths, window
tops neutral) and an anchored toy keeps its surface's
depth. wrap split-body renders at any z, mirror copy
same scale/offset. web pet emits the depth param but
has no z modality yet -- named gap in themes
PET-REGISTRY.md, not faked.

device check owed: depth read (growing vs approaching),
near loaf ceiling, far readability floor, bat-away
shrink, whiff-past in z, shelf depths in the room.

## emoji-form + morph parameterization (slice 6 part 1, oz dec 31)

parametric act `emoji-form(emoji, mode, fill, hold, scale)`
over the shared registry's `emoji` section: 149 entries of
codepoint (single scalar), category, sampling weight, and
exclusions naming modes/fills an entry never takes.
silhouettes and density targets are sampled at runtime
from the rendered emoji's alpha -- no hand-authored shape
per emoji. the render is direct2d `DrawTextLayout` with
`ENABLE_COLOR_FONT` onto a wic bitmap (wpf text renders
color fonts monochrome, dotnet/wpf#91); if that path
fails on a host, a monochrome bitmap fallback renders the
shape and `Color=false` names the gap in the debug log.
an emoji the host font cannot render (no glyph, empty or
solid alpha, or a grid indistinguishable from the host's
private-use tofu reference) is excluded at load, never
faked: sampling draws only from the renderable pool, a
pinned unrenderable emoji refuses by name. zwj sequences,
flags, keycaps, and skin-tone modifiers are excluded by
the single-codepoint rule until a later slice shapes them.

modes: become (density field re-targets cat -> emoji
silhouette, hold, back; eye holes yield to the
silhouette), build (cat stays cat and sheds elements
assembling into the emoji beside him, hold as a monument,
dissolve; the monument anchors to its build point like a
resting toy -- under gravity its feet rest on the surface
below -- and stays while he moves; riding a scrolling
surface is a named gap), mosaic (silhouette filled one
layer deep on a coarse grid, clipped by the alpha
threshold, never fractal). fills compose with every
mode: self (tiny same emoji, full color), other (other
emoji, full color, category-matched set -- food from
food, faces from faces; empty category pool falls back
to self), glyphs (his palette and density language).
mode and fill are weighted choice params, mosaic
heaviest (2/2/5), each pinnable: editor sliders carry a
`sampled` sentinel at 0 so every option and every emoji
pins exact, dispatch is
`pet-preview-act:emoji-form?emoji=1F431,mode=mosaic,fill=self,hold=3000`.
hold (800..6000ms, sampled 1600..4200) and scale
(60..160%) are numeric params; act duration is morph-in
+ hold + morph-out. glyph/shape morphs gain a `target`
choice param: default is the act's own glyph/shape,
pin/dispatch retargets the morph (chained morphs
spelling words are slice 6 part 2 territory).

visibility: weight 1.4, cooldown 45s gating sampling
entry only, ~11.6 sightings/hour by the registry
sightings model at defaults (real cadence lower under
stack/interact gates). reduced motion holds a static
form -- no morph travel, no shed flight -- sampled and
previewed alike. z, wrap, and gravity compose as with
any act (the act rides the stack, the z-scaled window,
and the wrap mirror; keyboard form yields it like other
morphs). web pet.js emits the morph target params but
does not apply them, and neither pet.js nor the
terrarium renders emoji-form yet -- named gap in themes
PET-REGISTRY.md, not faked.

device check owed: color actually full-color on the
lenovo (d2d path vs monochrome fallback, debug log
`emoji-form ... color=`), mosaic read at pet size,
build monument anchor while he wanders, become eye-hole
yield, excluded-emoji count in the debug log pool line.

## slice 6 part 2 acts, chains, z-gaits (oz dec 31)

new parametric acts, all declared in the shared registry
with sampled/pinned/dispatch params (editor sliders +
`pet-preview-act:cat-pounce?target=toy,arc=120,miss=0`
shape): `cat-pounce(target, arc, miss)` -- stalk, crouch
+ butt-wiggle, launch parabola, land; target cursor/toy/
point, miss chance load-bearing (rolled at start, landing
offset beside the target reads as a miss); contact is
physical, body reaching the toy in the commit window
shoves it (depth-plane whiff past it like bat-toy),
cursor target sparkles only and never moves oz's cursor.
`cat-hide-peek(edge, peek)` -- travels to the hiding edge
(nearest or pinned side), tucks behind the edge line so
only the peek fraction shows, ears/eyes over it; reduced
motion holds the static peek. `cat-mirror(lag, flip)` --
copies cursor movement from the act-start anchor, axis
flip none/x/y/both, lag smoothing 0..1200ms (lagged is
eerie, flipped is comedy). `cat-chase-tail(radius, speed,
catch)` -- circles the anchor spinning, catch chance
rolled at start. `cat-bonk(target, strength)` -- headbutt,
bat's sibling: head point dips forward, impulse lands on
collision with the toy, glancing contact partial.
fall is not a new act: `cat-fall(bounces, dignity)` from
the gravity slice is the parametric fall (alias `fall`),
dignity dignified/flail now declared, and sampled/pinned
bounces apply (they were explicit-dispatch-only before).
sampled only under gravity, preview forces it as a
performed bit, reduced motion never.

existing acts parameterized in place: `cat-zoomies(speed,
legs, path, depth)` -- path zigzag (sharp alternating
turns) / straight (shallow, long runs) / arc
(consistent-sign curve) shapes planner headings; speed/
legs editor pins ride the same behavior_params keys as
before, distance stays editor-only. `explode-teleport` +
`explode-idle(scatter, reassemble, spin)` -- scatter
scales burst radius, spin glyph rotation, reassemble
elsewhere/home/origin. `orbit-loop(radius, revolutions,
center)` -- center self/cursor/toy travels to the center
and the compose offset orbits it. `echo-ghost` +
`split-echo(delay, count, offset)` -- ghosts stack at
growing separation with delay-shifted envelope.
`barrel-roll(direction, revolutions, travel)`.
follow is `zoom-chase(distance, spring)` (alias
`follow`): distance scales kept distance from the
cursor, spring scales tracking tightness (lag as a
number). glyph morph targets gain `o`/`z` options so
morphs can spell.

chains: `ambush` (hide-peek, wait cursor-near with a
600ms min hold so the peek reads and a 7s timeout so it
springs anyway, then pounce(cursor)), `perch-knock`
(perch 3.5s timer step, bat-toy knock, dive-swoop,
toy-catch), `morph-spell` (glyph morphs spelling `oz`
via per-step string params -- chain steps now carry
fixed choice values beside numeric ranges, validated
against the act's declared options). cooldowns gate
sampling entry only, chain cooldown stamps after
completion, steps never consume act cooldowns, user
wins cancel as before.

desktop z-gaits: movement direction is a vector
(lateral velocity + z velocity in dip/s equivalents),
gait weights blend lateral / +z toward / -z away sets
by direction share (web terrarium prototype graduated);
canvas pitches/bobs/squeezes by the blend, diagonal
approach reads diagonal, never a hard cut. density-level
paw-reach toward/away is not in this pass -- pitch, bob,
and squeeze carry the read, named here rather than
faked. reduced motion stills the gait pose.

visibility budget: rarity by weight, cooldowns
entry-only capped at 45s. registry sightings model at
defaults (desktop idle pool + chains, PetSightings):
cat-pounce 8.7, cat-bonk 8.1, cat-chase-tail 7.5,
cat-hide-peek 6.9, cat-mirror 6.2, ambush 6.2,
perch-knock 5.6, morph-spell 5.6 sightings/hour; real cadence lower
under stack/interact gates. z/wrap/gravity compose:
pounce/bonk/follow targets unwrap to the nearest
toroidal copy, contact tests the depth plane, acts ride
the z-scaled window and wrap mirror; under gravity the
gravity body owns travel and the acts read as hops/dips
on the floor. web pet.js emits the new params for web
acts but does not apply them, and the five new acts +
three new chains are desktop-only -- named gap in
themes PET-REGISTRY.md, not faked.

device check owed: pounce miss read + toy shove,
hide-peek tuck at each edge (window clamp vs compose
offset), mirror lag/flip feel, chase-tail catch hop,
bonk head contact, ambush spring timing, perch-knock
toy actually leaves the perch, morph-spell letters
legible, z-gait pitch on approach/recede vs lateral,
zoomies path shapes, explode reassemble home/origin.

## open questions

- settings sync endpoint: build it, or per-surface settings are
  fine?
- reduced motion from windows animation setting vs explicit toggle
  only?
- scroll-follow desktop equivalent worth building?
- default home corner + size feel right on device?
- bar button for pet.toggle in defaults, or palette and tray
  enough? it is eligible either way and not in the defaults.
- click gating purpose on desktop beyond the ungating rule?
- keyboard pet defaults (probability, cooldown, burst) and chip
  feel on hardware? the mechanism is raw input, opt-in, default
  off.
- toy present whenever the pet is out: right default, or
  acts-only? today it is present, gated by toy_enabled.
- limbs: window growth versus reach clamp at full extension?
  paw-held carry by default once limbs land, or does the mouth
  anchor stay?

## inventory drift notes

- PET-BATTERY.md says floating pet pointer-events none; code sets
  auto (out-of-cage clicking).
- affinity is multiplicative per key in code, not the doc's additive
  formula. port follows code.
- guide states include builder (6), doc lists 5.
- any scatter increments scars, not only 5-poke.
- some theme motion labels have no draw branch.

## dnd and tray churn guards

a monitor-covering topmost window is what windows automatic
do-not-disturb's fullscreen-app rule looks for, so the particle
window is the live-particle bounding box (core
`PetParticleBounds`, quantized), hidden the frame it empties, with
`WS_EX_TOOLWINDOW`. same-class churn guards: module-window topmost
reasserts only on bit-lost, foreground change, or a 60s heartbeat,
with reasons and count logged; appbar `ABM_SETPOS` only when the
approved rect changed, which breaks the SETPOS, ABN_POSCHANGED,
reposition self-loop, with suppressions counted; tray approvals
text changes only when the text changes. checking on hardware:
dnd steady while playing and chasing, tray clock single.

## dec 29 feedback batch

orbit glyphs (scar ring) vary by formation epoch
(~24s weighted pick: ring/ellipse/spiral/halo/
scatter/wake/off, blended across the boundary);
acts override the read -- zoomies scatter wide,
loaf/sleep tighten to a halo, bat/knock ellipse,
poke bursts the radius. sitting paws protrude
below the haunch silhouette (web cat read).
window geometry: size applies quantized (2dip)
and particle bounds place in one SetWindowPos --
per-frame layered-window resize/origin steps were
the z/explode freeze+jitter family. trail puffs
spawn at the horizon-shifted render centre.

dec 31 trail z audit (oz: poofs in wrong places,
z not in the calculation?): centre, horizon, and
contact scale were z-correct; the missing terms
were the rendered act offset/scale/rotation
(zoomies hop ~17dip at z=+1, ~6dip at z=-1),
previous width across z-ease resize quanta, and
puff font/drift/settle-gravity as fixed dip
values while the body scales 0.61..1.65 (far
poofs oversized and long-falling, near poofs
specks). spawn now interpolates width + canvas
render transform by footfall fraction; puff
size/drift/gravity scale by spawn depth plane
and the puff keeps its plane; emission threshold
is world speed so far-z walking sheds; gait
distance counts horizon travel during z movement;
audio sparkles spawn at the horizon-shifted
centre. regression: spawn = rendered paw ground
point at z=-1,0,+1.
