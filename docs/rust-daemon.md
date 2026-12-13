# laplaya rust daemon -- spec

dec 13, 2026. oz: "can we just start on writing the rust
version? i don't like this ps1 business." powershell form stays
as interim until the exe proves itself on his machine.

## shape

one binary, subcommands (rust/ in this repo):

- `laplaya daemon` -- the desktop session. config ini/env same
  keys as ps1 form (existing laplaya-remote.ini works). token
  auth, session register class=desktop, poll api commands
  target=desktop, heartbeat now, play count at 30s listened,
  queue/shuffle/repeat/seek/volume/mute, status file, log.
- `laplaya ui` -- egui bar (feature `ui`): anchored, search,
  cheat sheet, global hotkeys. spawns daemon if status stale.
- `laplaya tui` -- terminal client; protocol test.
- driver verbs auth/now/command/play/queue/search/daemon-check,
  json stdout.

audio: symphonia decode (mp3/aac/wav/flac) + rodio/cpal output.
track downloads to cache file before decode -- streaming http
seek is unreliable, files are a few mb, seek must just work.

local control: json lines {cmd,args} over 127.0.0.1:47831
(config control_port). ps1 form used a named pipe; tcp localhost
is the cross-platform equivalent and the protocol is identical.
mpd-protocol shim is a future compatibility layer (bespoke
protocol audit, oz dec 13), additive.

library: /data.json cached 24h, search filters locally -- that
sync is the Invoke-WebRequest oz saw. an api search service
would remove the sync; future option, not now.

## config

env wins, then ini [config], then default. api_base_url / player_base_url,
session_id/label/class, cache_dir, poll_ms, heartbeat_ms,
cache_hours, control_port; [auth] token; [ui] anchor.
self-host: set api_base_url (or player_base_url, api derived
as <web>/api/player), run `laplaya auth`, done.
passcode never saved, never in argv.

## build

    cargo build --release            # daemon+driver+tui
    cargo build --release --features ui

windows exe: build on windows, or cross-compile
x86_64-pc-windows-gnu with mingw linker. linux daemon falls
out of the same source.

## interim ps1 fixes (same day)

profile/ folder = leftover edge profile from the old embedded
window form in the same directory; current daemon form creates
no browser profile. safe to delete.
double run-prompt = mark-of-the-web on downloaded ps1s, and in
a hidden console the prompt is invisible so nothing happens.
run-laplaya.bat now Unblock-File's the scripts first; ui traps
errors into a dialog + log path; already-running mutex says so
instead of exiting silently.

## crossfade + eq (oz dec 13 ~16:02 cst)

two decode decks, equal-power cos/sin ramp, configurable
duration 0-12s (default 4, default off), triggers: natural
end (pre-start when remaining <= fade, repeat-one exempt),
next/prev, play-track. eq: biquad chain as a rodio Source
wrapper, graphic customizable bands log-spaced (web math) +
parametric arbitrary filters (type/freq/q/gain), config =
player eqV2 json in ini [audio] eq_json, live via
`laplaya eq '<json>'` / `laplaya crossfade '{"on":true}'`,
ui panel graphic-10 sliders + toggles. defaults off = bypass.
