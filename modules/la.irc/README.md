# la.irc

la.irc is an irc client inside [casu-deck](../../README.md).
it attaches to an always-on bouncer, a service that holds
the irc connection on your behalf, so channels, dms, and
history are already there when the window opens.

## what it does

the window slides out or pops out with `ctrl+alt+win+i`, and
it talks to the bouncer over a websocket and rest api at the
`base_url` in the ini `[bouncer]` section. there is no irc
credential to type: the client signs in with the paired
device identity. `deck-auth.exe` beside the shell mints a
short-lived device token (`token-irc`, scopes
`hardchats:irc:read/write`), the hardchats relay exchanges
it for a scoped bouncer session, and that session (24h,
stored in the ini) is the bearer for websocket, rest, and
upload minting. a fresh stored session is reused without
minting. if the bouncer answers 401, the client parks the
session and re-mints from the device identity once. when
the device is unpaired, revoked, or missing the irc
scopes, the window identity-gates instead of connecting:
it names the reason and offers pair-device (the shell's
pairing approval) and retry, and it retries on its own
about once a minute.

conversations are grouped and pinned the way you arrange
them, and rooms and dms never intermingle. unread and mention
badges roll up per group, so a collapsed group still shows
what is waiting inside it. the layout is persisted by the
daemon (the deck's background service) and fanned out to
your other clients, so every client sees the same
arrangement.

the composer supports readline editing, including the kill
ring, history, and `ctrl+r`, and it has a full vim mode.
yes, in the irc client.
slash commands, tab completion, and autocomplete all work.
enter sends the message, and shift+enter inserts a newline.

ansi art gets special handling. a multi-line colored block
collapses into a tap-to-view chip, and the viewer sizes
itself to the art. ordinary prose is never mistaken for art
and never collapses.

notifications are set per conversation: all messages,
mentions only, pattern matches, or off. patterns are chips
that match either a substring or a regex. opening irc clears
its pending notifications.

any message, or a selected slice of the conversation, can be
shared as a rendered image. the image can be copied, saved,
or uploaded.

la.irc is also an overlay tenant. it registers an `irc.full`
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
Irc*.cs                 wire state, formatting, layout,
                        notify, wrap, art collapse
SlashComplete.cs        slash-command completion
ShareImage.cs           share-card model
AnsiViewerSize.cs       ansi viewer sizing
```

the commands are declared in this module (`IrcCommands`): `hub.irc`,
next and previous conversation, next unread, join, part,
archive search, and notify cycling. they stay bindable when
the module is down, and dispatching one then fails by name.
a keybind is never silently dead. attachment staging asks
the shared `upload.rules` capability (provided by la.broker)
for classification and size caps; if no provider generation
is loaded, staging refuses with that reason named.

## config

the ini `[bouncer]` section holds the base url, the
upload-token url (the session-exchange url is its
`bownser-token` sibling), the user and nick fallback, the
device token `deck-auth` mints, and the stored scoped
session. the bouncer api contract lives with the bouncer
service itself. this client needs rest and websocket at
`base_url`. see `laplaya-remote.ini.example` for the keys.

## lifecycle

the module is hot-swappable, which means the host can replace its
loaded generation — one loaded copy of the module's code — with a
newer one while the deck keeps running. the outgoing generation
hands its state over as a snapshot, a serialized bundle that the
incoming generation restores from. the open window, scroll
position, draft and caret, selection, and grouping ride the
snapshot across a swap. the websocket drops when the old
generation drains, and the next generation reconnects from the
stored session.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one fails.
the module has its own artifact, its own version, and its own
update channel, `module-la.irc`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
