# casu-deck shell (c# wpf)

this is the anchored bar and the module host. the daemon, `casu-daemon.exe`, is written in go and stays headless, and the shell is its client. the shell is the part you see. the daemon is the part that remembers.

most surfaces, including the palette, irc, options, toasts, and the pet, are modules in `../modules/`, and each one has its own readme. this file covers the shell itself. install and updates are covered in the [root readme](../README.md).

## how the shell talks to the daemon

the shell drives the daemon over the local protocol, which is json lines over tcp at `127.0.0.1:<control_port>`. the port defaults to 47831, and you can change it with `[config] control_port` in the ini or the `LAPLAYA_CONTROL_PORT` environment variable.

the playback verbs are play, pause, toggle, stop, next, prev, seek, volume, mute, shuffle, repeat, play-track, queue, eq, and crossfade. there are also verbs for shutdown, set-token, and reload-config.

for status, the shell polls `laplaya-status.json` about once a second. that file lives in the cache directory or beside the daemon, and the poll interval is `[ui] ui_poll_ms`.

for the library, the shell reads `data-cache.json` beside the exe or in the cache directory. if that file is not there, it fetches `GET {player_base}/data.json` instead. search filters the library locally.

## config and auth

the shell and the daemon share `laplaya-remote.ini`, which sits beside the exe. the shell reads `[config]` for `api_base_url`, `player_base_url`, `control_port`, `cache_dir`, and `daemon_path`. it reads the token from `[auth]`, the bar's appearance from `[ui]` (`anchor`, `accent`, `always_on_top`, `fade`, and `idle_opacity`), the eq and crossfade settings from `[audio]` (`eq_json`, `crossfade_on`, and `crossfade_secs`), keybind overrides from `[keys]`, and `autolaunch` from `[player]`. environment variables win over the ini, the same as they do for the daemon.

to authenticate, the shell posts the passcode to `POST {api}/auth` as `{"passcode":...}`. it writes the token it gets back into the ini under `[auth]`, and it pushes the token to the live daemon with the set-token verb. resetting auth clears the ini entry and sends set-token with an empty value. the api defaults to `https://api.casuconsulto.click/player`.

## daemon lifecycle

on launch, the shell checks whether the local protocol answers. if it does not, the shell spawns `casu-daemon.exe daemon` hidden. it looks for the daemon beside its own exe, in the parent directory, or at `[config] daemon_path`.

stopping the daemon is a sequence of fallbacks. the shell first sends the shutdown verb, then tries the driver's stop-daemon verb, and then kills the process. the driver verbs the shell uses are status, reset-auth, config-path, auth-status, health, and stop-daemon. these are best-effort, so an older daemon degrades gracefully instead of breaking the shell.

everything io-shaped in the shell is async and runs off the ui thread. the bar never waits on a file. that includes the protocol, the status file, the ini, the library, auth, and process spawning.

## layout

| path | what is there |
|---|---|
| `LaplayaWpf.csproj` | the shell project, targeting net8.0-windows with wpf and winforms. it publishes as a single framework-dependent file named `casu-deck-shell.exe`. `casu-deck.exe` is the go bootstrapper, which finds the .NET 8 desktop runtime or installs it locally. |
| `App.xaml(.cs)` | the application entry point, which enforces a single instance with a mutex and a named pipe. a second launch forwards its flag, one of `--search`, `--cheatsheet`, `--options`, `--eq`, or `--toggle`, to the running instance. |
| `MainWindow.xaml(.cs)` | the bar itself, with transport controls, now-playing, seek, shuffle and repeat, volume, and the find, eq, and options entry points. it also handles alt-drag snapping, fading, and the context menu. |
| `Hub/` | the shell's own windows, for audit, the cheat sheet, dialogue and view, and logs. |
| `Player/` | the eq, pond, and visualizer windows. |
| `Services/` | the shared services for the protocol, the daemon, auth, and the ini. `Services/Hub/` holds the appbar, tray, and update code, and `Services/Player/` holds the library code. |
| `CasuDeck.Contracts/` | the module contract that modules compile against. |
| `Laplaya.Core/` | pure logic on net8.0, with no Windows dependencies. `Hub/` holds the command registry and the hub commands, `Player/` holds the player commands and the eq and queue logic, and the shared protocol, keybinds, and models live at the root. the ownership map is [../docs/ownership.md](../docs/ownership.md). |
| `tests/` | xunit tests for Laplaya.Core. |
| `Themes/Theme.xaml` | the theme, which is dark with halftone dots, neon `#7cfc9a`, and a mono font. |

## build / publish / test (Windows)

```powershell
dotnet test tests\Laplaya.Core.Tests\Laplaya.Core.Tests.csproj
dotnet publish LaplayaWpf.csproj -c Release
# -> bin\Release\net8.0-windows\win-x64\publish\casu-deck-shell.exe
```

the shell is framework-dependent, so launch it through `casu-deck.exe`, the go bootstrapper in `../go/cmd/bootstrapper`. the bootstrapper finds the .NET 8 desktop runtime or installs it locally. the shell logs to `casu-deck.log` beside the exe.

## bar behavior

- the bar is anchored bottom-right by default. alt-drag snaps it to one of the 8 anchors, which are the corners and the edge-centers of the primary monitor's work area, and a dashed ghost previews where it will land. a plain drag does nothing.
- when the bar is not hovered, it fades to `[ui] idle_opacity`, which defaults to 205/255. setting `fade=0` disables fading. always-on-top is on by default.
- closing or hiding the bar sends it to the tray. quitting the ui only is an explicit action in the tray or the menu. ctrl+alt+win+x kills both the shell and the daemon, with no confirmation.
- clicking the progress bar seeks. the volume slider is debounced.
- if there is no token on launch, options opens on the auth section. this is non-blocking, and the bar stays usable.

## hotkeys (defaults)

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

in search, enter plays the selected track, shift+enter queues it next, and ctrl+enter queues it last. up and down move the selection, and esc closes the window.

you can override binds in the ini with `[keys] <slug>=<spec>`. the slugs are next, previous, toggle, stop, shuffle, repeat, mute, bar, daemon, keybinds, queue, and options, along with the `sem-*` slugs, including sem-search and sem-kill. a spec can be in human format, like `ctrl+win+kp6`, or in the legacy format, like `^#Numpad6`.

double-tap binds are a general bind type, written `double-<key>` or `ctrl+double-<key>`. a passive keyboard hook observes them, and the keys are never suppressed. the double-tap window is `[keys] double_tap_ms`, which defaults to 350.

binds are editable in options and re-register live when they change. the cheat sheet renders from the same table that registers the hotkeys, so the two cannot drift apart.

## known limits

- ctrl+win+enter is Windows narrator, and `RegisterHotKey` cannot tell numpad-enter from main enter, because both are VK_RETURN. there is therefore no kpenter search bind. saved ctrl+win+kpenter and ctrl+win+enter binds are stripped from the ini on load and rejected in options, and search is ctrl+alt+win+f only.
- anchoring uses the primary monitor's work area.
