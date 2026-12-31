//go:build !windows

package supervisor

// Non-windows builds (tests, ci): process identity via
// /proc where present, no shell pipe. single
// instance is the cross-session lock file (lock.go). The tray is windows-only; the reconcile
// logic is platform-free and tested here.

import (
	"os"
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
	"syscall"
)

func processExe(pid int) (string, bool) {
	proc, err := os.FindProcess(pid)
	if err != nil || proc.Signal(syscall.Signal(0)) != nil {
		return "", false
	}
	path, err := os.Readlink(filepath.Join(
		"/proc", strconv.Itoa(pid), "exe"))
	if err != nil {
		return "", true
	}
	return strings.TrimSuffix(path, " (deleted)"), true
}

func killProcess(pid int) {
	if proc, err := os.FindProcess(pid); err == nil {
		_ = proc.Kill()
	}
}

func detachCmd(cmd *exec.Cmd) {
	cmd.SysProcAttr = &syscall.SysProcAttr{Setsid: true}
}

func daemonProcesses(dir string) []int {
	entries, err := os.ReadDir("/proc")
	if err != nil {
		return nil
	}
	var pids []int
	for _, e := range entries {
		pid, err := strconv.Atoi(e.Name())
		if err != nil || pid == os.Getpid() {
			continue
		}
		if path, alive := processExe(pid); alive &&
			IsDaemonExePath(path, dir) {
			pids = append(pids, pid)
		}
	}
	return pids
}

func sendShellIntent(intent string) bool { return false }

func supervisorRunningLegacy() bool { return false }
