// laplaya -- go daemon + clients. no args = gui bar on windows
// (spawns daemon), tui elsewhere; daemon|ui|tui|driver verbs.
// gui is native win32 (internal/gui), rust egui bar retired.
package main

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/daemon"
	"laplaya/internal/driver"
	"laplaya/internal/gui"
	"runtime"
	"laplaya/internal/tui"
)

func route(args []string) string {
	if len(args) == 0 {
		if runtime.GOOS == "windows" {
			return "ui"
		}
		return "tui"
	}
	switch args[0] {
	case "daemon", "tui", "ui":
		return args[0]
	default:
		return "driver"
	}
}

// subArgs returns args after the verb; empty when invoked with no
// args at all (windows double-click routes to ui with args == []).
func subArgs(args []string) []string {
	if len(args) == 0 {
		return nil
	}
	return args[1:]
}

func spawnDaemon(cfg *config.Config) {
	// already running?
	if driver.SendLocal(cfg, "daemon-check-noop", map[string]any{}) {
		return
	}
	exe, err := os.Executable()
	if err != nil {
		return
	}
	cmd := exec.Command(exe, "daemon")
	cmd.Dir = cfg.Dir
	if f, err := os.OpenFile(filepath.Join(cfg.CacheDir, "laplaya-daemon.log"),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644); err == nil {
		cmd.Stdout, cmd.Stderr = f, f
	}
	if err := cmd.Start(); err == nil {
		_ = cmd.Process.Release()
		time.Sleep(300 * time.Millisecond)
	}
}

func main() {
	args := os.Args[1:]
	cfg := config.Load()
	code := 0
	switch route(args) {
	case "daemon":
		code = daemon.Run(cfg)
	case "tui":
		spawnDaemon(cfg)
		code = tui.Run(cfg)
	case "ui":
		spawnDaemon(cfg)
		code = gui.Run(cfg, subArgs(args))
	default:
		code = driver.Run(cfg, args)
	}
	if code != 0 && route(args) == "daemon" {
		fmt.Fprintf(os.Stderr, "daemon exited %d (log: %s)\n", code,
			filepath.Join(cfg.CacheDir, "laplaya-daemon.log"))
	}
	os.Exit(code)
}
