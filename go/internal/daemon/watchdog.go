package daemon

// shell watchdog (oz dec 16 23:40 cst: "i think it died"
// / "no tray icon" -- shell build 143 heartbeat froze
// 23:38:45, last wpf log a toast expiring 23:38:51, no
// exception line, no clean-exit line; daemon healthy and
// the build-144 hub-update approval queued to a wpf that
// was no longer there). the daemon is the survivor, so
// the daemon supervises the shell:
//
//   - shell heartbeat casu-deck-shell.json every ~15s,
//     state=running, exe_path for relaunch
//   - clean exit (tray quit, update handoff, kill verb)
//     writes state=exiting synchronously; never
//     resurrected
//   - heartbeat stale past [hub]
//     shell_watchdog_stale_secs (75 default) + watchdog
//     had seen it fresh since daemon boot (armed) =
//     crashed or hung: verify pid identity by exe path
//     (pid reuse never gets killed), kill a hung shell,
//     relaunch the installed exe
//   - crash-loop cap: 3 relaunches per 10min, then log
//     and stand down until a fresh heartbeat re-arms
//   - sleep/wake: a check gap far past the 5s cadence
//     means the machine slept; grace restarts from wake
//     instead of killing a shell that is resuming
//
// [hub] shell_watchdog=false disables. status surfaces
// in __diagnostics shell.watchdog.

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"sort"
	"strings"
	"sync"
	"time"
)

const (
	shellWatchdogCheckEvery = 5 * time.Second
	shellWatchdogMaxRestart = 3
	shellWatchdogWindow     = 10 * time.Minute
)

type shellWatchdog struct {
	mu        sync.Mutex
	armed     bool // saw a fresh running heartbeat
	restarts  []time.Time
	lastCheck time.Time
	graceTill time.Time
	lastNote  string
}

func (rt *runtime) shellWatchdogStatus() map[string]any {
	rt.watchdog.mu.Lock()
	defer rt.watchdog.mu.Unlock()
	return map[string]any{
		"enabled": rt.cfg.ShellWatchdogEffective(),
		"supervisor_enabled": rt.cfg.
			SupervisorEnabledEffective(),
		"armed":      rt.watchdog.armed,
		"restarts":   len(rt.watchdog.restarts),
		"stale_secs": rt.cfg.ShellWatchdogStaleEffective(),
		"note":       rt.watchdog.lastNote,
	}
}

// watchdogVerdict is the pure decision, tested without
// processes: given the heartbeat and supervision state,
// should the daemon relaunch the shell now?
type watchdogVerdict int

const (
	watchdogWait   watchdogVerdict = iota
	watchdogArm                    // fresh heartbeat: arm, no action
	watchdogDisarm                 // clean exit: stand down
	watchdogRelaunch
	watchdogCapped // crash loop: stand down, logged once
)

func judgeShellWatchdog(now time.Time, sf shellStateFile,
	present, armed bool, restarts []time.Time,
	staleSecs int) watchdogVerdict {
	if !present {
		return watchdogWait // no shell ever seen: not ours
	}
	if sf.State == "exiting" {
		return watchdogDisarm
	}
	updated, err := time.Parse(time.RFC3339, sf.UpdatedAt)
	if err != nil {
		return watchdogWait
	}
	age := now.Sub(updated)
	if age < 0 {
		age = 0
	}
	if age <= time.Duration(staleSecs)*time.Second {
		return watchdogArm
	}
	if !armed {
		// stale since before this daemon booted (reboot,
		// old quit): only supervise a shell we watched
		// alive, never resurrect from a cold file.
		return watchdogWait
	}
	recent := 0
	for _, at := range restarts {
		if now.Sub(at) < shellWatchdogWindow {
			recent++
		}
	}
	if recent >= shellWatchdogMaxRestart {
		return watchdogCapped
	}
	return watchdogRelaunch
}

