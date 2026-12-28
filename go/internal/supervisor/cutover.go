package supervisor

// cutover: how the supervisor gets started at all, and
// how it adopts a shell/daemon that predate it.
//
// self-start has exactly two sanctioned paths, both
// ending here:
//   - casu-deck.exe (bootstrapper) delegates every
//     ordinary launch to `casu-supervisor launch <args>`;
//     the launch verb decides (dispatch table below) and
//     either starts the supervisor, forwards an intent
//     to the running one, or tells the bootstrapper to
//     launch the shell itself (flag off, handoff
//     successor, staged updater).
//   - hub_config_set flipping supervisor_enabled=true
//     in the shell: daemon restarts once (restart tier,
//     new daemon has its shell watchdog off by config),
//     then the shell launches casu-supervisor.exe.
//
// manual launch semantics (decided, tested): launching
// casu-deck.exe is not a resurrection. desired=stopped
// (tray quit / shell quit persisted it) survives every
// auto-start path here, including a manual double-click
// and the login run key -- the two are indistinguishable
// at the bootstrapper, so neither overrides. a manual
// launch starts the supervisor (rescue tray appears
// while the shell is stopped) and forwards its intent
// only if the shell is desired running; resurrecting
// is the rescue-tray start toggle or
// `casu-supervisor start shell`, both explicit.
//
// adoption: a shell that predates the supervisor keeps
// its tray (it always does) but autolaunches the
// daemon; a daemon that predates it may still run its
// shell watchdog. neither is adopted as-is. the shell
// is asked to mark itself supervised in-process
// (adopt-supervised intent: heartbeat supervised=true,
// lifecycle + daemon autolaunch owned by the
// supervisor, tray untouched, no restart, state kept;
// the supervisor rescue icon hides once the shell
// reports tray_present); a shell that never answers
// (pre-cutover build) is restarted supervised after a
// grace. the daemon reports its
// watchdog state in its status payload; watchdog on
// or unreported (pre-cutover build) earns one graceful
// restart into a supervisor-spawned daemon. both
// adoption restarts are budgeted: past the cap the
// tray names the degraded state instead of looping.

import (
	"encoding/json"
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"time"

	"laplaya/internal/config"
)

const (
	// AdoptGrace: how long an unsupervised adopted
	// shell gets to answer adopt-supervised (heartbeat
	// supervised=true) before it is restarted supervised.
	AdoptGrace = 20 * time.Second
	// IntentExpiry: a queued intent older than this is
	// dropped, never delivered late to a shell that
	// started for unrelated reasons.
	IntentExpiry = 90 * time.Second
	// adoption restart budget, same shape as the
	// crash-loop cap.
	AdoptMaxRestarts = 3
)

// LaunchOutcome is what the bootstrapper does next.
// exit codes are the seam with go/cmd/bootstrapper;
// keep both sides named, never bare numbers there.
type LaunchOutcome int

const (
	// LaunchDelegated: supervisor running (started or
	// already), intent queued; bootstrapper exits 0.
	LaunchDelegated LaunchOutcome = iota
	// LaunchShellPlain: bootstrapper launches the shell
	// as today (flag off / staged updater / fallback).
	LaunchShellPlain
	// LaunchShellSupervised: bootstrapper launches the
	// shell with CASU_SUPERVISOR=1 (handoff successor
	// while the supervisor owns lifecycle).
	LaunchShellSupervised
)

// ExitCode maps the outcome onto the launch verb's
// process exit code.
func (o LaunchOutcome) ExitCode() int {
	switch o {
	case LaunchDelegated:
		return 0
	case LaunchShellPlain:
		return 3
	case LaunchShellSupervised:
		return 4
	}
	return 3
}

// LaunchFacts are the inputs to the launch decision:
// facts only, the table decides.
type LaunchFacts struct {
	Enabled           bool // [hub] supervisor_enabled effective
	SupervisedEnv     bool // CASU_SUPERVISOR=1 inherited
	Args              []string
	SupervisorRunning bool
	Desired           Desired
	Heartbeat         ShellHeartbeat
	HeartbeatSeen     bool
}

// argClass is the open set of launch argument shapes.
// new launch shapes register here; an unregistered arg
// is an intent arg (the shell's ParseIntent defaults
// unknown to show), never a silent fall-through to
// launching an unsupervised shell.
type argClass int

