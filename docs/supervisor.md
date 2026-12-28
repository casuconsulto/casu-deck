# supervisor

`casu-supervisor.exe` is a small go binary
(`go/cmd/supervisor`, logic in `go/internal/supervisor`)
that owns shell and daemon lifecycle and presents the
tray icon. It is slice 1 of the supervisor spec:
lifecycle and tray core only. No dependency leases, no
tray contributions from modules, no endpoint allocation,
no stdout/stderr capture — capture is death facts only
(who died, exit code, uptime, expected or not, appended
to `casu-supervisor-deaths.jsonl` in the cache dir).

It ships in the shell component and is **off by
default**. Nothing changes until it is enabled and
started:

```ini
[hub]
supervisor_enabled=true
```

or `LAPLAYA_SUPERVISOR_ENABLED=true` in its environment.
With the flag off the binary refuses to run.

## what it does when running

- spawns the shell through `casu-deck.exe` with
  `CASU_SUPERVISOR=1` set, so the shell suppresses its
  own tray icon and leaves daemon autolaunch to the
  supervisor. There is never more than one tray icon.
- spawns the daemon (`casu-daemon.exe daemon`) with
  `LAPLAYA_SHELL_WATCHDOG=false`: the shell watchdog
  logic (stale heartbeat, pid identity before any kill,
  crash-loop cap of 3 relaunches per 10 minutes) moved
  from the daemon into the supervisor, it does not run
  in both places.
- reconciles desired state against actual state every
  2 seconds. Desired state is a file,
  `casu-supervisor-desired.json` in the cache dir;
  actual state comes from child handles, the shell
  heartbeat (`casu-deck-shell.json`), the daemon
  control-port probe, and a process scan.
- tray menu: a status line (degraded state is named
  there, including crash-loop caps), start/stop toggles
  for shell and daemon (the label follows state),
  restart shell, restart daemon, and quit. Left-click
  toggles the bar. Restart daemon kill-escalates a
  wedged daemon or holder (including `.old-<build>`
  rename-asides) and works while the shell is dead,
  because the tray lives in the supervisor.
- quit stops the shell and the daemon, persists
  desired state as stopped, and the supervisor exits.
  Starting the supervisor again shows the tray with
  start toggles; it does not resurrect anything.

## quit versus handoff

The shell writes an `exit_reason` into its heartbeat
file when it exits: `quit` (tray/menu quit, shell only),
`kill` (ctrl+alt+win+x, daemon too), or `handoff`
(update/restart, a successor shell is expected).

- `quit`/`kill`: the supervisor persists desired state
  as stopped. A deliberate quit is never resurrected.
  Tray start resurrects explicitly.
- `handoff`: desired state stays running. The successor
  shell is adopted when its heartbeat appears. If the
  successor never heartbeats within the stale window,
  or heartbeats and then dies, the supervisor
  relaunches the shell.
- a shell killed outright (`kill -9`, crash, hang) has
  a stale heartbeat with no exit marker: relaunched,
  subject to the crash-loop cap. At the cap the tray
  status names the degraded state and the supervisor
  stands down until a manual tray restart.

## adoption and supervisor restart

A starting supervisor adopts what is already running: a
shell with a fresh heartbeat and matching exe identity,
a daemon answering its probe. It clean-restarts only
what desired state says should not be running, or what
is wedged past its grace (a daemon it spawned itself;
an adopted wedged daemon is named degraded in the tray
and only killed on tray restart, since player state may
live in it). One caveat: a daemon adopted from before
the supervisor existed still has its own shell watchdog
enabled; tray restart daemon replaces it with a
supervisor-spawned daemon that has it disabled.

Single instance is enforced with a named mutex; a
second supervisor exits immediately.

## cli

```
casu-supervisor.exe            run (needs the flag)
casu-supervisor.exe status     desired state + shell heartbeat, json
casu-supervisor.exe start shell|daemon
casu-supervisor.exe stop shell|daemon
casu-supervisor.exe quit
```

`start`/`stop`/`quit` write desired state; a running
supervisor reconciles within one tick.

Logs: `casu-supervisor.log` in the cache dir.

## rollback

Set `supervisor_enabled=false` (or remove it), quit the
supervisor from its tray, and launch `casu-deck.exe` as
before. The shell tray and daemon watchdog return with
the next shell/daemon start. Desired-state and
death-fact files in the cache dir are inert without the
supervisor running.
