**go daemon in `go/`** (dec 13 2026, oz: daemon rebuild in go):
same ini/env config, api default https://api.casuconsulto.click/player,
same local protocol/status/eqV2/crossfade, bubbletea tui, driver
cli. artifact `laplaya-go` from github actions build-go
(windows+linux). **go is daemon only** (oz dec 13 2026): the go
win32 gui bar froze repeatedly, archived old/go-gui/; interface
is the **c# wpf client in `wpf/`** (artifact `casu-deck`,
sleek anchored bar, search/eq/cheat popups, tray, options
dialogue with re-auth/reset). ahk driver + tui remain protocol
clients; rust egui bar retired in rust/. migration:
[docs/go-daemon.md](docs/go-daemon.md). protocol unchanged --
swap the binary, keep the ini.

**updates are one click** (dec 14 2026): ci publishes a rolling
`edge` github release (zip + version.json + sha256) on every main
build; options > updates or tray > check for updates downloads it,
verifies the hash, stops the daemon, swaps exe+daemon (ini/token
preserved, .bak rollback if the new build dies), and relaunches.
no more redownload/extract/kill/copy. first install is manual
from the edge release zip; after that the updater owns it.
the feed is config: `[hub] update_url` / `LAPLAYA_UPDATE_URL`,
and present-but-empty `update_url=` disables updates entirely
(a replicated setup must never self-update into the author's
build; publish your own edge release in the same shape or
disable it).

**double-click `casu-deck.exe`** for the bar (it starts the
daemon). `laplaya.exe` alone = headless daemon; `laplaya.exe tui`
terminal client; `laplaya.exe reset-auth|config-path|status`
for auth/config/status; `laplaya.exe help` lists driver verbs.

# laplaya-remote

casu-deck: a desktop hub shell + daemon for la.playa (media
player module), la.irc, approvals, palette/prompt, and
whatever module lands next, living on your windows machine
because reaching for the browser tab to skip a song is a
tiny tragedy repeated forty times a day. go daemon is the
desktop session (plays audio locally, owns gating/audit);
c# wpf shell is the interface. rust/powershell/ahk forms are
retired history in `rust/`, `laplaya-*.ps1`, `old/`.

## protocol

the daemon is driven by anything speaking the local protocol
(json lines, 127.0.0.1:`control_port`, default 47831): [docs/local-protocol.md](docs/local-protocol.md).
clients: c# wpf bar, bubbletea tui, driver cli, ahk keybind router
(`ahk/laplaya-keys.ahk`, keys only), `examples/client.py`.

## the pieces

- `laplaya.exe` (go, `go/`) -- the daemon + driver + tui.
  registers as the desktop device session, polls the player
  api for `target=desktop` commands, heartbeats now-playing,
  reports plays, holds the queue, streams/plays audio,
  owns the approval gate + audit. local control is the tcp
  json-lines protocol on 127.0.0.1:`control_port` (default
  47831, [docs/local-protocol.md](docs/local-protocol.md)) --
  not a named pipe.
- `casu-deck.exe` (c# wpf, `wpf/`) -- casu-deck shell
  (`laplaya-wpf.exe` ships as an identical transition
  alias; launched, it forwards to casu-deck.exe):
  anchored bar, command palette, prompt, approvals queue,
  la.irc slide-out, visualizers (incl. the [viz343] embed),
  options/keybind capture, tray, self-update. starts and
  supervises the daemon.
- `laplaya-*.ps1` -- retired powershell form, kept for
  reference/migration only. its named pipe (`pipe_name`),
  `layout=big`, and first-run prompt are ps1-era; the go
  daemon + wpf shell do not read them.
- `rust/` -- retired egui form. `old/` -- ahk era.

spec: [docs/hub.md](docs/hub.md) (casu-deck),
[docs/daemon.md](docs/daemon.md) (daemon).

## install

1. unzip the edge release anywhere (or build: ci artifacts
   `laplaya-go` + `casu-deck`).
2. double-click `casu-deck.exe`. it starts the daemon,
   shows the anchored bar, and options > connection/auth
   takes your api base + passcode once. plainly: **the
   passcode is never saved, the token is** (ini `[auth]`,
   ~30 days).
3. tray -> "start with windows" if you want it always there.
4. ctrl+alt+/ lists every keybind. ctrl+alt+win+/ is the
   command palette, double-alt the freeform prompt,
   ctrl+alt+win+f search, ctrl+alt+win+i la.irc,
   ctrl+alt+win+s approvals queue, ctrl+alt+win+x kills
   the player (wpf + daemon, no confirm).

replicating on your own setup: copy
`laplaya-remote.ini.example` to `laplaya-remote.ini` and
point every endpoint at your hosts (next section) --
especially `[hub] update_url=` (empty disables updates)
unless you publish your own edge feed.

## keybinds

| keys | does |
|---|---|
| ctrl+win+kp6 / kp4 | next / previous |
| ctrl+win+kp5 | play/pause |
| ctrl+win+kp0 | stop |
| ctrl+win+kp* / kp+ | shuffle / repeat |
| ctrl+alt+kp. | mute |
| ctrl+alt+win+f | search |
| ctrl+alt+win+x | kill player (wpf + daemon, no confirm) |
| ctrl+win+kp/ | show/hide bar |
| ctrl+win+kp- | daemon status |
| ctrl+alt+/ | keybinds list (esc closes) |
| ctrl+win+kp8 | queue / playlists |
| ctrl+win+kp9 | settings / options |

semantic set, ctrl+alt+win leader: space play/pause, left/right
previous/next, up/down volume, m mute, f search, h bar, p daemon,
q queue/playlists, l library browser, o settings/options,
r retention-pond, x kill player (wpf + daemon, no confirm).
saved ctrl+win+kpenter/enter binds in the ini are stripped on
load (that combo is windows narrator).

queue: play-track alone is a 1-track queue, so next at the end
says so in the bar instead of silently replaying. build queues
from search (queue all results), library browser (artist),
queue popup (shuffle artist/search/all), system playlists
(suno, suno legacy, each soundcloud slug, yung innanet, stems,
each artist), saved playlists, or a local .m3u.

the bar anchors flush to the work-area edges (corners +
edge-centers, no margin gap; bottom-right above the taskbar by
default), alt-drag snaps between anchors (across monitors too),
plain drag does nothing. side anchors (left-center/right-center)
switch the bar to a vertical column. appbar mode (options, tray,
or bar menu; `[ui] appbar=1`) makes the side bar a full-height
strip that reserves screen space via the windows appbar api --
maximized/fullscreen windows stop at its edge instead of
extending under it; hiding the bar releases the space.
`strip_width` (64-240, default 88) sets the column width.

## self-hosting / config

nothing instance-specific is hardcoded outside the config
layer's documented defaults (a grep test enforces this over
go + wpf + ps1: the author's hosts/repo appear only in
config defaults, the ini example, readme, and tests).
defaults point at the author's instance so it works out of
the box; every value is overridable in
`laplaya-remote.ini`, env vars win over ini, invalid values
fall back to the default and are logged. the ini example is
the full live key inventory; the load-bearing endpoints:

