package daemon

import (
	"strconv"
	"strings"
)

// per-artifact versioning (docs/module-feed.md, oz dec 19
// 2026): the daemon owns its version stamp,
// 0.1.<daemon-input-commits>+build.<n>.<input-sha>, set by
// ci via -ldflags -X laplaya/internal/daemon.Version=...
// (deploy/component_versions.py). never the feed snapshot
// (global ci run number) -- that is not any component's
// version. dev builds report "dev".
var Version = "dev"

// HistoryURL is this artifact's own build history
// (path-filtered commit log), stamped by ci the same way.
var HistoryURL = ""

// componentBuildOf parses the +build.<n> counter out of a
// per-artifact stamp; 0 for dev/unstamped.
func componentBuildOf(stamp string) int {
	plus := strings.Index(stamp, "+")
	if plus < 0 {
		return 0
	}
	parts := strings.Split(stamp[plus+1:], ".")
	for i, p := range parts {
		if p == "build" && i+1 < len(parts) {
			n, err := strconv.Atoi(parts[i+1])
			if err == nil {
				return n
			}
		}
	}
	return 0
}
