# la.trackist

the trackist slide-out for [casu-deck](../../README.md): the
trackist web app embedded in a deck window. embed, don't
rebuild — the web app is the product, this is a door to it.

## what it does

- `trackist.open` (titled exactly "trackist" so palette search
  tops it) toggles a slide-out hosting a webview2 embed of
  the configured url, default `trackist.casuconsulto.click`.
  toggling preserves page state; `trackist.reload` reloads;
  `trackist.browser` opens the same url in your browser.
- navigation is allowlisted to the configured host — links
  that would leave it don't navigate the embed away.
- the header reports navigation state and page title, so a
  stuck load reads as stuck instead of blank.
- restoring after restart or swap reopens and re-navigates;
  it never plays anything. webview state itself is not
  snapshot state — the page reloads in the new generation.

the artifact ships no webview2 dlls (ci gates their absence);
it uses the system webview2 runtime.

## structure

```
TrackistModule.cs   entry: commands, config, snapshot
TrackistWindow.cs   slide-out window + webview2 host
```

commands are declared in core (`TrackistCommands`) and stay
palette-visible when the module is down; dispatch fails by
name.

## config

ini `[trackist]`: `url`, restore switch. see
`laplaya-remote.ini.example` and
[docs/la-trackist.md](../../docs/la-trackist.md).

## lifecycle

hot-swappable generation: open/pinned/geometry ride the
snapshot. bundled artifact plus host last-good fallback; own
artifact, version, and `module-la.trackist` update channel.
see [docs/hot-swap.md](../../docs/hot-swap.md).
