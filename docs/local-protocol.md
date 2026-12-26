# the local protocol

this is the public contract for driving the daemon from your own
programs. anything that speaks it can drive the deck: the shell,
the tui, and a python script are interchangeable clients, and
`examples/client.py` in the repo is a minimal one to copy. local
commands never gate — the approval gate in
[mcp-dialogues.md](mcp-dialogues.md) is for requests that arrive
over the wire from an agent, not for your own machine.

## transport

tcp `127.0.0.1:<control_port>` (config `control_port`, default
47831, env `LAPLAYA_CONTROL_PORT`). json lines: one request object
per line, one response line `{"ok":true}`.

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
| play-track | `{"track_id": id}` or `{"track_ids": [id, ...]}` | replace queue, play (selection block in display order) |
| queue / queue-add | `{"track_id": id, "next": bool}` or `{"track_ids": [...], "next": bool}` | append or insert-next (block order preserved) |
| queue-list | | response: queue[]/index/total/name/message |
| queue-remove | `{"index": n}` | removing current plays the track that slides in |
| queue-remove-many | `{"indices": [n, ...]}` | atomic bulk remove (multi-select delete); current playing index protected (`kept_current`), paused current removable, index lands on slid-in track without autoplaying |
| queue-remove-tracks | `{"track_ids": [id, ...]}` | remove every queue occurrence of selected ids (library del); current playing protected, library tracks never deleted |
| queue-clear | `{"keep_current": bool}` (default true) | |
| queue-move | `{"from": n, "to": n}` | index stays glued to playing track |
| queue-play / play-index | `{"index": n}` | |
| queue-build | `{"source":"all\|artist\|search","query":s,"shuffle":bool,"limit":n,"play":bool}` | build queue from library |
| system-playlists / playlist-list | | pregenerated: sys:all, sys:suno, sys:suno-legacy, sys:suno-published, sys:sc-mine, sys:sc-others, sys:sc:<slug>, sys:yung-innanet, sys:stems, sys:artist:<name>; identical track sets list once (source grouping wins, e.g. sys:sc:eraser_pp4l over sys:artist:eraser_pp4l) but suppressed ids still resolve in playlist-load |
| playlist-load | `{"playlist_id": id, "shuffle": bool, "play": bool, "append": bool, "next": bool}` | api playlist, or sys:... resolved locally; append queues instead of replacing (next = right after current) |
| playlist-save | `{"name": s}` | save current queue as api playlist (async) |
| m3u-load | `{"path": s, "shuffle": bool, "play": bool}` | local.m3u/.m3u8, urls or local files |
| eq | eqV2 state object | live biquad chain, persisted |
| analysis | `{"bands": n, "scope_points": n}` optional | visualizer frame, response below; local only, mcp refused |
| crossfade | `{"on": bool, "secs": 0-12}` | persisted |
| station-mode | `{"mode": "stream\|direct"}` | persisted `[player] mode`. stream = station controller (below); direct = local queue, instant skip (default) |
| play-playlist / playlist | `{"playlist_id": id, "title"\|"name": s, "shuffle": bool}` | remote playlist start (tcpbot `:music playlist start`): sys: ids local, else `GET /player/playlist?id=`; replace queue, play. stream mode refuses (station's queue is the server's) |
| set-token | `{"token": "..."}` | live auth update/clear, persisted, no restart |
| reload-config | | re-read ini api base/token + [approval] gate |
| dialogue-list | | response: pending_dialogues[] (approval cards + dialogues, oldest first) |
| dialogue-answer | `{"id": s, "decision": "yes\|no\|other", "other_kind": "yes-and\|no-instead", "text": s, "answers": {...}, "via": "wpf\|keybind"}` | resolve a pending entry: approval yes / other+yes-and executes the held mcp command, no / other+no-instead drops it; dialogue records answers, executes nothing |
| dialogue-pause | `{"id": s, "paused": bool}` | hold/release a pending approval's ask/veto timer while you interact (other-text focus); paused entries never expire, remainder freezes; local only, mcp refused |
| audit-list | `{"limit": n}` (default 20, max 500) | response: audit[] mcp audit entries, chronological |
| logia-query | `{"limit": n, "errors_only": bool, "q": s, "cursor": {"boot_id": s, "seq": n}}` all optional | response: entries[] from the la.logia sink (newest limit, oldest first; cursor = delta after seq), next_cursor, resync, truncated; local only, mcp/remote refused (remote reads use diagnostics `log_since`) |
| view-action | `{"view_id": s, "button": s, "answers": {...}, "via": s}` | report a button/field submit on an agent-presented view; posts result kind `view` to the api, view stays up |
| diagnostics | `{"log_lines": n, "audit_limit": n, "errors_only": bool}` optional | response: `{ok, diagnostics}` casu-deck-diagnostics/v1 payload (below); local only, mcp uses `__diagnostics`, remote refused |
| shutdown | {reason} | daemon exits cleanly, reason logged with uptime |
| cast-youtube | `{"url": s}` (url or bare 11-char id) | la.cast ([la-cast.md](la-cast.md)): play youtube on the roku tv. async; outcome in status.cast/message |
| cast-launch | `{"name": s}` | launch roku channel by name (query/apps resolve, close matches on unknown). async |
| cast-remote | `{"key": s}` | tv remote key: up/down/left/right/ok/back/home/play/fwd/rev/replay/info/volume-up/volume-down/mute/power/input/hdmi1-4/tuner/av. async |
| cast-text | `{"text": s}` | type into a tv keyboard (Lit_ keypresses). async |
| cast-volume-up / cast-volume-down / cast-mute / cast-power | | tv volume/mute/power. async |
| cast-input | `{"input": "hdmi1\|hdmi2\|hdmi3\|hdmi4\|tuner\|av"}` optional | switch tv input; absent = input menu. async |
| cast-status / cast-apps | | read tv truth (device-info/active-app/media-player) / installed channels. async refresh; response carries last known status.cast |

