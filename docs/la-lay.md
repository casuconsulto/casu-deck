# la.lay

oz dec 25 2026 spec: generalized overlay layer hosting
tenant elements over borderless/windowed games. first
tenant: la.lay:irc. canonical spec lives in the specs
repo (`la-lay.md`); this file records what shipped in
the deck lane and the contract shape other lanes build
against.

## host contract (contract v17, shipped)

- a tenant module registers overlay elements during
  `Initialize` via
  `IModuleHostContext.RegisterOverlayElement(descriptor)`:
  element id (`irc.full`, must carry the tenant's own
  prefix -- la.irc registers `irc.*` only), title,
  surface factory handed over as `object` (contracts
  carries no wpf reference), preferred width/height,
  anchor (`center`, `top-left`, ... `bottom-right`),
  pinnable flag, focus callback, and lifecycle
  callbacks (summoned / dismissed / pinned / unpinned /
  drain). invalid or duplicate descriptors throw by
  name, failing Initialize with the running generation
  kept. la.lay itself cannot register: host, not
  tenant.
- the shell aggregates registrations keyed by
  (tenant module id, generation) in
  `OverlayElementRegistry` (core, pure) and lends
  la.lay the active-generation snapshot via
  `GetOverlayElements()` +
  `SubscribeOverlayElements(onChanged)` (la.lay only;
  other modules get an empty snapshot + dead
  subscription, logged). a candidate generation
  registers beside the running one without displacing
  it; membership flips at cutover, before the old
  generation drains and before the new one activates;
  initialize/activate failure drops the candidate's
  registrations with the running tenant untouched.
  drain fires each element's `OnDrain`, unregisters
  the generation, and the snapshot already excludes
  it -- la.lay never holds a surface from a drained
  generation. la.lay draining drops only its
  subscription; tenants are untouched.
- commands: la.lay declares `lay.toggle`,
  `lay.next-tenant`, `lay.prev-tenant` (declared in
  core `LayCommands`, reserved + bindable while the
  module is down). one `lay.<tenant>` command per
  registered tenant is generated from the snapshot by
  the shell (`LayCommands.Generated`, action
  `lay-tenant:<module-id>` routed to the la.lay
  generation): a new tenant gains its summon command
  with zero la.lay changes, a drained tenant loses
  it. default chord `ctrl+alt+win+t` is a row in the
  central defaults table (`sem-lay`, l is library),
  rebindable in the palette. la.keys needs no change:
  press-only toggle.
- diagnostics: `shell.modules[].overlay_elements`
  names each active generation's registered element
  ids.
- settings: `[lay] default_opacity` (0.2-1.0, default
  0.92). per-element geometry/opacity persist under
  `[lay.<tenant>.<element>]`, written by la.lay.

## overlay window (slice 1, shipped)

`modules/la.lay` owns the pane: `LayModule` (states,
dispatch, persistence) + `LayWindow` (code-built, no
xaml/baml) + `LayState`/`LayGeometry` (pure tenant
ordering, geometry math, ini shape).

- pane-sized window, deliberately not a transparent
  fullscreen canvas: clicks outside the pane never
  touch the window, so they reach the game by
  construction, nothing swallowed, no mouse hook.
  canvas (slice 3) revisits geometry; single-pane
  does not need hit-test transparency.
- registered with the shell (`lay`, default-pinned,
  `topmost.lay=0` in `[windows]` opts out) so topmost
  policy and the passkey-ceremony drop come from the
  shell. `HideOnFullscreen=false` on purpose: the
  shell probe (foreground covers its monitor) cannot
  tell a borderless game -- the exact surface la.lay
  exists for -- from exclusive fullscreen, and would
  hide the pane over borderless games. exclusive is
  probed via `SHQueryUserNotificationState`: only
  `QUNS_RUNNING_D3D_FULL_SCREEN` hides the pane
  (without dismissing; restore does not steal focus).
  busy/focus-assist states never hide it; probe
  failure fails open.
- hidden from alt-tab and taskbar always:
  `ShowInTaskbar=false` plus explicit toolwindow
  bits (shared `WindowChromeStyle` verdict),
  re-applied on source init and every show.
- summon: `lay.toggle` (ctrl+alt+win+t) lands on the
  last tenant, persisted in `[lay] last_tenant`
  across restarts and in the swap snapshot (which
  also carries summoned state, so a generation swap
  mid-typing reopens the pane). `lay.<tenant>`
  summons straight to a tenant (already there =
  refocus). `lay.next-tenant`/`lay.prev-tenant`
  cycle the tab order, wrapping; from closed they
  summon on the last tenant. tenant tabs at the top
  of the pane, selected tab bold with an accent
  underline (shape, not color alone). focus lands
  via the tenant focus callback after `OnSummoned`.
