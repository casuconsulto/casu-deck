//go:build windows

package main

import (
	"os/exec"
	"testing"
)

// The tui-spawned daemon is a console exe writing to
// its log file; it must not pop/keep a terminal
// window (oz dec 28 2026).
func TestHideDaemonCmdNoWindow(t *testing.T) {
	cmd := exec.Command("casu-daemon.exe", "daemon")
	hideDaemonCmd(cmd)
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
