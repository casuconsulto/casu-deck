# supervisor

`casu-supervisor.exe` is a small go binary
(`go/cmd/supervisor`, logic in `go/internal/supervisor`)
that owns shell and daemon lifecycle and presents the
tray icon. lifecycle and tray core only: no dependency
leases, no tray contributions from modules, no endpoint
allocation, no stdout/stderr capture — capture is death
facts only (who died, exit code, uptime, expected or
not, appended to `casu-supervisor-deaths.jsonl` in the
cache dir).

it ships in the shell component and is **off by
default**. with the flag off nothing changes: the shell
keeps its tray, the daemon keeps its shell watchdog,
and the supervisor binary refuses to run.

## turning it on

```ini
[hub]
supervisor_enabled=true
```

or `LAPLAYA_SUPERVISOR_ENABLED=true` in its environment.
enabling executes the cutover; nobody starts the
supervisor by hand:

- `hub_config_set` (or the options toggle): the daemon
  restarts once (restart tier) and comes back with its
  shell watchdog already off — `supervisor_enabled`
  dominates `shell_watchdog` in daemon config. the
  shell then launches `casu-supervisor.exe`, which
  adopts the running shell and daemon (adoption below).
- next `casu-deck.exe` launch: the bootstrapper
  delegates to `casu-supervisor launch`, which starts
  the supervisor if needed and queues the launch intent
  (bare launch = show, `--search` and friends forward
  to the running shell). handoff successors
  (`--shell-handoff`, `--restart-after`, the staged
  update relaunch) launch the shell directly,
  supervised, because the supervisor is expecting that
  heartbeat. `--apply-update` always launches plain.

end state either way: supervisor running, owning
shell+daemon spawn/restart, exactly one tray icon,
daemon shell-watchdog off. flipping from a running
shell (`hub_config_set`/options) is an explicit start:
it writes desired running before launching the
supervisor, so a desired=stopped left over from an
earlier supervised quit does not stop the deck being
adopted. hand-editing the ini while the deck runs
does not do that write; flip through config-set or
options, or launch from a stopped deck.

## what it does when running

- spawns the shell through `casu-deck.exe` with
  `CASU_SUPERVISOR=1` set, so the shell suppresses its
  own tray icon and leaves daemon autolaunch to the
  supervisor.
- spawns the daemon (`casu-daemon.exe daemon`) with
  `LAPLAYA_SHELL_WATCHDOG=false`: the shell watchdog
  logic (stale heartbeat, pid identity before any kill,
  crash-loop cap of 3 relaunches per 10 minutes) lives
  in the supervisor, it does not run in both places.
- reconciles desired state against actual state every
  2 seconds. desired state is a file,
  `casu-supervisor-desired.json` in the cache dir;
  actual state comes from child handles, the shell
  heartbeat (`casu-deck-shell.json`), the daemon
  control-port probe, and a process scan. queued
  intents (`casu-supervisor-intent-<kind>.json`,
  from the launch/intent verbs) deliver on the same tick.
- tray menu: a status line (degraded state is named
  there, including crash-loop caps), start/stop toggles
  for shell and daemon (the label follows state),
  restart shell, restart daemon, and quit. left-click
  toggles the bar. restart daemon kill-escalates a
  wedged daemon or holder (including `.old-<build>`
  rename-asides) and works while the shell is dead,
  because the tray lives in the supervisor.
- quit stops the shell and the daemon, persists
  desired state as stopped, and the supervisor exits.

## quit versus handoff

the shell writes an `exit_reason` into its heartbeat
file when it exits: `quit` (tray/menu quit, shell only),
`kill` (ctrl+alt+win+x, daemon too), or `handoff`
(update/restart, a successor shell is expected).

- `quit`/`kill`: the supervisor persists desired state
  as stopped. a deliberate quit is never resurrected.
  tray start resurrects explicitly.
- `handoff`: desired state stays running. the successor
  shell is adopted when its heartbeat appears. if the
  successor never heartbeats within the stale window,
  or heartbeats and then dies, the supervisor
  relaunches the shell.
- a shell killed outright (`kill -9`, crash, hang) has
  a stale heartbeat with no exit marker: relaunched,
  subject to the crash-loop cap. at the cap the tray
  status names the degraded state and the supervisor
  stands down until a manual tray restart.

launching `casu-deck.exe` does not resurrect a quit
deck. a manual launch and the login run key are
indistinguishable at the bootstrapper, so neither
overrides desired=stopped: the launch starts the
supervisor (tray appears, start toggles showing) and
its intent drops. resurrecting is the tray start
toggle or `casu-supervisor start shell`.

## adoption and supervisor restart

a starting supervisor adopts what is already running,
but never as-is when the adopted process still owns a
piece of lifecycle:

- shell: the heartbeat carries `supervised`. an
  unsupervised shell still has its own tray and
  autolaunches the daemon, so the supervisor asks it
  to hand the tray over in-process (`adopt-supervised`
  intent: tray disposed, heartbeat `supervised=true`,
  no restart, state kept). a shell that never answers
  (pre-cutover build) is restarted supervised after a
  20s grace. adoption restarts are budgeted (3 per
  10 minutes); past that the tray names the degraded
  state instead of looping, and tray restart shell
  retries.
- daemon: its status payload reports
  `shell_watchdog_enabled`. watchdog on, or unreported
  by a pre-cutover daemon, earns one graceful restart
  into a supervisor-spawned daemon with the watchdog
  off, same budget and degraded naming. watchdog off
  adopts as-is — which is the `hub_config_set` flip
  path, so that flip restarts the daemon exactly once.
- desired=stopped adopts nothing back to life: a shell
  or daemon running against desired stopped is stopped,
  never adoption-restarted.

a supervisor restart (crash, manual relaunch) adopts a
supervised shell and a watchdog-off daemon as-is, no
restarts. single instance is enforced with a named
mutex; a second supervisor exits immediately.

## cli

```
casu-supervisor.exe            run (needs the flag)
casu-supervisor.exe launch <deck args>
casu-supervisor.exe intent restart-daemon|restart-shell
casu-supervisor.exe intent shell-intent <name>
casu-supervisor.exe status     desired state + shell heartbeat, json
casu-supervisor.exe start shell|daemon
casu-supervisor.exe stop shell|daemon
casu-supervisor.exe quit
```

`launch` is the bootstrapper delegation point: exit 0
delegated (supervisor running, intent queued), exit 3
launch the shell plain, exit 4 launch it supervised.
`start`/`stop`/`quit` write desired state, `intent`
queues one intent; a running supervisor reconciles
within one tick. intents never resurrect a stopped
component and expire after 90s.

logs: `casu-supervisor.log` in the cache dir.

## rollback

set `supervisor_enabled=false` (or remove it), quit
the supervisor from its tray, and launch
`casu-deck.exe` as before. disabling under a running
supervisor does not strand lifecycle mid-flight: it
keeps owning shell+daemon+tray until the quit, and
the tray status line says so. after the quit, the
shell tray and daemon watchdog return with the next
launch. desired-state, intent, and death-fact files
in the cache dir are inert without the supervisor
running.
