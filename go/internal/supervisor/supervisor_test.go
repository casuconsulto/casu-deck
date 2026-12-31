package supervisor

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

var now = time.Date(2026, 12, 27, 22, 0, 0, 0, time.UTC)

func hb(state, reason string, age time.Duration) ShellHeartbeat {
	return ShellHeartbeat{
		State: state, ExitReason: reason, Pid: 4242,
		UpdatedAt: now.Add(-age).Format(time.RFC3339),
	}
}

func facts() ShellFacts {
	return ShellFacts{
		Desired: "running", StaleSecs: 75, Now: now,
		HeartbeatSeen: true, AgeKnown: true,
	}
}

func TestJudgeShellKill9SelfHeals(t *testing.T) {
	f := facts()
	f.Heartbeat = hb("running", "", 90*time.Second)
	f.HeartbeatAge = 90 * time.Second
	f.Armed = true
	f.ShellPidAlive = false // kill -9: pid gone
	if v := JudgeShell(f); v != RelaunchShell {
		t.Fatalf("kill -9 verdict = %v, want relaunch", v)
	}
}

func TestJudgeShellHungArmedRelaunches(t *testing.T) {
	f := facts()
	f.Heartbeat = hb("running", "", 90*time.Second)
	f.HeartbeatAge = 90 * time.Second
	f.Armed = true
	f.ShellPidAlive = true // hung: actor kills on identity
	if v := JudgeShell(f); v != RelaunchShell {
		t.Fatalf("hung verdict = %v, want relaunch", v)
	}
}

func TestJudgeShellTrayQuitDoesNotRelaunch(t *testing.T) {
	f := facts()
	f.Heartbeat = hb("exiting", "quit", time.Second)
	f.HeartbeatAge = time.Second
	f.Armed = true
	if v := JudgeShell(f); v != TranslateQuit {
		t.Fatalf("quit verdict = %v, want translate", v)
	}
	// after translation desired=stopped: no spawn, no stop
	f.Desired = "stopped"
	if v := JudgeShell(f); v != Wait {
		t.Fatalf("quit+stopped verdict = %v, want wait", v)
	}
	// explicit tray start after quit spawns past exit file
	f.Desired = "running"
	f.ExitTranslatedFor = f.Heartbeat.UpdatedAt
	if v := JudgeShell(f); v != SpawnShell {
		t.Fatalf("start-after-quit verdict = %v, want spawn", v)
	}
}

func TestJudgeShellHandoffSuccessor(t *testing.T) {
	f := facts()
	f.Heartbeat = hb("exiting", "handoff", time.Second)
	f.HeartbeatAge = time.Second
	f.HandoffSince = now
	if v := JudgeShell(f); v != ExpectSuccessor {
		t.Fatalf("handoff verdict = %v, want expect", v)
	}
	// successor heartbeats fresh: adopt/arm
	f.Heartbeat = hb("running", "", 2*time.Second)
	f.Heartbeat.Pid = 5555
	f.HeartbeatAge = 2 * time.Second
	f.ShellPidAlive = true
	if v := JudgeShell(f); v != Arm {
		t.Fatalf("successor verdict = %v, want arm", v)
	}
	// successor then dies (stale, armed): relaunch
	f.HeartbeatAge = 90 * time.Second
	f.Armed = true
	f.ShellPidAlive = false
	if v := JudgeShell(f); v != RelaunchShell {
		t.Fatalf("successor-death verdict = %v, want relaunch", v)
	}
	// successor never arrives: grace expiry relaunches
	f.Heartbeat = hb("exiting", "handoff", 90*time.Second)
	f.HeartbeatAge = 90 * time.Second
	f.HandoffSince = now.Add(-90 * time.Second)
	f.Armed = false
	if v := JudgeShell(f); v != RelaunchShell {
		t.Fatalf("handoff-timeout verdict = %v, want relaunch", v)
	}
}