// shellExeForWatchdog: relaunch target from the heartbeat,
// falling back to the wpf log's directory (pre-watchdog
// builds wrote no exe_path). only our own exe names.
func shellExeForWatchdog(sf shellStateFile) string {
	candidates := []string{sf.ExePath}
	if sf.WpfLogPath != "" {
		dir := filepath.Dir(sf.WpfLogPath)
		candidates = append(candidates,
			filepath.Join(dir, "casu-deck.exe"),
			filepath.Join(dir, "casu-deck-shell.exe"),
			filepath.Join(dir, "laplaya-wpf.exe"))
	}
	for _, c := range candidates {
		if !isShellExeName(filepath.Base(c)) {
			continue
		}
		if _, err := os.Stat(c); err == nil {
			// relaunch through the bootstrapper when
			// it sits beside the shell (oz dec 26
			// 2026): casu-deck.exe finds/installs the
			// runtime, then execs the shell. the
			// heartbeat exe_path is the shell itself
			// (pid identity), not the launcher.
			boot := filepath.Join(filepath.Dir(c),
				"casu-deck.exe")
			if _, err := os.Stat(boot); err == nil {
				return boot
			}
			return c
		}
	}
	return ""
}

// isShellExeName: bootstrapper, framework-dependent
// shell, or the legacy alias -- the three names a shell
// pid / relaunch target may carry.
func isShellExeName(base string) bool {
	switch strings.ToLower(base) {
	case "casu-deck.exe", "casu-deck-shell.exe",
		"laplaya-wpf.exe":
		return true
	}
	return false
}

func (rt *runtime) shellWatchdogLoop() {
	if !rt.cfg.ShellWatchdogEffective() {
		if rt.cfg.SupervisorEnabledEffective() {
			Log(rt.cfg, "shell watchdog: off "+
				"(supervisor_enabled=true; "+
				"casu-supervisor owns shell lifecycle)")
		} else {
			Log(rt.cfg, "shell watchdog: disabled ([hub] shell_watchdog=false)")
		}
		return
	}
	ticker := time.NewTicker(shellWatchdogCheckEvery)
	defer ticker.Stop()
	for {
		select {
		case <-rt.done:
			return
		case now := <-ticker.C:
			rt.shellWatchdogCheck(now)
		}
	}
}

func (rt *runtime) shellWatchdogCheck(now time.Time) {
	w := &rt.watchdog
	w.mu.Lock()
	// sleep/wake: checks run every 5s; a long gap means
	// the machine (and both processes) slept. restart
	// the stale clock from wake.
	if !w.lastCheck.IsZero() &&
		now.Sub(w.lastCheck) > 4*shellWatchdogCheckEvery {
		w.graceTill = now.Add(time.Duration(
			rt.cfg.ShellWatchdogStaleEffective()) * time.Second)
		w.lastNote = "wake grace"
	}
	w.lastCheck = now
	armed := w.armed
	restarts := append([]time.Time(nil), w.restarts...)
	grace := now.Before(w.graceTill)
	w.mu.Unlock()
	if grace {
		return
	}

	sf, present, _ := rt.readShellStateFile()
	verdict := judgeShellWatchdog(now, sf, present, armed,
		restarts, rt.cfg.ShellWatchdogStaleEffective())
	switch verdict {
	case watchdogArm:
		w.mu.Lock()
		if !w.armed {
			w.lastNote = "armed (fresh heartbeat)"
		}
		w.armed = true
		// a shell that stayed up past the window clears
		// the crash-loop count.
		kept := w.restarts[:0]
		for _, at := range w.restarts {
			if now.Sub(at) < shellWatchdogWindow {
				kept = append(kept, at)
			}
		}
		w.restarts = kept
		w.mu.Unlock()
	case watchdogDisarm:
		w.mu.Lock()
		w.armed = false
		w.lastNote = "shell exited cleanly; standing down"
		w.mu.Unlock()
	case watchdogCapped:
		w.mu.Lock()
		if w.lastNote != "crash-loop cap" {
			w.lastNote = "crash-loop cap"
			Log(rt.cfg, fmt.Sprintf(
				"shell watchdog: %d relaunches in %s, shell keeps dying; standing down until a fresh heartbeat",
				shellWatchdogMaxRestart, shellWatchdogWindow))
		}
		w.mu.Unlock()
	case watchdogRelaunch:
		rt.shellWatchdogRelaunch(now, sf)
	}
}

