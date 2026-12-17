# card bus — api routes, surfaces answer

status: spec only, no build. oz go to spec dec 16 2026
18:13 cst. supersedes the transport shape in
`docs/phone-approvals.md` (build 91) when built; that
shape stays live until migration phase 2 below.

## rulings vs proposals

oz rulings (dec 16 2026 18:08–18:12 cst):

- a card is a message pushed to the api; the api routes
  it to whatever connected channels/surfaces exist.
- the daemon is just a local interface: one surface plus
  executor, not the center, router, or authority.
- global allows are api-side: a globally allowed class
  bypasses confirmation on every surface and is sent out
  as a notification only.
- auto-allows are configurable per surface, including
  mobile and the laptop's local config. an auto-allow is
  a standing answer from that surface.
- conflict resolution is 1+4: (1) auto-answers are
  delayed — a generalized veto window during which any
  surface can veto or escalate, silence everywhere
  consents; (4) presence-aware — only a present/active
  surface's standing answers count. an idle surface
  neither auto-answers nor blocks.

tacitus proposals (not oz-ratified; open questions):

- signed answers over the card hash (passkey on phone,
  device key on laptop), transport untrusted, so api
  compromise is not approval compromise.
- auto-yes-now (timer zero) on a class another present
  surface wants to ask about requires global-allow
  status; otherwise timer zero is clamped to a minimum
  objection window.
- deck cards, dialogues, and local-agent grants converge
  on one signed-answer bus, with the grant boundary in
  "local-agent boundary" below.

## model

- the api (`api.casuconsulto.click`, card-bus service)
  holds card state, policy resolution, fan-out, and
  first-answer arbitration. it is the router and the
  record; it never executes anything.
- a **surface** is a connected subscriber that can
  render cards and answer them: desktop deck (daemon +
  shell), phone approve pwa, future surfaces (discord,
  la.irc, dashboard) by registration, not by daemon
  changes.
- an **executor** is a subscriber with hands: it
  receives resolved cards addressed to it and performs
  the action. the laptop daemon is executor for deck
  commands and simultaneously the desktop surface.
  executor and surface are separate roles; one process
  may hold both.
- a **card** is one approval or dialogue: id, class,
  kind (`approval`|`dialogue`), title, body, fields,
  origin, executor target, created/expires timestamps,
  and `card_hash` (sha256 over compact sorted-key json
  of the card as rendered, pinned at publish; pause
  moves expiry outside the hashed content).
- answers are `yes` / `no` / `other` (yes-and /
  no-instead + text) for approvals, field answers for
  dialogues. every answer names its surface and is
  signed over `{card_id, card_hash, decision, answers}`
  (proposal above). first valid signed answer wins;
  later answers are refused with the resolution record.
- approval rendering hard line unchanged: the signing
  surface is fixed/dumb/canonical from canonical bytes;
  cards/wizards/notifications are declarative, may
  explain/collect/deep-link, and are never the thing
  signed in. a surface that cannot sign canonically can
  render and deep-link but cannot answer signing-class
  cards.

## policy resolution

evaluated by the api at publish and re-evaluated on
presence change, in this exact order:

1. **global allow**: if the card's class matches an
   api-side global allow, the card resolves immediately
   `decision: yes, answered_via: global-allow`, no
   surface is asked, and a notification (not a
   confirmation) fans out to connected surfaces.
2. **collect present surfaces**: surfaces with a live
   connection and a fresh presence signal (below).
   absent/idle surfaces are excluded from standing
   answers and from blocking; they still receive the
   card for rendering when they reconnect, if unexpired.
3. **standing answers**: each present surface's config
   for the class is one of `ask`, `auto-yes:<secs>`,
   `auto-no:<secs>`, `ignore`. a standing auto-answer
   schedules resolution at `now + secs` (the generalized
   veto window). the earliest scheduled standing answer
   is the pending outcome; ties break to `no`.
