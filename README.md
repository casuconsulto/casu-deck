# casu-deck

casu-deck is a desktop hub for Windows. one install runs a small bar that is always on screen, a background daemon, and a set of modules that can be swapped while the deck is running. the modules cover media playback, irc, dictation, approvals, a desktop pet, an overlay for games, midi, logs, and everything else in the table below.

each module owns one thing. it ships on its own version and its own update channel, meaning its own feed of releases, so it can be updated on its own schedule. a module update swaps the new code in live, without restarting the deck. the music does not notice.

the bar, tray, keybinds, command palette, settings, themes, toasts, approvals, logs, and self-update are shared infrastructure that every module plugs into. a module declares its commands, its settings rows, its windows, its surfaces (bar segments, status chips, tray items), and any sidecar processes it needs. the bar is a host that allocates declared segments into zones, so a module's presence in it is data, not shell code. a sidecar is a helper program that runs alongside the module. the host registers everything the module declares, supervises its sidecars, and keeps it updated.

## how it fits together

the deck is three processes in one install directory. one launches, one draws, one remembers.

`casu-deck.exe` is the launcher, written in go (`go/cmd/bootstrapper`). the shell needs a .NET 8 desktop runtime, so the bootstrapper looks for one on the machine. if there is none, it installs one locally beside the exe, as described under install. it then starts the shell and exits with the shell's exit code. `laplaya-wpf.exe` also ships as a transition alias that forwards to the launcher. `casu-supervisor.exe` also ships, off by default: enabling it (`[hub] supervisor_enabled=true`, via `hub_config_set`, options, or the next `casu-deck.exe` launch) starts it, and it owns shell and daemon lifecycle and the tray icon instead — one tray, daemon shell-watchdog off (docs/supervisor.md).

`casu-deck-shell.exe` is the shell and the module host, written in c# wpf (`wpf/`). it draws the anchored bar, which sits flush against a screen edge or corner and moves when you alt-drag it. an optional appbar mode reserves screen space for the bar, the way the Windows taskbar does, so other windows do not slide underneath it. the shell also owns the system tray, hosts module windows, and handles self-update. it starts the daemon and supervises it.

modules load into the shell, and each generation of a module gets its own collectible load context. a generation is one loaded version of the module's code. because generations are isolated, an update can swap new code in place, and a generation that fails can roll back to the last one that worked. the contract for this is [docs/hot-swap.md](docs/hot-swap.md).

`casu-daemon.exe` is the daemon, the driver cli, and the terminal ui, all in one go binary (`go/`). its job is system-wide. it runs the approval gate and its audit log, and it is the log sink that la.logia reads from. it also serves the local control protocol that other programs use to drive the deck, which is json lines over tcp on 127.0.0.1, port 47831 by default. that protocol is documented in [docs/local-protocol.md](docs/local-protocol.md).

the daemon also holds la.playa's device session and audio engine. its watchdog relaunches the shell if the shell's heartbeat goes stale. when the daemon itself updates, the new generation takes over from the old one without dropping the session.

a module can declare sidecar processes in its manifest. the host verifies each sidecar by hash, starts it when the module loads, restarts it if it goes down while the module is running, and stops it when the module unloads.

a module can also live in its own repo and publish its own update channel. la.logos, the dictation module, does this, and it is listed in `deploy/external-modules.json`. external modules merge over the snapshot the same way in-repo modules do. the snapshot is the numbered release of the whole deck: the shell, the daemon, and the contracts between them.

## modules

