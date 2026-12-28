package daemon

import (
	"os"
	"path/filepath"
	"testing"
	"time"

	"laplaya/internal/config"
)

func shellFile(state string, updated time.Time) shellStateFile {
	return shellStateFile{
		State:     state,
		PID:       4242,
		UpdatedAt: updated.UTC().Format(time.RFC3339),
	}
}

func TestJudgeShellWatchdog(t *testing.T) {
	now := time.Date(2026, 12, 16, 23, 41, 0, 0, time.UTC)
	fresh := shellFile("running", now.Add(-10*time.Second))
	stale := shellFile("running", now.Add(-3*time.Minute))
	exiting := shellFile("exiting", now.Add(-3*time.Minute))

	if v := judgeShellWatchdog(now, fresh, true, false, nil, 75); v != watchdogArm {
		t.Fatalf("fresh heartbeat must arm, got %v", v)
	}
	if v := judgeShellWatchdog(now, stale, true, true, nil, 75); v != watchdogRelaunch {
		t.Fatalf("stale armed shell must relaunch, got %v", v)
	}
	if v := judgeShellWatchdog(now, stale, true, false, nil, 75); v != watchdogWait {
		t.Fatalf("stale unarmed (cold file) must wait, got %v", v)
	}
	if v := judgeShellWatchdog(now, exiting, true, true, nil, 75); v != watchdogDisarm {
		t.Fatalf("clean exit must disarm, got %v", v)
	}
	if v := judgeShellWatchdog(now, stale, false, true, nil, 75); v != watchdogWait {
		t.Fatalf("missing heartbeat must wait, got %v", v)
	}
	restarts := []time.Time{
		now.Add(-1 * time.Minute),
		now.Add(-2 * time.Minute),
		now.Add(-3 * time.Minute),
	}
	if v := judgeShellWatchdog(now, stale, true, true, restarts, 75); v != watchdogCapped {
		t.Fatalf("crash loop must cap, got %v", v)
	}
	old := []time.Time{now.Add(-time.Hour)}
	if v := judgeShellWatchdog(now, stale, true, true, old, 75); v != watchdogRelaunch {
		t.Fatalf("restarts outside window must not cap, got %v", v)
	}
	// pre-watchdog builds wrote no state: reads running.
	legacy := shellFile("", now.Add(-3*time.Minute))
	if v := judgeShellWatchdog(now, legacy, true, true, nil, 75); v != watchdogRelaunch {
		t.Fatalf("legacy stale shell must relaunch, got %v", v)
	}
}

func TestShellExeForWatchdog(t *testing.T) {
	dir := t.TempDir()
	exe := filepath.Join(dir, "casu-deck.exe")
	if err := os.WriteFile(exe, []byte("x"), 0o644); err != nil {
		t.Fatal(err)
	}
	sf := shellStateFile{WpfLogPath: filepath.Join(dir, "casu-deck.log")}
	if got := shellExeForWatchdog(sf); got != exe {
		t.Fatalf("log-dir fallback: got %q want %q", got, exe)
	}
	sf.ExePath = exe
	if got := shellExeForWatchdog(sf); got != exe {
		t.Fatalf("exe_path: got %q want %q", got, exe)
	}
	sf.ExePath = filepath.Join(dir, "notepad.exe")
	sf.WpfLogPath = ""
	if got := shellExeForWatchdog(sf); got != "" {
		t.Fatalf("foreign exe must refuse, got %q", got)
	}
	// framework-dependent shell (oz dec 26 2026):
	// heartbeat exe_path is casu-deck-shell.exe, relaunch
	// goes through the bootstrapper beside it.
	shell := filepath.Join(dir, "casu-deck-shell.exe")
	if err := os.WriteFile(shell, []byte("x"), 0o644); err != nil {
		t.Fatal(err)
	}
	sf.ExePath = shell
	if got := shellExeForWatchdog(sf); got != exe {
		t.Fatalf("shell heartbeat must relaunch via bootstrapper: got %q want %q", got, exe)
	}
	if !isShellExeName("casu-deck-shell.exe") ||
		!isShellExeName("casu-deck.exe") ||
		isShellExeName("laplaya.exe") {
		t.Fatal("isShellExeName wrong")
	}
}

func TestCrashDumpNames(t *testing.T) {
	dir := t.TempDir()
	for _, name := range []string{
		"casu-deck-crash-11996-20261216-233851.dmp",
		"casu-deck.exe.11996.dmp",
		"other.exe.123.dmp",
		"casu-deck.log",
	} {
		if err := os.WriteFile(filepath.Join(dir, name),
			[]byte("x"), 0o644); err != nil {
			t.Fatal(err)
		}
	}
	names := crashDumpNames(filepath.Join(dir, "casu-deck.log"))
	if len(names) != 2 {
		t.Fatalf("want 2 our dumps, got %v", names)
	}
}

// cutover adoption facts: status reports supervisor +
// watchdog state so the supervisor can tell a daemon
// it may adopt as-is from one still double-supervising.
func TestStatusReportsSupervisorWatchdog(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir(),
		Dir: t.TempDir()}
	rt := testRuntime(cfg)
	status := statusSnapshot(rt.cfg, rt.st)
	if status["supervisor_enabled"] != false ||
		status["shell_watchdog_enabled"] != true {
		t.Fatalf("default status supervisor/watchdog: %v %v",
			status["supervisor_enabled"],
			status["shell_watchdog_enabled"])
	}
	cfg.SupervisorEnabled = true
	status = statusSnapshot(rt.cfg, rt.st)
	if status["supervisor_enabled"] != true ||
		status["shell_watchdog_enabled"] != false {
		t.Fatalf("flip status supervisor/watchdog: %v %v",
			status["supervisor_enabled"],
			status["shell_watchdog_enabled"])
	}
}
