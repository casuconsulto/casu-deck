# la.irc

an irc client inside [casu-deck](../../README.md), attached to
an always-on bouncer so channels, dms, and history are there
when the window opens — the connection doesn't live or die
with this app.

## what it does

- slide-out / pop-out window (`ctrl+alt+win+i`) over a
  websocket + rest bouncer api (`[bouncer] base_url`). session
  survives restarts; a 401 parks and retries the stored session
  before asking for a passcode, and passkey login is supported
  alongside passcode.
- conversations grouped and pinned the way you arrange them —
  rooms and dms never intermingle — with unread/mention badges
  rolling up per group. layout is daemon-persisted and fanned
  out to other clients.
- composer with readline editing (kill ring, history, ctrl+r),
  a full vim mode, slash commands, tab completion, and
  autocomplete. enter sends, shift+enter is a newline.
- ansi art: multi-line colored blocks collapse to a tap-to-view
  chip; the viewer sizes to the art. prose is never mistaken
  for art.
- notifications per conversation (all / mentions / patterns /
  off), with substring and regex pattern chips. opening irc
  clears its pending notifications.
- share: copy, save, or upload a rendered image of a message
  or a selected slice of the conversation.
- overlay tenant: registers an `irc.full` element with
  [la.lay](../la.lay/README.md), so the same surface can be
  summoned over a borderless game.

## structure

```
IrcModule.cs            entry: commands, overlay element, snapshot
IrcSurface.*            the conversation surface (composer, layout)
IrcWindow.*             slide-out / pop-out window chrome
BouncerClient.cs        bouncer rest + websocket client
IrcSession.cs           session/auth state
AnsiViewerWindow.cs     ansi art viewer
ShareImageRenderer.cs   message/slice image export
```

commands (`hub.irc`, next/prev conversation, next unread,
join, part, archive search, notify cycling) are declared in
core (`IrcCommands`) and stay bindable when the module is
down; dispatch fails by name, never a silent dead keybind.

## config

ini `[bouncer]`: base url, upload-token url, user/nick
fallback, session. the bouncer api contract lives with the
bouncer service; this client needs rest + websocket at
`base_url`. see `laplaya-remote.ini.example`.

## lifecycle

hot-swappable generation: open window, scroll, draft and caret,
selection, and grouping ride the snapshot; the websocket drops
on drain and the next generation reconnects from the stored
session. bundled artifact plus host last-good fallback; own
artifact, version, and `module-la.irc` update channel. see
[docs/hot-swap.md](../../docs/hot-swap.md).
