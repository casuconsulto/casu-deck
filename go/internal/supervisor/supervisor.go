// Package supervisor is the casu-deck supervisor:
// lifecycle core + rescue tray (spec
// casu-deck-supervisor, dec 27 2026) plus cutover
// self-start + adoption (dec 28 2026, cutover.go). The
// supervisor owns shell + daemon spawn/restart and the
// wedged-holder kill. The shell keeps its tray always
// (declared items, styling, icon); the supervisor tray
// is rescue-only -- visible while the shell is not
// running or does not report tray_present (pre-restore
// shell), hidden while the shell runs with its tray --
// and carries the core section (status, restart
// shell/daemon, dynamic start/stop toggles, quit), so
// shell death shrinks the menu, never deletes it.
// Capture is death facts only: who died, exit code,
// uptime, expected or not. No leases, no tray
// contributions, no endpoint allocation, no stream
// capture -- those are later slices.
//
// Dumb is the requirement: facts about processes, never
// meaning. Desired state lives on disk
// (cache_dir/casu-supervisor-desired.json); the reconcile
// loop is level-triggered, so missed events and supervisor
// restarts self-heal by re-deriving actual state (child
// handles, shell heartbeat, daemon probe, process scan).
//
// Choices where oz had not yet ruled (reversible, named in
// the spec amendment): new small binary
// (casu-supervisor.exe), native win32 tray, quit = stop
// shell + daemon + supervisor with desired=stopped
// persisted, desired-state writer = supervisor (tray/CLI)
// plus supervisor translation of shell exit reasons.
//
// Default off: [hub] supervisor_enabled gates the binary,
// and enabling it starts it (hub_config_set / options /
// bootstrapper launch delegation, cutover.go). When it
// runs it spawns the daemon with
// LAPLAYA_SHELL_WATCHDOG=false (the daemon watchdog logic
// moved here verbatim in shape: stale heartbeat + armed +
// pid identity + crash-loop cap 3/10min; daemon config
// also turns its watchdog off whenever the flag is on)
// and the shell supervised (CASU_SUPERVISOR=1 or adopted
// in-process: lifecycle + daemon autolaunch owned here,
// shell tray untouched, rescue icon hides once the shell
// reports tray_present).
package supervisor

import (
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"time"
)

const (
	DesiredFileName = "casu-supervisor-desired.json"
	DeathsFileName  = "casu-supervisor-deaths.jsonl"
	LogFileName     = "casu-supervisor.log"
	ShellStateName  = "casu-deck-shell.json"

	// watchdog constants moved verbatim from the daemon
	// shell watchdog (dec 16 2026): relaunch cap and
	// window. Stale secs come from config (75 default).
	MaxRestarts   = 3
	RestartWindow = 10 * time.Minute
	CheckEvery    = 2 * time.Second
	// handoff grace: successor shell gets this long to
	// write a fresh heartbeat before the supervisor
	// relaunches. Bounded by the stale window in use.
	DaemonProbeTimeout = 800 * time.Millisecond
	DaemonStopGrace    = 15 * time.Second
	ShellStopGrace     = 10 * time.Second
	// wedged daemon we spawned: probe down + process
	// alive continuously this long = kill-escalate +
	// respawn. An adopted wedged daemon is never
	// auto-killed (player state may live in it); tray
	// restart kill-escalates it explicitly.
	WedgedKillAfter = 30 * time.Second
)

// Desired is the on-disk desired state. Writers: the
// supervisor tray, the supervisor CLI verbs, and the
// supervisor itself translating a shell exit reason
// (quit/kill -> stopped; handoff -> stays running).
// UpdatedAt lets a stale shell heartbeat lose to a newer
// explicit desired write, and vice versa.
type Desired struct {
	Version    int    `json:"version"`
	Shell      string `json:"shell"`      // running | stopped
	Daemon     string `json:"daemon"`     // running | stopped
	Supervisor string `json:"supervisor"` // running | quit
	Reason     string `json:"reason,omitempty"`
	Writer     string `json:"writer,omitempty"`
	UpdatedAt  string `json:"updated_at,omitempty"`
}

func DefaultDesired() Desired {
	return Desired{Version: 1, Shell: "running",
		Daemon: "running", Supervisor: "running"}
}

func normState(s, def string) string {
	switch strings.ToLower(strings.TrimSpace(s)) {
	case "running", "stopped", "quit":
		return strings.ToLower(strings.TrimSpace(s))
	}
	return def
}

func (d *Desired) normalize() {
	d.Version = 1
	d.Shell = normState(d.Shell, "running")
	if d.Shell == "quit" {
		d.Shell = "stopped"
	}
	d.Daemon = normState(d.Daemon, "running")
	if d.Daemon == "quit" {
		d.Daemon = "stopped"
	}
	d.Supervisor = normState(d.Supervisor, "running")
	if d.Supervisor == "stopped" {
		d.Supervisor = "quit"
	}
}

