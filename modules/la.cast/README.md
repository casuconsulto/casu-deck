# la.cast

la.cast sends music and YouTube to a Roku tv from
[casu-deck](../../README.md), and drives the tv once playback
is there.

## what it does

First the module associates with a tv. It looks for one with
ssdp discovery, then scans the subnet for the Roku ecp
control port, and finally accepts a manually entered ip
address. It tests the tv it finds and remembers it. The
window header always says which tv, if any, you are
associated with.

The YouTube omnibox takes a search, a url, or a video id.
Results and channels come back with thumbnails to browse, and
clicking one casts it to the tv.

You can also send the current song, the station stream, or
the whole queue or playlist. In cast mode, playback lives on
the tv, and the transport controls on the bar drive it there
instead of driving local playback.

The remote covers the d-pad, ok, back, and home, along with
transport, volume and mute, and power. There are pickers for
channel and hdmi input, and a keyboard for typing on the tv.
While the popout is focused, the arrow keys and enter work
as the remote.

If no cast receiver channel is installed on the tv, there is
a dlna fallback. The daemon (the deck's background service)
advertises a media server named `la.cast (casu-deck)`, and
the tv's own media player can browse it. Nothing is ever
installed on the tv itself, because the tv may be shared
hardware.

Discovery, the dlna server, playlist chaining, and cast-mode
transport all live on the daemon side. This module is the
window and the client surface. A cast started by an agent
goes through the approval gate (`policy.cast`), while a cast
you click yourself is direct. Restoring the window after a
restart or a module swap never searches, pairs, or casts on
its own.

## structure

```
CastModule.cs          entry: commands, daemon cast verbs, snapshot
CastWindow.cs          popout: omnibox, results, remote, layout
CastWindow.State.cs    window state + restore shape
```

The commands are declared in core (`CastCommands`): `cast.open`,
find tv, send song, stream, or playlist, YouTube, remote,
input, volume, and power. They stay visible in the palette
(the deck's searchable command list) when the module is down,
and dispatching one then fails by name instead of silently
doing nothing.

## config

The ini `[cast]` section holds the layout sections, whether
casting is enabled, the device and ip, and restore behavior.
`laplaya-remote.ini.example` documents each key, and
[docs/la-cast.md](../../docs/la-cast.md) covers the module in
more depth.

## lifecycle

la.cast is a hot-swappable generation, meaning the deck can
replace the loaded build while running. The open state, the
current query, the results, and the window geometry ride the
snapshot across a swap. The tv association and cast mode
persist on the daemon side, so they survive regardless. If a
new generation fails, the bundled artifact and the host's
last-good copy are the fallback. The module has its own
artifact, version, and `module-la.cast` update channel, so a
change here ships without rebuilding the shell. See
[docs/hot-swap.md](../../docs/hot-swap.md).