4. **objection window**: until the scheduled time, any
   present surface may `veto` (resolve `no` now),
   `escalate` (cancel all standing answers; card becomes
   pure ask on every present surface), or answer
   explicitly (resolves now). interaction (other-text
   focus/typing) pauses the timer from any surface;
   hiding/closing a surface does not.
5. **ask**: if no standing answer is scheduled, the
   card waits for an explicit answer until expiry.
   expiry resolves by card kind: approval-ask silence
   denies, dialogue silence returns timeout; a lapsed
   standing-answer timer resolves with that answer,
   audited `answered_via: auto:<surface>` — never a
   fake human yes.
6. **resolution fan-out**: every surface and the
   executor receive `{decision, answered_via, surface,
   at}`. losing surfaces render answered-elsewhere
   naming the surface/mechanism. the executor executes
   only on a resolution whose signature set verifies
   (proposal) and whose card_hash matches its target
   action; otherwise it refuses and logs.

timer-zero clamp (proposal): `auto-yes:0` is honored
only for globally allowed classes (where step 1 already
resolved) or when no other present surface configures
`ask` for the class; otherwise it clamps to a minimum
objection window (default 30s, api config).

## presence

- each surface heartbeats presence with its connection:
  phone = pwa foreground or push-subscription alive +
  recent interaction; desktop = shell running + user
  not idle (input recency). exact signals per surface
  are implementation, the contract is: `present`
  boolean + `last_active_at`, refreshed at least every
  60s, stale after 180s.
- presence gates standing answers only. explicit human
  answers are accepted from any authenticated surface
  regardless of presence.
- presence loss mid-window: that surface's scheduled
  standing answer is cancelled and policy re-evaluates;
  if no standing answer remains, the card falls back to
  ask with its original expiry. presence gain
  mid-window: the surface may object/escalate/answer,
  and its standing answer schedules from gain time,
  never retroactively.

## surface registration and capabilities

- `POST /cards/v1/surfaces` registers `{surface_id,
  kind, capabilities: [render, answer, sign, execute,
  notify], classes: [...], presence}` under the
  surface's credential; registration is idempotent and
  re-registration updates capabilities.
- fan-out is capability-filtered: render surfaces get
  the card, notify-only surfaces get the summary,
  executors get resolutions for their target only.
- a surface that disconnects keeps its config
  server-side; reconnect replays unexpired pending
  cards and resolutions it missed.

## api

base `https://api.casuconsulto.click/cards/v1`
(configurable everywhere; nothing hardcoded beyond
config-layer defaults).

- `POST /cards` publish (origin credential): card as
  above; returns id, hash, policy outcome so far
  (global-allow resolution, scheduled standing answer,
  or asking).
- `GET /cards?state=pending|resolved` list for a
  surface; `GET /cards/<id>` one card + resolution.
- `POST /cards/<id>/answer` signed answer; 409 with
  resolution record if already resolved, 410 if expired.
- `POST /cards/<id>/object` `{veto|escalate|pause|
  resume}` from a present surface.
- `WS /cards/stream` or long-poll equivalent: card,
  resolution, and policy-change events per surface.
  (transport choice open; bownser ws envelope shape is
  the house pattern.)
- `GET/PUT /policy/global` global allows (admin
  credential only); `GET/PUT /surfaces/<id>/policy`
  per-surface standing answers (that surface's
  credential, or admin).
- push doorbell: publish and scheduled-standing-answer
  events trigger web-push to subscribed surfaces
  (summary + deep link only; no answers/secrets/hash in
  payload). resolution does not buzz.

## auth and signing

- every surface and origin holds its own revocable
  credential; no unauthenticated publish, list, answer,
  or policy endpoint. unconfigured auth fails closed.
- answer signing (proposal): phone signs with the
  enrolled passkey, desktop with a device key in the
  deck config dir, over the canonical answer bytes.
  the api verifies and records; the executor
  re-verifies before executing, so a compromised or
  lying api cannot fabricate an approval the executor
  will honor. replay is refused by card id + resolution
  state on both api and executor.
- passcode-session (build 91 phone auth) remains the
  floor for rendering/list until signing lands; signing
  is required for classes marked `signing` in policy.

