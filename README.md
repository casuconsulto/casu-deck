# casu-deck

a desktop hub for windows. one install runs a small always-there
bar, a background daemon, and a set of hot-swappable modules —
media playback, irc, dictation, approvals, a desktop pet, an
overlay for games, midi, logs, and the rest of the table below.
each module owns one thing, ships on its own version and update
channel, and can be swapped live without restarting the deck.
**la.playa**, the media player, is one module among them.

the system parts — bar, tray, keybinds, command palette,
settings, themes, toasts, approvals, logs, self-update — are
shared infrastructure every module plugs into. a module declares
its commands, settings rows, windows, and any sidecar processes
it needs; the host registers, supervises, and updates them.

## how it fits together

three processes, one install directory:

- `casu-deck.exe` (go, `go/cmd/bootstrapper`) — the launcher.
  the shell is framework-dependent, so the bootstrapper finds a
  .NET 8 desktop runtime on the machine or installs one locally
  beside the exe (see install), then starts the shell and exits
  with its code. (`laplaya-wpf.exe` ships as a transition alias
  that forwards here.)
- `casu-deck-shell.exe` (c# wpf, `wpf/`) — the shell and module
  host: the anchored bar (flush to a screen edge or corner,
  alt-drag to move it, optional appbar mode that reserves screen
  space), system tray, window hosting, and self-update. it
  starts and supervises the daemon; modules load into it, each
  generation in its own collectible load context, so a module
  update swaps code in place and a failed generation rolls back
  to the last-good one. contract: [docs/hot-swap.md](docs/hot-swap.md).
- `laplaya.exe` (go, `go/`) — the daemon, driver cli, and
  terminal ui in one binary. the name is historical; the job is
  system-wide: the approval gate and audit log, the log sink
  behind la.logia, the local control protocol other programs
  drive the deck over (json lines on 127.0.0.1, port 47831 by
  default — [docs/local-protocol.md](docs/local-protocol.md)),
  and la.playa's device session and audio engine. its watchdog
  relaunches the shell if the shell heartbeat goes stale, and
  daemon updates hand off between generations without dropping
  the session.

modules may also declare sidecar processes in their manifest;
the host hash-verifies, starts, restarts, and stops them with
the module's lifecycle. modules can live in their own repo and
publish their own channel — la.logos (dictation) does
(`deploy/external-modules.json`) — and merge over the snapshot
the same way in-repo modules do.

## modules

| module | is |
|---|---|
| la.playa | media player: library/queue/streaming playback, eq, visualizers. built into the shell + daemon (`wpf/Player`, `go/internal/audio` + `player`) rather than a `modules/` dir; its library and api live in the [player](https://github.com/casuconsulto/player) repo, shared with the web player of the same name |
| [la.approvals](modules/la.approvals/README.md) | approval queue/card/history, visible-only keybinds, passkey signing |
| [la.cast](modules/la.cast/README.md) | roku tv: youtube, song/stream/queue send, remote, dlna fallback |
| [la.irc](modules/la.irc/README.md) | irc client on an always-on bouncer, overlay tenant |
| [la.keys](modules/la.keys/README.md) | hotkey engine: chords, double-taps, suppressing hold binds |
| [la.lay](modules/la.lay/README.md) | summonable overlay pane hosting tenant surfaces over games |
| [la.library](modules/la.library/README.md) | artists/playlists browser over la.playa's catalog cache |
| [la.logia](modules/la.logia/README.md) | log viewer over the daemon log sink; error toasts land filtered |
| [la.logos](https://github.com/casuconsulto/la-logos) | dictation: hold-to-talk transcription at the cursor (external repo, own channel) |
| [la.midi](modules/la.midi/README.md) | typing-keyboard midi controller (virtual-port driver for daws) |
| [la.options](modules/la.options/README.md) | tabbed settings: module-declared rows, global search |
| [la.palette](modules/la.palette/README.md) | command palette over the one composed registry |
| [la.pet](modules/la.pet/README.md) | desktop glyph-cat: acts, toy, audio-reactive, viz/keyboard forms |
| [la.prompt](modules/la.prompt/README.md) | double-alt freeform agent prompt + manifest renderer |
| [la.screenshots](modules/la.screenshots/README.md) | screenshot watcher, durable upload queue, indexed search |
| [la.search](modules/la.search/README.md) | track/playlist find window for la.playa |
| [la.themes](modules/la.themes/README.md) | reskin themes: color/texture/font/radius, picker, material |
| [la.toasts](modules/la.toasts/README.md) | notifications: kinds, lifetimes + max cap, fullscreen gate |
| [la.trackist](modules/la.trackist/README.md) | trackist web app slide-out embed |

every module readme covers what it does, its commands and
settings, and its dependencies. the architecture spec is
[docs/hub.md](docs/hub.md); the daemon spec is
[docs/go-daemon.md](docs/go-daemon.md); earlier forms of the
app are in [docs/history.md](docs/history.md).

## install

1. download the `edge` release zip (the rolling build) from
   this repo's github releases and unzip it anywhere. (or
   build: ci artifacts `laplaya-go` + `casu-deck`.)
2. double-click `casu-deck.exe`. if no .NET 8 desktop runtime
   is found, the bootstrapper downloads the official runtime
   zips from microsoft (sha512-verified) and installs them in a
   `dotnet\` folder beside the exe — no admin, one time. then
   the shell starts the daemon and shows the bar.
3. it starts on windows login by default (`[hub]
   start_on_login`, hkcu run key, reconciled on shell start;
   toggle in options).
4. ctrl+alt+/ lists every keybind; ctrl+alt+win+/ is the
   command palette.

services behind individual modules ask for their own
credentials on first use — la.playa's api passcode in
options > connection/auth (**the passcode is never saved; the
token is**, ini `[auth]`, ~30 days), la.irc's bouncer login in
its window, and so on.

`laplaya.exe` alone is the headless daemon; `laplaya.exe tui`
is the terminal client; `laplaya.exe reset-auth|config-path|status`
handles auth/config/status; `laplaya.exe help` lists the driver
verbs. `examples/client.py` is a minimal local-protocol client.

## updates

one click after the first install (options > updates, tray >
check for updates, or `hub.update` in the palette), and
per-component: only components whose hash changed download and
swap, so a module update pulls no shell download and a
shell-only change restarts the shell only, daemon and music
untouched. module-only releases publish on per-module channels
(`module-<id>`) without bumping the snapshot; the snapshot
number moves for shell/daemon/contracts changes. downloads are
github-first with a mirror fallback, resumable, and
sha256-verified before anything swaps, with per-component and
overall progress bars in the bar while they run. ini and token
are preserved; a failed swap rolls back. the feed is config —
`[hub] update_url` in the ini, or `LAPLAYA_UPDATE_URL` — and a
present-but-empty `update_url=` disables updates entirely,
which is what a replicated setup should do unless it publishes
its own feed. contract: [docs/module-feed.md](docs/module-feed.md).

## keybinds

the whole deck is keyboard-driven. defaults, all rebindable in
the palette (right-arrow on a command row captures a new bind):

| keys | does |
|---|---|
| ctrl+alt+win+/ | command palette |
| double-alt | freeform prompt (la.prompt) |
| ctrl+alt+/ | keybinds list (esc closes) |
| ctrl+alt+win+s / y / n / u | approvals queue / approve / veto / other (visible item only) |
| ctrl+alt+win+i | irc slide-out (la.irc) |
| ctrl+alt+win+t | overlay pane (la.lay) |
| ctrl+alt+win+o | settings / options |
| ctrl+alt+win+h | show/hide bar |
| ctrl+alt+win+p | daemon status |
| ctrl+alt+win+g | logs (la.logia) |
| ctrl+alt+win+x | kill deck (shell + daemon, no confirm) |
| ctrl+alt+win+space / left / right | la.playa play-pause / previous / next |
| ctrl+alt+win+up / down / m | volume up / down / mute |
| ctrl+alt+win+f / l / q | la.playa search / library / queue |
| ctrl+alt+win+k | insert now playing + link at cursor |
| ctrl+win+kp6 / kp4 / kp5 / kp0 | next / previous / play-pause / stop |
| ctrl+win+kp* / kp+ | shuffle / repeat |
| ctrl+win+kp/ / kp- / kp8 / kp9 | bar / daemon status / queue / options |

saved ctrl+win+kpenter/enter binds in the ini are stripped on
load (that combo is windows narrator).

la.playa queue behavior: playing a single track makes a
1-track queue, so "next" at the end says so in the bar instead
of silently replaying. build queues from search, the library
browser, the queue popup, system playlists, saved playlists,
or a local .m3u file.

## config / self-hosting

nothing instance-specific is hardcoded outside the config
layer's documented defaults (a grep test enforces this over
the go + wpf sources). defaults point at the author's instance
so it works out of the box; every value is overridable in
`laplaya-remote.ini` (copy `laplaya-remote.ini.example` to
start — it is the full live key inventory), environment
variables win over the ini, and invalid values fall back to
the default and are logged. each external service belongs to
one module, so a self-hosted setup configures only the modules
it runs:

| ini key | env | default | what |
|---|---|---|---|
| [hub] update_url | LAPLAYA_UPDATE_URL | author's edge version.json | self-update feed; **empty disables updates** |
| [config] control_port | LAPLAYA_CONTROL_PORT | 47831 | local tcp control protocol |
| [config] daemon_path | — | beside shell | laplaya.exe location |
| [config] cache_dir | LAPLAYA_CACHE_DIR | beside exe | cache/status/log dir (LAPLAYA_DIR relocates all) |
| [config] api_base_url | LAPLAYA_API_BASE | https://api.casuconsulto.click/player | la.playa api base |
| [config] player_base_url | LAPLAYA_BASE | (derived) | la.playa web installation url; api derived as `<web>/api/player` |
| [config] session_id/label/class | LAPLAYA_SESSION_* | desktop-daemon/desktop | la.playa device session identity |
| [config] poll_ms / heartbeat_ms / cache_hours | LAPLAYA_POLL_MS etc. | 2000 / 5000 / 24 | daemon cadences |
| [config] api_timeout_secs / stream_timeout_secs | LAPLAYA_API_TIMEOUT_SECS etc. | 15 / 10 | daemon http bounds |
| [bouncer] base_url | LAPLAYA_BOUNCER_BASE | https://api.casuconsulto.click/bownser | la.irc bouncer api (the always-on irc connection the client attaches to) |
| [bouncer] upload_token_url | LAPLAYA_BOUNCER_UPLOAD_TOKEN_URL | derived from base_url host | upload-token mint |
| [bouncer] user | LAPLAYA_BOUNCER_USER | (empty) | your nick fallback for mentions/dm/join |
| [viz343] origin | LAPLAYA_VIZ343_ORIGIN | https://343.casuconsulto.click | visualizer embed host + webview allowlist |

behavior knobs live beside them, one ini section per module
or system part: `[approval]` (veto window, phone-approval
relay — [docs/phone-approvals.md](docs/phone-approvals.md)),
`[hub]`, `[keys]` overrides, `[ui]`/`[bar]`, `[windows]`
per-window pins, `[audio]` eq/crossfade/stream-cache,
`[pet]`, `[lay]`, `[cast]`, `[screenshots]`, and the rest in
the ini example. la.options renders all of them, searchable,
from the modules' own declarations.

server side, la.playa needs a player api speaking:
`POST /api/player/auth` (passcode -> token),
`GET/POST /api/player/command` (targeted command queue; the
daemon polls with `sid`/`class`/`label` to register its
session), `POST /api/player/now` (heartbeat),
`POST /api/player/play` (play counting), and `/data.json`
(library with audio urls). `api_base_url` accepts an origin,
`origin/api`, `origin/api/player`, or an api-host root like
`https://api.example/player`. if you only know the web
installation url, set `player_base_url` instead. set both when
api and web live on different hosts: api calls go to
`api_base_url`, library sync (`/data.json`) still comes from
the web base.

la.irc additionally needs a bouncer api at `[bouncer]
base_url` (rest + websocket contract in the bownser repo's
API.md); uploads need the upload-token relay. the visualizer
needs an embed host at `[viz343] origin` serving
`/embed.html`; without one, that one mode falls back to the
browser and everything else works.

## repo layout / tests

```
go/          daemon, bootstrapper, alias stub (go/cmd/)
wpf/         shell + module host; CasuDeck.Contracts is the module contract
modules/     one dir per in-repo module, each with its own readme
deploy/      selective-ci selection, component versions, mirror sync
docs/        specs: hub, hot-swap, module-feed, local-protocol, per-module
examples/    local-protocol client
```

```
python3 -m unittest discover -s deploy -p 'test_*.py'
cd go && go test ./...                  # daemon + bootstrapper
dotnet test wpf/tests/Laplaya.Core.Tests/Laplaya.Core.Tests.csproj
```

ci is selective per component (`deploy/select_components.py`):
a module-only change rebuilds and republishes just that
module, contracts/core changes rebuild shell + every module
together, and unselected components carry over hash-verified.

wpf can't fully run off windows, so first launch on the real
machine is part of the proof; the daemon log (or la.logia) is
the first place to look if something misbehaves.