func DesiredPath(cacheDir string) string {
	return filepath.Join(cacheDir, DesiredFileName)
}

// ReadDesired: absent/corrupt file = defaults (running),
// present=false so callers can tell first-ever from an
// explicit stopped.
func ReadDesired(cacheDir string) (Desired, bool) {
	b, err := os.ReadFile(DesiredPath(cacheDir))
	if err != nil {
		return DefaultDesired(), false
	}
	var d Desired
	if json.Unmarshal(b, &d) != nil {
		return DefaultDesired(), false
	}
	d.normalize()
	return d, true
}

// WriteDesired: atomic tmp+rename, stamped.
func WriteDesired(cacheDir string, d Desired,
	writer, reason string, now time.Time) error {
	d.normalize()
	d.Writer = writer
	d.Reason = reason
	// Nano: desired-vs-exit ordering must resolve
	// inside one second (launch flip right after a
	// quit heartbeat).
	d.UpdatedAt = now.UTC().Format(time.RFC3339Nano)
	b, err := json.MarshalIndent(d, "", "  ")
	if err != nil {
		return err
	}
	if err := os.MkdirAll(cacheDir, 0o755); err != nil {
		return err
	}
	tmp := DesiredPath(cacheDir) + ".tmp"
	if err := os.WriteFile(tmp, append(b, '\n'), 0o644); err != nil {
		return err
	}
	return os.Rename(tmp, DesiredPath(cacheDir))
}

// ShellHeartbeat is the subset of casu-deck-shell.json the
// supervisor reads. ExitReason distinguishes tray-quit
// from handoff explicitly (dec 27 2026): "quit" (tray/menu
// quit, ui only), "kill" (ctrl+alt+win+x, daemon too),
// "handoff" (update/restart successor expected). Empty =
// pre-supervisor build: clean exit, never resurrected
// (watchdog rule verbatim).
type ShellHeartbeat struct {
	State      string `json:"state"`
	ExitReason string `json:"exit_reason"`
	Pid        int    `json:"pid"`
	Build      int    `json:"build"`
	ExePath    string `json:"exe_path"`
	UpdatedAt  string `json:"updated_at"`
	// Supervised: lifecycle + daemon autolaunch owned
	// by the supervisor (spawned with
	// CASU_SUPERVISOR=1, or adopted in-process via the
	// adopt-supervised intent); the shell tray stays
	// the shell's either way. nil = heartbeat from a
	// pre-cutover shell that never heard of adoption.
	Supervised *bool `json:"supervised,omitempty"`
	// TrayPresent: the shell's own tray icon is up
	// (shell lane writes it). Absent/false = pre-restore
	// shell or tray down: the supervisor rescue icon
	// stays visible (TrayVisible).
	TrayPresent bool `json:"tray_present,omitempty"`
}

func ReadShellHeartbeat(cacheDir string) (ShellHeartbeat, bool) {
	b, err := os.ReadFile(filepath.Join(cacheDir, ShellStateName))
	if err != nil {
		return ShellHeartbeat{}, false
	}
	var hb ShellHeartbeat
	if json.Unmarshal(b, &hb) != nil {
		return ShellHeartbeat{}, false
	}
	return hb, true
}

func (hb ShellHeartbeat) Age(now time.Time) (time.Duration, bool) {
	t, err := time.Parse(time.RFC3339, hb.UpdatedAt)
	if err != nil {
		// shell writes DateTimeOffset.Now (RFC3339 with
		// offset); tolerate fractional seconds too.
		t, err = time.Parse(time.RFC3339Nano, hb.UpdatedAt)
		if err != nil {
			return 0, false
		}
	}
	age := now.Sub(t)
	if age < 0 {
		age = 0
	}
	return age, true
}

// DeathFact is the whole of capture in slice 1.
type DeathFact struct {
	At         string  `json:"at"`
	Component  string  `json:"component"` // shell | daemon
	Pid        int     `json:"pid"`
	ExitCode   *int    `json:"exit_code,omitempty"`
	UptimeSecs float64 `json:"uptime_secs"`
	Expected   bool    `json:"expected"`
	Reason     string  `json:"reason,omitempty"`
}

func AppendDeathFact(cacheDir string, f DeathFact) {
	b, err := json.Marshal(f)
	if err != nil {
		return
	}
	_ = os.MkdirAll(cacheDir, 0o755)
	file, err := os.OpenFile(filepath.Join(cacheDir, DeathsFileName),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644)
	if err != nil {
		return
	}
	defer file.Close()
	_, _ = file.Write(append(b, '\n'))
}