## config shapes

api global policy (server-side store, admin-edited):

```json
{"global_allow": ["player.playback"],
 "min_objection_secs": 30}
```

laptop ini (daemon as desktop surface + executor):

```ini
[approval]
surface_policy.player.playback = auto-yes:0
surface_policy.hub.lifecycle = auto-yes:120
surface_policy.default = ask
bus_url = https://api.casuconsulto.click/cards/v1
```

phone pwa policy (stored server-side per surface,
edited in the pwa):

```json
{"player.playback": "auto-yes:30",
 "hub.lifecycle": "ask",
 "default": "ask"}
```

class names are daemon/origin-assigned, never
self-classified by the requesting agent. invalid policy
values fail closed to `ask` and log.

## offline and asleep semantics

- executor offline at publish: card still fans out and
  can be answered; resolution waits for the executor
  until card expiry, then resolves `executor-offline`
  and notifies. an answered card is never executed late
  past expiry.
- api unreachable from a surface: that surface renders
  its last known state marked stale; explicit answers
  queue locally only if they can be signed and carry
  the card hash, and are refused if the card resolved
  meanwhile. desktop local control never gates on the
  bus: local commands from the laptop itself do not
  become cards.
- origin offline after publish: resolution is recorded
  and delivered on reconnect; audit is complete either
  way.

## audit

one append-only record per card: publish (origin,
class, hash), policy evaluation (global allow, present
surfaces, standing answers scheduled/cancelled),
objections, pauses, resolution (decision, mechanism,
surface, signature verification), executor outcome.
`answered_via` values: `global-allow`, `auto:<surface>`,
`veto:<surface>`, explicit surface id, `timeout`,
`executor-offline`. silence is never recorded as a
human yes.

## local-agent boundary

local-agent grant/update proposals keep passkey
canonical signing over the exact grant scope, hard caps,
and nonce burning, unchanged. convergence means they
publish to the same bus as `signing`-class cards and
fan out to the same surfaces; it does not mean deck
answers can mint grants, global allows can bypass grant
signing, or standing auto-answers apply to grant
classes. grant classes are excluded from global allow
and auto-answer by construction.

## migration from build 91

1. **bus service**: stand up `/cards/v1` beside the
   existing relay; casu-mcp publishes cards to the bus
   in parallel with the build-91 expected-card flow;
   phone pwa reads from the bus. daemon behavior
   unchanged. verify parity of card state.
2. **daemon as surface**: daemon subscribes to the bus
   for desktop rendering/policy/execution; daemon-side
   parking and `__phone_answer` retire; approvals queue
   renders bus state. build-91 relay routes go read-only
   for in-flight cards, then delete.
3. **policy move**: ini `[approval] policy.*` migrates
   to desktop surface policy; veto:120 lifecycle default
   becomes desktop `auto-yes:120` + phone `ask` (or oz's
   chosen split); global allows start empty.
4. **signing**: passkey/device-key answer signing;
   classes marked `signing` require it; executor
   re-verification on.
5. **grants converge**: local-agent proposals publish
   as signing-class cards; approve pwa becomes one
   surface among several for them too.

each phase ships behind config (`bus_url` empty =
build-91 behavior) and is reversible until phase 2
deletes the relay routes.

## open questions

- signed answers proposal: ratify, and which classes
  are `signing` from day one?
- timer-zero clamp proposal: ratify, and the minimum
  objection window value?
- presence signals: phone foreground detection limits
  in ios pwa; desktop idle threshold; is push-delivery
  receipt a presence signal?
- stream transport: websocket vs long-poll per surface
  kind; replay window length.
- global allow administration surface: pwa settings,
  palette command, api-only?
- dialogue fields under standing answers: auto-answer
  applies to approvals only, or dialogues with declared
  default field values too?
- multi-executor cards (one card, two laptops): out of
  scope until a second executor exists?

## implementation amendment — phases 1-2 built (dec 16 2026)

