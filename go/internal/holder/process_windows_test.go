//go:build windows

package holder

import (
	"os/exec"
	"testing"
)

// The brain is a console-subsystem exe spawned by a
// no-console holder: without CREATE_NO_WINDOW Windows
// allocates it a persistent terminal (oz dec 28 2026).
func TestHideBrainCmdNoWindow(t *testing.T) {
	cmd := exec.Command("casu-daemon.exe", "daemon")
	hideBrainCmd(cmd)
	if cmd.SysProcAttr == nil {
		t.Fatal("SysProcAttr nil")
	}
	if cmd.SysProcAttr.CreationFlags&createNoWindow == 0 {
		t.Fatalf("CreationFlags %#x missing CREATE_NO_WINDOW",
			cmd.SysProcAttr.CreationFlags)
	}
	const detachedProcess = 0x00000008
	if cmd.SysProcAttr.CreationFlags&detachedProcess != 0 {
		t.Fatalf("CreationFlags %#x has DETACHED_PROCESS, "+
			"which nullifies CREATE_NO_WINDOW",
			cmd.SysProcAttr.CreationFlags)
	}
	if !cmd.SysProcAttr.HideWindow {
		t.Fatal("HideWindow false")
	}
}
