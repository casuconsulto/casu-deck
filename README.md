**go daemon in `go/`** (dec 13 2026, oz: daemon rebuild in go):
same ini/env config, api default https://api.casuconsulto.click/player,
same local protocol/status/eqV2/crossfade, bubbletea tui, driver
cli. artifact `laplaya-go` from github actions build-go
(windows+linux). **go is daemon only** (oz dec 13 2026): the go
win32 gui bar froze repeatedly, archived old/go-gui/; interface
is the **c# wpf client in `wpf/`** (artifact `laplaya-wpf`,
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

**double-click `laplaya-wpf.exe`** for the bar (it starts the
daemon). `laplaya.exe` alone = headless daemon; `laplaya.exe tui`
terminal client; `laplaya.exe reset-auth|config-path|status`
for auth/config/status; `laplaya.exe help` lists driver verbs.

# laplaya-remote

a desktop daemon + remote for [la.playa](https://tunes.casuconsulto.click)
that lives on your windows machine, because reaching for the browser
tab to skip a song is a tiny tragedy repeated forty times a day.
no browser window at all. **rust version in `rust/`** (native
single binary: daemon/ui/tui/driver, crossfade + eq) is the
future; the powershell form below is the interim that runs
today. a powershell daemon is the desktop
session, plays audio locally through windows' own media engine,
and a wpf bar + global hotkeys drive it. zero installs --
powershell, wpf, and the playback engine ship with windows.
(the autohotkey form is archived in `old/`.)

## protocol

the daemon is driven by anything speaking the local protocol
(json lines, 127.0.0.1:47831): [docs/local-protocol.md](docs/local-protocol.md).
clients: c# wpf bar, bubbletea tui, driver cli, ahk keybind router
(`ahk/laplaya-keys.ahk`, keys only), `examples/client.py`.

## the pieces

- `laplaya-daemon.ps1` -- the session. registers as the desktop
  device session, polls the player api for `target=desktop`
  commands, heartbeats now-playing, reports plays after 30s
  listened, holds the queue, plays mp3s via wpf
  `System.Windows.Media.MediaPlayer` (in-box; format limits are
  whatever windows codecs play -- the library is all mp3).
  single-instance mutex, no windows ever, status in
  `laplaya-status.json`, log in `laplaya-daemon.log`.
- `laplaya-driver.ps1` -- api/local cli: `auth`, `now`, `command`,
  `play`, `queue`, `search`, `daemon-check`. json on stdout.
  talks to the daemon over a local named pipe (instant), falls
  back to the api command queue when the daemon is down.
- `laplaya-common.ps1` -- shared config/ini/api/library logic.
- `laplaya-ui.ps1` -- wpf bar + search + cheat sheet + tray,
  global hotkeys via user32 RegisterHotKey (no autohotkey).
  playback control talks to the daemon's local pipe only.

spec: [docs/daemon.md](docs/daemon.md).

## install

1. unzip anywhere.
2. double-click `run-laplaya.bat`. it cds to its own folder and
   runs `powershell -STA -ExecutionPolicy Bypass -File laplaya-ui.ps1`,
   pausing on error so the window stays readable. (`run-laplaya.bat
   hidden` is the no-console form the startup shortcut uses.)
3. first run asks which la.playa instance (default oz's) and your
   passcode once. the driver trades the passcode for a session
   token (30 days) in `laplaya-remote.ini`. plainly: **the
   passcode is never saved, the token is** -- asked again only
   when the token expires (about monthly).
4. tray -> "start with windows", or `install-startup.bat`. the
   bar starts the daemon; the daemon is simply always there.
5. ctrl+alt+/ lists every keybind. ctrl+alt+win+f searches
   (only search bind; ctrl+win+enter is windows narrator, so
   the old kpenter alias is gone): type, enter plays,
   shift+enter queues next. ctrl+alt+win+x kills the player
   (wpf + daemon, no confirm).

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
`layout=big` in the ini brings back big buttons.

## self-hosting / config

nothing is hardcoded to oz's instance. defaults point at
tunes.casuconsulto.click so it works out of the box; every value
is overridable in `laplaya-remote.ini` `[config]` (env wins):

| ini key | env | default | what |
|---|---|---|---|
| api_base_url | LAPLAYA_API_BASE | https://api.casuconsulto.click/player | base serving the la.playa api (primary) |
| player_base_url | LAPLAYA_BASE | (derived) | web installation url; api derived as `<web>/api/player` |
| session_id | LAPLAYA_SESSION_ID | desktop-daemon | device session id |
| session_label | LAPLAYA_SESSION_LABEL | desktop-daemon | label in session lists |
| session_class | LAPLAYA_SESSION_CLASS | desktop | command target class |
| pipe_name | LAPLAYA_PIPE | laplaya-daemon | local control pipe |
| cache_dir | LAPLAYA_CACHE_DIR | beside scripts | cache/status/log dir |
| poll_ms | LAPLAYA_POLL_MS | 2000 | daemon command poll |
| heartbeat_ms | LAPLAYA_HEARTBEAT_MS | 5000 | now-playing heartbeat |
| cache_hours | LAPLAYA_CACHE_HOURS | 24 | library cache age |

bar knobs live in `[ui]` (anchor/appbar/strip_width/always_on_top/fade/idle_opacity),
keybind overrides in `[keybinds]` (`next=ctrl+win+kp6` style;
see the ini example for slugs).

server side, your instance needs the player api this speaks:
`POST /api/player/auth` (passcode -> token),
`GET/POST /api/player/command` (targeted command queue; daemon
polls with `sid`/`class`/`label` to register its session),
`POST /api/player/now` (heartbeat), `POST /api/player/play`
(play counting), and `/data.json` (library with audio urls).
that's the ozmos343/player api; point `api_base_url` at the base
serving it and the daemon is yours. `api_base_url` accepts an
origin, `origin/api`, `origin/api/player`, or an api-host root
like `https://api.example/player`. if you only know the web
installation url, set `player_base_url` instead and the api is
derived as `<web>/api/player`. set both when api and web live on
different hosts: api calls go to `api_base_url`, library sync
(`/data.json`) still comes from the web base.

## tests

```
python3 -m unittest discover -s tests   # static suite
pwsh -NoProfile -File tests/test_common.ps1
```

powershell/wpf can't fully run off windows, so first launch on
the real machine is part of the proof; the daemon log is the
first place to look if playback misbehaves.
