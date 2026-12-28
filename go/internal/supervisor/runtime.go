package supervisor

import (
	"bufio"
	"encoding/json"
	"fmt"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"sync"
	"time"

	"laplaya/internal/config"
)

// Action is a tray/CLI request routed into the reconcile
// loop (single goroutine owns component state).
type Action string

const (
	ActionToggleShell   Action = "toggle-shell"
	ActionToggleDaemon  Action = "toggle-daemon"
	ActionRestartShell  Action = "restart-shell"
	ActionRestartDaemon Action = "restart-daemon"
	ActionQuit          Action = "quit"
	ActionToggleBar     Action = "toggle-bar"
)

// MenuItem is the tray core model (pure; native tray
// renders it, tests assert it). Dynamic start/stop
// toggles: label follows desired+actual.
type MenuItem struct {
	ID      string
	Label   string
	Enabled bool
	Checked bool
}

func MenuModel(shell, daemon Component) []MenuItem {
	status := fmt.Sprintf("shell %s · daemon %s",
		shell.Actual, daemon.Actual)
	if shell.Degraded {
		status = "shell degraded: " + shell.Note +
			" · daemon " + daemon.Actual
	} else if daemon.Degraded {
		status = "shell " + shell.Actual +
			" · daemon degraded: " + daemon.Note
	}
	toggle := func(c Component, name string) MenuItem {
		if c.Desired == "running" {
			return MenuItem{ID: "toggle-" + name,
				Label: "stop " + name, Enabled: true,
				Checked: c.Actual == "running"}
		}
		return MenuItem{ID: "toggle-" + name,
			Label: "start " + name, Enabled: true}
	}
	return []MenuItem{
		{ID: "status", Label: status, Enabled: false},
		toggle(shell, "shell"),
		{ID: "restart-shell", Label: "restart shell",
			Enabled: true},
		toggle(daemon, "daemon"),
		{ID: "restart-daemon", Label: "restart daemon",
			Enabled: true},
		{ID: "quit", Label: "quit casu-deck",
			Enabled: true},
	}
}

func Tooltip(shell, daemon Component) string {
	if shell.Degraded || daemon.Degraded {
		return "casu-deck · degraded (shell " +
			shell.Actual + ", daemon " + daemon.Actual + ")"
	}
	return "casu-deck · shell " + shell.Actual +
		", daemon " + daemon.Actual
}

// child tracks a process we spawned (bootstrapper for
// shell, daemon exe for daemon). Adopted processes have
// no child; identity is pid + exe path.
type child struct {
	cmd       *exec.Cmd
	pid       int
	startedAt time.Time
	expected  bool // we asked it to stop
	done      chan DeathFact
}

type Supervisor struct {
	cfg     *config.Config
	actions chan Action
	logMu   sync.Mutex

	mu      sync.Mutex // guards snapshot for tray render
	shell   Component
	daemon  Component
	desired Desired
	quit    bool

	// loop-owned (reconcile goroutine only)
	shellChild            *child
	daemonChild           *child
	shellArmed            bool
	shellSpawnAt          time.Time
	handoffSince          time.Time
	exitTranslatedFor     string
	shellStopExpectedTill time.Time
	daemonSpawnAt         time.Time
	daemonWedgedSince     time.Time
	lastCheck             time.Time
	graceTill             time.Time
	stopInFlight          map[string]time.Time
}

func New(cfg *config.Config) *Supervisor {
	return &Supervisor{
		cfg:          cfg,
		actions:      make(chan Action, 16),
		shell:        Component{Name: "shell", Actual: "stopped"},
		daemon:       Component{Name: "daemon", Actual: "stopped"},
		desired:      DefaultDesired(),
		stopInFlight: map[string]time.Time{},
	}
}

func (s *Supervisor) Actions() chan<- Action { return s.actions }

func (s *Supervisor) Snapshot() (Component, Component) {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.shell, s.daemon
}

func (s *Supervisor) Log(format string, args ...any) {
	line := fmt.Sprintf("[%s] %s\n",
		time.Now().Format("2006-01-02 15:04:05"),
		fmt.Sprintf(format, args...))
	s.logMu.Lock()
	defer s.logMu.Unlock()
	_ = os.MkdirAll(s.cfg.CacheDir, 0o755)
	if f, err := os.OpenFile(
		filepath.Join(s.cfg.CacheDir, LogFileName),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644); err == nil {
		_, _ = f.WriteString(line)
		_ = f.Close()
	}
	fmt.Fprint(os.Stderr, line)
}

