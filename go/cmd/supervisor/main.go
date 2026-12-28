// casu-supervisor.exe -- supervisor slice 1
// (lifecycle core + rescue tray, spec
// casu-deck-supervisor) plus cutover self-start
// (dec 28 2026). owns shell + daemon spawn/restart
// when [hub] supervisor_enabled=true; the shell keeps
// its tray, the supervisor icon shows only while the
// shell is down or tray-less. default off: run
// refuses, launch tells the bootstrapper to launch
// the shell as today, nothing changes.
//
// verbs: run (default) | launch <deck args> |
// intent <kind> [arg] | status |
// start|stop shell|daemon | quit
// launch is the bootstrapper delegation point: it
// starts the supervisor if needed, queues the launch
// intent, and exits 0; exit 3 = bootstrapper launches
// the shell plain, exit 4 = launches it supervised
// (CASU_SUPERVISOR=1). start/stop/quit/intent write
// desired/intent state; a running supervisor
// reconciles within one tick. quit stops shell +
// daemon and the supervisor exits.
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

// verbs is the dispatch table: new verbs register
// here, unknown verbs fail loud with usage.
var verbs = map[string]func(*config.Config,
	[]string) int{
	"run":    verbRun,
	"launch": verbLaunch,
	"intent": verbIntent,
	"status": verbStatus,
	"start":  verbStartStop,
	"stop":   verbStartStop,
	"quit":   verbQuit,
}

func run(args []string) int {
	cfg := config.Load()
	verb := "run"
	if len(args) > 0 {
		verb = args[0]
	}
	handler, ok := verbs[verb]
	if !ok {
		fmt.Fprintln(os.Stderr, "usage: casu-supervisor "+
			"[run|launch <args>|intent <kind> [arg]|"+
			"status|start shell|daemon|"+
			"stop shell|daemon|quit]")
		return 2
	}
	return handler(cfg, args)
}

func verbRun(cfg *config.Config, args []string) int {
	return supervisor.New(cfg).Run()
}

func verbLaunch(cfg *config.Config, args []string) int {
	outcome, err := supervisor.Launch(cfg, args[1:],
		time.Now())
	if err != nil {
		// named fallback: bootstrapper launches the
		// shell plain and logs this line.
		fmt.Fprintln(os.Stderr,
			"supervisor launch: "+err.Error())
	}
	return outcome.ExitCode()
}

func verbIntent(cfg *config.Config, args []string) int {
	if len(args) < 2 {
		fmt.Fprintln(os.Stderr, "usage: casu-supervisor "+
			"intent shell-intent <name>|"+
			"restart-shell|restart-daemon")
		return 2
	}
	known := false
	for _, kind := range supervisor.IntentKinds() {
		if kind == args[1] {
			known = true
		}
	}
	if !known {
		fmt.Fprintln(os.Stderr,
			"unknown intent kind "+args[1]+
				" (want shell-intent|restart-shell|"+
				"restart-daemon)")
		return 2
	}
	in := supervisor.Intent{
		Kind:   args[1],
		Writer: "cli",
	}
	if len(args) > 2 {
		in.Intent = args[2]
	}
	if err := supervisor.WriteIntent(cfg.CacheDir, in,
		time.Now()); err != nil {
		fmt.Fprintln(os.Stderr, err)
		return 1
	}
	fmt.Printf("intent %s %s queued\n", in.Kind, in.Intent)
	return 0
}

func verbStatus(cfg *config.Config, args []string) int {
	d, present := supervisor.ReadDesired(cfg.CacheDir)
	hb, hbSeen := supervisor.ReadShellHeartbeat(
		cfg.CacheDir)
	supervised := hb.Supervised != nil && *hb.Supervised
	out := map[string]any{
		"enabled":              cfg.SupervisorEnabledEffective(),
		"desired":              d,
		"desired_present":      present,
		"shell_heartbeat_seen": hbSeen,
		"shell_state":          hb.State,
		"shell_exit_reason":    hb.ExitReason,
		"shell_pid":            hb.Pid,
		"shell_supervised":     supervised,
	}
	b, _ := json.MarshalIndent(out, "", "  ")
	fmt.Println(string(b))
	return 0
}

func verbStartStop(cfg *config.Config,
	args []string) int {
	verb := args[0]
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
}

func verbQuit(cfg *config.Config, args []string) int {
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
}