// update restart (oz dec 30 2026): shell exits
// handoff while our bootstrapper child still waits on
// it -- expect the successor, never relaunch over it
// or translate it. and a desired=running write newer
// than a quit exit heartbeat (launch flip) spawns
// past the exit instead of translating it back to
// stopped.
func TestJudgeShellUpdateHandoffAndLaunchFlip(t *testing.T) {
	f := facts()
	f.Heartbeat = hb("exiting", "handoff", time.Second)
	f.HeartbeatAge = time.Second
	f.ChildAlive = true // bootstrapper waiting old shell
	f.Armed = true
	if v := JudgeShell(f); v != ExpectSuccessor {
		t.Fatalf("handoff+child verdict = %v, "+
			"want expect successor", v)
	}
	// successor never arrives, child now gone: relaunch
	f.ChildAlive = false
	f.Heartbeat = hb("exiting", "handoff", 90*time.Second)
	f.HeartbeatAge = 90 * time.Second
	f.HandoffSince = now.Add(-90 * time.Second)
	if v := JudgeShell(f); v != RelaunchShell {
		t.Fatalf("handoff timeout verdict = %v, "+
			"want relaunch", v)
	}
	// quit exit, then launch flip writes desired
	// running after the exit heartbeat: spawn.
	f = facts()
	f.Heartbeat = hb("exiting", "quit", 10*time.Second)
	f.HeartbeatAge = 10 * time.Second
	f.DesiredUpdatedAt = now.Add(-5 * time.Second).
		Format(time.RFC3339Nano)
	if v := JudgeShell(f); v != SpawnShell {
		t.Fatalf("launch-flip-after-quit verdict = %v, "+
			"want spawn", v)
	}
	// same flip while bootstrapper child still dying:
	// wait, then spawn once it is gone (above).
	f.ChildAlive = true
	f.HeartbeatAge = time.Second
	f.Heartbeat = hb("exiting", "quit", time.Second)
	f.DesiredUpdatedAt = now.Format(time.RFC3339Nano)
	if v := JudgeShell(f); v != Wait {
		t.Fatalf("flip+child verdict = %v, want wait", v)
	}
	// desired write older than the quit exit: the
	// quit is the newer gesture, translate it.
	f.ChildAlive = false
	f.DesiredUpdatedAt = now.Add(-time.Hour).
		Format(time.RFC3339Nano)
	if v := JudgeShell(f); v != TranslateQuit {
		t.Fatalf("old-desired quit verdict = %v, "+
			"want translate", v)
	}
}

func TestJudgeShellCrashLoopCapDegraded(t *testing.T) {
	f := facts()
	f.Heartbeat = hb("running", "", 90*time.Second)
	f.HeartbeatAge = 90 * time.Second
	f.Armed = true
	f.Restarts = []time.Time{
		now.Add(-time.Minute), now.Add(-2 * time.Minute),
		now.Add(-3 * time.Minute)}
	if v := JudgeShell(f); v != CappedDegraded {
		t.Fatalf("cap verdict = %v, want capped", v)
	}
	// restarts outside the window do not cap
	f.Restarts = []time.Time{
		now.Add(-11 * time.Minute),
		now.Add(-12 * time.Minute),
		now.Add(-13 * time.Minute)}
	if v := JudgeShell(f); v != RelaunchShell {
		t.Fatalf("old-restarts verdict = %v, want relaunch", v)
	}
}

func TestJudgeShellColdAndDesiredStopped(t *testing.T) {
	f := facts()
	f.HeartbeatSeen = false
	if v := JudgeShell(f); v != SpawnShell {
		t.Fatalf("cold desired-running = %v, want spawn", v)
	}
	// live pre-supervisor shell, stale, never armed:
	// never double-spawn over it
	f.HeartbeatSeen = true
	f.Heartbeat = hb("running", "", 90*time.Second)
	f.HeartbeatAge = 90 * time.Second
	f.ShellPidAlive = true
	if v := JudgeShell(f); v != Wait {
		t.Fatalf("cold live shell = %v, want wait", v)
	}
	// desired stopped + alive: stop; + dead: wait
	f.Desired = "stopped"
	f.HeartbeatAge = time.Second
	if v := JudgeShell(f); v != StopShell {
		t.Fatalf("desired-stopped alive = %v, want stop", v)
	}
	f.ShellPidAlive = false
	f.Heartbeat = hb("exiting", "quit", time.Second)
	if v := JudgeShell(f); v != Wait {
		t.Fatalf("desired-stopped dead = %v, want wait", v)
	}
}

