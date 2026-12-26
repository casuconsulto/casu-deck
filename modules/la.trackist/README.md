# la.trackist

la.trackist is the trackist slide-out for
[casu-deck](../../README.md). it embeds the trackist web app in a
deck window.

## what it does

the `trackist.open` command toggles a slide-out window that
hosts a webview2 embed of the configured url, which defaults to
`trackist.casuconsulto.click`. the command is titled exactly
"trackist", so a palette search for it tops the results.
toggling the slide-out preserves the page state. the
`trackist.reload` command reloads the page, and
`trackist.browser` opens the same url in your browser instead.

navigation inside the embed is allowlisted to the configured
host. the slide-out is a window onto one app, not a browser
that wandered in. a link that would leave that host does not
navigate the embed away.

the window header reports the navigation state and the page
title. a load that is stuck therefore reads as stuck, rather
than as a blank window.

restoring the window after a restart or a generation swap
reopens it and re-navigates to the url. a generation is one
loaded copy of the module's code, and the host can replace it
while the deck keeps running. a restore never plays anything.
the webview state itself is not part of the snapshot, so the
page reloads in the new generation.

the module artifact ships no webview2 dlls, and ci gates their
absence. it uses the system webview2 runtime instead.

## structure

```
TrackistModule.cs   entry: commands, config, snapshot
TrackistWindow.cs   slide-out window + webview2 host
```

the commands are declared in core, in `TrackistCommands`. they
stay visible in the palette even when the module is down, and
dispatching one then fails by name.

## config

settings live in the ini under `[trackist]`. they are the
`url` and the restore switch. see `laplaya-remote.ini.example`
and [docs/la-trackist.md](../../docs/la-trackist.md).

## lifecycle

the module is hot-swappable. the outgoing generation hands its
state over as a snapshot, a serialized bundle that the incoming
generation restores from. for la.trackist that snapshot carries
the open state, the pinned state, and the window geometry.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one
fails. the module has its own artifact, its own version, and
its own update channel, `module-la.trackist`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
