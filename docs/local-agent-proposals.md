# local-agent proposal surfacing in casu-deck

oz, dec 16 2026 23:22-23:23 cst. api fan-out: phone + deck.
not agent -> deck direct.

## model

- local-agent proposal (grant/update/exec) posts to casu-mcp relay.
- casu-mcp fans out: phone web-push/deep link AND deck command
  channel publish. one proposal, both surfaces, same expiry.
- deck entry is notification/deep-link only: approvals queue +
  toast tier, scope summary, expiry countdown, open/copy approve
  link. no yes/no/other, no keybind answer, no pause.
- signing hard line: phone passkey on approve origin only.
  deck never signs, never answers, never mints grants.
- clears on resolve (casu-mcp publish clear) or expiry (deck
  local expiry clears; no result post, nothing executes).

## ingress contract (casu-mcp -> deck)

command channel, origin `mcp` only; any other origin refused.

`__local_proposal` args:
`{id, proposal_kind: grant|update|exec, title, scope_summary,
approve_url (https), expires_at (rfc3339) | timeout_secs}`

deck parks kind=`proposal`, presentation=`toast`,
class=`local-agent.<proposal_kind>`, origin=`local-agent`.
one pending proposal: new publish replaces prior proposal entry.

`__local_proposal_clear` args: `{id, resolution}` — casu-mcp
publishes on approve/deny/expire resolution; deck removes entry,
audits resolved. unknown id clears nothing, ok.

qr: approve link copy/open in queue detail; phone push remains
primary signing surface.
