//go:build windows

package daemon

// desktop presence idle signal (card bus): seconds since
// last user input, via GetLastInputInfo. Presence gates
// standing answers only; an idle desktop neither
// auto-answers nor blocks.

import (
	"syscall"
	"unsafe"
)

type lastInputInfo struct {
	cbSize uint32
	dwTime uint32
}

var (
	user32DLL          = syscall.NewLazyDLL("user32.dll")
	getLastInputInfoFn = user32DLL.NewProc("GetLastInputInfo")
	kernel32DLL        = syscall.NewLazyDLL("kernel32.dll")
	getTickCountFn     = kernel32DLL.NewProc("GetTickCount")
)

func idleSecs() int {
	info := lastInputInfo{cbSize: uint32(unsafe.Sizeof(lastInputInfo{}))}
	ok, _, _ := getLastInputInfoFn.Call(uintptr(unsafe.Pointer(&info)))
	if ok == 0 {
		return 0 // unknown: present (explicit answers unaffected)
	}
	tick, _, _ := getTickCountFn.Call()
	idleMs := uint32(tick) - info.dwTime
	return int(idleMs / 1000)
}
