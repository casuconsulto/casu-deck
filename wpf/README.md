# casu-deck — desktop hub shell (la.playa module) (C# WPF)

sleek anchored bar for the la.playa daemon. the daemon
(`laplaya.exe`, go) stays headless; this is a pure client:

- **local protocol**: json-lines tcp `127.0.0.1:<control_port>`
  (default 47831, ini `[config] control_port` /
  `LAPLAYA_CONTROL_PORT`). verbs: play/pause/toggle/stop/next/
  prev/seek/volume/mute/shuffle/repeat/play-track/queue/eq/
  crossfade, plus shutdown/set-token/reload-config.
- **status**: polls `laplaya-status.json` (cache_dir / beside
  daemon) ~1/s (`[ui] ui_poll_ms`).
- **library**: `data-cache.json` beside exe/cache_dir, else
  `GET {player_base}/data.json`; search filters locally.
- **config**: shared `laplaya-remote.ini` beside the exe
  (`[config] api_base_url player_base_url control_port cache_dir
  daemon_path`, `[auth] token`, `[ui] anchor accent
  always_on_top fade idle_opacity`, `[audio] eq_json
  crossfade_on crossfade_secs`, `[keys]` overrides,
  `[player] autolaunch`). env wins over ini, same as the daemon.
- **auth**: `POST {api}/auth {"passcode":...}` → token written
  to ini `[auth]` and pushed to the live daemon via `set-token`.
  reset clears ini + `set-token` empty. api default
  `https://api.casuconsulto.click/player`.
- **daemon lifecycle**: on launch, if the protocol is
  unreachable, spawns `laplaya.exe daemon` hidden (beside this
  exe, parent dir, or `[config] daemon_path`). stop uses the
  `shutdown` verb, then driver `stop-daemon`, then kill.
  driver verbs used: status/reset-auth/config-path/auth-status/
  health/stop-daemon (best-effort; older daemons degrade).

everything io-shaped is async off the ui thread — protocol,
status file, ini, library, auth, process spawn. the previous go
gui froze; this one is built so it can't.

## layout

```
LaplayaWpf.csproj     net8.0-windows wpf+winforms, single-file
                      framework-dependent publish, exe
                      casu-deck-shell.exe (casu-deck.exe is
                      the go bootstrapper: finds/installs
                      the .net 8 desktop runtime locally)
App.xaml(.cs)         single-instance (mutex + named pipe);
                      second launch forwards --search /
                      --cheatsheet / --options / --eq / --toggle
MainWindow.xaml(.cs)  the bar: transport, now-playing, seek,
                      shuffle/repeat, volume, find/eq/options,
                      alt-drag snap, fade, context menu
Hub/                  casu-deck shell windows: command palette
                      (ctrl+alt+win+/ or ctrl+alt+win+c),
                      audit, cheat sheet,
                      dialogue/view, logs, options
Player/               la.playa module windows: search, eq,
                      library, pond
Services/             shared: protocol, daemon, auth, ini;
                      Hub/ (appbar, hotkeys, tray, update),
                      Player/ (library)
Laplaya.Core/         pure logic, net8.0, no windows deps.
                      Hub/ command registry + hub commands,
                      Player/ player commands + eq/queue logic,
                      shared protocol/keybinds/models at root.
                      ownership map: ../docs/ownership.md
tests/                xunit tests for Laplaya.Core
Themes/Theme.xaml     dark + halftone dots + neon #7cfc9a, mono
```

## build / publish / test (windows)

```powershell
dotnet test tests\Laplaya.Core.Tests\Laplaya.Core.Tests.csproj
dotnet publish LaplayaWpf.csproj -c Release
# -> bin\Release\net8.0-windows\win-x64\publish\casu-deck.exe
```

drop `casu-deck.exe` beside `laplaya.exe` +
`laplaya-remote.ini` and run it. log: `casu-deck.log` beside
the exe. ci: `dotnet test` works on a windows runner (core has
no wpf deps, so linux runners work too).

## bar behavior

- anchored bottom-right by default; **alt-drag** snaps to the 8
  anchors (corners + edge-centers, primary monitor work area)
  with a dashed ghost preview. plain drag does nothing.
- fades to `[ui] idle_opacity` (default 205/255) when not
  hovered (`fade=0` disables). always-on-top default on.
- close/hide goes to tray; quit (ui only) is explicit
  (tray/menu); ctrl+alt+win+x kills wpf + daemon, no confirm.
- click the progress bar to seek. volume slider debounced.
- no token on launch → options opens on the auth section
  (non-blocking; the bar stays usable).

## hotkeys (defaults = ahk/laplaya-keys.ahk + old ahk bar)

| keys | action |
|---|---|
| ctrl+win+kp6 / kp4 / kp5 / kp0 | next / prev / play-pause / stop |
| ctrl+win+kp* / kp+ | shuffle / repeat |
| ctrl+alt+kp. | mute |
| ctrl+alt+win+f | search |
| ctrl+alt+win+x | kill player (wpf + daemon, no confirm) |
| ctrl+win+kp/ | show / hide bar |
| ctrl+win+kp- | daemon status |
| ctrl+alt+/ | keybinds cheat sheet |
| ctrl+alt+win+/ / ctrl+alt+win+c | command palette / router |
| double-alt | prompt (freeform dispatch; double-tap alt) |
| ctrl+win+kp8 | queue / playlists |
| ctrl+win+kp9 | settings / options |
| ctrl+alt+win+space / left / right | play-pause / prev / next |
| ctrl+alt+win+up / down | volume ±0.05 |
| ctrl+alt+win+m / f / h / p | mute / search / bar / daemon status |
| ctrl+alt+win+q / l / o / r / x | queue+playlists / library / options / pond / kill player |

in search: enter plays, shift+enter queues next, ctrl+enter
queues last, up/down picks, esc closes.

overrides: ini `[keys] <slug>=<spec>` (slugs next, previous,
toggle, stop, shuffle, repeat, mute, bar, daemon,
keybinds, queue, options, sem-* incl. sem-search/sem-kill), human
format (`ctrl+win+kp6`) or legacy ahk
format (`^#Numpad6`). double-tap binds are a general
type: `double-<key>` or `ctrl+double-<key>`, observed
by a passive keyboard hook (keys never suppressed),
window `[keys] double_tap_ms` (default 350).
editable in options, re-registered live.
the cheat sheet renders from the same table that registers the
hotkeys, so it cannot drift.

known limits:

- ctrl+win+enter is windows narrator, and `RegisterHotKey`
  cannot tell numpad-enter from main enter (same VK_RETURN), so
  there is no kpenter search bind; saved ctrl+win+kpenter/enter
  binds are stripped from the ini on load and rejected in
  options. search is ctrl+alt+win+f only.
- don't run the ahk keybind script at the same time: transport
  would fire twice / registration would fail (failures are
  logged + shown in the bar).
- anchoring uses the primary monitor work area, like the old
  ahk bar.