func TestJudgeShellRestartSuppressesQuitTranslate(t *testing.T) {
	f := facts()
	f.Heartbeat = hb("exiting", "quit", time.Second)
	f.HeartbeatAge = time.Second
	f.SuppressTranslate = true
	if v := JudgeShell(f); v != SpawnShell {
		t.Fatalf("restart exit = %v, want spawn", v)
	}
}

func TestJudgeDaemonWedged(t *testing.T) {
	base := DaemonFacts{Desired: "running", Now: now}
	// probe up: wait (adopt)
	f := base
	f.ProbeUp = true
	f.Processes = []int{111}
	if v := JudgeDaemon(f); v != DaemonWait {
		t.Fatalf("probe-up = %v, want wait", v)
	}
	// wedged adopted daemon: degraded, never auto-kill
	f = base
	f.Processes = []int{111}
	f.WedgedSince = now.Add(-time.Hour)
	if v := JudgeDaemon(f); v != DaemonWedgedDegraded {
		t.Fatalf("adopted wedge = %v, want degraded", v)
	}
	// wedged daemon we spawned past grace: kill+respawn
	f.SpawnedByUs = true
	f.ChildAlive = true
	if v := JudgeDaemon(f); v != DaemonKillWedged {
		t.Fatalf("spawned wedge = %v, want kill", v)
	}
	// within spawn grace: starting
	f.WedgedSince = time.Time{}
	f.SpawnGraceTill = now.Add(10 * time.Second)
	if v := JudgeDaemon(f); v != DaemonWait {
		t.Fatalf("starting = %v, want wait", v)
	}
	// down + desired running: spawn; capped: degraded
	f = base
	if v := JudgeDaemon(f); v != DaemonSpawn {
		t.Fatalf("down = %v, want spawn", v)
	}
	f.Restarts = []time.Time{now, now, now}
	if v := JudgeDaemon(f); v != DaemonCappedDegraded {
		t.Fatalf("daemon cap = %v, want capped", v)
	}
	// desired stopped + wedged processes: stop (kill path)
	f = base
	f.Desired = "stopped"
	f.Processes = []int{111}
	if v := JudgeDaemon(f); v != DaemonStop {
		t.Fatalf("stopped+wedged = %v, want stop", v)
	}
}

func TestDesiredRoundTripAndDefaults(t *testing.T) {
	dir := t.TempDir()
	d, present := ReadDesired(dir)
	if present || d.Shell != "running" ||
		d.Daemon != "running" {
		t.Fatalf("absent desired = %+v present=%v", d, present)
	}
	d.Shell = "stopped"
	d.Supervisor = "quit"
	if err := WriteDesired(dir, d, "tray", "quit",
		now); err != nil {
		t.Fatal(err)
	}
	got, present := ReadDesired(dir)
	if !present || got.Shell != "stopped" ||
		got.Supervisor != "quit" || got.Writer != "tray" {
		t.Fatalf("round trip = %+v present=%v", got, present)
	}
	// corrupt file falls back to defaults, not stopped
	if err := os.WriteFile(DesiredPath(dir),
		[]byte("{nope"), 0o644); err != nil {
		t.Fatal(err)
	}
	got, present = ReadDesired(dir)
	if present || got.Shell != "running" {
		t.Fatalf("corrupt desired = %+v present=%v",
			got, present)
	}
}

func TestDeathFactAppend(t *testing.T) {
	dir := t.TempDir()
	code := 1
	AppendDeathFact(dir, DeathFact{
		At: now.Format(time.RFC3339), Component: "shell",
		Pid: 42, ExitCode: &code, UptimeSecs: 12.5,
		Expected: false})
	b, err := os.ReadFile(filepath.Join(dir, DeathsFileName))
	if err != nil {
		t.Fatal(err)
	}
	if !strings.Contains(string(b), `"component":"shell"`) ||
		!strings.Contains(string(b), `"exit_code":1`) {
		t.Fatalf("death fact = %s", b)
	}
}