const (
	argIntent argClass = iota
	argApplyUpdate
	argHandoffSuccessor // --shell-handoff / --restart-after
)

var launchArgClasses = map[string]argClass{
	"--apply-update":  argApplyUpdate,
	"--shell-handoff": argHandoffSuccessor,
	"--restart-after": argHandoffSuccessor,
}

func classifyArgs(args []string) argClass {
	for _, a := range args {
		if class, ok := launchArgClasses[strings.ToLower(
			strings.TrimSpace(a))]; ok {
			return class
		}
	}
	return argIntent
}

// intentArgs mirrors the shell's ParseIntent table
// (wpf App.xaml.cs): second-instance launch args name
// a bar intent. dispatch table, same open-set rule.
var intentArgs = map[string]string{
	"--search": "search", "search": "search",
	"--queue": "queue", "queue": "queue",
	"--library": "library", "library": "library",
	"--pond": "pond", "pond": "pond",
	"--cheatsheet": "cheatsheet", "--cheat": "cheatsheet",
	"--keybinds": "cheatsheet", "cheatsheet": "cheatsheet",
	"--options": "options", "options": "options",
	"--eq": "eq", "eq": "eq",
	"--logs": "logs", "logs": "logs",
	"--audit": "audit", "audit": "audit",
	"--toggle": "toggle", "toggle": "toggle",
	"--kill": "kill", "kill": "kill",
	"--quit": "quit", "quit": "quit",
	"--show": "show", "show": "show",
}

// ParseLaunchIntent: first recognized intent arg wins;
// bare/unknown launch is show, exactly as the shell
// treats it today.
func ParseLaunchIntent(args []string) string {
	for _, a := range args {
		if intent, ok := intentArgs[strings.ToLower(
			strings.TrimSpace(a))]; ok {
			return intent
		}
	}
	return "show"
}

// JudgeLaunch is the pure launch decision.
//
//   - staged updater (--apply-update) always launches
//     the shell itself; it runs from staging and swaps
//     files, lifecycle ownership is not its business.
//   - handoff successor args launch the shell directly
//     (the supervisor is expecting this heartbeat, or
//     the relauncher waited for the old pid): supervised
//     when the env says so or the supervisor is running
//     with the flag on, plain otherwise.
//   - ordinary launch, flag off: plain shell, today.
//   - ordinary launch, flag on: delegate. the
//     supervisor starts if needed and the intent is
//     queued; desired state is never written here, so
//     desired=stopped cannot be overridden by launching.
//   - ordinary launch while the shell heartbeat says
//     exiting/handoff and desired is running: this is
//     the staged-update relaunch (bare casu-deck.exe
//     after the swap) or a restart relauncher that came
//     through the bootstrapper. the successor must
//     actually launch, supervised, or the supervisor
//     waits out the stale window before relaunching.
func JudgeLaunch(f LaunchFacts) LaunchOutcome {
	switch classifyArgs(f.Args) {
	case argApplyUpdate:
		return LaunchShellPlain
	case argHandoffSuccessor:
		if f.SupervisedEnv ||
			(f.Enabled && f.SupervisorRunning) {
			return LaunchShellSupervised
		}
		return LaunchShellPlain
	}
	if f.SupervisedEnv {
		// spawned by the supervisor, or a successor
		// inheriting its env: launch the shell.
		return LaunchShellSupervised
	}
	if !f.Enabled {
		return LaunchShellPlain
	}
	if f.HeartbeatSeen &&
		f.Heartbeat.State == "exiting" &&
		f.Heartbeat.ExitReason == "handoff" &&
		f.Desired.Shell == "running" &&
		f.SupervisorRunning {
		return LaunchShellSupervised
	}
	return LaunchDelegated
}

// Intent is one queued request for the running
// supervisor, written by the launch verb (shell
// intents) or the intent verb (restart-daemon from a
// supervised shell's config-set). one file per kind,
// latest wins within a kind: intents are gestures,
// not a queue of record, and a launch show must never
// overwrite a queued daemon restart.
type Intent struct {
	Kind   string `json:"kind"` // shell-intent | restart-daemon | restart-shell
	Intent string `json:"intent,omitempty"`
	Writer string `json:"writer,omitempty"`
	At     string `json:"at,omitempty"`
}

