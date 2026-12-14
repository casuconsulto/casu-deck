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
  tray, anchors/appbar/strip, audit, approvals, dialogues,
  agent views, options, logs, updates, identity/auth.
- **modules** own one property each. the player is module
  one. a module registers surfaces, commands, and status
  with the hub; it does not own windows or keybinds
  directly.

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

### future modules (shape only, not commitments)

each casu-mcp property can grow a local face the same way:
tasks (sign-off on dispatch, view of what's waiting),
pond (ingest progress view — already half here), discord
(approval cards for destructive verbs), bouncer (send
sign-off), gigglebitch (render progress). a module needs:
a command namespace, gateable-command declarations with
card summaries, optional status section, optional
surfaces. if it needs none of those, it stays server-only;
the hub is not a tax every property pays.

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
   surfaces (folders/namespaces, keybind registry,
   window manager); daemon splits hub core vs player
   module (packages, status sections additive — flat
   fields stay until wpf reads sections). tests pin
   behavior; geometry/hotkey/audit regressions gate merge.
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
   repo rename last, once.
5. **second module**: the proof. smallest real one wins
   (pond progress view is nearly free; tasks sign-off is
   the most valuable). if module two needs hub changes
   beyond registration, the boundary was wrong and gets
   fixed then, in the open.

invariants across all phases: local control never gates;
timeout is a denial, never silence; audit append-only and
complete; oz's window placement is his; declarative
catalog only, no agent code on the desktop; one-click
self-update keeps working (a rename that breaks update
strands the installed base of one, who is oz, which is
worse).

## non-goals

- splitting into multiple apps/binaries. one install is
  the point; modules are codepaths, not products.
- a plugin system for third parties. modules are ours,
  compiled in, registered in code. bb's plugin lesson is
  direction, not mechanism (see mcp-dialogues.md).
- moving server logic local. casu-mcp stays the server;
  the hub presents, gates, and audits.
- renaming anything outside phase 4. the name is picked
  (casu-deck); the rename still happens once, whole,
  with aliases — no half-renames in the meantime.

## open calls for oz

(hub name closed dec 14 ~15:08 cst: casu-deck.)

1. hub channel timing: phase 3 as written, or straight to
   hub channel when module two lands.
2. second module: pond view vs tasks sign-off vs other.
3. icon: la.playa touch icon stays hub-wide until a hub
   mark, or player-only with a neutral hub glyph.