func TestMenuModelDynamicTogglesAndDegraded(t *testing.T) {
	shell := Component{Name: "shell", Desired: "running",
		Actual: "running"}
	daemon := Component{Name: "daemon", Desired: "stopped",
		Actual: "stopped"}
	items := MenuModel(shell, daemon, false)
	labels := map[string]string{}
	for _, it := range items {
		labels[it.ID] = it.Label
	}
	if labels["toggle-shell"] != "stop shell" ||
		labels["toggle-daemon"] != "start daemon" ||
		labels["restart-shell"] != "restart shell" ||
		labels["restart-daemon"] != "restart daemon" ||
		labels["quit"] != "quit casu-deck" {
		t.Fatalf("menu labels = %v", labels)
	}
	shell.Degraded = true
	shell.Actual = "degraded"
	shell.Note = "crash-loop cap (3 restarts/10m0s)"
	items = MenuModel(shell, daemon, false)
	if !strings.Contains(items[0].Label, "degraded") ||
		!strings.Contains(items[0].Label, "crash-loop") {
		t.Fatalf("degraded status = %q", items[0].Label)
	}
	if !strings.Contains(Tooltip(shell, daemon, false),
		"degraded") {
		t.Fatalf("tooltip = %q", Tooltip(shell, daemon, false))
	}
}

func TestIsDaemonExePath(t *testing.T) {
	dir := `C:\casu-deck`
	// filepath separators are platform-specific; build
	// candidate paths with the host separator and a
	// matching dir so the identity logic is what varies.
	dir = filepath.Join("install")
	for _, name := range []string{"casu-daemon.exe",
		"laplaya.exe", "casu-daemon.exe.bak",
		"casu-daemon.exe.old-520", "laplaya.exe.old-143"} {
		if !IsDaemonExePath(filepath.Join(dir, name), dir) {
			t.Fatalf("%s should match", name)
		}
	}
	for _, name := range []string{"casu-deck.exe",
		"casu-deck-shell.exe", "casu-supervisor.exe",
		"other.exe"} {
		if IsDaemonExePath(filepath.Join(dir, name), dir) {
			t.Fatalf("%s must not match", name)
		}
	}
	if IsDaemonExePath(
		filepath.Join("elsewhere", "casu-daemon.exe"), dir) {
		t.Fatal("other dir must not match")
	}
}

func TestMenuModelFlagOffNamesRollback(t *testing.T) {
	shell := Component{Name: "shell",
		Desired: "running", Actual: "running"}
	daemon := Component{Name: "daemon",
		Desired: "running", Actual: "running"}
	items := MenuModel(shell, daemon, true)
	if !strings.Contains(items[0].Label,
		"supervisor_enabled=false") ||
		!strings.Contains(items[0].Label, "quit") {
		t.Fatalf("flag-off status = %q", items[0].Label)
	}
	if !strings.Contains(Tooltip(shell, daemon, true),
		"supervisor_enabled=false") {
		t.Fatalf("flag-off tooltip = %q",
			Tooltip(shell, daemon, true))
	}
}

func TestTrayIconSourcesShellFirstNoBootstrapper(t *testing.T) {
	if len(TrayIconSources) == 0 ||
		TrayIconSources[0] != "casu-deck-shell.exe" {
		t.Fatalf("tray icon sources = %v, want shell exe first",
			TrayIconSources)
	}
	// go binaries carry no icon resource; extracting
	// from them is the stock-icon bug (dec 28 2026).
	for _, name := range TrayIconSources {
		switch name {
		case "casu-deck.exe", "casu-supervisor.exe",
			"casu-daemon.exe":
			t.Fatalf("%s has no icon resource, must not "+
				"be a tray icon source", name)
		}
	}
}