// Component is one supervised process's derived state.
type Component struct {
	Name     string // shell | daemon
	Desired  string
	Actual   string // running|stopped|starting|wedged|degraded|handoff
	Pid      int
	Adopted  bool
	Degraded bool
	Note     string
	// TrayPresent (shell only): fresh heartbeat reports
	// the shell tray icon up. Derived every reconcile;
	// gates the rescue tray (TrayVisible).
	TrayPresent bool
	Restarts    []time.Time
	LastExit    *DeathFact
}

func (c *Component) RecentRestarts(now time.Time) int {
	n := 0
	for _, at := range c.Restarts {
		if now.Sub(at) < RestartWindow {
			n++
		}
	}
	return n
}

// Capped: crash-loop cap reached (watchdog verbatim:
// 3 relaunches per 10min, then stand down degraded until
// a fresh heartbeat / manual restart re-arms).
func (c *Component) Capped(now time.Time) bool {
	return c.RecentRestarts(now) >= MaxRestarts
}

func (c *Component) pruneRestarts(now time.Time) {
	kept := c.Restarts[:0]
	for _, at := range c.Restarts {
		if now.Sub(at) < RestartWindow {
			kept = append(kept, at)
		}
	}
	c.Restarts = kept
}

// Verdict is the pure shell decision, tested without
// processes. Inputs are facts; output is one action.
type Verdict int

const (
	Wait Verdict = iota
	Arm          // fresh heartbeat: adopt/arm, no action
	SpawnShell
	RelaunchShell // stale/hung/dead: kill-if-identity, spawn
	StopShell     // desired stopped but shell alive
	TranslateQuit // shell quit/kill: persist desired stopped
	ExpectSuccessor
	CappedDegraded
)

type ShellFacts struct {
	Desired string
	// DesiredUpdatedAt: when desired state was last
	// written. A desired=running write newer than the
	// shell's exit heartbeat (launch flip, tray start,
	// cli start) is an explicit resurrection after
	// that exit and wins over translating it.
	DesiredUpdatedAt string
	Heartbeat        ShellHeartbeat
	HeartbeatSeen    bool
	HeartbeatAge     time.Duration
	AgeKnown         bool
	ChildAlive       bool // our bootstrapper child
	ShellPidAlive    bool // heartbeat pid alive + shell exe identity
	Armed            bool // saw fresh heartbeat since boot/spawn
	Restarts         []time.Time
	StaleSecs        int
	// HandoffSince: when the current handoff expectation
	// began (zero = none). Successor deadline = stale
	// window from then.
	HandoffSince time.Time
	// ExitTranslatedFor: heartbeat UpdatedAt already
	// translated into desired state (idempotence).
	ExitTranslatedFor string
	// SuppressTranslate: supervisor itself asked the
	// shell to stop for a restart; its quit exit must
	// not translate desired to stopped.
	SuppressTranslate bool
	Now               time.Time
}

