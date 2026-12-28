# la.cast

la.cast sends music and YouTube to a Roku tv from
[casu-deck](../../README.md), and drives the tv once playback
is there.

## what it does

first the module associates with a tv. it looks for one with
ssdp discovery, then scans the subnet for the Roku ecp
control port, and finally accepts a manually entered ip
address. it tests the tv it finds and remembers it. the
window header always says which tv, if any, you are
associated with.

the YouTube omnibox takes a search, a url, or a video id.
results and channels come back with thumbnails to browse, and
clicking one casts it to the tv.

you can also send the current song, the station stream, or
the whole queue or playlist. in cast mode, playback lives on
the tv, and the transport controls on the bar drive it there
instead of driving local playback.

the remote covers the d-pad, ok, back, and home, along with
transport, volume and mute, and power. there are pickers for
channel and hdmi input, and a keyboard for typing on the tv.
while the popout is focused, the arrow keys and enter work
as the remote.

if no cast receiver channel is installed on the tv, there is
a dlna fallback. the daemon (the deck's background service)
advertises a media server named `la.cast (casu-deck)`, and
the tv's own media player can browse it. nothing is ever
installed on the tv itself, because the tv may be shared
hardware.

discovery, the dlna server, playlist chaining, and cast-mode
transport all live on the daemon side. this module is the
window and the client surface. a cast started by an agent
goes through the approval gate (`policy.cast`), while a cast
you click yourself is direct. restoring the window after a
restart or a module swap never searches, pairs, or casts on
its own. opening a window is not consent to rearrange the
living room.

## structure

```
CastModule.cs          entry: commands, daemon cast verbs, snapshot
CastWindow.cs          popout: omnibox, results, remote, layout
CastWindow.State.cs    window state + restore shape
CastLayout.cs          [cast] layout element grammar
CastRemoteNav.cs       arrow/enter remote mapping
YouTubeSearch.cs       youtube results parsing
```

the commands are declared in this module (`CastCommands`): `cast.open`,
find tv, send song, stream, or playlist, YouTube, remote,
input, volume, and power. they stay visible in the palette
(the deck's searchable command list) when the module is down,
and dispatching one then fails by name instead of silently
doing nothing.

## config

the ini `[cast]` section holds the layout sections, whether
casting is enabled, the device and ip, and restore behavior.
`laplaya-remote.ini.example` documents each key, and
[docs/la-cast.md](../../docs/la-cast.md) covers the module in
more depth.

## lifecycle

the module is hot-swappable, which means the host can replace its
loaded generation — one loaded copy of the module's code — with a
newer one while the deck keeps running. the outgoing generation
hands its state over as a snapshot, a serialized bundle that the
incoming generation restores from. the open state, the current
query, the results, and the window geometry ride the snapshot
across a swap. the tv association and cast mode persist on the
daemon side, so they survive regardless.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one fails.
the module has its own artifact, its own version, and its own
update channel, `module-la.cast`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
