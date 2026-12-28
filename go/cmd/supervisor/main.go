// casu-supervisor.exe -- supervisor slice 1
// (lifecycle + tray core, spec casu-deck-supervisor).
// New small binary (lean choice, reversible): owns
// shell + daemon spawn/restart and the tray core when
// [hub] supervisor_enabled=true. Default off: run
// refuses, nothing changes. No cutover is implied by
// shipping the binary; enabling is oz's call on device.
//
// verbs: run (default) | status |
// start|stop shell|daemon | quit
// start/stop/quit write desired state; a running
// supervisor reconciles within one tick. quit stops
// shell + daemon and the supervisor exits.
package main

import (
	"encoding/json"
	"fmt"
	"os"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/supervisor"
)

func main() { os.Exit(run(os.Args[1:])) }

func run(args []string) int {
	cfg := config.Load()
	verb := "run"
	if len(args) > 0 {
		verb = args[0]
	}
	switch verb {
	case "run":
		return supervisor.New(cfg).Run()
	case "status":
		d, present := supervisor.ReadDesired(cfg.CacheDir)
		hb, hbSeen := supervisor.ReadShellHeartbeat(
			cfg.CacheDir)
		out := map[string]any{
			"enabled":              cfg.SupervisorEnabledEffective(),
			"desired":              d,
			"desired_present":      present,
			"shell_heartbeat_seen": hbSeen,
			"shell_state":          hb.State,
			"shell_exit_reason":    hb.ExitReason,
			"shell_pid":            hb.Pid,
		}
		b, _ := json.MarshalIndent(out, "", "  ")
		fmt.Println(string(b))
		return 0
	case "start", "stop":
		if len(args) < 2 ||
			(args[1] != "shell" && args[1] != "daemon") {
			fmt.Fprintln(os.Stderr,
				"usage: casu-supervisor start|stop shell|daemon")
			return 2
		}
		d, _ := supervisor.ReadDesired(cfg.CacheDir)
		state := "running"
		if verb == "stop" {
			state = "stopped"
		}
		if args[1] == "shell" {
			d.Shell = state
		} else {
			d.Daemon = state
		}
		d.Supervisor = "running"
		if err := supervisor.WriteDesired(cfg.CacheDir, d,
			"cli", verb+"-"+args[1], time.Now()); err != nil {
			fmt.Fprintln(os.Stderr, err)
			return 1
		}
		fmt.Printf("desired %s=%s\n", args[1], state)
		return 0
	case "quit":
		d, _ := supervisor.ReadDesired(cfg.CacheDir)
		d.Shell = "stopped"
		d.Daemon = "stopped"
		d.Supervisor = "quit"
		if err := supervisor.WriteDesired(cfg.CacheDir, d,
			"cli", "quit", time.Now()); err != nil {
			fmt.Fprintln(os.Stderr, err)
			return 1
		}
		fmt.Println("desired quit (supervisor stops " +
			"shell+daemon and exits)")
		return 0
	default:
		fmt.Fprintln(os.Stderr, "usage: casu-supervisor "+
			"[run|status|start shell|daemon|"+
			"stop shell|daemon|quit]")
		return 2
	}
}
