//go:build windows

package daemon

// shell watchdog process identity/kill on windows: the
// pid in the heartbeat is only killed when its image
// path is exactly the shell exe we would relaunch.

import (
	"os/exec"
	"syscall"
	"unsafe"
)

const (
	processQueryLimitedInformation = 0x1000
	processTerminate               = 0x0001
	createNewProcessGroup          = 0x00000200
	createNoWindow                 = 0x08000000
)

var (
	queryFullProcessImageNameFn = kernel32DLL.NewProc(
		"QueryFullProcessImageNameW")
	openProcessFn      = kernel32DLL.NewProc("OpenProcess")
	terminateProcessFn = kernel32DLL.NewProc("TerminateProcess")
	closeHandleFn      = kernel32DLL.NewProc("CloseHandle")
)

func shellProcessExe(pid int) (string, bool) {
	h, _, _ := openProcessFn.Call(
		processQueryLimitedInformation, 0, uintptr(pid))
	if h == 0 {
		return "", false
	}
	defer closeHandleFn.Call(h)
	buf := make([]uint16, 1024)
	size := uint32(len(buf))
	ok, _, _ := queryFullProcessImageNameFn.Call(h, 0,
		uintptr(unsafe.Pointer(&buf[0])),
		uintptr(unsafe.Pointer(&size)))
	if ok == 0 {
		return "", true // alive, path unknown: never kill
	}
	return syscall.UTF16ToString(buf[:size]), true
}

func killShellProcess(pid int) {
	h, _, _ := openProcessFn.Call(
		processTerminate, 0, uintptr(pid))
	if h == 0 {
		return
	}
	defer closeHandleFn.Call(h)
	terminateProcessFn.Call(h, 1)
}

// CREATE_NO_WINDOW stands alone (ignored beside
// DETACHED_PROCESS): no console for the relaunched
// shell chain, ever (oz dec 28 2026 terminal pop).
func detachShellCmd(cmd *exec.Cmd) {
	cmd.SysProcAttr = &syscall.SysProcAttr{
		CreationFlags: createNewProcessGroup | createNoWindow,
		HideWindow:    true,
	}
}
