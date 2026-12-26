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

## module scaffold (shipped)

`modules/la.lay` is a real module from day one: own
artifact/channel/version, bundled fallback in the
shell zip, contract v17 pinned. this generation
subscribes to the snapshot, tracks tenant membership
across swaps, carries last-tenant in its snapshot,
and answers dispatch with a named not-yet: the
overlay window (summon/dismiss states, tenant tab
switcher, focus handoff, click-through outside the
pane, esc layering, geometry persistence, last-tenant
restore) is the la.lay lane's build on this contract,
and la.irc surface extraction is the la.irc lane's.
pinning (slice 2) and canvas (slice 3) are
contract-shaped, not shipped: the pinnable flag and
per-element geometry keys already exist.

## acceptance state

- contract tests: registration validation,
  active-generation snapshot, drain removal + OnDrain,
  publish-on-membership-change, generated commands
  tracking the snapshot, fake-second-tenant extension
  test (core `OverlayElementRegistryTests`), tenant
  swap through the real module host (fixture module,
  `ModuleHostTests.OverlayElementTenantSwap`), la.lay
  entry + subscription tracking + honest dispatch
  (wpf `LayModuleTests`).
- device checks owed on the lenovo, named as owed
  until the overlay window lands: summon over a
  borderless game, focus lands in composer, type and
  send, esc dismiss returns focus to the game, hotkey
  toggle from in-game, click outside pane reaches the
  game and pane stays, click pane refocuses, alt-tab
  does not list the overlay, exclusive fullscreen
  hides it, passkey ceremony is not covered by it,
  last-tenant persistence across a deck restart.
