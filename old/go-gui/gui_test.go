package gui

import "testing"

func TestSnapAnchors(t *testing.T) {
	work := Rect{0, 0, 1920, 1040}
	cases := []struct {
		win    Rect
		anchor string
		x, y   int32
	}{
		{Rect{1200, 900, 1840, 964}, "bottom-right", 1280, 976},
		{Rect{640, 900, 1280, 964}, "bottom-center", 640, 976},
		{Rect{10, 10, 650, 74}, "top-left", 0, 0},
		{Rect{10, 500, 650, 564}, "middle-left", 0, 488},
	}
	for _, c := range cases {
		x, y, anchor := Snap(c.win, work)
		if anchor != c.anchor || x != c.x || y != c.y {
			t.Errorf("Snap(%v) = %d,%d,%s want %d,%d,%s", c.win, x, y, anchor, c.x, c.y, c.anchor)
		}
	}
}

func TestCheatsheetBindPresent(t *testing.T) {
	found := false
	for _, b := range Binds {
		if b.Keys == "ctrl+alt+/" && b.Cmd == "cheatsheet" {
			found = true
		}
	}
	if !found {
		t.Fatal("ctrl+alt+/ cheatsheet bind missing")
	}
}
