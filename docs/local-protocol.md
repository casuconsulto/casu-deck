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
| queue | `{"track_id": id, "next": bool}` | append or insert-next |
| eq | eqV2 state object | live biquad chain, persisted |
| crossfade | `{"on": bool, "secs": 0-12}` | persisted |
| set-token | `{"token": "..."}` | live auth update/clear, persisted, no restart |
| reload-config | | re-read ini api base/token |
| shutdown | | daemon exits cleanly |

eqV2: `{"v":2,"on":true,"mode":"graphic","gain":0,
"graphic":{"count":10,"gains":[db,...]},
"parametric":{"filters":[{"type":"peaking","freq":1000,
"q":0.9,"gain":3}]}}` -- same shape as the web player.

## status

daemon writes `laplaya-status.json` beside the exe (cache_dir)
~1/s: title/artist/track_id/is_playing/position/duration/
volume/muted/shuffle/repeat/queue_position/queue_total/queue[]
{id,title,artist}/index/updated_at. clients poll the file;
no status verb on the socket (yet).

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
