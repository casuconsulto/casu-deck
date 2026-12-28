// casu-daemon -- go daemon only (oz dec 13 2026: go gui froze,
// interface is c# wpf in wpf/). no args / double-click = daemon
// headless foreground, status file + log beside exe; tui verb
// spawns daemon + terminal client; rest are driver verbs.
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
	"laplaya/internal/tui"
)

func route(args []string) string {
	if len(args) == 0 {
		return "daemon"
	}
	switch args[0] {
	case "daemon", "tui":
		return args[0]
	default:
		return "driver"
	}
}

// subArgs returns args after the verb; empty when invoked with no
// args at all (windows double-click). regression dec 13 2026:
// args[1:] on empty args panicked slice bounds [1:0].
func subArgs(args []string) []string {
	if len(args) == 0 {
		return nil
	}
	return args[1:]
}

func spawnDaemon(cfg *config.Config) {
	if driver.SendLocal(cfg, "daemon-check-noop", map[string]any{}) {
		return
	}
	exe, err := os.Executable()
	if err != nil {
		return
	}
	cmd := exec.Command(exe, "daemon")
	cmd.Dir = cfg.Dir
	cmd.Env = append(os.Environ(),
		"LAPLAYA_BOOT_REASON=tui", "LAPLAYA_SPAWNED_BY=tui")
	hideDaemonCmd(cmd)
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
		fmt.Fprintf(os.Stderr, "casu-daemon (headless). status: %s  log: %s  config: %s\n",
			filepath.Join(cfg.CacheDir, "laplaya-status.json"),
			filepath.Join(cfg.CacheDir, "laplaya-daemon.log"),
			cfg.IniPath())
		if cfg.Token == "" {
			fmt.Fprintln(os.Stderr, "no auth token yet: run `casu-daemon auth`, or use the wpf client options dialogue")
		}
		code = daemon.Run(cfg)
	case "tui":
		spawnDaemon(cfg)
		code = tui.Run(cfg)
	default:
		code = driver.Run(cfg, args)
	}
	if code != 0 && route(args) == "daemon" {
		fmt.Fprintf(os.Stderr, "daemon exited %d (log: %s)\n", code,
			filepath.Join(cfg.CacheDir, "laplaya-daemon.log"))
	}
	os.Exit(code)
}
