# la.vault

la.vault is the vault fill notification module for
[casu-deck](../../README.md). a vault fill prompt is
agent-owned: the local-agent helper window owns plaintext
input and sealing. this module only notifies.

## what it does

when a vault secret request is delivered to the agent, the
deck shows a persistent toast and a native dialog with the
metadata it is allowed to hold: title, purpose, recipient
and scope and declared field kinds when they arrive signed,
prompt age, and the plain-words consequence. the actions
are open/focus agent prompt and dismiss. dismiss hides the
notice; the request stays open with no deck expiry, and
only fill or requesting-side cancel closes it.

no plaintext input, no ciphertext, no fill token, and no
recipient key ever enter the deck. payloads carrying those
keys are refused by name at daemon ingress
(`go/internal/vaultnotify`) and again at status parse
(core `VaultPrompt`). reveal/export prompts are a
different, step-up-gated surface and do not ride this one.

## ingress

- fan-out (live): casu-mcp relay publishes
  `__vault_fill_prompt {id,title,purpose,expires_at,node_id}`
  and `__vault_fill_prompt_clear {id,resolution}` on the
  deck command channel, origin `mcp` only. unsigned and
  deliberately thin: recipient/scope/field kinds are not
  accepted unsigned, so the dialog names where they are
  shown (the agent prompt).
- signed check-in (unified-auth slice 3): discriminated
  items `device-grant | vault-prompt | revoke | cancel`.
  the daemon verb `vault-checkin-item` (local only)
  verifies a vault-prompt/cancel envelope against the
  pinned vault identity (`[vault]
  identity_pubkey_spki_b64`, ecdsa p-256 sha-256 der over
  canonical json), fail closed. unpinned identity closes
  that door by name and the dialog shows the degradation;
  fan-out keeps working and the shell never dies for auth
  state. device-grant/revoke belong to the auth core.
  the shell/daemon check-in loop that will call this verb
  is not wired yet; until it is, fan-out carries delivery.

notices park daemon-side in status `vault_prompts`, never
as pending dialogues, so the approvals queue can never
answer one. the single-use nonce (check-in) and prompt id
burn at terminal state: a filled or cancelled prompt never
re-surfaces on replay.

## structure

```
VaultModule.cs    entry: feed, toast, snapshot
VaultWindow.cs    notification dialog (no inputs)
VaultCommands.cs  vault.open declaration
```

the model, strict parse, age, and dialog lines are core
logic in `VaultPrompt` (Laplaya.Core), mirrored by go
`vaultnotify`; both carry unit tests. `vault.open` toggles
the dialog; toast clicks land on `vault-open:<id>`.

## config

`[vault] identity_pubkey_spki_b64` in the ini (env
`LAPLAYA_VAULT_IDENTITY_PUBKEY` wins), also a settings
row. it is a public key, not a secret.

## lifecycle

hot-swappable like other modules. the snapshot carries
open state and toasted surface seqs, so a generation swap
never re-toasts a waiting prompt; notices themselves stay
parked daemon-side and re-present on load. own artifact,
own version, own update channel `module-la.vault`. see
[docs/hot-swap.md](../../docs/hot-swap.md).
