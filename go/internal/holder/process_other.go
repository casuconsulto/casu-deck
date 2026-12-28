//go:build !windows

package holder

import "os/exec"

// hideBrainCmd: windows-only concern (console window
// allocation); see process_windows.go.
func hideBrainCmd(cmd *exec.Cmd) {}
