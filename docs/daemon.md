# laplaya daemon -- spec

dec 13, 2026. oz direction, in order: embedded browser window
(rejected: foreground, login, window spam), mpv dependency
(rejected: write it ourselves, bespoke-first), hardcoded values
(rejected: other people spin up their own instance + daemon).

## shape

three pieces, one ini, no installs at all:

- daemon (`laplaya-daemon.ps1`, powershell STA): the desktop
  session. mutex single-instance. wpf mediaplayer engine.
  dispatcher timers: api command poll (2s), heartbeat +
  play-count (5s), status file (1s), control pipe + position
  (250ms). queue/shuffle/repeat/volume/mute/seek state local.
- driver (`laplaya-driver.ps1`): cli over api + local pipe.
  subcommands auth/auth-status/now/command/play/queue/search/
  daemon-check, json stdout, exit 2 = unauthorized.
- ui (`laplaya-ui.ps1`): wpf bar/search/cheat-sheet/tray,
  global hotkeys via RegisterHotKey interop (autohotkey dropped
  entirely; old form archived in old/). playback control via
  daemon pipe only; ensures daemon running (status freshness +
  30s spawn rate limit); search debounced 300ms.

## api semantics mapped

- auth: POST /api/player/auth {passcode} -> token, saved ini.
  passcode never saved; prompt in ui, token to ini.
- receive: GET /api/player/command?oztoken&sid&class&label --
  registers the device session, takes desktop-targeted +
  broadcast + unresolved-desktop commands, 60s staleness server
  side. remote senders (mcp, /remote/, phone) reach the daemon
  through this; local bar commands bypass via named pipe.
- heartbeat: POST /api/player/now with sid/oztoken/class/label,
  queue position/total, shuffle, repeat. brand-new downloads
  may 400 until server meta catches up; playback unaffected.
- play counting: POST /api/player/play once per track start
  after 30s actually listened (position deltas while playing).
- library: /data.json cached 24h; search filters locally;
  play-track/queue resolve ids against it, refresh on miss.
- commands: play pause toggle stop next prev seek volume mute
  shuffle repeat play-track queue(next). prev restarts track
  when position > 3s. repeat cycles off/all/one. shuffle
  avoids immediate repeat of current index.

## engine choice

wpf System.Windows.Media.MediaPlayer vs winmm mci (ancient,
stringly, flaky) vs media foundation com (capable, interop
swamp from powershell). wpf: Open/Play/Pause/Stop, Position,
Volume, IsMuted, NaturalDuration, MediaEnded/MediaFailed.
formats = windows codecs: mp3/m4a/aac/wav/wma certain,
flac/ogg/opus codec-dependent. library verified 1854/1854 mp3
(dec 13, 2026). MediaFailed logs, never silent.

## bugs that shaped this

1. ahk pcre error -10: hand-rolled json unicode unescape regex
   used a backslash-u pattern ahk pcre rejects. fix: driver
   owns json; ahk parses flat fields, titles arrive utf-8.
2. window spam: embedded-window discovery by pid failed (edge
   app-mode hands off to another process), watchdog relaunched
   every 5s, each launch a new window. fix: no windows at all;
   mutex daemon, rate-limited spawn, find never launches.

## config

all deployment values config: ini [config] + env override,
defaults oz's instance. api_base_url (primary, base serving the api) /
player_base_url (web, api derived <web>/api/player), session id/label/
class, pipe name, cache dir, poll/heartbeat/cache intervals;
bar layout/anchor/poll and keybind overrides in ini. first run
prompts base url + passcode. see readme config table.

## superseded

one-time handoff auto-login (player _handoff.js, preview-held)
was built for the embedded window and is moot under the daemon;
left in the preview batch, harmless, not needed by this design.
