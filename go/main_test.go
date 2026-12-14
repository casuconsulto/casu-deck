package main

import "testing"

// regression dec 13 2026: windows double-click (no args) panicked
// slice bounds [1:0] at gui.Run(cfg, args[1:]).
func TestNoArgsDoubleClick(t *testing.T) {
	if got := subArgs(nil); got != nil {
		t.Fatalf("subArgs(nil) = %v, want nil", got)
	}
	if got := subArgs([]string{}); got != nil {
		t.Fatalf("subArgs(empty) = %v, want nil", got)
	}
	if got := subArgs([]string{"ui"}); len(got) != 0 {
		t.Fatalf("subArgs([ui]) = %v, want empty", got)
	}
	got := subArgs([]string{"ui", "--search"})
	if len(got) != 1 || got[0] != "--search" {
		t.Fatalf("subArgs([ui --search]) = %v", got)
	}
	// route must never need args[0] on empty input
	_ = route(nil)
	_ = route([]string{})
	if route([]string{"ui", "--cheatsheet"}) != "ui" {
		t.Fatal("ui verb misrouted")
	}
}