func IntentPath(cacheDir, kind string) string {
	return filepath.Join(cacheDir,
		"casu-supervisor-intent-"+kind+".json")
}

// IntentKinds: the registered intent kinds, for the
// CLI verb to refuse unknown kinds by name.
func IntentKinds() []string {
	kinds := make([]string, 0, len(intentKinds))
	for kind := range intentKinds {
		kinds = append(kinds, kind)
	}
	return kinds
}

func WriteIntent(cacheDir string, in Intent,
	now time.Time) error {
	in.At = now.UTC().Format(time.RFC3339)
	b, err := json.MarshalIndent(in, "", "  ")
	if err != nil {
		return err
	}
	if err := os.MkdirAll(cacheDir, 0o755); err != nil {
		return err
	}
	tmp := IntentPath(cacheDir, in.Kind) + ".tmp"
	if err := os.WriteFile(tmp, append(b, '\n'), 0o644); err != nil {
		return err
	}
	return os.Rename(tmp, IntentPath(cacheDir, in.Kind))
}

func ReadIntent(cacheDir, kind string) (Intent, bool) {
	b, err := os.ReadFile(IntentPath(cacheDir, kind))
	if err != nil {
		return Intent{}, false
	}
	var in Intent
	if json.Unmarshal(b, &in) != nil || in.Kind == "" {
		return Intent{}, false
	}
	return in, true
}

func ClearIntent(cacheDir, kind string) {
	_ = os.Remove(IntentPath(cacheDir, kind))
}

// IntentVerdict is the pure consume decision.
type IntentVerdict int

const (
	IntentWait    IntentVerdict = iota // shell starting: hold
	IntentForward                      // deliver now
	IntentDrop                         // stopped/expired/unknown: drop, logged
)

// intentKinds is the open set of intent kinds and the
// desired-state field each one may act on. an intent
// never resurrects a stopped component: restart-daemon
// against desired daemon=stopped drops, a shell intent
// against desired shell=stopped drops. unknown kinds
// drop loudly (caller logs the kind by name).
var intentKinds = map[string]func(Desired) string{
	"shell-intent":   func(d Desired) string { return d.Shell },
	"restart-shell":  func(d Desired) string { return d.Shell },
	"restart-daemon": func(d Desired) string { return d.Daemon },
}

func JudgeIntent(in Intent, d Desired,
	shellActual string, now time.Time) IntentVerdict {
	desiredOf, ok := intentKinds[in.Kind]
	if !ok {
		return IntentDrop
	}
	if at, err := time.Parse(time.RFC3339, in.At); err == nil &&
		now.Sub(at) > IntentExpiry {
		return IntentDrop
	}
	if desiredOf(d) != "running" {
		return IntentDrop
	}
	if in.Kind == "shell-intent" &&
		shellActual != "running" {
		// shell starting/handoff: hold the gesture
		// until it can land, expiry bounds the hold.
		return IntentWait
	}
	return IntentForward
}

// AdoptShellVerdict: what to do with a fresh-heartbeat
// shell the supervisor did not spawn supervised.
type AdoptShellVerdict int

const (
	AdoptShellAsIs     AdoptShellVerdict = iota // supervised heartbeat
	AdoptShellAsk                               // send adopt-supervised intent
	AdoptShellRestart                           // grace expired: restart supervised
	AdoptShellDegraded                          // budget spent: name it, stop
)

type AdoptShellFacts struct {
	Desired     string
	Fresh       bool      // heartbeat fresh + pid identity
	Supervised  *bool     // heartbeat supervised; nil = pre-cutover build
	SpawnedByUs bool      // our bootstrapper child (env supervised)
	AskSince    time.Time // first adopt ask for this pid; zero = none
	Restarts    []time.Time
	Now         time.Time
}

func JudgeAdoptShell(f AdoptShellFacts) AdoptShellVerdict {
	if f.Desired != "running" || !f.Fresh || f.SpawnedByUs {
		return AdoptShellAsIs
	}
	if f.Supervised != nil && *f.Supervised {
		return AdoptShellAsIs
	}
	if f.AskSince.IsZero() ||
		f.Now.Sub(f.AskSince) < AdoptGrace {
		return AdoptShellAsk
	}
	if cappedAt(f.Restarts, f.Now) {
		return AdoptShellDegraded
	}
	return AdoptShellRestart
}

