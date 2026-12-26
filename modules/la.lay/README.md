# la.lay

la.lay is a generalized overlay layer for
[casu-deck](../../README.md). it is one summonable pane that
floats over borderless games and other windows, hosting
surfaces that other modules register as tenants. a tenant is
a module surface living inside the pane. la.lay owns the
pane, and it owns no tenant content.

## what it does

`ctrl+alt+win+t`, or the `lay.toggle` command, summons and
dismisses the pane. commands move to the next or previous
tenant, and each registered tenant also gets a generated
`lay.<tenant>` command of its own. summoning lands on the
last tenant you used.

a tenant registers an overlay element with the host. the
registration carries an id, a title, a surface factory, a
preferred size, an anchor, whether the element is pinnable,
its focus behavior, and callbacks for summon, dismiss, and
pin. la.lay renders the set the shell aggregated, in a
tabbed pane. the `irc.full` element from la.irc is the first
tenant.

an element can be pinned. while the overlay is closed, a
pinned element renders click-through in its own layer, so it
stays visible over the game without taking clicks. it hides
while overlay mode owns the screen, and it comes back on
every dismiss path. `lay.pin-toggle` and `lay.unpin-all` are
palette commands (the palette is the deck's searchable
command list), and pin state survives a restart.

summoning the pane darkens the pane's monitor under the
overlay. the darkness is `[lay] dim_opacity` in the ini, and
0 disables it. clicks pass through the dim layer. clicking
outside the pane dismisses it, and that click still reaches
the game.

if a true exclusive-fullscreen app owns the screen, the pane
and any pinned elements hide. they restore afterwards
without stealing focus. the game keeps the keyboard. the
pane just borrows the screen.

## structure

```
LayModule.cs    entry: tenant subscription, commands, snapshot
LayWindow.cs    pane window, dim layer, pinned layers
LayLayers.cs    layer geometry/opacity handling
LayState.cs     last tenant + pin persistence shape
```

tenant registration, aggregation, and command generation are
host and core concerns: `LayCommands` and the overlay
element registry in the shell. this module consumes the
snapshot of who is registered and renders it.

## config

the ini `[lay]` section holds `default_opacity`,
`dim_opacity`, and the last tenant used.
`laplaya-remote.ini.example` documents the keys, and
[docs/la-lay.md](../../docs/la-lay.md) covers the overlay in
more depth.

## lifecycle

the module is hot-swappable, which means the host can replace its
loaded generation — one loaded copy of the module's code — with a
newer one while the deck keeps running. the outgoing generation
hands its state over as a snapshot, a serialized bundle that the
incoming generation restores from. the last tenant and the
summoned state ride the snapshot across a swap. draining hides the
pane and drops the subscription only, so tenants and their
sessions are untouched.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one fails.
the module has its own artifact, its own version, and its own
update channel, `module-la.lay`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