// Run is the reconcile loop. Tray runs on its own thread
// (windows message loop); actions arrive on the channel.
func (s *Supervisor) Run() int {
	if !s.cfg.SupervisorEnabledEffective() {
		s.Log("supervisor: disabled ([hub] " +
			"supervisor_enabled=false); refusing to run")
		return 2
	}
	if !acquireSingleInstance(s.cfg.CacheDir) {
		s.Log("supervisor: another instance holds the " +
			"lock; exiting (never two tray icons)")
		return 0
	}
	defer releaseSingleInstance(s.cfg.CacheDir)
	d, present := ReadDesired(s.cfg.CacheDir)
	// quit is one-shot: a fresh supervisor start clears
	// supervisor=quit (shell/daemon stay stopped, tray
	// start toggles resurrect explicitly).
	if d.Supervisor == "quit" {
		d.Supervisor = "running"
		_ = WriteDesired(s.cfg.CacheDir, d,
			"supervisor-boot", "quit-consumed", time.Now())
	}
	s.desired = d
	s.Log("supervisor: starting desired shell=%s "+
		"daemon=%s (file present=%v writer=%s)",
		d.Shell, d.Daemon, present, d.Writer)
	tray := startTray(s)
	defer tray.Close()
	ticker := time.NewTicker(CheckEvery)
	defer ticker.Stop()
	s.reconcile(time.Now())
	for {
		select {
		case a := <-s.actions:
			if s.handleAction(a, time.Now()) {
				return 0
			}
			s.reconcile(time.Now())
			tray.Refresh()
		case now := <-ticker.C:
			if s.reconcile(now) {
				return 0
			}
			tray.Refresh()
		}
	}
}

func (s *Supervisor) setDesired(mut func(*Desired),
	writer, reason string, now time.Time) {
	d, _ := ReadDesired(s.cfg.CacheDir)
	mut(&d)
	if err := WriteDesired(s.cfg.CacheDir, d, writer,
		reason, now); err != nil {
		s.Log("supervisor: desired write failed: %v", err)
	}
	s.desired = d
}

// handleAction returns true when the supervisor should exit.
func (s *Supervisor) handleAction(a Action, now time.Time) bool {
	switch a {
	case ActionToggleShell:
		s.setDesired(func(d *Desired) {
			if d.Shell == "running" {
				d.Shell = "stopped"
			} else {
				d.Shell = "running"
			}
		}, "tray", "toggle-shell", now)
		// manual start re-arms past the crash-loop cap
		s.mu.Lock()
		s.shell.Restarts = nil
		s.shell.Degraded = false
		s.mu.Unlock()
	case ActionToggleDaemon:
		s.setDesired(func(d *Desired) {
			if d.Daemon == "running" {
				d.Daemon = "stopped"
			} else {
				d.Daemon = "running"
			}
		}, "tray", "toggle-daemon", now)
		s.mu.Lock()
		s.daemon.Restarts = nil
		s.daemon.Degraded = false
		s.mu.Unlock()
		s.daemonWedgedSince = time.Time{}
	case ActionRestartShell:
		s.Log("supervisor: tray restart shell")
		s.setDesired(func(d *Desired) {
			d.Shell = "running"
		}, "tray", "restart-shell", now)
		s.mu.Lock()
		s.shell.Restarts = nil
		s.shell.Degraded = false
		s.mu.Unlock()
		s.shellStopExpectedTill = now.Add(ShellStopGrace + 30*time.Second)
		s.stopShell(now, "tray-restart")
		// reconcile respawns once actually down; force
		// the spawn path by clearing armed/handoff.
		s.shellArmed = false
		s.handoffSince = time.Time{}
	case ActionRestartDaemon:
		s.Log("supervisor: tray restart daemon " +
			"(kill-escalates a wedged holder)")
		s.setDesired(func(d *Desired) {
			d.Daemon = "running"
		}, "tray", "restart-daemon", now)
		s.mu.Lock()
		s.daemon.Restarts = nil
		s.daemon.Degraded = false
		s.mu.Unlock()
		s.daemonWedgedSince = time.Time{}
		s.stopDaemon(now, "tray-restart", true)
	case ActionToggleBar:
		sendShellIntent("toggle")
	case ActionQuit:
		// quit semantics (lean default): stop shell +
		// daemon, persist desired=stopped, supervisor
		// exits. Next supervisor start shows the tray
		// with start toggles; it does not resurrect.
		s.Log("supervisor: tray quit casu-deck")
		s.setDesired(func(d *Desired) {
			d.Shell = "stopped"
			d.Daemon = "stopped"
			d.Supervisor = "quit"
		}, "tray", "quit", now)
		s.stopShell(now, "tray-quit")
		s.stopDaemon(now, "tray-quit", false)
		s.waitStopped(now.Add(DaemonStopGrace))
		return true
	}
	return false
}

