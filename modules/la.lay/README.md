# la.lay

a generalized overlay layer for [casu-deck](../../README.md):
one summonable pane over borderless games and other windows,
hosting surfaces other modules register as tenants. la.lay
owns the pane; it owns no tenant content.

## what it does

- summon/dismiss (`ctrl+alt+win+t`, `lay.toggle`), next/prev
  tenant, and a generated `lay.<tenant>` command per registered
  tenant. summoning lands on the last tenant you used.
- tenants register an overlay element with the host — id,
  title, surface factory, preferred size, anchor, pinnable,
  focus behavior, summon/dismiss/pin callbacks — and la.lay
  renders the shell-aggregated set in a tabbed pane. la.irc's
  `irc.full` element is the first tenant.
- pinning: a pinned element renders click-through in its own
  layer while the overlay is closed, hides while overlay mode
  owns the screen, and comes back on every dismiss path.
  `lay.pin-toggle` and `lay.unpin-all` are palette commands;
  pin state survives restart.
- dim layer: summoning darkens the pane's monitor under the
  overlay (`[lay] dim_opacity`, 0 disables). clicks pass
  through it; clicking outside the pane dismisses and the
  click reaches the game — focus loss does the work, no mouse
  hook.
- exclusive fullscreen: if a true fullscreen app owns the
  screen, the pane and pinned elements hide and restore
  afterwards without stealing focus.

## structure

```
LayModule.cs    entry: tenant subscription, commands, snapshot
LayWindow.cs    pane window, dim layer, pinned layers
LayLayers.cs    layer geometry/opacity handling
LayState.cs     last tenant + pin persistence shape
```

tenant registration, aggregation, and command generation are
host/core concerns (`LayCommands`, the overlay element
registry in the shell); this module consumes the snapshot of
who is registered.

## config

ini `[lay]`: `default_opacity`, `dim_opacity`, last tenant.
see `laplaya-remote.ini.example` and
[docs/la-lay.md](../../docs/la-lay.md).

## lifecycle

hot-swappable generation: last tenant and summoned state ride
the snapshot; draining hides the pane and drops the
subscription only — tenants and their sessions are untouched.
bundled artifact plus host last-good fallback; own artifact,
version, and `module-la.lay` update channel. see
[docs/hot-swap.md](../../docs/hot-swap.md).
