# laplaya local protocol

public contract. the daemon is driven by anything that speaks
this; ui/tui/ahk/python are interchangeable clients. bespoke
first; an mpd-protocol shim is a future additive layer.

## transport

tcp `127.0.0.1:<control_port>` (config `control_port`, default
47831, env `LAPLAYA_CONTROL_PORT`). json lines: one request
object per line, one response line `{"ok":true}`.

request: `{"cmd": "<verb>", "args": { ... }}`

## verbs

| cmd | args | effect |
|---|---|---|
| play / pause / toggle / stop | | transport |
| next / prev | | queue navigation (shuffle/repeat aware) |
| seek | `{"position": secs}` or `{"seconds": delta}` | |
| volume | `{"level": 0.0-1.0}` | |
| mute | `{"muted": bool}` optional | toggle if absent |
| shuffle | `{"on": bool}` optional | toggle if absent |
| repeat | `{"mode": "off\\|all\\|one"}` optional | cycle if absent |
| play-track | `{"track_id": id}` | replace queue, play |
| queue / queue-add | `{"track_id": id, "next": bool}` | append or insert-next |
| queue-list | | response: queue[]/index/total/name/message |
| queue-remove | `{"index": n}` | removing current plays the track that slides in |
| queue-clear | `{"keep_current": bool}` (default true) | |
| queue-move | `{"from": n, "to": n}` | index stays glued to playing track |
| queue-play / play-index | `{"index": n}` | |
| queue-build | `{"source":"all\|artist\|search","query":s,"shuffle":bool,"limit":n,"play":bool}` | build queue from library |
| system-playlists / playlist-list | | pregenerated: sys:all, sys:suno, sys:suno-legacy, sys:suno-published, sys:sc:<slug>, sys:yung-innanet, sys:stems, sys:artist:<name> |
| playlist-load | `{"playlist_id": id, "shuffle": bool, "play": bool, "append": bool, "next": bool}` | api playlist, or sys:... resolved locally; append queues instead of replacing (next = right after current) |
| playlist-save | `{"name": s}` | save current queue as api playlist (async) |
| m3u-load | `{"path": s, "shuffle": bool, "play": bool}` | local .m3u/.m3u8, urls or local files |
| eq | eqV2 state object | live biquad chain, persisted |
| crossfade | `{"on": bool, "secs": 0-12}` | persisted |
| set-token | `{"token": "..."}` | live auth update/clear, persisted, no restart |
| reload-config | | re-read ini api base/token |
| shutdown | | daemon exits cleanly |

eqV2: `{"v":2,"on":true,"mode":"graphic","gain":0,
"graphic":{"count":10,"gains":[db,...]},
"parametric":{"filters":[{"type":"peaking","freq":1000,
"q":0.9,"gain":3}]}}` -- same shape as the web player.
filter types: peaking/lowshelf/highshelf/lowpass/highpass/
bandpass/notch, freq 20-20000, q 0.1-18, gain +-18db, max 32
bands. additive `"off":true` per filter = band bypass (absent
= enabled). wpf eq window edits parametric FL-style (curve,
draggable nodes, wheel=q) or graphic 10-band.

## status

daemon writes `laplaya-status.json` beside the exe (cache_dir)
~1/s: title/artist/track_id/is_playing/position/duration/
volume/muted/shuffle/repeat/queue_position/queue_total/queue[]
{id,title,artist}/index/queue_name/message/message_at/updated_at,
plus streaming fields buffering/buffered_secs/stream_kind
(http|cache|local; buffering = playing but waiting on network,
position frozen). playback is http streaming with range-restart
seek, nothing downloaded by default ([audio] stream_cache=1
opts into a background cache).
message is user-facing feedback (next at end of queue, queue
loaded, playlist saved) -- clients flash it on change. next/prev
at the ends never silently replay: they set message instead
(repeat-one excepted, and it says so). clients poll the file;
no status verb on the socket (yet). anti-flicker contract:
status_seq increments every write, queue_version increments
only when queue contents (name+ids, not index) change, and
boot_id names the daemon process epoch -- seq/version reset
on daemon restart, so clients must not compare counters
across boot_ids (a stale candidate file from the previous
boot otherwise shadows the live one indefinitely).
clients must gate polls on seq/version (stale candidate files,
transient empty), never rebuild lists on unchanged signature,
and let optimistic local toggles (volume/shuffle/repeat/mute/
play) win over pre-click poll state until the daemon catches
up. wpf implements this in StatusGate/QueueGate/VolumeGate/
LocalOverrideGate (Laplaya.Core).

## driver cli (helper script)

`laplaya.exe command <verb> [json]`, `play <id>`, `queue <id>`,
`now`, `search <q>`, `auth`, `reset-auth`, `auth-status`,
`config-path`, `status`, `stop-daemon`, `health`, `daemon-check`,
`eq '<json>'`, `crossfade '<json>'`. json stdout, exit 2 =
unauthorized. no args = daemon headless; `ui` is retired (go gui
froze dec 13 2026) -- interface is the c# wpf client `wpf/`.
ahk (ahk/laplaya-keys.ahk) only routes keybinds to this.

## server api

daemon registers as the desktop session against `api_base_url`
(default https://api.casuconsulto.click/player): polls
commands target=desktop, heartbeats now, counts plays at 30s.
config: laplaya-remote.ini / env, nothing hardcoded beyond
defaults; self-hosters set api_base_url + auth once.