// reconcile returns true when desired supervisor=quit
// (CLI quit verb) has been honored and we should exit.
func (s *Supervisor) reconcile(now time.Time) bool {
	// sleep/wake grace, watchdog verbatim shape: a check
	// gap far past cadence means the machine slept.
	if !s.lastCheck.IsZero() &&
		now.Sub(s.lastCheck) > 4*CheckEvery {
		s.graceTill = now.Add(time.Duration(
			s.cfg.ShellWatchdogStaleEffective()) *
			time.Second)
		s.Log("supervisor: wake grace")
	}
	s.lastCheck = now
	s.reapChildren(now)

	d, _ := ReadDesired(s.cfg.CacheDir)
	s.desired = d
	if d.Supervisor == "quit" {
		s.Log("supervisor: desired supervisor=quit "+
			"(writer=%s); stopping shell+daemon", d.Writer)
		s.stopShell(now, "desired-quit")
		s.stopDaemon(now, "desired-quit", false)
		s.waitStopped(now.Add(DaemonStopGrace))
		return true
	}
	if now.Before(s.graceTill) {
		s.publish(d)
		return false
	}
	s.reconcileShell(now, d)
	s.reconcileDaemon(now, d)
	s.publish(d)
	return false
}

func (s *Supervisor) publish(d Desired) {
	s.mu.Lock()
	s.shell.Desired = d.Shell
	s.daemon.Desired = d.Daemon
	s.mu.Unlock()
}

func (s *Supervisor) reapChildren(now time.Time) {
	for _, slot := range []struct {
		name string
		c    **child
		comp *Component
	}{
		{"shell", &s.shellChild, &s.shell},
		{"daemon", &s.daemonChild, &s.daemon},
	} {
		if *slot.c == nil {
			continue
		}
		select {
		case fact := <-(*slot.c).done:
			s.Log("supervisor: %s pid %d exited "+
				"code=%s uptime=%.0fs expected=%v",
				fact.Component, fact.Pid,
				exitCodeText(fact.ExitCode),
				fact.UptimeSecs, fact.Expected)
			AppendDeathFact(s.cfg.CacheDir, fact)
			s.mu.Lock()
			slot.comp.LastExit = &fact
			s.mu.Unlock()
			*slot.c = nil
			if slot.name == "shell" {
				// re-arm on fresh heartbeat; a crash
				// exit keeps armed so stale judges
				// relaunch immediately, a clean exit
				// is translated via heartbeat reason.
				if fact.Expected {
					s.shellArmed = false
				}
			} else {
				s.daemonWedgedSince = time.Time{}
				if !fact.Expected {
					s.mu.Lock()
					s.daemon.Restarts = append(
						s.daemon.Restarts, now)
					s.mu.Unlock()
				}
			}
		default:
		}
	}
}

func exitCodeText(c *int) string {
	if c == nil {
		return "?"
	}
	return fmt.Sprintf("%d", *c)
}

