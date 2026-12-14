package main

import "testing"

// regression dec 13 2026: windows double-click (no args) panicked
// slice bounds [1:0]. no args now routes to headless daemon.
func TestNoArgsDoubleClick(t *testing.T) {
	if got := subArgs(nil); got != nil {
		t.Fatalf("subArgs(nil) = %v, want nil", got)
	}
	if got := subArgs([]string{}); got != nil {
		t.Fatalf("subArgs(empty) = %v, want nil", got)
	}
	if route(nil) != "daemon" || route([]string{}) != "daemon" {
		t.Fatal("no args must route to daemon")
	}
	if route([]string{"daemon"}) != "daemon" {
		t.Fatal("daemon verb misrouted")
	}
	if route([]string{"tui"}) != "tui" {
		t.Fatal("tui verb misrouted")
	}
	// go gui stripped dec 13 2026: ui is a driver error now,
	// pointing at the wpf client.
	if route([]string{"ui"}) != "driver" {
		t.Fatal("ui verb must not route to a go gui")
	}
}