// AdoptDaemonVerdict mirrors the shell side for the
// daemon shell-watchdog.
type AdoptDaemonVerdict int

const (
	AdoptDaemonAsIs AdoptDaemonVerdict = iota
	AdoptDaemonRestart
	AdoptDaemonDegraded
)

type AdoptDaemonFacts struct {
	Desired         string
	ProbeUp         bool
	SpawnedByUs     bool
	WatchdogEnabled *bool // status payload; nil = pre-cutover daemon
	Restarts        []time.Time
	Now             time.Time
}

func JudgeAdoptDaemon(f AdoptDaemonFacts) AdoptDaemonVerdict {
	if f.Desired != "running" || !f.ProbeUp ||
		f.SpawnedByUs {
		return AdoptDaemonAsIs
	}
	if f.WatchdogEnabled != nil && !*f.WatchdogEnabled {
		return AdoptDaemonAsIs
	}
	// watchdog on, or unreported by a daemon that
	// predates the field: double supervision until it
	// is replaced by a supervisor-spawned daemon.
	if cappedAt(f.Restarts, f.Now) {
		return AdoptDaemonDegraded
	}
	return AdoptDaemonRestart
}

// Launch is the `casu-supervisor launch <args>` verb
// the bootstrapper delegates to. it returns the
// outcome; the caller maps it to the exit code. on
// delegate it queues the intent and makes sure a
// supervisor is running, spawning one detached if
// needed. desired state is read, never written.
func Launch(cfg *config.Config, args []string,
	now time.Time) (LaunchOutcome, error) {
	desired, _ := ReadDesired(cfg.CacheDir)
	hb, hbSeen := ReadShellHeartbeat(cfg.CacheDir)
	facts := LaunchFacts{
		Enabled:           cfg.SupervisorEnabledEffective(),
		SupervisedEnv:     os.Getenv("CASU_SUPERVISOR") == "1",
		Args:              args,
		SupervisorRunning: supervisorRunning(cfg.CacheDir),
		Desired:           desired,
		Heartbeat:         hb,
		HeartbeatSeen:     hbSeen,
	}
	outcome := JudgeLaunch(facts)
	if outcome != LaunchDelegated {
		return outcome, nil
	}
	intent := Intent{
		Kind:   "shell-intent",
		Intent: ParseLaunchIntent(args),
		Writer: "bootstrapper-launch",
	}
	if err := WriteIntent(cfg.CacheDir, intent, now); err != nil {
		return LaunchShellPlain,
			fmt.Errorf("queue launch intent: %w", err)
	}
	if facts.SupervisorRunning {
		return LaunchDelegated, nil
	}
	if err := spawnSupervisor(cfg); err != nil {
		// supervisor will not start: fall back to
		// today's lifecycle rather than a deck that
		// does not launch at all. the bootstrapper
		// logs the fallback by name.
		ClearIntent(cfg.CacheDir, intent.Kind)
		return LaunchShellPlain, err
	}
	return LaunchDelegated, nil
}

// spawnSupervisor starts `casu-supervisor run` detached
// and waits briefly for it to claim the single-instance
// lock, so the bootstrapper exit means the supervisor
// actually exists.
func spawnSupervisor(cfg *config.Config) error {
	self, err := os.Executable()
	if err != nil {
		return err
	}
	cmd := exec.Command(self, "run")
	cmd.Dir = cfg.Dir
	detachCmd(cmd)
	if err := cmd.Start(); err != nil {
		return fmt.Errorf("spawn supervisor: %w", err)
	}
	go func() { _ = cmd.Wait() }()
	deadline := time.Now().Add(5 * time.Second)
	for time.Now().Before(deadline) {
		if supervisorRunning(cfg.CacheDir) {
			return nil
		}
		time.Sleep(100 * time.Millisecond)
	}
	return fmt.Errorf(
		"supervisor spawned pid %d but did not claim "+
			"the single-instance lock in 5s",
		cmd.Process.Pid)
}
