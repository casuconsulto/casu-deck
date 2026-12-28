package main

import (
	"strings"
	"testing"
)

// cutover seam: launch verb exit codes map to
// bootstrapper actions; unknown codes fall back to
// plain shell launch, never a bricked deck.
func TestActionForLaunchExit(t *testing.T) {
	for code, want := range map[int]launchAction{
		0:  actionDelegated,
		3:  actionLaunchShell,
		4:  actionLaunchShellSupervised,
		1:  actionLaunchShell,
		2:  actionLaunchShell,
		-1: actionLaunchShell,
	} {
		if got := actionForLaunchExit(code); got != want {
			t.Errorf("exit %d: got %v want %v",
				code, got, want)
		}
	}
}

func TestSupervisedEnvExactlyOnce(t *testing.T) {
	env := []string{"PATH=x", "CASU_SUPERVISOR=0"}
	got := strings.Join(supervisedEnv(env), ";")
	if strings.Count(got, "CASU_SUPERVISOR=") != 1 ||
		!strings.Contains(got, "CASU_SUPERVISOR=1") {
		t.Fatalf("supervised env = %s", got)
	}
}

// supervised spawn path never round-trips the verb:
// the supervisor spawned us, launch the shell.
func TestDelegateSupervisedEnvShortCircuits(t *testing.T) {
	t.Setenv("CASU_SUPERVISOR", "1")
	if got := delegateToSupervisor(t.TempDir(),
		nil); got != actionLaunchShellSupervised {
		t.Fatalf("supervised env = %v", got)
	}
}

// no supervisor exe beside the bootstrapper (partial
// install): plain shell launch, today's lifecycle.
func TestDelegateMissingSupervisorExe(t *testing.T) {
	t.Setenv("CASU_SUPERVISOR", "")
	if got := delegateToSupervisor(t.TempDir(),
		nil); got != actionLaunchShell {
		t.Fatalf("missing supervisor exe = %v", got)
	}
}
