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
- own two-deck mixer: streaming decks (below), linear resample
  to 48k, gains, master, eq post-mix.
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


## startup/responsiveness contract (dec 13 2026 freeze fix)

protocol listens first and status is written before any network.
health, library sync, heartbeat, play-count, stream open and
audio-device init are async with bounded timeouts (health/heartbeat
5s, api 8s, library 20s, stream open 20s, audio ready 10s); results land
as events on the main loop, which never blocks on network. command
poll backs off exponentially (cap 60s) on network error/401/5xx
instead of retrying+logging every poll_ms. status gains phase,
health, audio_error, has_token, library_tracks/loading, loading,
startup_ms. log lines carry per-phase elapsed times
(`startup: protocol listening ... in 1ms`, `daemon up in ...`).

## streaming playback (dec 14 2026)

oz feedback: daemon downloaded each mp3 locally before playing.
now true http streaming, nothing stored by default:

- play opens the audio url and starts after headers + first
  frame; a producer goroutine per deck decodes ahead into a
  bounded ~4s PCM buffer, back-pressuring the body read when
  full. the oto callback only consumes: network stalls are
  silence + buffering, never a blocked audio thread or loop.
- go-mp3 trap: a seekable source makes NewDecoder scan every
  frame header first (whole download). sources are wrapped
  non-seeker so decode is progressive.
- seek = async range restart: `Range: bytes=<offset>-` at the
  estimated offset (content-length/duration; exact cbr,
  approximate vbr), decoder resyncs on the next frame header.
  range-ignoring servers (200) get streamed discard to the
  offset. unknown length/duration restarts at 0 and discards
  decoded PCM. seek failure resumes the old stream + message.
- crossfade decks stream independently; in-deck buffers while
  out-deck plays. pause/stop/next close the body, unblocking
  the producer. pre-streaming `laplaya-track-*.mp3` leftovers
  are removed at startup.
- status: `buffering` (playing but waiting on network: initial
  buffer, underrun, seek restart; position/listened freeze),
  `buffered_secs`, `stream_kind` http|cache|local. wpf bar
  shows "buffering…" and freezes its position display.
- cache opt-in only: `[audio] stream_cache=1` (env
  `LAPLAYA_STREAM_CACHE=1`) tees a byte-0 stream to
  `stream-cache/<hash>.mp3` in the background while it plays;
  completed cache serves later plays locally, partial
  (seek/stop/next) is discarded. default off.
- bounded cache (dec 22 2026, shared policy with web
  la.playa): `stream-cache/index.json` tracks url/track/
  bytes/pinned/plays/last-played; unpinned auto-cache is
  capped (`stream_cache_max_mb`, default 2048) with LRU
  eviction (recent + frequent kept), tracks over
  `stream_cache_track_max_mb` (default 25, shared with web) never auto-cache,
  and station `radio.mp3` never caches (before the cap,
  stream_cache + station mode grew a `.part` forever).
  explicit pins (`cache-pin` verb, palette "pin / download
  track") download in the background, are never evicted,
  don't count against the cap, and play offline even with
  `stream_cache=0`. status carries `audio_cache` stats +
  current-track state; the bar labels it in text
  (⬇ pinned / cached / local file). stream GETs send
  `user-agent: casu-deck-daemon/<version>` so server egress
  logs attribute deck audio (before: go default).