la.cast verbs are async (discovery can take the ssdp window; no
network on the daemon main loop): the response is
`{ok, accepted, cast: <last known readout>}` and the outcome lands
in `status.cast` + `message`. local/palette executes directly;
mcp-origin cast verbs are approval-carded by default (classes
cast.launch/cast.control/cast, default ask;
`[approval] policy.cast=always` ungates, `mode=auto` does not).
cast-status/cast-apps are mcp read-only. config:
`[cast] enabled/device/ip/media_assistant_id`.

## analysis

`analysis` returns one visualizer frame computed from the mixer tap:
stereo pre-eq (summed decks x master, before biquads) and post-eq
(actual output) rings, 16384 frames. response: `{ok, analysis: {seq,
sample_rate, bands, freq_min, freq_max, db_floor, pre_db[],
post_db[], scope_l[], scope_r[], wave_min[], wave_max[], rms_l,
rms_r, peak_l, peak_r}, playing, volume, muted, deck_gains[2],
active_deck, fading, crossfade_on, crossfade_secs, eq_on, eq_mode,
title}`.

spectrum is a 4096-point hann fft folded to log bands 20hz-20khz
(peak per band, sine-referenced db, floor -90; bands default 128,
clamp 16-256). scope is trigger-stabilized stereo post-eq
(scope_points default 512). waveform is mono post-eq min/max over
the ring (~341ms, 256 columns). the eq window background draws
post_db only -- actual output, responsive to node drags. poll
~30fps; the verb early-returns like `status`, no status-file churn.
local protocol only: mcp-origin `analysis` is refused by the
dialogue gate; audio-derived data never leaves the machine.

## mcp dialogues, approvals, views

the full contract is [mcp-dialogues.md](mcp-dialogues.md). on the
daemon side, api-polled commands carry `origin` + `id` (the api
tags command-key posts `mcp`, user-token posts `remote`). only `mcp` gates: gated verbs resolve
through the approval policy (ask / veto:<secs>/ always per
daemon-assigned class, below). ask and veto become pending approval
entries (kind `approval`, title `mcp request: <cmd>`, plain-language
body, one `yes-no-other` field id `decision`, plus `approval_class`
/ `policy` / `paused` / `remaining_secs` in status) in the hub
approvals queue; yes / other+yes-and executes, no /other+no-instead
drops, ask expiry (default 180s) denies, veto lapse auto-approves
(`decision:"auto-approved"`, `answered_via:"veto-window"`).

