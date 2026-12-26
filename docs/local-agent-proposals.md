# local-agent proposals in the deck

when a local agent wants a grant, an update, an exec, or an ssh
action approved, the proposal reaches you on both surfaces: your
phone, and the deck on your laptop. you can answer from either.
the proposal travels through the casu-mcp api fan-out, never from
the agent straight to the deck, and answering always means a
passkey signature over the exact scope — a yes in the deck is
never a plain unauthenticated click.

## model

- local-agent proposal (grant/update/exec/ssh) posts to casu-mcp
  relay.
- casu-mcp fans out: phone web-push/deep link AND deck command
  channel publish. one proposal, both surfaces, same expiry.
- the deck entry sits in the approvals queue at toast tier, with
  scope summary, expiry countdown, and native yes/no controls
  (below), plus open/copy for the approve link as a fallback.
- signing hard line: a yes is a passkey assertion over the
  canonical bytes, on the phone or inside the deck. no surface
  answers unsigned, and no deck answer mints a grant by itself.
- clears on resolve (casu-mcp publish clear) or expiry (deck local
  expiry clears; no result post, nothing executes).

## ingress contract (casu-mcp -> deck)

command channel, origin `mcp` only; any other origin refused.

`__local_proposal` args: `{id, proposal_kind: grant|update|exec|ssh,
title, scope_summary, approve_url (https), expires_at (rfc3339) |
timeout_secs}`

deck parks kind=`proposal`, presentation=`toast`,
class=`local-agent.<proposal_kind>`, origin=`local-agent`. one
pending proposal: new publish replaces prior proposal entry.

`__local_proposal_clear` args: `{id, resolution}` — casu-mcp
publishes on approve/deny/expire resolution; deck removes entry,
audits resolved. unknown id clears nothing, ok.

qr: approve link copy/open in queue detail; phone push remains
primary signing surface.

## native deck yes/no

the deck card answers directly, like any other approval card:
yes/no in the deck, passkey auth triggered inside the deck flow,
no separate browser and no link-only detour.

- card yes/no are native deck controls. yes is never a plain
  unauthenticated answer.
- deck fetches the same relay payload the approve page reads
  (`GET relay/page/proposals/<id>`), cross-checks canonical hash +
  challenge + kind exactly like the page, renders from canonical
  bytes (relay summary never rendered for signing). any mismatch =
  refuse, nothing signed.
- yes: native webauthn (windows api, webauthn.dll) assertion, rp
  `approve.casuconsulto.click`, user verification required,
  challenge = sha256(canonical || nonce || node_id) — identical
  formula/verification as phone page. passkey picker /windows hello
  is the platform's, inside deck flow.
- no: signed denial, denial canonical bytes, same assertion path. no
  unsigned denial.
- answer posts to existing relay page response route; agent verifies
  against enrolled credential, burns nonce, resolution clears deck
  entry via existing `__local_proposal_clear`. no api/agent change
  needed.
- credential: must be enrolled for approve rp and reachable from
  laptop (hello passkey enrolled via approve page on this machine,
  or phone hybrid). assertion failure surfaces honestly; approve
  link remains fallback, demoted.
- config `[approval] relay_url`, empty = default casu relay, env
  `LAPLAYA_APPROVAL_RELAY_URL`.

## keybind signing

exec approvals by keybind too: ctrl+alt+win+y on a visible proposal
(queue selected, card, or toast on screen -- visible-only guard
unchanged) opens the queue on it, renders canonical bytes, then
triggers the passkey signing flow; n = signed denial same path; u =
open its card. hidden proposal = no-op, never fall-through. y/n
never becomes a plain answer.

## dedupe/escalate + label

same-id `__local_proposal` repeats inside 60s dedupe: fields/expiry
refresh in place, no re-toast, no re-audit, response carries
`deduped:true`. a repeat at/after 60s since last surface escalates:
`surface_seq` bumps (wpf re-toasts despite the seen id), audit
`requested` with `escalated:true`, response `escalated:true`.
`__local_proposal_clear` ends the window (expiry or a replacing
proposal too): next publish of that id surfaces fresh at
`surface_seq:1`. every response -- errors included -- carries
`label` ("local-agent <kind> proposal[: <title>]").

## universal keybind

proposals are one kind in the universal approve matrix
([hub.md](hub.md)): visible y/n (queue/card/toast) opens queue detail,
renders canonical bytes, passkey-signs (n signed denial); u opens
queue detail; hidden = no-op. ssh signs natively -- canonical
byte-kind mirrors the approve page exactly (grant = no action field;
exec = entries+cwd+caps, action optional; update/ssh action names
the kind; unknown action or two-kind bytes refuse); echo field names
update/exec/ssh, grant rides `proposal` (verified app.js). future
proposal kinds route to this surface and refuse plainly until the
page and the deck learn them.
