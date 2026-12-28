//go:build windows

package daemon

import (
	"os/exec"
	"testing"
)

// Watchdog relaunch must not allocate a console for
// the shell chain (oz dec 28 2026 terminal pop):
// CREATE_NO_WINDOW, and no DETACHED_PROCESS beside it
// (that combination ignores CREATE_NO_WINDOW).
func TestDetachShellCmdNoWindow(t *testing.T) {
	cmd := exec.Command("casu-deck.exe")
	detachShellCmd(cmd)
	if cmd.SysProcAttr == nil {
		t.Fatal("SysProcAttr nil")
	}
	flags := cmd.SysProcAttr.CreationFlags
	if flags&createNoWindow == 0 {
		t.Fatalf("CreationFlags %#x missing CREATE_NO_WINDOW", flags)
	}
	const detachedProcess = 0x00000008
	if flags&detachedProcess != 0 {
		t.Fatalf("CreationFlags %#x has DETACHED_PROCESS, "+
			"which nullifies CREATE_NO_WINDOW", flags)
	}
	if !cmd.SysProcAttr.HideWindow {
		t.Fatal("HideWindow false")
	}
}