oz go dec 16 2026 18:17 cst. phases 1 (bus service) and 2
(daemon as surface) built together; phase 3 policy move is
the ini translation below; phases 4 (signing) and 5 (grants
converge) remain future work with the v1 gap named here.

resolved defaults (were open questions):

- **signed answers**: signing classes are `hub.lifecycle`
  (+ `hub.update`/`hub.reload`), `module-install*`, and
  grant-adjacent classes. playback/dialogue are session-auth
  in v1. every resolution carries a hash-bound signed-answer
  structure `{card_id, card_hash, decision, other_kind,
  text, answers, surface, auth_method, signature}` and the
  executor re-verifies structure + `card_hash` recompute +
  class/held-command consistency + expiry + replay before
  executing. **named gap**: `signature` is null in v1 —
  passkey/device-key signing is not faked. the approve
  passkey registry is agent-side (local-agent) so the bus
  cannot verify it, and the daemon has no device key yet.
  session/device-token auth is the floor until phase 4.
  grant classes stay excluded from global allow and standing
  auto-answers by construction, so no bus answer mints a
  grant.
- **timer-zero clamp**: minimum objection window **10s**
  (supersedes the 30s proposal default) when another present
  surface asks; `auto-yes:0` is otherwise honored, and
  global allow already resolved at step 1.
- **presence**: stale after **180s** without heartbeat.
  desktop idle threshold config `[approval] bus_idle_secs`,
  default **300s** (windows `GetLastInputInfo`; heartbeat
  every ~25s with the long-poll). phone present =
  pwa foreground (heartbeat 30s while open + visibility
  changes); a closed/backgrounded phone goes absent and
  neither auto-answers nor blocks.
- **transport**: long-poll v1 (`GET /cards/v1/stream?
  since=<seq>&wait=25`), replay from seq; list replays
  unexpired pending cards on reconnect.
- **global-allow administration**: admin config file
  (`state/card-bus.json`, mode 600, beside the relay in
  casu-mcp) + phone pwa settings behind the dashboard
  passcode session (the session is the admin credential;
  optional `CARD_BUS_ADMIN_KEY` bearer beside it).
- **dialogue standing answers**: only with explicit
  declared field defaults (`default` per field at publish);
  no defaults, no standing auto-yes for dialogues.
- **executor**: single executor v1 (desktop daemon).

implementation shape, as built:

- the bus lives in casu-mcp at `/cards/v1` (beside the
  relay, not a new service): publish/list/get/answer/object/
  activate/executor-outcome, surfaces register/presence/
  policy, policy/global, stream long-poll. policy resolution
  in the exact order above, re-evaluated on presence/policy
  change; standing schedules keep their fire time across
  heartbeats. audit append-only (`state/card-bus-audit.jsonl`
  + per-card record); `answered_via` honest (`global-allow`,
  `auto:<surface>`, `veto:<surface>`, surface id, `timeout`;
  executor-offline is an executor state beside the honest
  `answered_via`, never overwriting it). push doorbell reuses
  relay subscriptions: summary + `?deck=<phone_id>` deep link
  only, no body/fields/answers/hash; resolution does not
  buzz; global-allow is notification via stream/list, no
  push.
- **activation** (migration hybrid): casu-mcp publishes the
  card when it posts the command (origin-assigned class from
  the command it posted; agent controls none of it), but the
  card is `expected` — invisible, no push, no standing
  schedule — until the daemon activates it by parking the
  held command with its rendered title/body. global-allow
  alone evaluates at publish. an expected card nobody
  activates (policy-always fallback, refused, asleep) sweeps
  silently. `card_hash` pins at activation over
  `{id, kind, class, title, body, fields, origin, executor}`;
  expiry/policy live outside the hash so pause moves expiry
  freely.
- **auth, fail closed, existing seams**: phone surface +
  admin = build-91 passcode session. desktop surface/
  executor = enrolled device token delivered over the
  existing command channel (`__bus_enroll`, origin mcp only,
  token never in the enroll response; pending token
  activates on first use and revokes the previous; daemon
  stores it `cache_dir/laplaya-bus-token` 0600) — no new
  credential for oz to copy. http origin publish needs
  `CARD_BUS_ORIGIN_KEY` (unset = 503; casu-mcp's player
  module publishes in-process). unauthenticated everything
  is 401.