| ini key | env | default | what |
|---|---|---|---|
| [config] api_base_url | LAPLAYA_API_BASE | https://api.casuconsulto.click/player | base serving the la.playa api (primary) |
| [config] player_base_url | LAPLAYA_BASE | (derived) | web installation url; api derived as `<web>/api/player` |
| [config] session_id/label/class | LAPLAYA_SESSION_* | desktop-daemon/desktop | device session identity |
| [config] control_port | LAPLAYA_CONTROL_PORT | 47831 | local tcp control protocol |
| [config] daemon_path | -- | beside shell | laplaya.exe location |
| [config] cache_dir | LAPLAYA_CACHE_DIR | beside exe | cache/status/log dir (LAPLAYA_DIR relocates all) |
| [config] poll_ms / heartbeat_ms / cache_hours | LAPLAYA_POLL_MS etc. | 2000 / 5000 / 24 | daemon cadences |
| [config] api_timeout_secs / stream_timeout_secs | LAPLAYA_API_TIMEOUT_SECS etc. | 15 / 10 | daemon http bounds |
| [hub] update_url | LAPLAYA_UPDATE_URL | author's edge version.json | self-update feed; **empty disables updates** |
| [bouncer] base_url | LAPLAYA_BOUNCER_BASE | https://api.casuconsulto.click/bownser | la.irc bouncer api |
| [bouncer] upload_token_url | LAPLAYA_BOUNCER_UPLOAD_TOKEN_URL | derived from base_url host | upload-token mint |
| [bouncer] user | LAPLAYA_BOUNCER_USER | (empty) | your nick fallback for mentions/dm/join |
| [viz343] origin | LAPLAYA_VIZ343_ORIGIN | https://343.casuconsulto.click | 343 embed host + webview allowlist |

behavior knobs (defaults = historic values) live beside
them: `[approval] default_veto_secs` and the phone-approval
keys (`phone_push` default true, `phone_relay_url`,
`phone_approve_url` -- every parked card also posts to the
casu-mcp deck-cards relay for the approve pwa; see
`docs/phone-approvals.md`), `[bouncer]`
notify/max-messages/upload-caps/reconnect/ansi-font,
`[hub]` respawn/balloon, `[state] volume`, `[ui]` bar
knobs, `[keybinds]` overrides (37 slugs), `[windows]`
per-window pins, `[views]` agent-view layout, `[audio]`
eq/crossfade/stream-cache. see the ini example.

server side, your instance needs the player api this speaks:
`POST /api/player/auth` (passcode -> token),
`GET/POST /api/player/command` (targeted command queue; daemon
polls with `sid`/`class`/`label` to register its session),
`POST /api/player/now` (heartbeat), `POST /api/player/play`
(play counting), and `/data.json` (library with audio urls).
point `api_base_url` at the base serving it and the daemon
is yours. `api_base_url` accepts an origin, `origin/api`,
`origin/api/player`, or an api-host root like
`https://api.example/player`. if you only know the web
installation url, set `player_base_url` instead and the api
is derived as `<web>/api/player`. set both when api and web
live on different hosts: api calls go to `api_base_url`,
library sync (`/data.json`) still comes from the web base.

la.irc needs a bownser-compatible bouncer api at
`[bouncer] base_url` (rest + ws contract in the bownser
repo's API.md); uploads additionally need the upload-token
relay at the derived (or configured) mint endpoint. the
343 visualizer needs an embed host at `[viz343] origin`
serving `/embed.html` (the file, not the droppable
`/embed/` rewrite -- oz dec 17 2026); without one, that one mode falls back
to the browser and everything else works.

## tests

```
python3 -m unittest discover -s tests   # static suite
pwsh -NoProfile -File tests/test_common.ps1
```

powershell/wpf can't fully run off windows, so first launch on
the real machine is part of the proof; the daemon log is the
first place to look if playback misbehaves.
