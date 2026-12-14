# go daemon (rust -> go migration)

oz dec 13 2026 ~17:40 cst: daemon rebuild in go. standing
preference: go for daemons/backends/clis/tuis, rust for
audio/dsp-heavy work. the daemon is mostly protocol + queue +
api client, so go; eq/crossfade dsp ported as plain biquad math.

## unchanged contracts

- config: same `laplaya-remote.ini` + env keys. `api_base_url`
  primary, default `https://api.casuconsulto.click/player`;
  `player_base_url` web form derives `<web>/api/player`.
  derivation tested for every base form (origin, /api,
  /api/player, api-host /player, both set, neither).
- startup health check: `GET <api>/health`, exact url + error
  in log, stderr, status `api_error`, and `laplaya health` verb.
  no silent unreachable. (rust exe could not reach the api box
  dec 13 while it verified live from the vm -- likely derivation
  double-path or tls; go surfaces the exact failing url.)
- token auth (`POST <api>/auth {passcode}` -> `{token}`, ini
  `[auth] token`, passcode never saved), desktop session
  sid/class/label, command poll partitioned target=desktop,
  heartbeat `POST /now`, play count at 30s listened.
- local protocol identical: json-lines 127.0.0.1:47831,
  verbs play/pause/toggle/stop/next/prev/seek/volume/mute/
  shuffle/repeat/play-track/queue/eq/crossfade, status file
  `laplaya-status.json` same fields (`engine:"go"`, plus
  `api_base`/`api_error`). ahk driver, examples/client.py, and
  the rust egui bar work against either daemon unchanged.
- eqV2 graphic+parametric biquads, same band math as web;
  two-deck equal-power crossfade 0-12s default 4 default off,
  natural-end pre-start (repeat-one exempt) + manual triggers.
  note: rust fade-out gain was cos((1-t)*pi/2) -- both decks
  rising; go uses cos(t*pi/2)/sin(t*pi/2), actual equal power.

## audio library choice

oto/v3 + hajimehoshi/go-mp3, over malgo (miniaudio bindings):

- oto windows via purego: no cgo, `CGO_ENABLED=0` cross-compiles
  windows+linux from one runner. malgo is cgo -- cross-compile
  needs mingw toolchains per target, artifact matrix pain.
- go-mp3 pure go decode; library verified all mp3.
- own two-deck mixer: cache-to-file per deck (seek reliable,
  fade-safe), linear resample to 48k, gains, master, eq post-mix.
- limits, honest: mp3 only (flac/ogg/m4a unsupported; rust
  symphonia played more). linux output pulse/alsa via oto.
  first windows run is the real audio test.

## clients

- tui: bubbletea reactive full-screen (alt screen, raw keys,
  now/queue/search/eq/auth panes), same local protocol.
- driver cli: same verbs + `health`.
- gui: NOT go. native win32 bar (internal/gui) froze on oz's
  machine dec 13 2026 (auth prompt unsubmittable, main window
  locked on launch); archived old/go-gui/. oz ruled go daemon
  only, interface c# wpf (`wpf/`, artifact laplaya-wpf) for
  pretty custom styling headroom. protocol is the seam.
- daemon verbs: no args = headless daemon; `reset-auth`,
  `config-path`, `status`, `stop-daemon` driver verbs;
  set-token/reload-config/shutdown protocol verbs so wpf
  options can re-auth/reset without daemon restart.

## build

github actions `build-go.yml`: go test, windows+linux
cgo-free builds, artifact `laplaya-go` (laplaya.exe,
laplaya-linux, ini example, ahk, docs, examples).
