package supervisor

import (
	"testing"
	"time"
)

// characterization: cutover self-start, adoption, and
// quit-no-resurrect (dec 28 2026). the flip must
// execute: enabling ends with the supervisor owning
// lifecycle (shell tray stays the shell's, rescue icon
// hidden while it reports tray_present), daemon
// watchdog off; quitting stays quit through every
// auto-start path.

func boolp(b bool) *bool { return &b }

func TestJudgeLaunchSelfStart(t *testing.T) {
	running := DefaultDesired()
	cases := []struct {
		name string
		f    LaunchFacts
		want LaunchOutcome
	}{
		{"flag off bare launch is today",
			LaunchFacts{Desired: running},
			LaunchShellPlain},
		{"flag on bare launch delegates",
			LaunchFacts{Enabled: true,
				Desired: running},
			LaunchDelegated},
		{"flag on intent launch delegates",
			LaunchFacts{Enabled: true,
				Args:    []string{"--search"},
				Desired: running},
			LaunchDelegated},
		{"flag on supervisor already running delegates",
			LaunchFacts{Enabled: true,
				SupervisorRunning: true,
				Desired:           running},
			LaunchDelegated},
		{"supervised env launches shell direct",
			LaunchFacts{Enabled: true,
				SupervisedEnv: true,
				Desired:       running},
			LaunchShellSupervised},
		{"staged updater always plain",
			LaunchFacts{Enabled: true,
				SupervisorRunning: true,
				Args: []string{"--apply-update",
					"--target", `C:\deck`},
				Desired: running},
			LaunchShellPlain},
		{"handoff successor supervised",
			LaunchFacts{Enabled: true,
				SupervisorRunning: true,
				Args: []string{"--shell-handoff",
					"1234"},
				Desired: running},
			LaunchShellSupervised},
		{"restart-after successor supervised",
			LaunchFacts{Enabled: true,
				SupervisorRunning: true,
				Args:              []string{"--restart-after", "9"},
				Desired:           running},
			LaunchShellSupervised},
		{"handoff successor flag off plain",
			LaunchFacts{
				Args:    []string{"--shell-handoff", "1"},
				Desired: running},
			LaunchShellPlain},
		{"update relaunch after handoff launches supervised",
			LaunchFacts{Enabled: true,
				SupervisorRunning: true,
				Desired:           running,
				HeartbeatSeen:     true,
				Heartbeat: ShellHeartbeat{
					State:      "exiting",
					ExitReason: "handoff"}},
			LaunchShellSupervised},
		{"handoff heartbeat but supervisor down delegates",
			LaunchFacts{Enabled: true,
				Desired:       running,
				HeartbeatSeen: true,
				Heartbeat: ShellHeartbeat{
					State:      "exiting",
					ExitReason: "handoff"}},
			LaunchDelegated},
	}
	for _, c := range cases {
		if got := JudgeLaunch(c.f); got != c.want {
			t.Errorf("%s: got %v want %v",
				c.name, got, c.want)
		}
	}
}

