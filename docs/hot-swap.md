# casu-deck update-in-place / hot-swap roadmap

status: spec only, no build go beyond slice 1 trivialities.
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
- window geometry persistence (`[windows] size.<key>`) is
  state-externalization groundwork for every higher tier:
  geometry must live outside the thing being swapped.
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
