# phone approvals — every casu-deck card, both surfaces

anything sent to the laptop to approve is also approvable from
the phone. both surfaces are pushed to, and the answer comes
from wherever it comes from — first answer wins, and the other
surface says so. this document is the transport that makes that
true today; [card-bus.md](card-bus.md) is the planned general
form of the same idea.

## model

- every pending card the daemon holds — approval (ask and veto
  policies) and dialogue (`player_ask` fields) — is presented on
  desktop (approvals queue / card, unchanged) and on the phone
  (approve pwa, `?deck=<phone_id>`), with a web-push doorbell to the
  phone on card creation.
- first answer wins, atomically, in the daemon's single main loop.
  the losing surface shows the card as answered elsewhere, naming
  the surface. audit and result `answered_via` are honest: `phone`,
  the existing desktop values (`wpf`, `keybind`), `veto-window`,
  `timeout`, `always`/`auto`.
- policy is unchanged: `always` never creates a card on either
  surface; veto silence still auto-approves at lapse; ask silence
  still denies at expiry. interacting (other-text focus/typing)
  pauses the timer from either surface; hiding/closing a surface
  does not.
- local-agent grant/update proposals are not deck cards: they keep
  passkey canonical signing on the same approve origin, untouched.
  deck cards are declarative explain/collect; nothing on the phone
  surface is signed in the grant sense, and no deck answer can mint
  a grant.

## transport

no new credential is provisioned to the laptop. the card mailbox
lives in casu-mcp (`deck_cards.py`), beside the local-agent relay,
reusing its web-push subscriptions and vapid keys (same approve
origin, so the existing phone subscription rings for deck cards
too).

1. casu-mcp's player module posts a command as today and, for
   commands that can gate (playback, hub lifecycle, `__dialogue`),
   registers an *expected card* in-process under the command id,
   with a fresh unguessable `phone_id` (128-bit). registration alone
   shows nothing and pushes nothing: policy `always` and refused
   commands never become cards.
2. when the daemon actually parks a card, it posts
   `POST /deck-cards/v1/cards/<command_id>/live` with the card as
   rendered (kind, title, body, fields, policy, class, expires_at)
   and `card_hash` (below). the relay accepts only ids it registered
   itself, marks the card live, and sends the push doorbell (summary
   + deep link only). first live post pushes; re-posts do not
   re-ring.
3. on any resolution — desktop answer, phone answer, veto lapse,
   timeout — the daemon posts
   `POST /deck-cards/v1/cards/<command_id>/resolved`
   `{via, decision}`; first resolved post wins relay-side, so the
   phone list can show "answered on desktop" / "veto window lapsed"
   honestly.
4. a phone answer travels back over the existing command channel:
   casu-mcp (server-side, holding the command key; no mcp tool
   exposes this) posts `__phone_answer`  `{card_id, card_hash,
   decision, other_kind, text, answers}` targeted at desktop. the
   daemon accepts it only with origin `mcp`, only for a
   still-pending card, and only when `card_hash` recomputes equal —
   the answer is bound to the exact card content the phone
   displayed. `__phone_pause`  `{card_id, paused}` carries the
   interaction-pause the same way. neither verb posts a result of
   its own; the card's own result posts as today with
   `answered_via: "phone"`.
5. if the laptop is asleep/offline, no card parks, nothing pushes,
   and the command expires undelivered as today. if the daemon parks
   a card but the relay is unreachable, the desktop card is
   unaffected and the failure logs. a phone answer for an
   expired/resolved card is refused relay-side (409) and, if it
   races past, daemon-side (no pending card / hash mismatch) — never
   executed.

`card_hash` is sha256 hex over the compact, sorted-key json of `{id,
kind, title, body, fields, policy, expires_at}` exactly as the
daemon rendered the card. the relay stores it opaque and compares
the phone's echoed hash; the daemon pins the hash at park time and
compares against the pin before answering (pause/resume moves
expires_at, so a literal recompute would refuse answers after any
interaction-pause; the pin binds to the card as shown).

## phone auth

- the deck view on the approve pwa requires login with your
  dashboard passcode (the relay already holds its sha256 as
  `MCP_PASSCODE_HASH`); the relay issues a short-lived hmac session
  bearer token for the approve origin (`DECK_CARD_SESSION_SECRET`,
  generated once at deploy, preserved). login is rate-limited per
  ip; wrong passcode and expired session are plain 401s.
- no unauthenticated endpoint lists cards or accepts an answer. the
  daemon-facing live/resolved posts are unauthenticated but
  id-bound: they only affect cards casu-mcp itself registered, and
  the worst a forged post achieves is a misleading phone summary or
  a denial of the phone surface for that card — the daemon remains
  authoritative, the hash binds the answer to the real card, and
  desktop answering is never blocked.
- replay: an answer is accepted relay-side once (the entry
  resolves); a replayed answer post gets 409, and a replayed
  `__phone_answer` command finds no pending card daemon-side.
  expired cards refuse answers on both sides.

## phone surface

- `approve.casuconsulto.click/?deck=<phone_id>` deep-links one card;
  bare deck view lists pending cards plus recently resolved ones
  with their answering surface.
- approval: yes / no / other with yes-and / no-instead toggle and
  text. dialogue: every field type (text, choice, yes-no-other) with
  required validation mirroring desktop. veto/ask countdown renders
  from `expires_at`, shows paused state, and other-text focus pauses
  via `__phone_pause` (blur resumes).
- push tap opens the absolute deep link in a fresh window
  (`clients.openWindow`), never navigate-an-existing-window (ios
  dropped the `?request=` that way).
- ios constraints honored: push only from the installed home-screen
  pwa (already subscribed for local-agent); no inline notification
  actions are assumed.

## config

`[approval]` in the deck ini (env overlay in parentheses):

- `phone_push=true|false` (`LAPLAYA_APPROVAL_PHONE_PUSH`, default
  true): off = no live/resolved posts, no push; desktop behavior
  identical. phone answers still refuse daemon-side when off (no
  card hash was ever published).
- `phone_relay_url` (`LAPLAYA_APPROVAL_PHONE_RELAY_URL`, default
  `https://mcp.casuconsulto.click/deck-cards/v1`).
- `phone_approve_url` (`LAPLAYA_APPROVAL_PHONE_APPROVE_URL`, default
  `https://approve.casuconsulto.click`), used for the push deep link
  the relay composes.

relay-side env: `MCP_PASSCODE_HASH` (existing),
`DECK_CARD_SESSION_SECRET` (deploy-generated, preserved). unset
passcode hash = deck phone routes 503, fail closed; local-agent
relay routes are unaffected either way.

## open questions

- passkey assertion for deck answers, stronger than the passcode
  session, needs a relay-side credential registry. it is planned,
  not required by the current shape.
- push on resolution (buzz when answered elsewhere): no; the list
  state is enough.
