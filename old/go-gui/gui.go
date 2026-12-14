// Package gui: sleek anchored bar client of the daemon local
// protocol (docs/local-protocol.md). native win32 via syscall --
// no cgo, cross-compiles CGO_ENABLED=0, full control of anchor /
// alt-drag snap / global hotkeys / tray that fyne/giu/gio don't
// expose. fyne (cgo+gl, slow build) and giu (cgo imgui) evaluated
// and rejected for a bar; gio can't set window position/topmost.
package gui

type Bind struct{ Keys, Cmd, Desc string }

var Binds = []Bind{
	{"ctrl+win+kp6", "next", "next track"},
	{"ctrl+win+kp4", "prev", "previous track"},
	{"ctrl+win+kp5", "toggle", "play/pause"},
	{"ctrl+win+kp0", "stop", "stop"},
	{"ctrl+win+kp*", "shuffle", "toggle shuffle"},
	{"ctrl+win+kp+", "repeat", "cycle repeat"},
	{"ctrl+win+kpenter", "search", "search popup"},
	{"ctrl+win+kp/", "showhide", "show/hide bar"},
	{"ctrl+alt+kp.", "mute", "mute"},
	{"ctrl+alt+/", "cheatsheet", "keybind list"},
	{"ctrl+alt+win+space", "toggle", "play/pause"},
	{"ctrl+alt+win+right", "next", "next track"},
	{"ctrl+alt+win+left", "prev", "previous track"},
	{"ctrl+alt+win+up", "volup", "volume up"},
	{"ctrl+alt+win+down", "voldown", "volume down"},
	{"ctrl+alt+win+m", "mute", "mute"},
	{"ctrl+alt+win+f", "search", "search popup"},
	{"ctrl+alt+win+h", "showhide", "show/hide bar"},
}

type Rect struct{ L, T, R, B int32 }

func (r Rect) W() int32 { return r.R - r.L }
func (r Rect) H() int32 { return r.B - r.T }

// AnchorPos: position for a named anchor inside work area.
func AnchorPos(anchor string, w, h int32, work Rect) (int32, int32) {
	x := work.R - w // right default
	y := work.B - h // bottom default
	switch anchor {
	case "bottom-left", "middle-left", "top-left", "left-center":
		x = work.L
	case "bottom-center", "top-center", "middle-center", "center":
		x = work.L + (work.W()-w)/2
	}
	switch anchor {
	case "top-left", "top-center", "top-right":
		y = work.T
	case "middle-left", "middle-center", "middle-right", "left-center", "right-center", "center":
		y = work.T + (work.H()-h)/2
	}
	return x, y
}

// Snap: nearest corner/edge-center for a dragged window rect.
func Snap(win, work Rect) (int32, int32, string) {
	cx := float64(win.L+win.W()/2-work.L) / float64(max32(work.W(), 1))
	cy := float64(win.T+win.H()/2-work.T) / float64(max32(work.H(), 1))
	vert, horiz := "middle", "center"
	if cy < 0.33 {
		vert = "top"
	} else if cy > 0.67 {
		vert = "bottom"
	}
	if cx < 0.33 {
		horiz = "left"
	} else if cx > 0.67 {
		horiz = "right"
	}
	anchor := vert + "-" + horiz
	x, y := AnchorPos(anchor, win.W(), win.H(), work)
	return x, y, anchor
}

func max32(a, b int32) int32 {
	if a > b {
		return a
	}
	return b
}
