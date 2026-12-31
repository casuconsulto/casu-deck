package main

// supervisor cutover delegation (dec 28 2026): when
// [hub] supervisor_enabled=true, casu-supervisor.exe
// owns shell+daemon lifecycle (the shell keeps its
// tray; the supervisor tray is rescue-only), so an
// ordinary casu-deck.exe launch delegates to it
// instead of launching the shell directly. the
// decision itself lives in the supervisor
// (`casu-supervisor launch <args>`, internal/supervisor
// cutover.go dispatch table); this file is only the
// bootstrapper side of the seam:
//
//	exit 0  delegated: supervisor running (or alive
//	        and claiming), intent queued, desired
//	        flipped to running -- launch is explicit
//	        user intent and resurrects a quit deck
//	        (oz dec 30 2026); bootstrapper exits 0.
//	exit 3  launch the shell plain, as today
//	        (flag off, staged updater, fallback).
//	exit 4  launch the shell supervised
//	        (CASU_SUPERVISOR=1): handoff successor
//	        while the supervisor owns lifecycle.
//
// anything else -- supervisor exe missing, verb
// failure, timeout -- falls back to launching the
// shell plain and logs it by name: a broken supervisor
// must not brick the deck launch. CASU_SUPERVISOR=1
// inherited means the supervisor (or a supervised
// predecessor) spawned us: launch the shell directly,
// no verb round-trip.

import (
	"bytes"
	"context"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"time"
)

const supervisorExeName = "casu-supervisor.exe"

// launchAction is the bootstrapper's next step.
type launchAction int

const (
	actionLaunchShell launchAction = iota
	actionDelegated
	actionLaunchShellSupervised
)

// launchExitActions maps the launch verb's exit codes
// (supervisor.LaunchOutcome.ExitCode) to actions.
// unmapped codes fall back to plain shell launch.
var launchExitActions = map[int]launchAction{
	0: actionDelegated,
	3: actionLaunchShell,
	4: actionLaunchShellSupervised,
}

func actionForLaunchExit(code int) launchAction {
	if action, ok := launchExitActions[code]; ok {
		return action
	}
	return actionLaunchShell
}

// delegateToSupervisor asks casu-supervisor.exe what
// this launch should do. supervisedEnv short-circuits:
// we are already the supervised spawn path.
func delegateToSupervisor(dir string,
	args []string) launchAction {
	if os.Getenv("CASU_SUPERVISOR") == "1" {
		return actionLaunchShellSupervised
	}
	exe := filepath.Join(dir, supervisorExeName)
	if _, err := os.Stat(exe); err != nil {
		return actionLaunchShell
	}
	// verb timeout must exceed the supervisor's
	// claim wait (SupervisorClaimWait, 20s): killing
	// the verb mid-claim and plain-launching the shell
	// beside a starting supervisor is the duplicate-
	// tray fight (dec 30 2026).
	ctx, cancel := context.WithTimeout(
		context.Background(), 30*time.Second)
	defer cancel()
	verbArgs := append([]string{"launch"}, args...)
	cmd := exec.CommandContext(ctx, exe, verbArgs...)
	cmd.Dir = dir
	var stderr bytes.Buffer
	cmd.Stderr = &stderr
	err := cmd.Run()
	code := 0
	if err != nil {
		if ee, ok := err.(*exec.ExitError); ok {
			code = ee.ExitCode()
		} else {
			logLine(dir, "supervisor launch verb "+
				"failed ("+err.Error()+
				"); launching shell plain")
			return actionLaunchShell
		}
	}
	action := actionForLaunchExit(code)
	detail := strings.TrimSpace(stderr.String())
	switch action {
	case actionDelegated:
		msg := "launch delegated to casu-supervisor" +
			" (args " + strings.Join(args, " ") + ")"
		if detail != "" {
			// e.g. supervisor alive but slow to
			// claim the lock; still delegated.
			msg += "; " + detail
		}
		logLine(dir, msg)
	case actionLaunchShellSupervised:
		logLine(dir, "launching shell supervised "+
			"(supervisor owns lifecycle)")
	default:
		if detail != "" {
			logLine(dir, "supervisor launch: "+
				detail+"; launching shell plain")
		}
	}
	return action
}

// supervisedEnv returns env with CASU_SUPERVISOR=1 set
// exactly once.
func supervisedEnv(env []string) []string {
	out := make([]string, 0, len(env)+1)
	for _, kv := range env {
		if strings.HasPrefix(kv, "CASU_SUPERVISOR=") {
			continue
		}
		out = append(out, kv)
	}
	return append(out, "CASU_SUPERVISOR=1")
}
