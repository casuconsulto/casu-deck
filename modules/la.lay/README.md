# la.lay

la.lay is a generalized overlay layer for
[casu-deck](../../README.md). It is one summonable pane that
floats over borderless games and other windows, hosting
surfaces that other modules register as tenants. A tenant is
a module surface living inside the pane. la.lay owns the
pane, and it owns no tenant content.

## what it does

`ctrl+alt+win+t`, or the `lay.toggle` command, summons and
dismisses the pane. Commands move to the next or previous
tenant, and each registered tenant also gets a generated
`lay.<tenant>` command of its own. Summoning lands on the
last tenant you used.

A tenant registers an overlay element with the host. The
registration carries an id, a title, a surface factory, a
preferred size, an anchor, whether the element is pinnable,
its focus behavior, and callbacks for summon, dismiss, and
pin. la.lay renders the set the shell aggregated, in a
tabbed pane. The `irc.full` element from la.irc is the first
tenant.

An element can be pinned. While the overlay is closed, a
pinned element renders click-through in its own layer, so it
stays visible over the game without taking clicks. It hides
while overlay mode owns the screen, and it comes back on
every dismiss path. `lay.pin-toggle` and `lay.unpin-all` are
palette commands (the palette is the deck's searchable
command list), and pin state survives a restart.

Summoning the pane darkens the pane's monitor under the
overlay. The darkness is `[lay] dim_opacity` in the ini, and
0 disables it. Clicks pass through the dim layer. Clicking
outside the pane dismisses it, and that click still reaches
the game.

If a true exclusive-fullscreen app owns the screen, the pane
and any pinned elements hide. They restore afterwards
without stealing focus.

## structure

```
LayModule.cs    entry: tenant subscription, commands, snapshot
LayWindow.cs    pane window, dim layer, pinned layers
LayLayers.cs    layer geometry/opacity handling
LayState.cs     last tenant + pin persistence shape
```

Tenant registration, aggregation, and command generation are
host and core concerns: `LayCommands` and the overlay
element registry in the shell. This module consumes the
snapshot of who is registered and renders it.

## config

The ini `[lay]` section holds `default_opacity`,
`dim_opacity`, and the last tenant used.
`laplaya-remote.ini.example` documents the keys, and
[docs/la-lay.md](../../docs/la-lay.md) covers the overlay in
more depth.

## lifecycle

la.lay is a hot-swappable generation, meaning the deck can
replace the loaded build while running. The last tenant and
the summoned state ride the snapshot across a swap. Draining
hides the pane and drops the subscription only, so tenants
and their sessions are untouched. If a new generation fails,
the bundled artifact and the host's last-good copy are the
fallback. The module has its own artifact, version, and
`module-la.lay` update channel, so a change here ships
without rebuilding the shell. See
[docs/hot-swap.md](../../docs/hot-swap.md).