func (s *Supervisor) reconcileShell(now time.Time, d Desired) {
	hb, seen := ReadShellHeartbeat(s.cfg.CacheDir)
	age, ageKnown := hb.Age(now)
	pidAlive := false
	if seen && hb.Pid > 0 {
		if path, alive := processExe(hb.Pid); alive &&
			isShellExeName(filepath.Base(path)) &&
			strings.EqualFold(filepath.Dir(path),
				s.cfg.Dir) {
			pidAlive = true
		} else if alive && path == "" {
			pidAlive = false // unknown identity: never kill
		}
	}
	s.mu.Lock()
	restarts := append([]time.Time(nil), s.shell.Restarts...)
	s.mu.Unlock()
	verdict := JudgeShell(ShellFacts{
		Desired: d.Shell, Heartbeat: hb,
		HeartbeatSeen: seen, HeartbeatAge: age,
		AgeKnown:      ageKnown,
		ChildAlive:    s.shellChild != nil,
		ShellPidAlive: pidAlive, Armed: s.shellArmed,
		Restarts:          restarts,
		StaleSecs:         s.cfg.ShellWatchdogStaleEffective(),
		HandoffSince:      s.handoffSince,
		ExitTranslatedFor: s.exitTranslatedFor,
		SuppressTranslate: now.Before(s.shellStopExpectedTill),
		Now:               now,
	})
	s.mu.Lock()
	defer s.mu.Unlock()
	switch verdict {
	case Arm:
		if !s.shellArmed {
			s.Log("supervisor: shell armed/adopted "+
				"pid %d build %d", hb.Pid, hb.Build)
		}
		s.shellArmed = true
		s.handoffSince = time.Time{}
		s.shell.Actual = "running"
		s.shell.Pid = hb.Pid
		s.shell.Adopted = s.shellChild == nil
		s.shell.Degraded = false
		s.shell.Note = ""
		s.shell.pruneRestarts(now)
	case ExpectSuccessor:
		if s.handoffSince.IsZero() {
			s.handoffSince = now
			s.Log("supervisor: shell handoff, " +
				"expecting successor heartbeat")
		}
		s.shell.Actual = "handoff"
		s.shell.Pid = hb.Pid
	case TranslateQuit:
		s.exitTranslatedFor = hb.UpdatedAt
		s.shellArmed = false
		s.shell.Actual = "stopped"
		s.shell.Pid = 0
		reason := hb.ExitReason
		if reason == "" {
			reason = "clean-exit (pre-supervisor build)"
		}
		s.Log("supervisor: shell exit reason=%s; "+
			"desired shell=stopped (tray start "+
			"resurrects)", reason)
		// unlock around file write via goroutine-free
		// path: setDesired reads/writes disk only.
		s.mu.Unlock()
		s.setDesired(func(dd *Desired) {
			dd.Shell = "stopped"
			if hb.ExitReason == "kill" {
				dd.Daemon = "stopped"
			}
		}, "shell-exit", reason, now)
		s.mu.Lock()
	case SpawnShell, RelaunchShell:
		if verdict == RelaunchShell {
			// hung shell: kill only on pid identity
			// (watchdog verbatim), never pid reuse.
			if pidAlive && hb.Pid > 0 &&
				hb.Pid != os.Getpid() {
				s.Log("supervisor: shell pid %d "+
					"heartbeat stale (hung); "+
					"killing before relaunch", hb.Pid)
				killProcess(hb.Pid)
			}
			s.shell.Restarts = append(s.shell.Restarts, now)
		}
		s.mu.Unlock()
		s.spawnShell(now)
		s.mu.Lock()
	case StopShell:
		s.shell.Actual = "stopped"
		s.mu.Unlock()
		s.stopShell(now, "desired-stopped")
		s.mu.Lock()
		s.shellArmed = false
	case CappedDegraded:
		if !s.shell.Degraded {
			s.Log("supervisor: shell crash-loop cap "+
				"(%d relaunches in %s); degraded, "+
				"standing down until tray restart",
				MaxRestarts, RestartWindow)
		}
		s.shell.Actual = "degraded"
		s.shell.Degraded = true
		s.shell.Note = fmt.Sprintf(
			"crash-loop cap (%d restarts/%s)",
			MaxRestarts, RestartWindow)
	case Wait:
		if d.Shell == "stopped" {
			s.shell.Actual = "stopped"
			s.shell.Pid = 0
		} else if s.shellChild != nil {
			s.shell.Actual = "starting"
		} else if pidAlive {
			s.shell.Actual = "running"
			s.shell.Pid = hb.Pid
			s.shell.Adopted = true
		}
	}
}

