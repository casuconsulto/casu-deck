# casu-deck

a desktop hub for windows: a small always-there bar plus a background
daemon, hosting modules for media playback, irc, approvals, a command
palette, and more — living on your own machine, because reaching for a
browser tab to skip a song is a tiny tragedy repeated forty times a
day.

the pieces have names from the author's wider system. the ones that
matter here: **la.playa** is the media player (its library and api live
in the [player](https://github.com/casuconsulto/player) repo; this app
is the desktop client that actually plays the audio locally),
**la.irc** is an irc client module, **approvals** is a queue of
proposed actions waiting for a human yes/no, and the **palette/prompt**
are keyboard-first ways to run commands and talk to agents. modules
are hot-swappable: changing one doesn't rebuild the rest.

## the pieces

- `laplaya.exe` (go, in `go/`) — the daemon, driver cli, and terminal
  ui in one binary. it registers as the desktop device session, polls
  the player api for commands targeted at the desktop, heartbeats
  now-playing, reports plays, holds the queue, streams and plays
  audio, and owns the approval gate + audit log. other programs drive
  it over a local tcp protocol: json lines on 127.0.0.1, port 47831 by
  default (`control_port`). protocol spec:
  [docs/local-protocol.md](docs/local-protocol.md).
- `casu-deck.exe` (go, in `go/cmd/bootstrapper`) — a small
  bootstrapper that owns the name: it finds a .NET 8 desktop
  runtime (or installs one locally, see install below) and
  launches the shell. `casu-deck-shell.exe` (c# wpf, in `wpf/`)
  is the shell itself: an anchored bar (flush to a screen edge
  or corner, alt-drag to move it, optional appbar mode that
  reserves screen space), visualizers, system tray, module
  host, and self-update. it starts and supervises the daemon,
  and the daemon's watchdog relaunches it if its heartbeat goes
  stale. most of what used to be compiled into the shell —
  palette, prompt, approvals, irc, options, toasts, themes —
  is modules now, below. (`laplaya-wpf.exe` ships as a
  transition alias stub; launched, it forwards to
  casu-deck.exe.)
- `modules/` — the hot-swappable modules. each has its own
  readme, artifact, version, and update channel:

  | module | is |
  |---|---|
  | [la.approvals](modules/la.approvals/README.md) | approval queue/card/history, visible-only keybinds, passkey signing |
  | [la.cast](modules/la.cast/README.md) | roku tv: youtube, song/stream/queue send, remote, dlna fallback |
  | [la.irc](modules/la.irc/README.md) | irc client on an always-on bouncer, overlay tenant |
  | [la.keys](modules/la.keys/README.md) | hotkey engine: chords, double-taps, suppressing hold binds |
  | [la.lay](modules/la.lay/README.md) | summonable overlay pane hosting tenant surfaces over games |
  | [la.library](modules/la.library/README.md) | artists/playlists browser over the shared catalog cache |
  | [la.logia](modules/la.logia/README.md) | log viewer over the daemon log sink; error toasts land filtered |
  | [la.midi](modules/la.midi/README.md) | typing-keyboard midi controller (virtual-port driver for daws) |
  | [la.options](modules/la.options/README.md) | tabbed settings: module-declared rows, global search |
  | [la.palette](modules/la.palette/README.md) | command palette over the one composed registry |
  | [la.pet](modules/la.pet/README.md) | desktop glyph-cat: acts, toy, audio-reactive, viz/keyboard forms |
  | [la.prompt](modules/la.prompt/README.md) | double-alt freeform agent prompt + manifest renderer |
  | [la.screenshots](modules/la.screenshots/README.md) | screenshot watcher, durable upload queue, indexed search |
  | [la.search](modules/la.search/README.md) | track/playlist find window |
  | [la.themes](modules/la.themes/README.md) | reskin themes: color/texture/font/radius, picker, material |
  | [la.toasts](modules/la.toasts/README.md) | notifications: kinds, lifetimes + max cap, fullscreen gate |
  | [la.trackist](modules/la.trackist/README.md) | trackist web app slide-out embed |

  a module may declare sidecar/daemon dependencies in its
  manifest + code; the host supervises them (start on load,
  restart on crash, kill on unload) -- see
  [docs/hot-swap.md](docs/hot-swap.md). modules can also live
  in their own repo and publish their own channel (la.logos,
  dictation, is the first; `deploy/external-modules.json`) --
  the client merges external channels over the snapshot the
  same way as in-repo ones.
- `ahk/laplaya-keys.ahk` — an AutoHotkey keybind router; keys only, it
  speaks the same local protocol. `examples/client.py` is a minimal
  protocol client.
- `rust/`, `laplaya-*.ps1`, `old/` — retired earlier forms, kept as
  history. see [docs/history.md](docs/history.md).

specs: [docs/hub.md](docs/hub.md) (the shell),
[docs/daemon.md](docs/daemon.md) (the daemon).

## install

1. download the `edge` release zip from this repo's github releases
   and unzip it anywhere. (or build: ci artifacts `laplaya-go` +
   `casu-deck`.)
2. double-click `casu-deck.exe`. it is a small bootstrapper: the
   shell (`casu-deck-shell.exe`) is framework-dependent, so the
   bootstrapper finds a .NET 8 desktop runtime on the machine or,
   failing that, downloads the official runtime zip from Microsoft
   (sha512-verified) and installs it locally in a `dotnet\` folder
   beside the exe — no admin, one time. then it starts the daemon
   and shows the bar; options > connection/auth takes your api
   base + passcode once.
   plainly: **the passcode is never saved, the token is** (stored in
   the ini `[auth]` section, ~30 days).
3. it starts on windows login by default (`[hub]
   start_on_login`, hkcu run key, reconciled on shell start;
   toggle in options).
4. ctrl+alt+/ lists every keybind.

`laplaya.exe` alone is the headless daemon; `laplaya.exe tui` is the
terminal client; `laplaya.exe reset-auth|config-path|status` handles
auth/config/status; `laplaya.exe help` lists the driver verbs.

updates after the first install are one click (options > updates,
tray > check for updates, or `hub.update` in the palette), and
they are per-component: the manifest lists daemon, shell, and
every module with its own version and hash, and only components
whose hash changed download and swap — a module update never
drags a shell download behind it, and a shell-only change
restarts the shell only, daemon and music untouched. module-only
releases publish on per-module channels (`module-<id>`) without
bumping the snapshot at all. downloads are github-first with a
mirror fallback, resumable, sha256-verified before anything
swaps, with per-component and overall progress bars in the bar
while they run; ini/token are preserved and a failed swap rolls
back to the last-good generation. the update feed is config —
`[hub] update_url` in the ini, or `LAPLAYA_UPDATE_URL` — and a
present-but-empty `update_url=` disables updates entirely, which
is what a replicated setup should do unless it publishes its own
feed. the full contract is [docs/module-feed.md](docs/module-feed.md).

## keybinds

| keys | does |
|---|---|
| ctrl+win+kp6 / kp4 | next / previous |
| ctrl+win+kp5 | play/pause |
| ctrl+win+kp0 | stop |
| ctrl+win+kp* / kp+ | shuffle / repeat |
| ctrl+alt+kp. | mute |
| ctrl+alt+win+f | search |
| ctrl+alt+win+x | kill player (shell + daemon, no confirm) |
| ctrl+win+kp/ | show/hide bar |
| ctrl+win+kp- | daemon status |
| ctrl+alt+/ | keybinds list (esc closes) |
| ctrl+win+kp8 | queue / playlists |
| ctrl+win+kp9 | settings / options |

there is also a semantic set behind a ctrl+alt+win leader: space
play/pause, left/right previous/next, up/down volume, m mute, f
search, h bar, p daemon, q queue/playlists, l library browser,
o settings/options, r retention-pond (the download service), x kill
player. ctrl+alt+win+/ is the command palette and double-alt is the
freeform prompt. saved ctrl+win+kpenter/enter binds in the ini are
stripped on load (that combo is windows narrator).

queue behavior: playing a single track makes a 1-track queue, so "next"
at the end says so in the bar instead of silently replaying. build
queues from search, the library browser, the queue popup, system
playlists, saved playlists, or a local .m3u file.

## self-hosting / config

nothing instance-specific is hardcoded outside the config layer's
documented defaults (a grep test enforces this over the go + wpf +
ps1 sources). defaults point at the author's instance so it works out
of the box; every value is overridable in `laplaya-remote.ini`
(copy `laplaya-remote.ini.example` to start — it is the full live key
inventory), environment variables win over the ini, and invalid values
fall back to the default and are logged. the load-bearing endpoints:

| ini key | env | default | what |
|---|---|---|---|
| [config] api_base_url | LAPLAYA_API_BASE | https://api.casuconsulto.click/player | base serving the la.playa api |
| [config] player_base_url | LAPLAYA_BASE | (derived) | web installation url; api derived as `<web>/api/player` |
| [config] session_id/label/class | LAPLAYA_SESSION_* | desktop-daemon/desktop | device session identity |
| [config] control_port | LAPLAYA_CONTROL_PORT | 47831 | local tcp control protocol |
| [config] daemon_path | — | beside shell | laplaya.exe location |
| [config] cache_dir | LAPLAYA_CACHE_DIR | beside exe | cache/status/log dir (LAPLAYA_DIR relocates all) |
| [config] poll_ms / heartbeat_ms / cache_hours | LAPLAYA_POLL_MS etc. | 2000 / 5000 / 24 | daemon cadences |
| [config] api_timeout_secs / stream_timeout_secs | LAPLAYA_API_TIMEOUT_SECS etc. | 15 / 10 | daemon http bounds |
| [hub] update_url | LAPLAYA_UPDATE_URL | author's edge version.json | self-update feed; **empty disables updates** |
| [bouncer] base_url | LAPLAYA_BOUNCER_BASE | https://api.casuconsulto.click/bownser | la.irc bouncer api (the always-on irc connection the client attaches to) |
| [bouncer] upload_token_url | LAPLAYA_BOUNCER_UPLOAD_TOKEN_URL | derived from base_url host | upload-token mint |
| [bouncer] user | LAPLAYA_BOUNCER_USER | (empty) | your nick fallback for mentions/dm/join |
| [viz343] origin | LAPLAYA_VIZ343_ORIGIN | https://343.casuconsulto.click | visualizer embed host + webview allowlist |

behavior knobs live beside them: `[approval]` (veto window,
phone-approval relay — see [docs/phone-approvals.md](docs/phone-approvals.md)),
`[bouncer]`, `[hub]`, `[state] volume`, `[ui]` bar knobs, `[keys]`
overrides, `[windows]` per-window pins, `[views]`, and `[audio]`
eq/crossfade/stream-cache. see the ini example.

server side, your instance needs a player api speaking:
`POST /api/player/auth` (passcode -> token),
`GET/POST /api/player/command` (targeted command queue; the daemon
polls with `sid`/`class`/`label` to register its session),
`POST /api/player/now` (heartbeat), `POST /api/player/play`
(play counting), and `/data.json` (library with audio urls).
`api_base_url` accepts an origin, `origin/api`, `origin/api/player`,
or an api-host root like `https://api.example/player`. if you only
know the web installation url, set `player_base_url` instead. set both
when api and web live on different hosts: api calls go to
`api_base_url`, library sync (`/data.json`) still comes from the web
base.

la.irc additionally needs a bouncer api at `[bouncer] base_url`
(rest + websocket contract in the bownser repo's API.md); uploads need
the upload-token relay. the visualizer needs an embed host at
`[viz343] origin` serving `/embed.html`; without one, that one mode
falls back to the browser and everything else works.

## tests

```
python3 -m unittest discover -s tests   # static suite
python3 -m unittest discover -s deploy -p 'test_*.py'
pwsh -NoProfile -File tests/test_common.ps1
cd go && go test ./...                  # daemon + bootstrapper
dotnet test wpf/tests/Laplaya.Core.Tests/Laplaya.Core.Tests.csproj
```

ci is selective per component (`deploy/select_components.py`):
a module-only change rebuilds and republishes just that module,
contracts/core changes rebuild shell + every module together,
and unselected components carry over hash-verified. proof for a
build is the ci log's test counts, not just a green check.

powershell/wpf can't fully run off windows, so first launch on the
real machine is part of the proof; the daemon log is the first place
to look if playback misbehaves.
