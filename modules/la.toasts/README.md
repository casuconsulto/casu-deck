# la.toasts

la.toasts is the notifications module for
[casu-deck](../../README.md). it owns the toast windows, the
stack they form in the bottom-right of the screen, and the
rules for how long anything gets to sit there.

## what it does

every notification enters through one raise path. approval,
proposal, irc, screenshot, info, and error notifications all
route here, each by its kind. a click on a toast routes back to
the surface that owns it, addressed by string, so a toast stays
clickable across a module swap.

each kind has its own lifetime, set in options through
`toast_secs` and the per-kind rows. a lifetime of 0 means the
toast is persistent until it is dismissed. a global maximum
lifetime cap, `toast_max_secs`, bounds even the persistent
kinds. hovering over a timed toast pauses its clock. reading
something should not race it.

the stack has its own discipline. the stack is capped, but
approval and proposal toasts are never evicted to make room. irc
notifications aggregate into one dwelling toast that carries a
count. dragging a toast horizontally dismisses it. a short drag
snaps back, and a drag is never treated as a click.

a fullscreen and do-not-disturb gate holds non-urgent toasts
back. while a fullscreen app or windows focus assist owns the
screen, those toasts queue, and they flush afterwards.
approval, proposal, and error toasts always show.

the module also reports which approval target is currently
visible. that report is what makes the visible-only approve and
veto keybinds honest, because they act on the approval you can
actually see.

every toast that is raised is also written as a log entry, of
kind `toast`. a notification you saw on screen can therefore be
pulled back through diagnostics later, instead of being gone
when it fades.

## structure

```
ToastsModule.cs   entry: raise bridge, routing, snapshot
ToastWindow.cs    toast windows + stack
```

the routing, durations, drag handling, and text shaping are
core logic, in `ToastRouter`, `ToastDurations`, `ToastDrag`,
and `ToastText`, with unit tests there. the
`hub.toasts.dismiss-all` command clears the stack.

## config

settings live in the ini under `[hub]`. they are `toast_secs`,
the per-kind `toast_*_secs` rows, `toast_max_secs`,
`toast_queue_fullscreen`, and the balloon timings. see
`laplaya-remote.ini.example`.

## lifecycle

the module is hot-swappable, which means the host can replace
its loaded generation — one loaded copy of the module's code —
with a newer one while the deck keeps running. pending toasts
survive the swap. the snapshot, the serialized bundle of state
the outgoing generation hands over, carries each toast's title,
body, route, kind, aggregate count, and remaining seconds.
draining closes the windows silently, without settling the
toasts, so click routing stays live. toasts raised before the
new generation activates queue up and flush in arrival order.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one
fails. the module has its own artifact, its own version, and
its own update channel, `module-la.toasts`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
