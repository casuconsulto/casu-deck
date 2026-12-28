//go:build !windows

package main

import "os/exec"

// hideDaemonCmd: windows-only concern (console window
// allocation); see spawn_windows.go.
func hideDaemonCmd(cmd *exec.Cmd) {}
