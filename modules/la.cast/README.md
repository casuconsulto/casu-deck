# la.cast

send music and youtube to a roku tv from
[casu-deck](../../README.md), and drive the tv once it's there.

## what it does

- association: finds the tv (ssdp discovery, then a subnet scan
  for the roku ecp control port, then manual ip entry), tests
  it, and remembers it. the header always says which tv, if
  any, you're associated with.
- youtube omnibox: type a search, a url, or a video id; browse
  results and channels with thumbnails; click to cast.
- send the current song, the station stream, or the whole
  queue/playlist to the tv. in cast mode playback lives on the
  tv and the bar transport drives it there.
- remote: d-pad, ok/back/home, transport, volume/mute, power,
  channel and hdmi input pickers, and a type-on-tv keyboard.
  arrow keys and enter work while the popout is focused.
- dlna fallback: the daemon advertises a media server
  (`la.cast (casu-deck)`) the tv's own media player can browse,
  for when no cast receiver channel is installed. nothing is
  ever installed on the tv — it may be shared hardware.

discovery, the dlna server, playlist chaining, and cast-mode
transport live daemon-side; this module is the window and
client surface. agent-initiated casts go through the approval
gate (`policy.cast`); casts you click yourself are direct.
restoring the window after a restart or swap never searches,
pairs, or casts on its own.

## structure

```
CastModule.cs          entry: commands, daemon cast verbs, snapshot
CastWindow.cs          popout: omnibox, results, remote, layout
CastWindow.State.cs    window state + restore shape
```

commands (`cast.open`, find tv, send song/stream/playlist,
youtube, remote, input, volume, power) are declared in core
(`CastCommands`) and stay palette-visible when the module is
down; dispatch fails by name.

## config

ini `[cast]`: layout sections, enabled/device/ip, restore.
see `laplaya-remote.ini.example` and
[docs/la-cast.md](../../docs/la-cast.md).

## lifecycle

hot-swappable generation: open state, query, results, and
geometry ride the snapshot; association and cast mode persist
daemon-side. bundled artifact plus host last-good fallback;
own artifact, version, and `module-la.cast` update channel.
see [docs/hot-swap.md](../../docs/hot-swap.md).