// quit-no-resurrect: desired=stopped survives manual
// launch, intent forwarding, and supervisor boot
// reconcile verdicts. resurrecting is tray start /
// start verb only.
func TestQuitNoResurrectThroughLaunch(t *testing.T) {
	stopped := Desired{Version: 1, Shell: "stopped",
		Daemon: "stopped", Supervisor: "quit"}
	// manual casu-deck.exe launch delegates to the
	// supervisor; it does not launch the shell and
	// JudgeLaunch has no desired write to make.
	if got := JudgeLaunch(LaunchFacts{
		Enabled: true, Desired: stopped,
	}); got != LaunchDelegated {
		t.Fatalf("manual launch after quit = %v, "+
			"want delegate (tray only)", got)
	}
	if got := JudgeLaunch(LaunchFacts{
		Enabled: true, Args: []string{"--search"},
		Desired: stopped,
	}); got != LaunchDelegated {
		t.Fatalf("intent launch after quit = %v, "+
			"want delegate", got)
	}
	// the queued intent drops against stopped desired.
	in := Intent{Kind: "shell-intent", Intent: "search",
		At: now.Format(time.RFC3339)}
	if v := JudgeIntent(in, stopped, "stopped",
		now); v != IntentDrop {
		t.Fatalf("intent vs stopped = %v, want drop", v)
	}
	// restart intents drop too: config-set while
	// stopped applies at next explicit start.
	in = Intent{Kind: "restart-daemon",
		At: now.Format(time.RFC3339)}
	if v := JudgeIntent(in, stopped, "stopped",
		now); v != IntentDrop {
		t.Fatalf("restart-daemon vs stopped = %v, "+
			"want drop", v)
	}
	// supervisor boot reconcile: nothing spawns.
	f := facts()
	f.Desired = "stopped"
	f.HeartbeatSeen = false
	if v := JudgeShell(f); v != Wait {
		t.Fatalf("boot shell verdict = %v, want wait", v)
	}
	if v := JudgeDaemon(DaemonFacts{
		Desired: "stopped", Now: now,
	}); v != DaemonWait {
		t.Fatalf("boot daemon verdict = %v, want wait", v)
	}
	// explicit start is the resurrection path.
	started := stopped
	started.Shell = "running"
	started.Supervisor = "running"
	in = Intent{Kind: "shell-intent", Intent: "show",
		At: now.Format(time.RFC3339)}
	if v := JudgeIntent(in, started, "running",
		now); v != IntentForward {
		t.Fatalf("intent vs running = %v, want forward", v)
	}
}

func TestJudgeIntentWaitExpireUnknown(t *testing.T) {
	d := DefaultDesired()
	in := Intent{Kind: "shell-intent", Intent: "search",
		At: now.Format(time.RFC3339)}
	if v := JudgeIntent(in, d, "starting",
		now); v != IntentWait {
		t.Fatalf("starting shell = %v, want wait", v)
	}
	in.At = now.Add(-2 * IntentExpiry).
		Format(time.RFC3339)
	if v := JudgeIntent(in, d, "running",
		now); v != IntentDrop {
		t.Fatalf("expired = %v, want drop", v)
	}
	in = Intent{Kind: "teleport",
		At: now.Format(time.RFC3339)}
	if v := JudgeIntent(in, d, "running",
		now); v != IntentDrop {
		t.Fatalf("unknown kind = %v, want drop", v)
	}
	in = Intent{Kind: "restart-daemon",
		At: now.Format(time.RFC3339)}
	if v := JudgeIntent(in, d, "stopped",
		now); v != IntentForward {
		t.Fatalf("restart-daemon = %v, want forward", v)
	}
}

func TestParseLaunchIntent(t *testing.T) {
	for args, want := range map[string]string{
		"":         "show",
		"--search": "search",
		"queue":    "queue",
		"--cheat":  "cheatsheet",
		"--bogus":  "show",
		"--kill":   "kill",
		"--quit":   "quit",
	} {
		var a []string
		if args != "" {
			a = []string{args}
		}
		if got := ParseLaunchIntent(a); got != want {
			t.Errorf("ParseLaunchIntent(%q) = %q, "+
				"want %q", args, got, want)
		}
	}
}