always executes at once, audited. `__dialogue` from mcp parks an
arbitrary field form (kind `dialogue`, caps: title 200 / body 4000 /
fields 12 / options 24 / ids `[a-z0-9_-]{1,64}` unique; malformed =
refused, result decision `invalid`, never rendered half-broken).
`__view` from mcp stores/replaces/closes an agent-presented panel
(blocks text/progress/table/buttons/field; caps blocks 24 /rows 100
/ columns 8 / cell 200 / buttons 12; ttl default 3600 cap 86400) --
presentation only, never gates, never executes; buttons report via
`view-action`. read-only mcp verbs
(status/queue-list/playlist-list/system-playlists) execute at once;
shutdown/set-token/reload-config/dialogue verbs/unknown verbs from
mcp are refused. local protocol and remote-origin commands never
gate.

hub lifecycle: `__hub {action: update|reload, reason?}` from mcp
resolves through approval policy, default `veto:120` for both
(mode=auto alone never ungates it); on approval (yes or veto lapse)
the daemon queues `hub_actions[]` in status for the shell, which
executes (self-update / in-place reload) and reports local-only
`hub-action-done {id, ok, detail, phase?}`; only then the result
posts. unclaimed actions expire 600s as timeout. local
`hub-update`/`hub-reload` queue ungated. the contract is in
[mcp-dialogues.md](mcp-dialogues.md), under hub lifecycle.

config `[approval]`: `policy.<cmd-or-class>=
ask[:secs]|veto:<secs>|always` (classes hub.update /hub.reload /
hub.lifecycle / hub / player.transport /player.queue /
player.playlist / player.library /player.audio / player.playback /
player; exact > class > legacy > default; invalid fails closed to
ask; class is daemon-assigned, never agent-supplied),
`mode=ask|auto` (default ask; auto executes mcp playback
immediately, still audited), `auto_approve=pause,volume` (legacy csv
= always), `timeout_secs=180`, `dialogue_timeout_secs=300`; env
`LAPLAYA_APPROVAL_MODE` / `_AUTO_APPROVE` / `_TIMEOUT_SECS` /
`_DIALOGUE_TIMEOUT_SECS` / `_POLICY="name=value;..."` win. audit is
append-only jsonl at `cache_dir/laplaya-mcp-audit.jsonl` (events
requested /auto-approved / approved / denied / other / timeout
/answered / executed / hub-queued / hub-failed / view-presented /
view-updated /view-action / view-closed / view-expired /
view-refused; every line id/origin/kind/cmd/title/ts). answers post
async to the api `{oztoken, id, result}` ->
`/api/player/command/result`; failure logs, never blocks.

eqV2: `{"v":2,"on":true,"mode":"graphic","gain":0,
"graphic":{"count":10,"gains":[db,...]},
"parametric":{"filters":[{"type":"peaking","freq":1000,
"q":0.9,"gain":3}]}}` -- same shape as the web player. filter types:
peaking/lowshelf/highshelf/lowpass/highpass/bandpass/notch, freq
20-20000, q 0.1-18, gain +-18db, max 32 bands. additive `"off":true`
per filter = band bypass (absent = enabled). wpf eq window edits
parametric FL-style (curve, draggable nodes, wheel=q) or graphic
10-band.

## diagnostics

query errors remotely without describing them by hand:
`__diagnostics {log_lines?, audit_limit?, errors_only?}` from mcp
is read-only querying, so it needs no approval card. it is audited
requested+executed, result posts `{decision:"yes", executed:true,
kind:"diagnostics", answered_via:"auto", diagnostics:{...}}`. remote
origin refused (log tails are mcp/local only). local verb
`diagnostics` returns `{ok:true, diagnostics:{...}}` directly,
unaudited.