func (s *Supervisor) spawnShell(now time.Time) {
	exe := filepath.Join(s.cfg.Dir, "casu-deck.exe")
	if _, err := os.Stat(exe); err != nil {
		// fall back to the shell exe directly
		exe = filepath.Join(s.cfg.Dir, "casu-deck-shell.exe")
		if _, err := os.Stat(exe); err != nil {
			s.Log("supervisor: no casu-deck.exe / "+
				"casu-deck-shell.exe in %s; cannot "+
				"spawn shell", s.cfg.Dir)
			s.mu.Lock()
			s.shell.Actual = "degraded"
			s.shell.Degraded = true
			s.shell.Note = "shell exe not found"
			s.mu.Unlock()
			return
		}
	}
	cmd := exec.Command(exe)
	cmd.Dir = s.cfg.Dir
	cmd.Env = append(os.Environ(),
		"CASU_SUPERVISOR=1",
		"LAPLAYA_SPAWNED_BY=supervisor")
	detachCmd(cmd)
	if err := cmd.Start(); err != nil {
		s.Log("supervisor: shell spawn failed: %v", err)
		return
	}
	s.shellChild = watchChild(cmd, "shell", now)
	s.shellSpawnAt = now
	s.shellArmed = false
	s.handoffSince = time.Time{}
	s.Log("supervisor: spawned shell via %s pid %d",
		filepath.Base(exe), cmd.Process.Pid)
	s.mu.Lock()
	s.shell.Actual = "starting"
	s.shell.Pid = cmd.Process.Pid
	s.shell.Adopted = false
	s.mu.Unlock()
}

// stopShell: graceful pipe quit intent first, kill on
// identity after grace. Wedged shell (pipe unanswering)
// still dies: tray stop/restart must work with the shell
// wedged, that is the point of the tray living here.
func (s *Supervisor) stopShell(now time.Time, reason string) {
	hb, seen := ReadShellHeartbeat(s.cfg.CacheDir)
	if s.shellChild != nil {
		s.shellChild.expected = true
	}
	if seen && hb.State != "exiting" {
		sendShellIntent("quit")
	}
	deadline := now.Add(ShellStopGrace)
	for time.Now().Before(deadline) {
		s.reapChildren(time.Now())
		if s.shellChild == nil &&
			!shellPidAlive(hb, s.cfg.Dir) {
			return
		}
		time.Sleep(200 * time.Millisecond)
	}
	// kill-escalate on identity only
	if seen && hb.Pid > 0 && shellPidAlive(hb, s.cfg.Dir) {
		s.Log("supervisor: shell pid %d did not quit "+
			"(%s); killing", hb.Pid, reason)
		killProcess(hb.Pid)
	}
	if s.shellChild != nil && s.shellChild.cmd.Process != nil {
		_ = s.shellChild.cmd.Process.Kill()
	}
	s.reapChildren(time.Now())
}

func shellPidAlive(hb ShellHeartbeat, dir string) bool {
	if hb.Pid <= 0 {
		return false
	}
	path, alive := processExe(hb.Pid)
	return alive && isShellExeName(filepath.Base(path)) &&
		strings.EqualFold(filepath.Dir(path), dir)
}

func isShellExeName(base string) bool {
	switch strings.ToLower(base) {
	case "casu-deck.exe", "casu-deck-shell.exe",
		"laplaya-wpf.exe":
		return true
	}
	return false
}

func (s *Supervisor) reconcileDaemon(now time.Time, d Desired) {
	probeUp := s.daemonProbe()
	procs := daemonProcesses(s.cfg.Dir)
	s.mu.Lock()
	restarts := append([]time.Time(nil), s.daemon.Restarts...)
	s.mu.Unlock()
	graceTill := time.Time{}
	if s.daemonChild != nil {
		graceTill = s.daemonSpawnAt.Add(20 * time.Second)
	}
	verdict := JudgeDaemon(DaemonFacts{
		Desired: d.Daemon, ProbeUp: probeUp,
		Processes: procs, ChildAlive: s.daemonChild != nil,
		SpawnedByUs: s.daemonChild != nil,
		WedgedSince: s.daemonWedgedSince,
		Restarts:    restarts, Now: now,
		SpawnGraceTill: graceTill,
	})
	s.mu.Lock()
	defer s.mu.Unlock()
	switch verdict {
	case DaemonWait:
		if d.Daemon == "stopped" {
			s.daemon.Actual = "stopped"
			s.daemon.Pid = 0
		} else if probeUp {
			s.daemon.Actual = "running"
			s.daemon.Degraded = false
			s.daemon.Note = ""
			s.daemon.pruneRestarts(now)
			if len(procs) > 0 {
				s.daemon.Pid = procs[0]
			}
			s.daemon.Adopted = s.daemonChild == nil
			s.daemonWedgedSince = time.Time{}
		} else {
			s.daemon.Actual = "starting"
		}
	case DaemonSpawn:
		s.mu.Unlock()
		s.spawnDaemon(now)
		s.mu.Lock()
	case DaemonStop:
		s.mu.Unlock()
		s.stopDaemon(now, "desired-stopped", false)
		s.mu.Lock()
		s.daemon.Actual = "stopped"
		s.daemon.Pid = 0
	case DaemonWedgedDegraded:
		if s.daemonWedgedSince.IsZero() {
			s.daemonWedgedSince = now
			s.Log("supervisor: daemon wedged (probe "+
				"down, pid(s) %v alive); tray "+
				"restart daemon kill-escalates", procs)
		}
		s.daemon.Actual = "wedged"
		s.daemon.Degraded = true
		s.daemon.Note = "wedged (probe down, process alive)"
		if len(procs) > 0 {
			s.daemon.Pid = procs[0]
		}
	case DaemonKillWedged:
		s.Log("supervisor: daemon we spawned wedged "+
			"past %s; kill-escalating + respawn",
			WedgedKillAfter)
		s.daemonWedgedSince = time.Time{}
		s.daemon.Restarts = append(s.daemon.Restarts, now)
		s.mu.Unlock()
		s.stopDaemon(now, "wedged-kill", true)
		s.spawnDaemon(now)
		s.mu.Lock()
	case DaemonCappedDegraded:
		if !s.daemon.Degraded {
			s.Log("supervisor: daemon crash-loop cap; " +
				"degraded until tray restart")
		}
		s.daemon.Actual = "degraded"
		s.daemon.Degraded = true
		s.daemon.Note = fmt.Sprintf(
			"crash-loop cap (%d restarts/%s)",
			MaxRestarts, RestartWindow)
	}
}

