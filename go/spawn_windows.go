//go:build windows

package main

// hideDaemonCmd: the tui-spawned daemon is a console
// exe whose output already goes to the daemon log
// file; it must not keep (or pop) a terminal window
// of its own once the tui exits (oz dec 28 2026).
// CREATE_NO_WINDOW allocates/inherits no console.

import (
	"os/exec"
	"syscall"
)

const createNoWindow = 0x08000000

func hideDaemonCmd(cmd *exec.Cmd) {
	cmd.SysProcAttr = &syscall.SysProcAttr{
		CreationFlags: createNoWindow,
		HideWindow:    true,
	}
}