payload schema `casu-deck-diagnostics/v1`: `generated_at`,
`truncated`, `errors_only`; `daemon`
(pid/boot_id/boot_reason/started_at/uptime_secs/phase/health/auth_state/has_token
bool/api_host
host-only/library_tracks/library_loading/audio_error/api_error/playback_state/queue_total/queue_index/buffering/pending_dialogues
{count,items[{id,kind,cmd,title,expires_at}]} +
pending_dialogues_count/hub_actions {pending,items} +
hub_actions_pending); `shell`
(present/stale/age_secs/version/build/pid/started_at/updated_at/hotkeys_registered/hotkeys_total/hotkey_failures[])
from `cache_dir/casu-deck-shell.json`, which wpf writes atomically
on startup, hotkey rebind, and ~60s (throttled status poll) with
`{version,build,pid,started_at,updated_at,
hotkeys_registered,hotkeys_total,hotkey_failures[],
wpf_log_path,update_log_path}` -- missing file = `present:false`, updated_at older than 180s = `stale:true`,
never an error, log paths consumed but never echoed; `approval`
(mode_effective/auto_approve[]/policy{configured, effective per key
command,timeout_secs,default_veto}/audit_tail, audit_limit default
30 cap 100); `boots` last 5 from `laplaya-daemon-boots.jsonl`;
`logs` {daemon,wpf, daemon_stderr,update} tails (log_lines default
60 cap 200 each, last ~256KB window per file, missing = [] + a
`log_notes` entry; errors_only filters tails to error lines);
`recent_errors` [{source,line}] cap 50 extracted across the log
windows (error/fail/exception/401/timeout/refused/nre patterns).

redaction is mandatory before anything leaves:
token/passcode/bearer/authorization/api-key values, url query
strings, `C:\Users\<name>` -> `~`, and any occurrence of the
configured token. marshaled payload trims log lines progressively
(oldest first) to <=80KB, `truncated:true` when trimmed.

## status

daemon writes `laplaya-status.json` beside the exe (cache_dir) ~1/s:
title/artist/track_id/is_playing/position/duration/volume/muted/shuffle/repeat/queue_position/queue_total/queue[]
{id,title,artist,duration_ms?}/index/queue_name/message/message_at/updated_at
(queue duration_ms,: catalog milliseconds, present only when known
-- absent = unknown, clients render --:-- never 0:00; present 0 is a
real zero. queue-list rows carry the same field.

duration is part of the queue_version signature, so a runtime
learned late -- stream open, station advertisement -- bumps the
version and repaints the row), plus pending_dialogues[] (full
approval/dialogue schemas, oldest first), hub_actions[] (approved
lifecycle actions awaiting the shell), views[] (agent-presented
panels + updated_at/expires_at), audit_tail[] (last 20 mcp audit
entries), plus streaming fields buffering/buffered_secs/stream_kind
(http|cache|local|radio; buffering = playing but waiting on network,
position frozen) and audio_cache {enabled, tracks, pinned, bytes,
pinned_bytes, max_bytes, track_max_bytes, current:
""|cached|pinned|pin-pending}. playback is http streaming with
range-restart seek, nothing downloaded by default ([audio]
stream_cache=1 opts into a bounded background cache: LRU cap
stream_cache_max_mb default 2048, per-track cap
stream_cache_track_max_mb default 25, station radio never cached).

verbs cache-pin/cache-unpin (no args = current track, {track_id} =
library track) manage explicit pinned downloads -- never evicted,
offline-playable with stream_cache off; cache-status returns the
audio_cache block. station mode (the station announcer contract): status carries
`mode` (stream|direct) and `station` {phase, label, current, next,
pending_action, switch_id, error} from the daemon's ~1s
`GET /player/radio.json` poll (404/501 degrades to `/now`).

in stream mode title/artist/track_id/position mirror the station's
advertised current and flip only on the switch-complete
advertisement; next/prev/play-track/queue-play POST a queue intent
to `/player/radio/queue` instead of skipping locally (never a local
fallback, even on intent failure); play/pause/toggle/seek/stop and
queue loads refuse with a message; local decks stop and
heartbeat/play-count suppress (the station owns `/now`). origin
`station` commands execute locally (the server's switch-complete
instruction).

