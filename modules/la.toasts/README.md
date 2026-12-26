# la.toasts

notifications for [casu-deck](../../README.md): the toast
windows, the bottom-right stack, and the rules for how long
anything gets to sit on your screen.

## what it does

- one raise path: approval, proposal, irc, screenshot, info,
  and error notifications all route here by kind, and clicks
  route back to the owning surface by string — so a toast
  stays clickable across a module swap.
- per-kind lifetimes in options (`toast_secs` plus per-kind
  rows; 0 = persistent until dismissed), and a global max
  lifetime cap (`toast_max_secs`) that bounds even persistent
  kinds — nothing hovers over a game forever unless you set
  it that way. hover pauses a timed toast's clock.
- stack discipline: capped stack, approval/proposal toasts
  are never evicted, irc notifications aggregate into one
  dwelling toast with a count, drag horizontally to dismiss
  (a short drag snaps back; a drag is never a click).
- fullscreen / do-not-disturb gate: non-urgent toasts queue
  while a fullscreen app or windows focus assist owns the
  screen and flush after. approval, proposal, and error
  toasts always show — approval visibility is load-bearing.
- reports the visible approval target, which is what makes
  the visible-only approve/veto keybinds honest.

every toast raised is also a log entry (kind `toast`), so a
notification you saw on screen can be pulled back through
diagnostics later instead of being gone when it fades.

## structure

```
ToastsModule.cs   entry: raise bridge, routing, snapshot
ToastWindow.cs    toast windows + stack
```

routing, durations, drag, and text shaping are core logic
(`ToastRouter`, `ToastDurations`, `ToastDrag`, `ToastText`)
with unit tests there. `hub.toasts.dismiss-all` clears the
stack.

## config

ini `[hub]`: `toast_secs`, per-kind `toast_*_secs`,
`toast_max_secs`, `toast_queue_fullscreen`, balloon timings.
see `laplaya-remote.ini.example`.

## lifecycle

hot-swappable generation: pending toasts — title, body,
route, kind, aggregate count, remaining seconds — survive a
swap; drain closes windows silently without settling, so
click routing stays live. raises before activate queue and
flush in arrival order. bundled artifact plus host last-good
fallback; own artifact, version, and `module-la.toasts`
update channel. see [docs/hot-swap.md](../../docs/hot-swap.md).