func (s *Supervisor) daemonExe() string {
	for _, name := range []string{"casu-daemon.exe",
		"laplaya.exe"} {
		p := filepath.Join(s.cfg.Dir, name)
		if _, err := os.Stat(p); err == nil {
			return p
		}
	}
	return filepath.Join(s.cfg.Dir, "casu-daemon.exe")
}

func (s *Supervisor) spawnDaemon(now time.Time) {
	exe := s.daemonExe()
	if _, err := os.Stat(exe); err != nil {
		s.Log("supervisor: daemon exe not found: %s", exe)
		s.mu.Lock()
		s.daemon.Actual = "degraded"
		s.daemon.Degraded = true
		s.daemon.Note = "daemon exe not found"
		s.mu.Unlock()
		return
	}
	cmd := exec.Command(exe, "daemon")
	cmd.Dir = s.cfg.Dir
	// watchdog moved here: daemon must not also relaunch
	// the shell. Death facts only: no stream capture.
	cmd.Env = append(os.Environ(),
		"LAPLAYA_SHELL_WATCHDOG=false",
		"LAPLAYA_BOOT_REASON=supervisor",
		"LAPLAYA_SPAWNED_BY=supervisor")
	detachCmd(cmd)
	if err := cmd.Start(); err != nil {
		s.Log("supervisor: daemon spawn failed: %v", err)
		return
	}
	s.daemonChild = watchChild(cmd, "daemon", now)
	s.daemonSpawnAt = now
	s.Log("supervisor: spawned daemon pid %d",
		cmd.Process.Pid)
	s.mu.Lock()
	s.daemon.Actual = "starting"
	s.daemon.Pid = cmd.Process.Pid
	s.daemon.Adopted = false
	s.mu.Unlock()
}

// stopDaemon mirrors DaemonService.StopAsync shape:
// shutdown verb, verified grace, kill every matching
// process (incl .old-<build> holder rename-asides),
// verify gone. force=true skips the long grace (tray
// restart of a wedged daemon, shell dead or alive).
func (s *Supervisor) stopDaemon(now time.Time,
	reason string, force bool) {
	if s.daemonChild != nil {
		s.daemonChild.expected = true
	}
	procs := daemonProcesses(s.cfg.Dir)
	if !s.daemonProbe() && len(procs) == 0 &&
		s.daemonChild == nil {
		return
	}
	s.Log("supervisor: daemon stop reason=%s pid(s)=%v",
		reason, procs)
	grace := DaemonStopGrace
	if force {
		grace = 3 * time.Second
	}
	if s.daemonSend("shutdown",
		map[string]any{"reason": "supervisor-" + reason}) {
		if s.waitDaemonGone(now.Add(grace)) {
			s.Log("supervisor: daemon stopped via " +
				"shutdown verb")
			return
		}
		s.Log("supervisor: daemon shutdown accepted " +
			"but still alive; kill-escalating")
	}
	for pass := 1; pass <= 2; pass++ {
		procs = daemonProcesses(s.cfg.Dir)
		if len(procs) == 0 {
			break
		}
		for _, pid := range procs {
			s.Log("supervisor: killing daemon pid %d "+
				"(pass %d)", pid, pass)
			killProcess(pid)
		}
		if s.waitDaemonGone(time.Now().Add(5 * time.Second)) {
			break
		}
	}
	if s.daemonChild != nil && s.daemonChild.cmd.Process != nil {
		_ = s.daemonChild.cmd.Process.Kill()
	}
	s.reapChildren(time.Now())
	left := daemonProcesses(s.cfg.Dir)
	if len(left) > 0 {
		s.Log("supervisor: daemon stop FAILED, pid(s) "+
			"%v still alive", left)
		s.mu.Lock()
		s.daemon.Actual = "wedged"
		s.daemon.Degraded = true
		s.daemon.Note = "stop failed, process still alive"
		s.mu.Unlock()
	} else {
		s.Log("supervisor: daemon stopped (verified)")
	}
}

