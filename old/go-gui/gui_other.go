//go:build !windows

package gui

import (
	"fmt"
	"os"

	"laplaya/internal/config"
)

// Run: gui bar is win32; elsewhere tui is the client.
func Run(cfg *config.Config, args []string) int {
	fmt.Fprintln(os.Stderr, "gui bar is windows-only; use: laplaya tui")
	return 2
}
