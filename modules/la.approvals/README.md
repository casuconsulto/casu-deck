# la.approvals

the approvals queue for [casu-deck](../../README.md): proposed
actions from agents and services wait here for a human yes/no
instead of just happening.

## what it does

- queue window with pending items and a history tab (api ledger
  plus the local audit log), opened from the bar badge, the tray,
  the `hub.approvals` palette command, or its keybind.
- presentation tiers — queue, toast, or modal card — with floors
  by action class (lifecycle/exec/grant/module at least toast,
  destructive and send-as-you actions card), and escalation
  re-toasts as a deadline approaches. the queue window closes
  itself when the last pending item settles; a hand-opened empty
  queue and the history tab stay put.
- approve / veto / view keybinds (`ctrl+alt+win+y` / `n` / `u`)
  act only on the approval currently visible on screen — queue,
  card, or toast. no visible target, no action, just a toast
  saying so. a keypress can never approve something you are not
  looking at.
- passkey signing for proposals that need it: the exact canonical
  bytes are rendered before the passkey picker opens, and a hash
  mismatch refuses instead of signing. secrets never enter the
  module snapshot or the log.

the daemon owns the cards themselves — policy (`ask` / `veto` /
`always` per class in ini `[approval]`), timers, and the audit
log. this module owns the windows and how a decision gets made.
a veto window lapsing is recorded as auto-approved by lapse,
never as a yes you didn't give.

## structure

```
ApprovalsModule.cs        entry: commands, host seams, snapshot
ApprovalsWindow.*         queue + history window
DialogueWindow.*          card / other-text dialogue
```

commands are declared in core (`ApprovalsCommands`) so they stay
bindable and palette-visible even when this generation is down;
dispatch then fails by name instead of silently.

## config

ini `[approval]`: per-class policy, presentation defaults,
escalation, restore. see `laplaya-remote.ini.example` at the
repo root and [docs/approval-history.md](../../docs/approval-history.md),
[docs/phone-approvals.md](../../docs/phone-approvals.md).

## lifecycle

hot-swappable generation like every casu-deck module: pending
cards, selection, and drafts ride the snapshot across a swap
without re-toasting; bundled artifact plus host last-good are
the fallback. own artifact, version, and update channel — a
change here ships on the `module-la.approvals` channel without
rebuilding the shell. see [docs/hot-swap.md](../../docs/hot-swap.md)
and [docs/module-feed.md](../../docs/module-feed.md).