- **daemon**: `[approval] bus_url` empty = build-91 exactly.
  set + bus reachable = desktop surface + executor: register
  with standing policy, presence heartbeat idle-aware,
  long-poll stream, queue renders bus state (scheduled
  answer, present surfaces, pause), desktop answer/pause
  post to the bus, resolution event executes after
  re-verification, executor outcome reported. bus set but
  unreachable = build-91 fallback per card, logged; a bus
  card whose bus dies resolves timeout locally after
  expiry+60s grace, never executes late. `__phone_answer`
  and the relay stay live for fallback cards until the bus
  is proven.
- **policy move**: explicit `[approval]
  surface_policy.<class>=ask|auto-yes:<secs>|auto-no:<secs>|
  ignore` wins; absent that, legacy `policy.*` translates
  (always -> auto-yes:0, veto:<s> -> auto-yes:<s>) over the
  migration default desktop `hub.lifecycle auto-yes:120` +
  phone `ask`, so `bus_url` alone preserves veto:120.
  global allows start empty.
- **phone pwa**: reads/answers the bus first (veto/escalate
  when a standing answer is scheduled), build-91 relay
  fallback when the bus is unreachable; presence heartbeat;
  settings for phone standing answers + global allow +
  min-objection behind the passcode session.

## presentation tiers (amendment, dec 16 2026 22:37 cst)

provenance: oz reported he never sees approval cards pop
up, the queue gets forgotten, and the notification is not
notable where it appears (bar now-playing line); oz
suggested a system-level notification and cards carrying
metadata for display-card vs queue. the tier model, floors,
badge, and escalation schedule below are tacitus framing
built on that report, not oz-ratified clause by clause.

- every parked card carries `presentation` metadata:
  `queue` (approvals queue + persistent bar/tray badge
  only), `toast` (+ deck-owned toast window; click opens the
  queue with that card selected), `card` (+ modal card
  window pops; toast click opens the card). clickable
  toasts are deck windows routed per toast id, not
  winforms balloon tips: shell-rendered balloon toasts
  don't reliably raise the click event (oz dec 16 23:04
  cst, update-approval toast click did nothing), and
  each toast keeps its own handler so a newer toast
  can't steal an older one's target. shown/clicked/
  dismissed/expired all log with the route label. badge count
  persists on deck bar and tray icon until the queue
  empties.
- the proposer sets the tier (`args.presentation` on a
  gated command, `presentation` on `__dialogue`/`__hub`
  args). the daemon assigns a floor by class from the held
  command alone: `hub.lifecycle`, exec, and grant-adjacent
  classes at least `toast`; destructive and send-as-oz
  classes `card`. the proposer may raise the tier, never
  lower it below the floor. invalid proposer values are
  ignored (default stands), never honored downward.
- no proposer value: `[approval] presentation_default`
  (default `toast`) for approvals, `card` for dialogues
  (they always popped). resolved tier + source
  (`proposer|default|dialogue-default|floor:<tier>`) ride
  the pending entry, audit, log, and bus activation
  payload; the bus carries the field, surfaces render it.
- expiry escalation: toast/card tiers re-toast at
  half-life and again in the final minute
  (`[approval] escalation`, `escalation_final_secs=60`);
  short windows skip half-life when it would land inside
  the final minute; paused timers never escalate; final
  minute re-pops a snoozed card-tier card.
- card pop respects `[approval]
  card_respect_fullscreen=true`: while a fullscreen app
  owns the screen the pop defers (toast + badge carry it,
  logged once) and lands when the screen clears.
- visible-only approve/veto/other keybinds; a toast on
  screen counts as its approval being visible (oz dec 17
  14:08 cst, most recent visible toast; hidden queue head
  still never a target), phone push and
  answering, policy resolution and audit honesty.