func (s *Supervisor) waitDaemonGone(deadline time.Time) bool {
	for time.Now().Before(deadline) {
		s.reapChildren(time.Now())
		if !s.daemonProbe() &&
			len(daemonProcesses(s.cfg.Dir)) == 0 {
			return true
		}
		time.Sleep(250 * time.Millisecond)
	}
	return !s.daemonProbe() &&
		len(daemonProcesses(s.cfg.Dir)) == 0
}

func (s *Supervisor) waitStopped(deadline time.Time) {
	for time.Now().Before(deadline) {
		s.reapChildren(time.Now())
		hb, _ := ReadShellHeartbeat(s.cfg.CacheDir)
		if s.shellChild == nil && s.daemonChild == nil &&
			!shellPidAlive(hb, s.cfg.Dir) &&
			len(daemonProcesses(s.cfg.Dir)) == 0 {
			return
		}
		time.Sleep(250 * time.Millisecond)
	}
}

// daemonProbe / daemonSend: the local control protocol,
// one json line each way. Dumb: status + shutdown only.
func (s *Supervisor) daemonProbe() bool {
	return s.daemonSend("status", map[string]any{})
}

func (s *Supervisor) daemonSend(cmd string,
	args map[string]any) bool {
	conn, err := net.DialTimeout("tcp",
		fmt.Sprintf("127.0.0.1:%d", s.cfg.ControlPort),
		DaemonProbeTimeout)
	if err != nil {
		return false
	}
	defer conn.Close()
	line, _ := json.Marshal(map[string]any{
		"cmd": cmd, "args": args})
	_ = conn.SetDeadline(time.Now().Add(DaemonProbeTimeout))
	if _, err := conn.Write(append(line, '\n')); err != nil {
		return false
	}
	resp, err := bufio.NewReader(conn).ReadString('\n')
	if err != nil && resp == "" {
		return false
	}
	return strings.Contains(resp, `"ok":true`)
}

func watchChild(cmd *exec.Cmd, name string,
	now time.Time) *child {
	c := &child{cmd: cmd, pid: cmd.Process.Pid,
		startedAt: now, done: make(chan DeathFact, 1)}
	go func() {
		err := cmd.Wait()
		fact := DeathFact{
			At:        time.Now().UTC().Format(time.RFC3339),
			Component: name, Pid: c.pid,
			UptimeSecs: time.Since(now).Seconds(),
			Expected:   c.expected,
		}
		if cmd.ProcessState != nil {
			code := cmd.ProcessState.ExitCode()
			fact.ExitCode = &code
		}
		if err != nil && fact.ExitCode == nil {
			fact.Reason = err.Error()
		}
		c.done <- fact
	}()
	return c
}

// IsDaemonExePath mirrors wpf DaemonProcessMatch: daemon
// name + legacy name, .bak/.old-<build> variants, same
// directory, never a ui exe.
func IsDaemonExePath(candidate, dir string) bool {
	if candidate == "" || dir == "" {
		return false
	}
	if !strings.EqualFold(filepath.Dir(candidate), dir) {
		return false
	}
	base := strings.ToLower(filepath.Base(candidate))
	if isShellExeName(base) {
		return false
	}
	for _, name := range []string{"casu-daemon.exe",
		"laplaya.exe"} {
		if base == name || base == name+".bak" ||
			strings.HasPrefix(base, name+".old-") {
			return true
		}
	}
	return false
}