message is user-facing feedback (next at end of queue, queue loaded,
playlist saved) -- clients flash it on change. next/prev at the ends
never silently replay: they set message instead (repeat-one
excepted, and it says so). canonical status read is the protocol
`status` verb (same map as the file, socket only reaches the daemon
holding the control port); the file is a fallback at the single
canonical cache_dir path.

status readers defend against stale writers: the shell polls the
socket first; legacy foreign snapshots (no boot_id/status_seq)
are ignored once a go boot is seen; empty-after-track/queue must
be explicit state (empty/stopped) sustained 5 snapshots over 4s;
and the daemon writes laplaya-daemon.lock (pid/boot/exe).

auth_state (none|unknown|ok|expired) rides status: on 401 the daemon
backs command poll off to 5m for that token and stops heartbeating
until set-token; wpf prompts re-login in options. status transitions
(state/title/queue/auth) log one line each. anti-flicker contract:
status_seq increments every write, queue_version increments only
when queue contents (name+ids, not index) change, and boot_id names
the daemon process epoch -- seq/version reset on daemon restart, so
clients must not compare counters across boot_ids (a stale candidate
file from the previous boot otherwise shadows the live one
indefinitely).

clients must gate polls on seq/version (stale candidate files,
transient empty), never rebuild lists on unchanged signature, and
let optimistic local toggles (volume/shuffle/repeat/mute/play) win
over pre-click poll state until the daemon catches up. wpf
implements this in StatusGate/QueueGate/VolumeGate/
LocalOverrideGate (Laplaya.Core).

## daemon lifecycle + logs

every boot/exit leaves evidence, because "why did the daemon restart
so many times" had no answer: spawners name themselves
(`LAPLAYA_BOOT_REASON` / `LAPLAYA_SPAWNED_BY` env -- wpf-autolaunch,
wpf-restart, wpf-manual-start, wpf-command-retry, tui, manual), the
daemon logs `boot:`/`exit:` lines with boot_id, pid, reason and
uptime, appends one json event per
boot/exit/duplicate-spawn/previous-unclean to
`laplaya-daemon-boots.jsonl` (cache_dir), and keeps the latest boot
in `laplaya-daemon-boot.json` (last_seen heartbeat ~10s). an open
boot record at next start = previous daemon died uncleanly
(crash/kill/power) and is logged as a warning with its last-seen
bound.

panics (main loop + guarded goroutines) log a stack and mark
`exit_reason=panic:<where>`, code 2. a spawn that finds the control
port bound is a duplicate: it logs `duplicate-spawn`, exits 1, and
never overwrites the live daemon's boot record. status carries
pid/boot_reason/started_at/uptime_secs alongside boot_id.

wpf side: daemon stdout/stderr captured to
`laplaya-daemon-stderr.log`, exit watcher logs
code/uptime/expected-vs-unexpected, respawn backoff is exponential
(15s..300s) on crash loops, no duplicate spawn while the spawned
process is alive-but-unanswering, and only a truly unreachable
daemon earns a command-retry respawn. visible logs window
(ctrl+alt+win+g, tray/bar menu, options > view logs) merges daemon +
wpf + stderr + boot markers into one live tail with search/level
filter/copy/open-folder.

## driver cli

`casu-daemon.exe command <verb> [json]`, `play <id>`, `queue <id>`,
`now`, `search <q>`, `auth`, `reset-auth`, `auth-status`,
`config-path`, `status`, `stop-daemon`, `health`, `daemon-check`,
`eq '<json>'`, `crossfade '<json>'`. output is json on stdout;
exit 2 means unauthorized. no args runs the daemon headless, and
`tui` opens the terminal client.

## server api

daemon registers as the desktop session against `api_base_url`
(default https://api.casuconsulto.click/player): polls commands
target=desktop, heartbeats now, counts plays at 30s. config:
laplaya-remote.ini / env, nothing hardcoded beyond defaults;
self-hosters set api_base_url + auth once.