// JudgeShell is the watchdog verdict generalized with
// desired state + exit reasons. Order matters:
// explicit desired stopped wins; quit/kill translate;
// handoff expects a successor and relaunches if the
// successor never arrives or later dies (its stale
// heartbeat is judged like any armed shell); stale +
// armed relaunches subject to the cap; a cold stale file
// with desired running spawns (supervisor boot / reboot),
// except a clean-exit file, which translates to stopped
// instead of resurrecting a deliberate quit.
func JudgeShell(f ShellFacts) Verdict {
	stale := time.Duration(f.StaleSecs) * time.Second
	fresh := f.HeartbeatSeen && f.AgeKnown &&
		f.HeartbeatAge <= stale &&
		f.Heartbeat.State != "exiting"
	alive := f.ChildAlive || (fresh && f.ShellPidAlive) ||
		(f.HeartbeatSeen && f.ShellPidAlive &&
			f.Heartbeat.State != "exiting" && f.Armed)

	if f.Desired == "stopped" {
		if alive || f.ChildAlive {
			return StopShell
		}
		return Wait
	}

	// desired running from here.
	if f.HeartbeatSeen && f.Heartbeat.State == "exiting" {
		switch f.Heartbeat.ExitReason {
		case "handoff":
			// update restart: the old shell exits
			// handoff while our bootstrapper child
			// may still be waiting on it and the
			// successor is starting. expect the
			// successor heartbeat regardless of the
			// child; only a successor that never
			// arrives (stale window) relaunches.
			if !f.HandoffSince.IsZero() &&
				f.Now.Sub(f.HandoffSince) > stale {
				// successor never heartbeated (died
				// before first heartbeat, or handoff
				// target missing): relaunch.
				if cappedAt(f.Restarts, f.Now) {
					return CappedDegraded
				}
				return RelaunchShell
			}
			return ExpectSuccessor
		default: // quit | kill | "" (old build)
			if f.SuppressTranslate {
				return SpawnShell
			}
			if f.ExitTranslatedFor == f.Heartbeat.UpdatedAt &&
				f.Heartbeat.UpdatedAt != "" {
				// already translated; a later explicit
				// desired=running (tray start) wins and
				// spawns past the old exit file.
				return SpawnShell
			}
			if desiredNewerThanExit(f) {
				// desired=running was written after
				// this exit heartbeat (launch flip /
				// tray start / cli start resurrecting
				// a quit deck): the exit is history,
				// never translate it over the newer
				// explicit write. wait for our
				// bootstrapper child to finish dying
				// before spawning past it.
				if f.ChildAlive {
					return Wait
				}
				return SpawnShell
			}
			if f.ChildAlive && f.AgeKnown &&
				f.HeartbeatAge <= stale {
				// shell quit on its own; our
				// bootstrapper child exits with it.
				// translate once it is gone so a
				// launch flip in the meantime (desired
				// newer, above) can still win. a
				// child still alive past the stale
				// window is wedged; translate anyway.
				return Wait
			}
			return TranslateQuit
		}
	}

	if fresh {
		return Arm
	}

	// no fresh heartbeat.
	if f.ChildAlive {
		// our child is up but heartbeat stale/absent:
		// starting (grace = stale window from spawn,
		// tracked by caller via Armed/HandoffSince
		// shape) or hung. Armed means it heartbeated
		// fresh before: hung -> relaunch. Not armed:
		// still starting, wait; caller escalates via
		// spawn-age if it never heartbeats.
		if f.Armed && f.AgeKnown && f.HeartbeatAge > stale {
			if cappedAt(f.Restarts, f.Now) {
				return CappedDegraded
			}
			return RelaunchShell
		}
		return Wait
	}
	if f.Armed {
		// watched it alive, now stale/dead: crash or
		// hang (kill -9 self-heals here). Pid identity
		// check before any kill happens in the actor.
		if cappedAt(f.Restarts, f.Now) {
			return CappedDegraded
		}
		return RelaunchShell
	}
	// cold: never armed, no child, desired running.
	// Spawn -- unless a shell pid is alive with a stale
	// heartbeat we never watched (pre-supervisor shell
	// possibly hung): adopt-and-watch one stale window
	// is the caller's grace; pure verdict waits so we
	// never double-spawn over a live shell.
	if f.ShellPidAlive && f.HeartbeatSeen &&
		f.Heartbeat.State != "exiting" {
		return Wait
	}
	return SpawnShell
}

// desiredNewerThanExit: the desired=running write
// postdates the shell exit heartbeat. both stamps are
// RFC3339 (desired) / shell heartbeat format; an
// unparseable stamp never wins by accident.
func desiredNewerThanExit(f ShellFacts) bool {
	desiredAt, err1 := time.Parse(time.RFC3339Nano,
		f.DesiredUpdatedAt)
	exitAt, err2 := time.Parse(time.RFC3339Nano,
		f.Heartbeat.UpdatedAt)
	if err1 != nil || err2 != nil {
		return false
	}
	return !desiredAt.Before(exitAt)
}

func cappedAt(restarts []time.Time, now time.Time) bool {
	recent := 0
	for _, at := range restarts {
		if now.Sub(at) < RestartWindow {
			recent++
		}
	}
	return recent >= MaxRestarts
}

// DaemonVerdict mirrors JudgeShell for the daemon: probe
// is truth for running, process scan for wedged.
type DaemonVerdict int

const (
	DaemonWait DaemonVerdict = iota
	DaemonSpawn
	DaemonStop
	DaemonWedgedDegraded // adopted wedge: tray restart kills
	DaemonKillWedged     // our spawned wedge past grace
	DaemonCappedDegraded
)

type DaemonFacts struct {
	Desired        string
	ProbeUp        bool
	Processes      []int // matching daemon pids (scan)
	ChildAlive     bool
	SpawnedByUs    bool
	WedgedSince    time.Time
	Restarts       []time.Time
	Now            time.Time
	SpawnGraceTill time.Time
}

func JudgeDaemon(f DaemonFacts) DaemonVerdict {
	if f.Desired == "stopped" {
		if f.ProbeUp || len(f.Processes) > 0 || f.ChildAlive {
			return DaemonStop
		}
		return DaemonWait
	}
	if f.ProbeUp {
		return DaemonWait
	}
	if len(f.Processes) > 0 || f.ChildAlive {
		// alive but unanswering. Within spawn grace it
		// is starting; past it, wedged.
		if f.Now.Before(f.SpawnGraceTill) {
			return DaemonWait
		}
		if f.SpawnedByUs && !f.WedgedSince.IsZero() &&
			f.Now.Sub(f.WedgedSince) >= WedgedKillAfter {
			return DaemonKillWedged
		}
		return DaemonWedgedDegraded
	}
	if cappedAt(f.Restarts, f.Now) {
		return DaemonCappedDegraded
	}
	return DaemonSpawn
}