// adoption: unsupervised shell marks itself supervised
// in-process (tray stays the shell's); a shell that
// never answers restarts supervised; the budget names
// degraded instead of looping. desired stopped never
// adoption-restarts.
func TestJudgeAdoptShell(t *testing.T) {
	base := AdoptShellFacts{
		Desired: "running", Fresh: true, Now: now,
	}
	f := base
	f.Supervised = boolp(true)
	if v := JudgeAdoptShell(f); v != AdoptShellAsIs {
		t.Fatalf("supervised = %v, want as-is", v)
	}
	f = base
	f.SpawnedByUs = true
	if v := JudgeAdoptShell(f); v != AdoptShellAsIs {
		t.Fatalf("spawned by us = %v, want as-is", v)
	}
	// unsupervised: ask first.
	f = base
	f.Supervised = boolp(false)
	if v := JudgeAdoptShell(f); v != AdoptShellAsk {
		t.Fatalf("unsupervised = %v, want ask", v)
	}
	// pre-cutover heartbeat (field absent): ask too.
	f = base
	if v := JudgeAdoptShell(f); v != AdoptShellAsk {
		t.Fatalf("absent field = %v, want ask", v)
	}
	// within grace: keep asking.
	f.AskSince = now.Add(-AdoptGrace / 2)
	if v := JudgeAdoptShell(f); v != AdoptShellAsk {
		t.Fatalf("within grace = %v, want ask", v)
	}
	// grace expired, shell never answered: restart.
	f.AskSince = now.Add(-AdoptGrace - time.Second)
	if v := JudgeAdoptShell(f); v != AdoptShellRestart {
		t.Fatalf("grace expired = %v, want restart", v)
	}
	// budget spent: degraded named, no loop.
	f.Restarts = []time.Time{now, now, now}
	if v := JudgeAdoptShell(f); v != AdoptShellDegraded {
		t.Fatalf("budget spent = %v, want degraded", v)
	}
	// desired stopped: adoption never resurrects;
	// StopShell verdict owns the stop.
	f = base
	f.Desired = "stopped"
	f.Supervised = boolp(false)
	f.AskSince = now.Add(-time.Hour)
	if v := JudgeAdoptShell(f); v != AdoptShellAsIs {
		t.Fatalf("desired stopped = %v, want as-is", v)
	}
}

// adoption: daemon watchdog on or unreported earns
// one replacement; watchdog off adopts as-is.
func TestJudgeAdoptDaemon(t *testing.T) {
	base := AdoptDaemonFacts{
		Desired: "running", ProbeUp: true, Now: now,
	}
	f := base
	f.WatchdogEnabled = boolp(false)
	if v := JudgeAdoptDaemon(f); v != AdoptDaemonAsIs {
		t.Fatalf("watchdog off = %v, want as-is", v)
	}
	f = base
	f.SpawnedByUs = true
	f.WatchdogEnabled = boolp(true)
	if v := JudgeAdoptDaemon(f); v != AdoptDaemonAsIs {
		t.Fatalf("spawned by us = %v, want as-is", v)
	}
	f = base
	f.WatchdogEnabled = boolp(true)
	if v := JudgeAdoptDaemon(f); v != AdoptDaemonRestart {
		t.Fatalf("watchdog on = %v, want restart", v)
	}
	f = base // pre-cutover daemon: field absent
	if v := JudgeAdoptDaemon(f); v != AdoptDaemonRestart {
		t.Fatalf("unreported = %v, want restart", v)
	}
	f.Restarts = []time.Time{now, now, now}
	if v := JudgeAdoptDaemon(f); v != AdoptDaemonDegraded {
		t.Fatalf("budget spent = %v, want degraded", v)
	}
	f = base
	f.Desired = "stopped"
	f.WatchdogEnabled = boolp(true)
	if v := JudgeAdoptDaemon(f); v != AdoptDaemonAsIs {
		t.Fatalf("desired stopped = %v, want as-is", v)
	}
}

func TestIntentRoundTrip(t *testing.T) {
	dir := t.TempDir()
	if _, ok := ReadIntent(dir, "restart-daemon"); ok {
		t.Fatal("absent intent must not read")
	}
	in := Intent{Kind: "restart-daemon", Writer: "cli"}
	if err := WriteIntent(dir, in, now); err != nil {
		t.Fatal(err)
	}
	got, ok := ReadIntent(dir, "restart-daemon")
	if !ok || got.Kind != "restart-daemon" ||
		got.At == "" {
		t.Fatalf("intent round trip = %+v ok=%v", got, ok)
	}
	ClearIntent(dir, "restart-daemon")
	if _, ok := ReadIntent(dir, "restart-daemon"); ok {
		t.Fatal("cleared intent must not read")
	}
}

func TestLaunchOutcomeExitCodes(t *testing.T) {
	if LaunchDelegated.ExitCode() != 0 ||
		LaunchShellPlain.ExitCode() != 3 ||
		LaunchShellSupervised.ExitCode() != 4 {
		t.Fatal("launch exit codes drifted from " +
			"bootstrapper seam")
	}
}
