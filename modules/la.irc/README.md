# la.irc

la.irc is an irc client inside [casu-deck](../../README.md).
It attaches to an always-on bouncer, a service that holds
the irc connection on your behalf, so channels, dms, and
history are already there when the window opens.

## what it does

The window slides out or pops out with `ctrl+alt+win+i`, and
it talks to the bouncer over a websocket and rest api at the
`base_url` in the ini `[bouncer]` section. The session
survives restarts. If the bouncer answers 401, the client
parks and retries the stored session before it asks for a
passcode. Passkey login is supported alongside passcode
login.

Conversations are grouped and pinned the way you arrange
them, and rooms and dms never intermingle. Unread and mention
badges roll up per group, so a collapsed group still shows
what is waiting inside it. The layout is persisted by the
daemon (the deck's background service) and fanned out to
your other clients, so every client sees the same
arrangement.

The composer supports readline editing, including the kill
ring, history, and `ctrl+r`, and it has a full vim mode.
Slash commands, tab completion, and autocomplete all work.
Enter sends the message, and shift+enter inserts a newline.

Ansi art gets special handling. A multi-line colored block
collapses into a tap-to-view chip, and the viewer sizes
itself to the art. Ordinary prose is never mistaken for art
and never collapses.

Notifications are set per conversation: all messages,
mentions only, pattern matches, or off. Patterns are chips
that match either a substring or a regex. Opening irc clears
its pending notifications.

Any message, or a selected slice of the conversation, can be
shared as a rendered image. The image can be copied, saved,
or uploaded.

la.irc is also an overlay tenant. It registers an `irc.full`
element with [la.lay](../la.lay/README.md), the deck's
overlay layer, so the same conversation surface can be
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

The commands are declared in core (`IrcCommands`): `hub.irc`,
next and previous conversation, next unread, join, part,
archive search, and notify cycling. They stay bindable when
the module is down, and dispatching one then fails by name.
A keybind is never silently dead.

## config

The ini `[bouncer]` section holds the base url, the
upload-token url, the user and nick fallback, and the stored
session. The bouncer api contract lives with the bouncer
service itself. This client needs rest and websocket at
`base_url`. See `laplaya-remote.ini.example` for the keys.

## lifecycle

la.irc is a hot-swappable generation, meaning the deck can
replace the loaded build while running. The open window,
scroll position, draft and caret, selection, and grouping
ride the snapshot across a swap. The websocket drops when
the old generation drains, and the next generation reconnects
from the stored session. If a new generation fails, the
bundled artifact and the host's last-good copy are the
fallback. The module has its own artifact, version, and
`module-la.irc` update channel, so a change here ships
without rebuilding the shell. See
[docs/hot-swap.md](../../docs/hot-swap.md).
