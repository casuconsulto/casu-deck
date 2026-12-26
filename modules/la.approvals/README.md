# la.approvals

la.approvals is the approvals queue for
[casu-deck](../../README.md). When an agent or a service wants
to do something that needs a human decision, the proposed
action waits here until someone approves it or vetoes it.

## what it does

The queue window lists everything still pending, and a history
tab shows what was already decided. The history combines the
api ledger with the local audit log. You can open the window
from the badge on the bar, from the tray, from the
`hub.approvals` command in the palette (the deck's searchable
command list), or with its keybind.

How loudly a proposal presents itself depends on what kind of
action it is. Presentation has three tiers: it can sit quietly
in the queue, pop up as a toast, or demand attention as a
modal card. Each action class has a floor it cannot present
below. Lifecycle, exec, grant, and module actions present at
least as a toast, and destructive actions and anything sent
as you always present as a card. As a decision deadline
approaches, the proposal re-toasts to escalate. When the last
pending item settles, the queue window closes itself. A queue
you opened by hand while it was empty stays open, and so does
the history tab.

Three keybinds decide the approval currently visible on
screen, whether it is showing in the queue, on a card, or as a
toast: `ctrl+alt+win+y` approves, `ctrl+alt+win+n` vetoes,
and `ctrl+alt+win+u` opens the full view. If no approval is
visible, the keybinds do nothing except toast that there is
no target. They never act on something you cannot see.

Some proposals need a passkey signature. For those, the exact
canonical bytes being signed are rendered on screen before
the passkey picker opens, so what you see is what gets
signed. If the hash does not match, the module refuses
instead of signing. Secrets never enter the module snapshot
or the log.

The daemon (the deck's background service) owns the cards
themselves: the policy for each action class, the timers, and
the audit log. Policy is set per class in the ini `[approval]`
section, and each class is one of `ask`, `veto`, or `always`.
Under `veto`, the action proceeds unless you stop it inside
its veto window, and a window that lapses is recorded as
auto-approved by lapse. This module owns the windows and how
a decision gets made.

## structure

```
ApprovalsModule.cs        entry: commands, host seams, snapshot
ApprovalsWindow.*         queue + history window
DialogueWindow.*          card / other-text dialogue
```

The commands are declared in core (`ApprovalsCommands`), so
they stay bindable and visible in the palette even when this
generation is down. A generation is one loaded build of a
module, and the deck can swap in a newer one while running.
When the module is down, dispatching one of its commands
fails by name instead of silently doing nothing.

## config

The ini `[approval]` section holds the per-class policy, the
presentation defaults, the escalation timing, and restore
behavior. `laplaya-remote.ini.example` at the repo root
documents each key. Two longer documents cover the history
and the phone side of approvals:
[docs/approval-history.md](../../docs/approval-history.md)
and [docs/phone-approvals.md](../../docs/phone-approvals.md).

## lifecycle

Like every casu-deck module, la.approvals is a hot-swappable
generation. Pending cards, the current selection, and drafts
ride the snapshot across a swap, so an update does not
re-toast proposals you have already seen. If a new generation
fails, the bundled artifact and the host's last-good copy are
the fallback. The module has its own artifact, version, and
update channel: a change here ships on the
`module-la.approvals` channel without rebuilding the shell.
See [docs/hot-swap.md](../../docs/hot-swap.md) and
[docs/module-feed.md](../../docs/module-feed.md).