| module | is |
|---|---|
| la.playa | the media player, with library, queue, and streaming playback, an eq, and visualizers. |
| [la.broker](modules/la.broker/README.md) | the capability broker between modules: modules declare what they provide, need, and want, and the broker matches them up without any module referencing another. this module is the window onto that matching. |
| [la.approvals](modules/la.approvals/README.md) | the approval queue, shown as cards with a history, with keybinds that act only on the visible item and passkey signing. |
| [la.cast](modules/la.cast/README.md) | sends YouTube, a song, a stream, or the queue to a Roku tv, acts as its remote, and falls back to dlna. |
| [la.irc](modules/la.irc/README.md) | an irc client attached to an always-on bouncer, which is a server-side connection that stays in your channels while the client is closed, and it can appear as a tenant of the overlay. |
| [la.keys](modules/la.keys/README.md) | the hotkey engine, handling chords, double-taps, and hold binds that suppress the key. |
| [la.lay](modules/la.lay/README.md) | a summonable overlay pane that hosts tenant surfaces over games. |
| [la.library](modules/la.library/README.md) | an artists and playlists browser over la.playa's catalog cache. |
| [la.logia](modules/la.logia/README.md) | the log viewer over the daemon's log sink, and error toasts land in it already filtered. |
| [la.logos](https://github.com/casuconsulto/la-logos) | dictation that transcribes hold-to-talk speech at the cursor, from an external repo on its own channel. |
| [la.midi](modules/la.midi/README.md) | a typing-keyboard midi controller that presents a virtual port to daws. |
| [la.options](modules/la.options/README.md) | the tabbed settings window, built from rows the modules declare, with global search. |
| [la.palette](modules/la.palette/README.md) | the command palette over the one composed registry of commands. |
| [la.pet](modules/la.pet/README.md) | a desktop glyph-cat with acts and a toy, which reacts to audio and has visualizer and keyboard forms. |
| [la.prompt](modules/la.prompt/README.md) | a freeform agent prompt on double-alt, with a manifest renderer. |
| [la.screenshots](modules/la.screenshots/README.md) | a screenshot watcher with a durable upload queue and indexed search. |
| [la.search](modules/la.search/README.md) | the track and playlist find window for la.playa. |
| [la.themes](modules/la.themes/README.md) | reskin themes covering color, texture, font, and radius, with a picker and material support. |
| [la.toasts](modules/la.toasts/README.md) | notifications, with kinds, lifetimes under a maximum cap, and a fullscreen gate. |
| [la.trackist](modules/la.trackist/README.md) | the trackist web app embedded as a slide-out. |
| [la.vault](modules/la.vault/README.md) | vault fill prompt notifications: metadata, consequence, and age only, with open/focus for the agent-owned input prompt. no values, tokens, or ciphertext in the deck. |

la.playa is built into the shell and the daemon rather than living in a `modules/` directory. its shell side is `wpf/Player`, and its daemon side is `go/internal/audio` and `go/internal/player`. its library and api live in the [player](https://github.com/casuconsulto/player) repo, which it shares with the web player of the same name.

every module readme covers what the module does, its commands and settings, and its dependencies. the architecture spec is [docs/hub.md](docs/hub.md), and the daemon spec is [docs/go-daemon.md](docs/go-daemon.md). earlier forms of the app are described in [docs/history.md](docs/history.md).

## install

1. download the `edge` release zip from this repo's GitHub releases. `edge` is the rolling build. unzip it anywhere. you can also build from the ci artifacts named `laplaya-go` and `casu-deck`.
2. double-click `casu-deck.exe`. if no .NET 8 desktop runtime is found, the bootstrapper downloads the official runtime zips from Microsoft, verifies them by sha512, and installs them in a `dotnet\` folder beside the exe. this needs no admin rights and happens one time. after that, the bootstrapper is just a launcher. the shell then starts the daemon and shows the bar.
3. the deck starts on Windows login by default. this is the `[hub] start_on_login` setting, which the shell reconciles into the hkcu run key on start. you can toggle it in options.
4. ctrl+alt+/ lists every keybind. ctrl+alt+win+/ opens the command palette.

the services behind individual modules ask for their own credentials on first use. la.playa asks for its api passcode in options, under connection/auth. **the passcode is never saved; the token is**, in the ini under `[auth]`, and it lasts about 30 days. la.irc asks for its bouncer login in its own window. other modules follow the same pattern.

`casu-daemon.exe` on its own is the headless daemon. `casu-daemon.exe tui` is the terminal client. `casu-daemon.exe reset-auth`, `config-path`, and `status` handle auth, config, and status, and `casu-daemon.exe help` lists all the driver verbs. `examples/client.py` is a minimal client for the local protocol.

## updates

after the first install, updating is one click. you can start it from options under updates, from the tray menu's check for updates, or by running `hub.update` in the palette.

updates are per-component. only the components whose hash changed are downloaded and swapped. a module update therefore pulls no shell download, and a shell-only change restarts only the shell, leaving the daemon and the music untouched.

module-only releases publish on per-module channels named `module-<id>`, and they do not bump the snapshot number. the snapshot number moves when the shell, the daemon, or the contracts change.

downloads come from GitHub first, with a mirror as fallback. they are resumable, and each one is verified by sha256 before anything swaps. while an update runs, the bar shows progress bars for each component and for the update overall. your ini file and token are preserved across updates, and a swap that fails rolls back. a deck that updates itself into a wall is just a wall.

the update feed is configuration. set `[hub] update_url` in the ini, or the `LAPLAYA_UPDATE_URL` environment variable. a present-but-empty `update_url=` disables updates entirely. a replicated setup should do exactly that, unless it publishes its own feed. the feed contract is [docs/module-feed.md](docs/module-feed.md).

## keybinds

the whole deck is keyboard-driven. these are the defaults, and all of them can be rebound in the palette by pressing right-arrow on a command row and capturing a new bind.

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

saved ctrl+win+kpenter and ctrl+win+enter binds in the ini are stripped on load, because that combination belongs to Windows narrator. Windows was here first, and it does not share.

la.playa's queue behavior is worth knowing. playing a single track makes a one-track queue, so pressing next at the end says so in the bar instead of silently replaying the track. to build a longer queue, use search, the library browser, the queue popup, system playlists, saved playlists, or a local .m3u file.

## config / self-hosting

nothing instance-specific is hardcoded outside the config layer's documented defaults, and a grep test over the go and wpf sources enforces this. the defaults point at the author's instance, so the deck works out of the box. point them at yours and it is yours. that is the whole trick. every value can be overridden in `laplaya-remote.ini`. copy `laplaya-remote.ini.example` to start, because it is the full inventory of live keys. environment variables win over the ini. a value that is invalid falls back to the default and is logged.

each external service belongs to one module, so a self-hosted setup only configures the modules it actually runs.

| ini key | env | default | what |
|---|---|---|---|
| [hub] update_url | LAPLAYA_UPDATE_URL | author's edge version.json | the self-update feed, and **an empty value disables updates** |
| [config] control_port | LAPLAYA_CONTROL_PORT | 47831 | the port for the local tcp control protocol |
| [config] daemon_path | — | beside shell | where casu-daemon.exe lives |
| [config] cache_dir | LAPLAYA_CACHE_DIR | beside exe | the directory for cache, status, and logs, and LAPLAYA_DIR relocates all of it |
| [config] api_base_url | LAPLAYA_API_BASE | https://api.casuconsulto.click/player | the base url of the la.playa api |
| [config] player_base_url | LAPLAYA_BASE | (derived) | the url of the la.playa web installation, with the api derived as `<web>/api/player` |
| [config] session_id/label/class | LAPLAYA_SESSION_* | desktop-daemon/desktop | the identity of la.playa's device session |
| [config] poll_ms / heartbeat_ms / cache_hours | LAPLAYA_POLL_MS etc. | 2000 / 5000 / 24 | how often the daemon polls, heartbeats, and refreshes its cache |
| [config] api_timeout_secs / stream_timeout_secs | LAPLAYA_API_TIMEOUT_SECS etc. | 15 / 10 | the daemon's http timeouts, in seconds |
| [bouncer] base_url | LAPLAYA_BOUNCER_BASE | https://api.casuconsulto.click/bownser | the la.irc bouncer api, which is the always-on irc connection the client attaches to |
| [bouncer] upload_token_url | LAPLAYA_BOUNCER_UPLOAD_TOKEN_URL | derived from base_url host | where upload tokens are minted |
| [bouncer] user | LAPLAYA_BOUNCER_USER | (empty) | your nick, used as a fallback for mentions, dms, and joins |
| [viz343] origin | LAPLAYA_VIZ343_ORIGIN | https://343.casuconsulto.click | the visualizer embed host, which is also on the webview allowlist |

behavior knobs live beside these keys, with one ini section per module or system part. `[approval]` holds the veto window, which is how long an approval waits for a veto before it goes through, and the phone-approval relay described in [docs/phone-approvals.md](docs/phone-approvals.md). there are also sections for `[hub]`, `[keys]` overrides, `[ui]` and `[bar]`, per-window pins in `[windows]`, eq, crossfade, and the stream cache in `[audio]`, and `[pet]`, `[lay]`, `[cast]`, and `[screenshots]`. the ini example lists the rest. la.options renders all of them, searchable, from the modules' own declarations.

on the server side, la.playa needs a player api that speaks these endpoints.

| endpoint | what it does |
|---|---|
| `POST /api/player/auth` | exchanges a passcode for a token |
| `GET/POST /api/player/command` | the targeted command queue, which the daemon polls with `sid`, `class`, and `label` to register its session |
| `POST /api/player/now` | receives the now-playing heartbeat |
| `POST /api/player/play` | counts plays |
| `/data.json` | serves the library, with audio urls |

`api_base_url` accepts several shapes. it can be an origin, `origin/api`, `origin/api/player`, or an api-host root such as `https://api.example/player`. if you only know the web installation url, set `player_base_url` instead. set both when the api and the web installation live on different hosts. in that case api calls go to `api_base_url`, while library sync from `/data.json` still comes from the web base.

la.irc additionally needs a bouncer api at `[bouncer] base_url`. its rest and websocket contract is in the bownser repo's API.md, and uploads need the upload-token relay. the visualizer needs an embed host at `[viz343] origin` serving `/embed.html`. without one, that one mode falls back to the browser and everything else still works.

## repo layout / tests

```
go/          daemon, bootstrapper, alias stub, supervisor (go/cmd/)
wpf/         shell + module host; CasuDeck.Contracts is the module contract
modules/     one dir per in-repo module, each with its own readme
deploy/      selective-ci selection, component versions, mirror sync
docs/        specs: hub, hot-swap, module-feed, local-protocol, per-module
examples/    local-protocol client
```

```
python3 -m unittest discover -s deploy -p 'test_*.py'
cd go && go test ./...                  # daemon + bootstrapper + supervisor
dotnet test wpf/tests/Laplaya.Core.Tests/Laplaya.Core.Tests.csproj
```

ci is selective per component, driven by `deploy/select_components.py`. a module-only change rebuilds and republishes just that module. a change to the contracts or the core rebuilds the shell and every module together. components that are not selected carry over, verified by hash.

wpf cannot fully run off Windows, so the first launch on the real machine is part of the proof. if something misbehaves, the daemon log, or la.logia, is the first place to look. it has usually already written down what happened.