func (rt *runtime) shellWatchdogRelaunch(now time.Time,
	sf shellStateFile) {
	exe := shellExeForWatchdog(sf)
	if exe == "" {
		rt.watchdog.mu.Lock()
		rt.watchdog.lastNote = "no relaunch exe found"
		rt.watchdog.mu.Unlock()
		Log(rt.cfg, "shell watchdog: heartbeat stale but no casu-deck.exe found to relaunch")
		return
	}
	// pid identity: a live pid whose exe matches is a
	// hung shell (kill it, its single-instance mutex
	// would swallow the relaunch); a live pid with a
	// different exe is pid reuse (never kill); a dead
	// pid is a plain crash.
	if sf.PID > 0 && sf.PID != os.Getpid() {
		if path, alive := shellProcessExe(sf.PID); alive {
			// hung-shell identity: the heartbeat pid is
			// the shell process (casu-deck-shell.exe),
			// while the relaunch target is the
			// bootstrapper beside it -- same directory
			// + a shell exe name is identity enough;
			// exact-path equality would read every hung
			// shell as pid reuse and never kill it.
			if isShellExeName(filepath.Base(path)) &&
				strings.EqualFold(filepath.Dir(path),
					filepath.Dir(exe)) {
				Log(rt.cfg, fmt.Sprintf(
					"shell watchdog: shell pid %d heartbeat stale (hung); killing before relaunch",
					sf.PID))
				killShellProcess(sf.PID)
			} else {
				Log(rt.cfg, fmt.Sprintf(
					"shell watchdog: shell pid %d now belongs to another exe; shell is gone, relaunching",
					sf.PID))
			}
		}
	}
	cmd := exec.Command(exe)
	cmd.Dir = filepath.Dir(exe)
	detachShellCmd(cmd)
	if err := cmd.Start(); err != nil {
		Log(rt.cfg, "shell watchdog: relaunch failed: "+err.Error())
		return
	}
	// reap in background so the daemon holds no zombie;
	// the shell outlives us by design.
	go func() { _ = cmd.Wait() }()
	rt.watchdog.mu.Lock()
	rt.watchdog.restarts = append(rt.watchdog.restarts, now)
	rt.watchdog.armed = false // re-arm on fresh heartbeat
	rt.watchdog.lastNote = "relaunched shell"
	// grace for the new shell to write its first
	// heartbeat before stale can trigger again.
	rt.watchdog.graceTill = now.Add(time.Duration(
		rt.cfg.ShellWatchdogStaleEffective()) * time.Second)
	n := len(rt.watchdog.restarts)
	rt.watchdog.mu.Unlock()
	Log(rt.cfg, fmt.Sprintf(
		"shell watchdog: relaunched shell (snapshot %d heartbeat stale, relaunch %d/%d in %s)",
		sf.Build, n, shellWatchdogMaxRestart, shellWatchdogWindow))
}

// crashDumpNames: newest-first dump file names (never
// paths) beside the wpf log and in WER's per-user
// CrashDumps folder, capped at 5.
func crashDumpNames(wpfLogPath string) []string {
	type dump struct {
		name string
		mod  time.Time
	}
	var dumps []dump
	seen := map[string]bool{}
	dirs := []string{}
	if wpfLogPath != "" {
		dirs = append(dirs, filepath.Dir(wpfLogPath))
	}
	if local := os.Getenv("LOCALAPPDATA"); local != "" {
		dirs = append(dirs, filepath.Join(local, "CrashDumps"))
	}
	for _, dir := range dirs {
		entries, err := os.ReadDir(dir)
		if err != nil {
			continue
		}
		for _, e := range entries {
			name := e.Name()
			lower := strings.ToLower(name)
			if seen[lower] || !strings.HasSuffix(lower, ".dmp") {
				continue
			}
			if !strings.HasPrefix(lower, "casu-deck-crash-") &&
				!strings.HasPrefix(lower, "casu-deck.exe.") &&
				!strings.HasPrefix(lower, "casu-deck-shell.exe.") &&
				!strings.HasPrefix(lower, "laplaya-wpf.exe.") {
				continue
			}
			info, err := e.Info()
			if err != nil {
				continue
			}
			seen[lower] = true
			dumps = append(dumps, dump{name, info.ModTime()})
		}
	}
	sort.Slice(dumps, func(i, j int) bool {
		return dumps[i].mod.After(dumps[j].mod)
	})
	names := []string{}
	for i, d := range dumps {
		if i >= 5 {
			break
		}
		names = append(names, d.name)
	}
	return names
}
