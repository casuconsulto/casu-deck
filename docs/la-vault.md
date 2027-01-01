# la.vault

vault fill prompts are agent-owned; the deck notifies only
(oz dec 31 2026, spec `vault-fill-deck-dialog`). the
local-agent helper window owns plaintext input and sealing
to the recipient key. casu-deck receives metadata, shows a
persistent toast and a native dialog (purpose, recipient,
scope, declared field kinds, consequence, prompt age), and
offers open/focus agent prompt + dismiss. no plaintext
input, no ciphertext, no fill token, and no recipient key
enter the deck process, logs, or module config; payloads
carrying those keys are refused by name at ingress and at
status parse. reveal/export is a different step-up surface
and does not ride this one. browser fill remains the phone
fallback.

## ingress contract

fan-out door (live, casu-mcp relay): command channel,
origin `mcp` only, anything else refused.

- `__vault_fill_prompt {id, title, purpose, expires_at,
  node_id}` — allowlisted exactly; richer unsigned metadata
  (recipient/scope/field kinds/nonce) refuses, because
  unsigned display metadata is spoofable. the dialog names
  the agent prompt as where recipient/scope are shown.
- `__vault_fill_prompt_clear {id, resolution}` —
  resolution `filled|cancelled|expired|refused`; closes
  the notice and burns the id. unknown id clears nothing
  but still burns, so a late delivery cannot surface a
  prompt that already resolved elsewhere.

signed check-in door (unified-auth slice 3): discriminated
items `device-grant | vault-prompt | revoke | cancel`, no
separate poll. the daemon verb `vault-checkin-item`
(local only) takes a signed envelope
`{item, signature_b64, alg: "ecdsa-p256-sha256-der",
identity_pubkey_spki_b64?}` and verifies it against the
pinned vault identity (`[vault]
identity_pubkey_spki_b64`) over canonical json of the
item, fail closed: unpinned, mismatched identity, unknown
alg/type, bad signature, or a metadata-only violation all
refuse and nothing is shown. encryption to the device key
is the auth core's layer before this verb; device-grant
and revoke items belong to the auth core and are named,
not swallowed. a `vault-prompt` item carries
`{request_id, name, purpose, recipient, scope,
field_kinds, issued_at, expires_at?, nonce}` with field
kinds in `password | api-key | totp-seed`; a `cancel` item
carries `{request_id, nonce, resolution}`.

the shell/daemon automatic check-in loop is not wired yet
(deck-auth is the manual seam, pairing on the lenovo
pending oz), so until that loop calls `vault-checkin-item`
the fan-out door carries delivery. that is the named
server/loop blocker for signed delivery; the deck side is
built against the contract above.

## state rules

- no deck expiry: a notice leaves on clear, or when the
  underlying request's own `expires_at` passes. dismiss
  hides; the request stays open and redelivery
  re-surfaces it.
- single-use: prompt id and check-in nonce burn at
  terminal state. a filled or cancelled prompt never
  collects a second notification; convergence replays of
  a live prompt dedupe.
- prompt age is always shown, in the toast and the dialog,
  so a stale prompt cannot silently collect a fill.
- auth/identity degradation is named in status
  `vault_notify.degraded` and in the dialog; it never
  kills the shell.
- audit: requested/dismissed/opened/resolved/refused with
  prompt id, title, outcome. never values (none exist
  here).

notices park daemon-side in status `vault_prompts`, never
as pending dialogues, so the approvals queue can never
answer one. the module (`modules/la.vault`, contract v24
feed seam) renders them; toast clicks route `vault:<id>`
into the dialog; open/focus focuses the helper window
(class `LocalAgentVaultPrompt`) when it is up and names
the queued/not-running state when it is not.