- dismiss: hotkey toggles from anywhere; esc only
  while the overlay has focus, tenant-local esc
  layers first (surface tunnel handlers mark
  handled; the window's bubble handler dismisses
  only an unclaimed esc). no global esc swallow.
  esc/hotkey dismiss returns focus to the
  pre-summon foreground window when it still
  exists. alt+f4 is a dismiss, never a closed
  window in a live generation.
- focus loss dismisses (oz dec 25 2026 device
  feedback, reversing summoned-but-unfocused
  persistence): clicking outside the pane exits
  overlay mode and the click still reaches the
  game; alt-tab away dismisses too. deactivation
  is a hint, the verdict runs deferred against
  the settled foreground (`LayState
  .FocusLossDismisses`), and the 1s probe tick
  re-checks panes restored without activation
  (exclusive restore, ceremony end). foreground
  that is the pane, a window owned by the pane
  (tenant file dialogs), or any same-process
  window (tenant child windows like the ansi
  viewer, other deck surfaces) is tenant/deck
  focus, not outside; a passkey ceremony is
  covered by the host ceremony flag; no
  foreground (alt-tab transient) fails open.
  focus-loss dismiss never yanks focus back --
  it is already where the user clicked. dismiss
  ends overlay mode only: pinned elements
  (slice 2) render in their own layer and stay
  visible through it.
- surfaces are cached per (tenant, generation,
  element), created lazily on first show, detached
  when the snapshot drops them; a removed
  generation's lifecycle callbacks are never invoked.
  shown tenant drains under a summoned pane: fall
  back to another tenant or the empty state. same-
  tenant generation swap rebuilds the surface in
  place and the new generation hears `OnSummoned`.
  factory failure is named in the pane. la.lay
  draining hides the pane, fires the shown element's
  `OnDismissed`, and drops only its subscription;
  tenant sessions are untouched.
- geometry/opacity: per element under
  `[lay.<element-id>]` (`lay.irc.full` =
  lay.<tenant>.<element>): `anchor`, `offset_x`,
  `offset_y`, `width`, `height`, optional `opacity`.
  anchor+offset, not absolute left/top, so the pane
  re-anchors to the pre-summon foreground window's
  display. drag (header) and resize (grip) while
  summoned rewrite the same keys, debounced and on
  dismiss/switch; opacity is never written by
  drag/resize, so `[lay] default_opacity` (live)
  still reaches elements without their own.
  mixed-dpi multi-monitor conversion is approximate
  (named open edge in the spec).
- theme follows the deck theme via resource
  references; the pane carries no palette of its own.
- known contract gap, worked around: no
  tenant->host dismiss callback in v17, so la.irc's
  in-surface esc/close routes through
  `DispatchCommand("lay.toggle")`. correct while
  the overlay is open (toggle = dismiss); a tenant
  that wants dismiss-without-toggle semantics needs
  the callback added to the contract.
- pinning (slice 2) and canvas (slice 3) are
  contract-shaped, not shipped: the pinnable flag
  and per-element geometry keys already exist.

## acceptance state

- contract tests: registration validation,
  active-generation snapshot, drain removal + OnDrain,
  publish-on-membership-change, generated commands
  tracking the snapshot, fake-second-tenant extension
  test (core `OverlayElementRegistryTests`), tenant
  swap through the real module host (fixture module,
  `ModuleHostTests.OverlayElementTenantSwap`).
- la.lay window tests (wpf `LayModuleTests`): entry
  contract, summon/dismiss/esc transitions with
  focus return, toolwindow alt-tab bits, fake second
  tenant registering after la.lay is running,
  appearing in the switcher, summoning, cycling,
  and draining under the pane with fallback,
  last-tenant + geometry persistence across module
  instances, empty state, exclusive-hide verdict,
  geometry math, focus-loss dismiss (tenant child
  / owned dialog / ceremony / transient stay,
  outside foreground dismisses without focus
  return, esc still returns focus).
- device checks owed on the lenovo, named as owed
  until done: summon over a borderless game, focus
  lands in composer, type and send, esc dismiss
  returns focus to the game, hotkey toggle from
  in-game, click outside pane reaches the game and
  overlay hides, alt-tab away hides, tenant popup /
  dialog does not dismiss, alt-tab does not
  list the overlay, exclusive fullscreen hides it,
  passkey ceremony is not covered by it, draft
  continuity slide-out<->overlay, last-tenant
  persistence across a deck restart.
