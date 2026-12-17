//go:build !windows

package daemon

// non-windows builds (tests, ci): no input-idle signal, the
// desktop surface reports present while the daemon runs.
func idleSecs() int { return 0 }
