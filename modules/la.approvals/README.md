# la.approvals

la.approvals is the approvals queue for
[casu-deck](../../README.md). when an agent or a service wants
to do something that needs a human decision, the proposed
action waits here until someone approves it or vetoes it.

## what it does

the queue window lists everything still pending, and a history
tab shows what was already decided. the history combines the
api ledger with the local audit log. you can open the window
from the badge on the bar, from the tray, from the
`hub.approvals` command in the palette (the deck's searchable
command list), or with its keybind.

how loudly a proposal presents itself depends on what kind of
action it is. presentation has three tiers: it can sit quietly
in the queue, pop up as a toast, or demand attention as a
modal card. each action class has a floor it cannot present
below. lifecycle, exec, grant, and module actions present at
least as a toast, and destructive actions and anything sent
as you always present as a card. there is no quiet way to
delete something. as a decision deadline approaches, the
proposal re-toasts to escalate. when the last
pending item settles, the queue window closes itself. a queue
you opened by hand while it was empty stays open, and so does
the history tab.

three keybinds decide the approval currently visible on
screen, whether it is showing in the queue, on a card, or as a
toast: `ctrl+alt+win+y` approves, `ctrl+alt+win+n` vetoes,
and `ctrl+alt+win+u` opens the full view. if no approval is
visible, the keybinds do nothing except toast that there is
no target. they never act on something you cannot see.

some proposals need a passkey signature. for those, the exact
canonical bytes being signed are rendered on screen before
the passkey picker opens, so what you see is what gets
signed. if the hash does not match, the module refuses
instead of signing. secrets never enter the module snapshot
or the log.

the daemon (the deck's background service) owns the cards
themselves: the policy for each action class, the timers, and
the audit log. policy is set per class in the ini `[approval]`
section, and each class is one of `ask`, `veto`, or `always`.
under `veto`, the action proceeds unless you stop it inside
its veto window, and a window that lapses is recorded as
auto-approved by lapse. this module owns the windows and how
a decision gets made.

## structure

```
ApprovalsModule.cs        entry: commands, host seams, snapshot
ApprovalsWindow.*         queue + history window
DialogueWindow.*          card / other-text dialogue
```

the commands are declared in core, the shell's pure-logic
library (`ApprovalsCommands`), so they stay bindable and
visible in the palette even when this generation is down. a
generation is one loaded build of a module, and the deck can
swap in a newer one while running.
when the module is down, dispatching one of its commands
fails by name instead of silently doing nothing.

## config

the ini `[approval]` section holds the per-class policy, the
presentation defaults, the escalation timing, and restore
behavior. `laplaya-remote.ini.example` at the repo root
documents each key. two longer documents cover the history
and the phone side of approvals:
[docs/approval-history.md](../../docs/approval-history.md)
and [docs/phone-approvals.md](../../docs/phone-approvals.md).

## lifecycle

the module is hot-swappable, which means the host can replace its
loaded generation — one loaded copy of the module's code — with a
newer one while the deck keeps running. the outgoing generation
hands its state over as a snapshot, a serialized bundle that the
incoming generation restores from. pending cards, the current
selection, and drafts ride the snapshot across a swap, so an
update does not re-toast proposals you have already seen.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one fails.
the module has its own artifact, its own version, and its own
update channel, `module-la.approvals`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap
contract and [docs/module-feed.md](../../docs/module-feed.md)
for how module channels publish.
