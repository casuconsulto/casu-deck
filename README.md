# laplaya-remote

a remote control for [la.playa](https://tunes.casuconsulto.click) that lives
on your windows machine, because reaching for the browser tab to skip a
song is a tiny tragedy repeated forty times a day. one autohotkey v2
script: global keybinds for the keypad, a sleek bar anchored to the
edge of your screen, and an embedded la.playa window running in the
background so no browser tab has to stay open.

## install

1. install [autohotkey v2](https://www.autohotkey.com/) (v1 will not
   run this; the script says so at the top and means it).
2. unzip anywhere, double-click `laplaya-remote.ahk`.
3. enter your la.playa passcode once. the script trades it for an oz
   session token (30 days) and stores the token in
   `laplaya-remote.ini` beside the script. the passcode itself is
   never stored. when the token expires, the next command asks again.
4. it belongs in startup: tray menu -> "start with windows", or
   double-click `install-startup.bat`. either way a shortcut lands
   in `shell:startup` and the whole contraption is simply always
   there, like furniture.
5. first launch opens the embedded player window: log in there once
   with your passcode. that window is the session the keybinds
   drive, and it remembers you (own browser profile beside the
   script). after that it starts hidden in the background.

## the bar

borderless, always on top, anchored bottom-right just above the
taskbar by default, semi-transparent until you hover it. prev,
play/pause, next, now-playing, volume, find -- that's the whole
face. to move it, alt-drag its background: a ghost previews the
nearest anchor (4 corners + 4 edge-centers, bottom-center over the
taskbar included) and it snaps there on release. anchored locations
only, never free-floating, and plain drag does nothing so it cannot
be knocked loose. right-click for stop/shuffle/repeat/mute, anchor,
always-on-top, hide, exit. ctrl+win+kp/ hides and shows it;
keybinds and tray keep working while hidden.

ini knobs (`laplaya-remote.ini`, `[ui]`): `layout=sleek|big` (big is
the old big-button window),
`anchor=bottom-right|bottom-center|bottom-left|top-right|top-center|top-left|right-center|left-center`
(old `right|left|top|bottom` still read as the edge-centers),
`always_on_top=1`, `fade=1`, `idle_opacity=205`. tray menu changes
anchor and always-on-top live; layout needs a restart.

## the embedded player

an app-mode edge window (chrome if edge is missing, plain browser
window if both are) with its own profile in `profile/` beside the
script, auto-launched hidden at start (`autolaunch=0` in `[player]`
to stop that). ctrl+win+kp- or ctrl+alt+win+p or tray double-click
pulls it up; same again hides it and the audio keeps playing. close
it outright and the script relaunches it hidden within seconds --
the session has to survive for the keybinds to mean anything, so
hide is the gesture, not close. no browser window of yours needs to
stay open ever again.

## keybinds

oz's keypad layout, with a leader so the keypad still types numbers
the rest of the time:

| keys | does |
|---|---|
| ctrl+win+kp6 | next |
| ctrl+win+kp4 | previous |
| ctrl+win+kp5 | play/pause |
| ctrl+win+kp0 | stop |
| ctrl+win+kp* | shuffle |
| ctrl+win+kp+ | repeat |
| ctrl+alt+kp. | mute |
| ctrl+win+kpenter | search |
| ctrl+win+kp/ | show/hide bar |
| ctrl+win+kp- | show/hide player window |

and the semantic set, ctrl+alt+win leader: space play/pause,
left/right previous/next, up/down volume, m mute, f search,
h show/hide bar, p show/hide player window.

## search

ctrl+win+kpenter (or ctrl+alt+win+f, or the find button) expands a
search panel out of the bar. type, and the library filters as you go --
title and artist, every word must match. up/down pick, enter plays,
shift+enter queues next, esc closes the panel, double-click plays.
playing a result collapses the panel back into the bar.
the library is a cached copy of la.playa's `data.json` (~4mb, fetched
on first search, refreshed daily) filtered locally, because there is
no search api and inventing one for a keybind felt like overkill.
new downloads can lag the cache by up to a day; delete
`data-cache.json` to force a refetch.

## how it talks

direct https to tunes.casuconsulto.click, no middleman:

- `POST /api/player/auth` -- passcode in, oz token out.
- `POST /api/player/command` -- `{ cmd, token, ...args }`, the same
  path the /remote/ page uses. commands queue server-side and oz's
  playing session polls for them every ~5s, so a keypress can take a
  few seconds to land, longer if the tab is backgrounded. a command
  nobody collects within 60s is dropped, on purpose: a pause from ten
  minutes ago must not ambush the next track.
- `GET /api/player/now` -- public now-playing, polled every 3s for
  the readout.
- `GET /data.json` -- the library, for search.

no server secret is in this repo. the only credential on disk is your
own session token in the ini, which is why the ini is gitignored and
why you should not commit yours either.

## known limits, stated plainly

- volume is a local guess. the api takes an absolute level and offers
  no readback, so the script tracks its own number (persisted in the
  ini) and steps it by 5%. change volume in the player and the two
  drift until the guess hits 0% or 100%, where it resyncs by force.
- http calls are synchronous with short timeouts; a dead network can
  freeze the window for a few seconds per poll. failures traytip,
  successes stay quiet.
- ctrl+win combos are intercepted before windows sees them; if some
  other app wanted ctrl+win+kp6, it loses. that is the point of a
  global keybind, but it is still a land grab worth knowing about.

## tests

`python3 -m unittest discover -s tests` -- checks the script stays
pure ascii, keeps every promised keybind, talks to the right
endpoints, and contains no baked-in credential. it cannot run the
script (autohotkey is windows-only), so the real proof is oz's
machine; everything else is review.
