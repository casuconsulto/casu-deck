package main

import (
	"syscall"
	"unsafe"
)

// gui subsystem binary: no console, so a failure dialog
// is the visible surface (log file carries the detail).
func messageBox(title, text string) {
	user32 := syscall.NewLazyDLL("user32.dll")
	proc := user32.NewProc("MessageBoxW")
	t, _ := syscall.UTF16PtrFromString(title)
	m, _ := syscall.UTF16PtrFromString(text)
	// MB_OK | MB_ICONERROR | MB_SETFOREGROUND
	proc.Call(0,
		uintptr(unsafe.Pointer(m)),
		uintptr(unsafe.Pointer(t)),
		0x10|0x10000)
}
