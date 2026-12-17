//go:build !windows

package daemon

// non-windows builds (tests, ci): no shell process
// identity; a stale heartbeat reads as a dead shell and
// relaunch is a plain detached exec.

import (
	"os"
	"os/exec"
	"syscall"
)

func shellProcessExe(pid int) (string, bool) {
	proc, err := os.FindProcess(pid)
	if err != nil {
		return "", false
	}
	if err := proc.Signal(syscall.Signal(0)); err != nil {
		return "", false
	}
	return "", true
}

func killShellProcess(pid int) {
	if proc, err := os.FindProcess(pid); err == nil {
		_ = proc.Kill()
	}
}

func detachShellCmd(cmd *exec.Cmd) {
	cmd.SysProcAttr = &syscall.SysProcAttr{Setsid: true}
}
