//go:build windows

package supervisor

import (
	"os/exec"
	"testing"
)

// oz dec 28 2026: tray "start daemon" popped a
// persistent terminal. The daemon is console-subsystem
// and this supervisor has no console, so Windows
// allocates the child one unless CREATE_NO_WINDOW.
// DETACHED_PROCESS must not ride along: it makes
// CREATE_NO_WINDOW ignored.
func TestDetachCmdNoWindow(t *testing.T) {
	cmd := exec.Command("casu-daemon.exe", "daemon")
	detachCmd(cmd)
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
