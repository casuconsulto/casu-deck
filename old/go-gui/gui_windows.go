//go:build windows

package gui

import (
	"bufio"
	"fmt"
	"net"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"syscall"
	"time"
	"unsafe"

	"laplaya/internal/config"
	"laplaya/internal/daemon"
	"laplaya/internal/driver"
	"laplaya/internal/eq"
	"laplaya/internal/player"
)

var (
	user32   = syscall.NewLazyDLL("user32.dll")
	gdi32    = syscall.NewLazyDLL("gdi32.dll")
	shell32  = syscall.NewLazyDLL("shell32.dll")
	kernel32 = syscall.NewLazyDLL("kernel32.dll")

	pRegisterClassExW   = user32.NewProc("RegisterClassExW")
	pCreateWindowExW    = user32.NewProc("CreateWindowExW")
	pDefWindowProcW     = user32.NewProc("DefWindowProcW")
	pGetMessageW        = user32.NewProc("GetMessageW")
	pTranslateMessage   = user32.NewProc("TranslateMessage")
	pDispatchMessageW   = user32.NewProc("DispatchMessageW")
	pPostQuitMessage    = user32.NewProc("PostQuitMessage")
	pShowWindow         = user32.NewProc("ShowWindow")
	pUpdateWindow       = user32.NewProc("UpdateWindow")
	pDestroyWindow      = user32.NewProc("DestroyWindow")
	pSetWindowPos       = user32.NewProc("SetWindowPos")
	pGetWindowRect      = user32.NewProc("GetWindowRect")
	pInvalidateRect     = user32.NewProc("InvalidateRect")
	pBeginPaint         = user32.NewProc("BeginPaint")
	pEndPaint           = user32.NewProc("EndPaint")
	pFillRect           = user32.NewProc("FillRect")
	pDrawTextW          = user32.NewProc("DrawTextW")
	pSetTimer           = user32.NewProc("SetTimer")
	pRegisterHotKey     = user32.NewProc("RegisterHotKey")
	pUnregisterHotKey   = user32.NewProc("UnregisterHotKey")
	pGetAsyncKeyState   = user32.NewProc("GetAsyncKeyState")
	pSetCapture         = user32.NewProc("SetCapture")
	pReleaseCapture     = user32.NewProc("ReleaseCapture")
	pSystemParametersW  = user32.NewProc("SystemParametersInfoW")
	pMessageBoxW        = user32.NewProc("MessageBoxW")
	pPostMessageW       = user32.NewProc("PostMessageW")
	pSendMessageW       = user32.NewProc("SendMessageW")
	pSetForeground      = user32.NewProc("SetForegroundWindow")
	pGetWindowTextW     = user32.NewProc("GetWindowTextW")
	pSetWindowTextW     = user32.NewProc("SetWindowTextW")
	pCreatePopupMenu    = user32.NewProc("CreatePopupMenu")
	pAppendMenuW        = user32.NewProc("AppendMenuW")
	pTrackPopupMenu     = user32.NewProc("TrackPopupMenu")
	pDestroyMenu        = user32.NewProc("DestroyMenu")
	pGetCursorPos       = user32.NewProc("GetCursorPos")
	pLoadCursorW        = user32.NewProc("LoadCursorW")
	pLoadIconW          = user32.NewProc("LoadIconW")
	pSetFocus           = user32.NewProc("SetFocus")

	pCreateSolidBrush = gdi32.NewProc("CreateSolidBrush")
	pCreateFontW      = gdi32.NewProc("CreateFontW")
	pSelectObject     = gdi32.NewProc("SelectObject")
	pSetTextColor     = gdi32.NewProc("SetTextColor")
	pSetBkMode        = gdi32.NewProc("SetBkMode")
	pRectangle        = gdi32.NewProc("Rectangle")
	pDeleteObject     = gdi32.NewProc("DeleteObject")

	pShellNotifyIconW = shell32.NewProc("Shell_NotifyIconW")
	pFreeConsole      = kernel32.NewProc("FreeConsole")
	pGetModuleHandleW = kernel32.NewProc("GetModuleHandleW")
)

const (
	wsPopup        = 0x80000000
	wsVisible      = 0x10000000
	wsChild        = 0x40000000
	wsBorder       = 0x00800000
	wsExTopmost    = 0x00000008
	wsExToolwindow = 0x00000080
	swShow         = 5
	swHide         = 0
	hwndTopmost    = ^uintptr(0) // -1
	swpNoSize      = 0x0001
	swpNoMove      = 0x0002
	swpShowWindow  = 0x0040

	wmDestroy      = 0x0002
	wmPaint        = 0x000F
	wmClose        = 0x0010
	wmCommand      = 0x0111
	wmTimer        = 0x0113
	wmHotkey       = 0x0312
	wmLButtonDown  = 0x0201
	wmLButtonUp    = 0x0202
	wmMouseMove    = 0x0200
	wmKeyDown      = 0x0100
	wmTray         = 0x0400 + 20
	wmShowCmd      = 0x0400 + 21 // lparam: 1 show 2 cheat 3 search 4 auth-done
	wmRButtonUp    = 0x0205

	modAlt     = 0x0001
	modControl = 0x0002
	modWin     = 0x0008
	modNoRepeat = 0x4000

	vkMenu   = 0x12
	vkEscape = 0x1B
	vkReturn = 0x0D

	barW, barH = 640, 64
)

type point struct{ X, Y int32 }
type msg struct {
	Hwnd    uintptr
	Message uint32
	WParam  uintptr
	LParam  uintptr
	Time    uint32
	Pt      point
}
type wndClassEx struct {
	Size       uint32
	Style      uint32
	WndProc    uintptr
	ClsExtra   int32
	WndExtra   int32
	Instance   uintptr
	Icon       uintptr
	Cursor     uintptr
	Background uintptr
	MenuName   *uint16
	ClassName  *uint16
	IconSm     uintptr
}
type paintStruct struct {
	Hdc         uintptr
	Erase       int32
	Paint       Rect
	Restore     int32
	IncUpdate   int32
	Reserved    [32]byte
}
type notifyIconData struct {
	Size            uint32
	Hwnd            uintptr
	ID              uint32
	Flags           uint32
	CallbackMessage uint32
	Icon            uintptr
	Tip             [128]uint16
}

func u16(s string) *uint16 { p, _ := syscall.UTF16PtrFromString(s); return p }
func rgb(r, g, b byte) uintptr {
	return uintptr(uint32(r) | uint32(g)<<8 | uint32(b)<<16)
}

var (
	colBG     = rgb(0x0a, 0x0a, 0x0f)
	colPanel  = rgb(0x12, 0x12, 0x18)
	colFG     = rgb(0xe8, 0xe8, 0xec)
	colDim    = rgb(0x8a, 0x8f, 0x98)
	colAccent = rgb(0x7c, 0xfc, 0x9a)
	colErr    = rgb(0xff, 0x6b, 0x6b)
)

type app struct {
	cfg     *config.Config
	bar     uintptr
	popups  map[string]uintptr
	kind    map[uintptr]string
	visible bool
	anchor  string

	mu       sync.Mutex
	status   map[string]any
	library  []player.Track
	results  []player.Track
	volume   float64
	eqState  eq.State
	xfadeOn  bool
	xfadeSec float64
	authMsg  string

	dragging  bool
	dragStart point
	winStart  Rect
	volDrag   bool
	eqDrag    int // band index or -1

	editSearch uintptr
	listSearch uintptr
	editPass   uintptr
	font       uintptr
	brushBG    uintptr
	brushPanel uintptr
	brushAccent uintptr
}

var theApp *app

func (a *app) logf(format string, args ...any) {
	line := time.Now().Format("15:04:05 ") + fmt.Sprintf(format, args...) + "\n"
	f, err := os.OpenFile(filepath.Join(a.cfg.CacheDir, "laplaya-ui.log"),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644)
	if err == nil {
		f.WriteString(line)
		f.Close()
	}
}

func (a *app) fatal(msg string) {
	a.logf("fatal: %s", msg)
	pMessageBoxW.Call(0, uintptr(unsafe.Pointer(u16(msg+"\n\nlog: laplaya-ui.log"))),
		uintptr(unsafe.Pointer(u16("la.playa remote"))), 0x10)
}

func (a *app) send(cmd string, args map[string]any) {
	go func() {
		if !driver.SendLocal(a.cfg, cmd, args) {
			a.logf("command %s: daemon unreachable (port %d)", cmd, a.cfg.ControlPort)
		}
	}()
}

func workArea() Rect {
	var r Rect
	pSystemParametersW.Call(0x0030, 0, uintptr(unsafe.Pointer(&r)), 0) // SPI_GETWORKAREA
	if r.W() == 0 {
		return Rect{0, 0, 1920, 1040}
	}
	return r
}

func (a *app) createWindow(kind, title string, w, h int32) uintptr {
	hinst, _, _ := pGetModuleHandleW.Call(0)
	hwnd, _, err := pCreateWindowExW.Call(wsExTopmost|wsExToolwindow,
		uintptr(unsafe.Pointer(u16("LaplayaBar"))),
		uintptr(unsafe.Pointer(u16(title))),
		wsPopup|wsBorder,
		0, 0, uintptr(w), uintptr(h), 0, 0, hinst, 0)
	if hwnd == 0 {
		a.fatal(fmt.Sprintf("CreateWindow %s failed: %v", kind, err))
		return 0
	}
	a.kind[hwnd] = kind
	return hwnd
}

func (a *app) showPopup(kind string) {
	if hwnd, ok := a.popups[kind]; ok && hwnd != 0 {
		pShowWindow.Call(hwnd, swShow)
		pSetForeground.Call(hwnd)
		pInvalidateRect.Call(hwnd, 0, 1)
		return
	}
	work := workArea()
	var w, h int32
	switch kind {
	case "cheat":
		w, h = 420, 360
	case "search":
		w, h = 520, 340
	case "eq":
		w, h = 560, 320
	case "auth":
		w, h = 420, 200
	}
	hwnd := a.createWindow(kind, "la.playa "+kind, w, h)
	if hwnd == 0 {
		return
	}
	a.popups[kind] = hwnd
	x, y := AnchorPos(a.anchor, w, h, work)
	// popups sit above the bar, not on it
	if strings.HasPrefix(a.anchor, "bottom") {
		y -= barH + 8
	}
	pSetWindowPos.Call(hwnd, hwndTopmost, uintptr(x), uintptr(y), uintptr(w), uintptr(h), swpShowWindow)
	if kind == "search" {
		a.editSearch = a.child(hwnd, "EDIT", "", 10, 10, w-20, 26, 0x80|0x01) // ES_AUTOHSCROLL|left
		a.listSearch = a.child(hwnd, "LISTBOX", "", 10, 44, w-20, h-56, 0x01|0x0100) // LBS_NOTIFY|sort? no: notify
		pSetFocus.Call(a.editSearch)
		a.refreshSearch("")
	}
	if kind == "auth" {
		a.editPass = a.child(hwnd, "EDIT", "", 10, 70, w-20, 26, 0x0020|0x80) // ES_PASSWORD
		pSetFocus.Call(a.editPass)
	}
	pShowWindow.Call(hwnd, swShow)
	pUpdateWindow.Call(hwnd)
	pSetForeground.Call(hwnd)
}

func (a *app) child(parent uintptr, class, text string, x, y, w, h int32, style uintptr) uintptr {
	hinst, _, _ := pGetModuleHandleW.Call(0)
	hwnd, _, _ := pCreateWindowExW.Call(0,
		uintptr(unsafe.Pointer(u16(class))),
		uintptr(unsafe.Pointer(u16(text))),
		wsChild|wsVisible|wsBorder|style,
		uintptr(x), uintptr(y), uintptr(w), uintptr(h), parent, 0, hinst, 0)
	if a.font != 0 {
		pSendMessageW.Call(hwnd, 0x0030, a.font, 1) // WM_SETFONT
	}
	return hwnd
}

func (a *app) hidePopup(kind string) {
	if hwnd, ok := a.popups[kind]; ok {
		pShowWindow.Call(hwnd, swHide)
	}
}

func (a *app) togglePopup(kind string) {
	if hwnd, ok := a.popups[kind]; ok && hwnd != 0 {
		// IsWindowVisible
		vis, _, _ := user32.NewProc("IsWindowVisible").Call(hwnd)
		if vis != 0 {
			a.hidePopup(kind)
			return
		}
	}
	a.showPopup(kind)
}

func (a *app) refreshSearch(q string) {
	if a.listSearch == 0 {
		return
	}
	a.mu.Lock()
	a.results = player.FilterLibrary(a.library, q, 50)
	results := a.results
	a.mu.Unlock()
	pSendMessageW.Call(a.listSearch, 0x0184, 0, 0) // LB_RESETCONTENT
	for _, t := range results {
		pSendMessageW.Call(a.listSearch, 0x0180, 0,
			uintptr(unsafe.Pointer(u16(t.Title+" -- "+t.Artist)))) // LB_ADDSTRING
	}
}

func windowText(hwnd uintptr) string {
	buf := make([]uint16, 512)
	n, _, _ := pGetWindowTextW.Call(hwnd, uintptr(unsafe.Pointer(&buf[0])), 512)
	if n > uintptr(len(buf)) {
		n = uintptr(len(buf))
	}
	return syscall.UTF16ToString(buf[:n])
}

func (a *app) doAuth() {
	pass := strings.TrimSpace(windowText(a.editPass))
	if pass == "" {
		return
	}
	a.mu.Lock()
	a.authMsg = "connecting..."
	a.mu.Unlock()
	go func() {
		status, data, err := daemon.API(a.cfg, "POST", "/api/player/auth",
			map[string]any{"passcode": pass})
		a.mu.Lock()
		switch {
		case err != nil:
			a.authMsg = "could not reach " + a.cfg.API
		case status == 200:
			if token, ok := data["token"].(string); ok {
				a.cfg.WriteINI("auth", "token", token)
				a.cfg.Token = token
				a.authMsg = "connected"
			} else {
				a.authMsg = "auth: no token in response"
			}
		case status == 401:
			a.authMsg = "wrong passcode"
		default:
			a.authMsg = fmt.Sprintf("auth failed: http %d", status)
		}
		a.mu.Unlock()
		pPostMessageW.Call(a.bar, wmShowCmd, 0, 4)
	}()
}

// hit rects on the bar
type hit struct {
	r   Rect
	cmd string
}

func barHits() []hit {
	return []hit{
		{Rect{8, 14, 44, 50}, "prev"},
		{Rect{48, 14, 88, 50}, "toggle"},
		{Rect{92, 14, 128, 50}, "next"},
		{Rect{430, 14, 490, 50}, "search"},
		{Rect{494, 14, 534, 50}, "eq"},
		{Rect{538, 14, 574, 50}, "cheat"},
		{Rect{578, 14, 632, 50}, "hide"},
	}
}

func inRect(r Rect, x, y int32) bool { return x >= r.L && x < r.R && y >= r.T && y < r.B }

func (a *app) dispatch(cmd string) {
	switch cmd {
	case "search":
		a.togglePopup("search")
	case "eq":
		a.togglePopup("eq")
	case "cheat", "cheatsheet":
		a.togglePopup("cheat")
	case "hide", "showhide":
		a.visible = !a.visible
		if a.visible {
			pShowWindow.Call(a.bar, swShow)
			pSetForeground.Call(a.bar)
		} else {
			pShowWindow.Call(a.bar, swHide)
		}
	case "volup":
		a.mu.Lock()
		a.volume = minF(1, a.volume+0.05)
		v := a.volume
		a.mu.Unlock()
		a.send("volume", map[string]any{"level": v})
	case "voldown":
		a.mu.Lock()
		a.volume = maxF(0, a.volume-0.05)
		v := a.volume
		a.mu.Unlock()
		a.send("volume", map[string]any{"level": v})
	default:
		a.send(cmd, map[string]any{})
	}
	pInvalidateRect.Call(a.bar, 0, 1)
}

func minF(a, b float64) float64 { if a < b { return a }; return b }
func maxF(a, b float64) float64 { if a > b { return a }; return b }

func (a *app) drawText(hdc uintptr, s string, r Rect, color uintptr, align uint32) {
	pSetTextColor.Call(hdc, color)
	pSetBkMode.Call(hdc, 1) // transparent
	if a.font != 0 {
		pSelectObject.Call(hdc, a.font)
	}
	pDrawTextW.Call(hdc, uintptr(unsafe.Pointer(u16(s))), uintptr(len([]rune(s))),
		uintptr(unsafe.Pointer(&r)), uintptr(align|0x20|0x8000)) // vcenter|end-ellipsis... 0x8000 DT_END_ELLIPSIS? DT_NOPREFIX=0x800
}

func (a *app) paint(hwnd uintptr, kind string) {
	var ps paintStruct
	hdc, _, _ := pBeginPaint.Call(hwnd, uintptr(unsafe.Pointer(&ps)))
	defer pEndPaint.Call(hwnd, uintptr(unsafe.Pointer(&ps)))
	var rc Rect
	pGetWindowRect.Call(hwnd, uintptr(unsafe.Pointer(&rc)))
	w, h := rc.W(), rc.H()
	full := Rect{0, 0, w, h}
	pFillRect.Call(hdc, uintptr(unsafe.Pointer(&full)), a.brushBG)
	a.mu.Lock()
	status := a.status
	vol := a.volume
	eqState := a.eqState
	authMsg := a.authMsg
	a.mu.Unlock()
	switch kind {
	case "bar":
		labels := map[string]string{"prev": "|<", "next": ">|", "search": "find", "eq": "eq", "cheat": "?", "hide": "-"}
		playing, _ := status["is_playing"].(bool)
		if playing {
			labels["toggle"] = "||"
		} else {
			labels["toggle"] = ">"
		}
		for _, hit := range barHits() {
			r := hit.r
			pFillRect.Call(hdc, uintptr(unsafe.Pointer(&r)), a.brushPanel)
			c := colFG
			if hit.cmd == "toggle" {
				c = colAccent
			}
			a.drawText(hdc, labels[hit.cmd], r, c, 0x1) // center
		}
		title, _ := status["title"].(string)
		artist, _ := status["artist"].(string)
		if title == "" {
			title = "nothing playing"
		}
		a.drawText(hdc, title, Rect{136, 6, 424, 32}, colFG, 0)
		a.drawText(hdc, artist, Rect{136, 32, 424, 56}, colDim, 0)
		// volume track under title
		track := Rect{136, 56, 424, 60}
		pFillRect.Call(hdc, uintptr(unsafe.Pointer(&track)), a.brushPanel)
		fill := Rect{136, 56, 136 + int32(288*vol), 60}
		pFillRect.Call(hdc, uintptr(unsafe.Pointer(&fill)), a.brushAccent)
	case "cheat":
		a.drawText(hdc, "keybinds (esc closes)", Rect{12, 8, w - 12, 32}, colAccent, 0)
		y := int32(36)
		for _, b := range Binds {
			a.drawText(hdc, b.Keys, Rect{12, y, 220, y + 18}, colAccent, 0)
			a.drawText(hdc, b.Desc, Rect{224, y, w - 12, y + 18}, colDim, 0)
			y += 18
		}
	case "search":
		a.drawText(hdc, "type to filter, double-click plays, esc closes",
			Rect{10, h - 24, w - 10, h - 4}, colDim, 0)
	case "eq":
		on := "eq: off"
		if eqState.On {
			on = "eq: ON"
		}
		a.drawText(hdc, on+"   [flat] [bass] [vocal] [lofi]   drag bands",
			Rect{12, 8, w - 12, 32}, colAccent, 0)
		freqs := eq.BandFreqs(eqState.Graphic.Count)
		n := len(eqState.Graphic.Gains)
		for i, g := range eqState.Graphic.Gains {
			x := int32(24 + i*(int(w)-48)/maxI(n, 1))
			top, bot := int32(60), h-60
			track := Rect{x, top, x + 6, bot}
			pFillRect.Call(hdc, uintptr(unsafe.Pointer(&track)), a.brushPanel)
			mid := (top + bot) / 2
			gy := mid - int32(g/12*float64((bot-top)/2))
			thumb := Rect{x - 5, gy - 5, x + 11, gy + 5}
			pFillRect.Call(hdc, uintptr(unsafe.Pointer(&thumb)), a.brushAccent)
			a.drawText(hdc, fmt.Sprintf("%+.0f", g), Rect{x - 14, bot + 4, x + 20, bot + 22}, colFG, 0x1)
			f := freqs[i]
			fl := fmt.Sprintf("%.0f", f)
			if f >= 1000 {
				fl = fmt.Sprintf("%.0fk", f/1000)
			}
			a.drawText(hdc, fl, Rect{x - 14, bot + 22, x + 20, bot + 40}, colDim, 0x1)
		}
	case "auth":
		a.drawText(hdc, "la.playa remote -- first run", Rect{12, 8, w - 12, 32}, colAccent, 0)
		a.drawText(hdc, "api: "+a.cfg.API, Rect{12, 36, w - 12, 58}, colDim, 0)
		a.drawText(hdc, "passcode (never saved; token is):", Rect{12, 100, w - 12, 122}, colFG, 0)
		btn := Rect{12, 130, 140, 162}
		pFillRect.Call(hdc, uintptr(unsafe.Pointer(&btn)), a.brushPanel)
		a.drawText(hdc, "connect", btn, colAccent, 0x1)
		if authMsg != "" {
			c := colErr
			if authMsg == "connected" {
				c = colAccent
			}
			a.drawText(hdc, authMsg, Rect{150, 130, w - 12, 162}, c, 0)
		}
	}
}

func maxI(a, b int) int { if a > b { return a }; return b }

func (a *app) sendEQ() {
	a.mu.Lock()
	st := a.eqState
	a.mu.Unlock()
	go driver.SendLocal(a.cfg, "eq", st)
}

func (a *app) eqPreset(name string) {
	a.mu.Lock()
	n := len(a.eqState.Graphic.Gains)
	for i := range a.eqState.Graphic.Gains {
		t := 0.5
		if n > 1 {
			t = float64(i) / float64(n-1)
		}
		switch name {
		case "bass":
			a.eqState.Graphic.Gains[i] = 8 * (1 - t) * (1 - t)
		case "vocal":
			d := (t - 0.55) * 3
			a.eqState.Graphic.Gains[i] = 5 * (1 / (1 + d*d))
		case "lofi":
			a.eqState.Graphic.Gains[i] = -10 * maxF(0, t-0.3) / 0.7
		default:
			a.eqState.Graphic.Gains[i] = 0
		}
	}
	a.eqState.On = true
	a.mu.Unlock()
	a.sendEQ()
}

func wndProc(hwnd uintptr, message uint32, wparam, lparam uintptr) uintptr {
	a := theApp
	if a == nil {
		r, _, _ := pDefWindowProcW.Call(hwnd, uintptr(message), wparam, lparam)
		return r
	}
	kind := a.kind[hwnd]
	x := int32(int16(lparam & 0xffff))
	y := int32(int16((lparam >> 16) & 0xffff))
	switch message {
	case wmPaint:
		a.paint(hwnd, kind)
		return 0
	case wmClose:
		if kind == "bar" {
			a.visible = false
			pShowWindow.Call(hwnd, swHide)
		} else {
			pShowWindow.Call(hwnd, swHide)
		}
		return 0
	case wmDestroy:
		if kind == "bar" {
			pPostQuitMessage.Call(0)
		}
		return 0
	case wmTimer:
		if kind == "bar" {
			s := driver.Status(a.cfg)
			a.mu.Lock()
			changed := fmt.Sprint(s["title"], s["is_playing"]) !=
				fmt.Sprint(a.status["title"], a.status["is_playing"])
			a.status = s
			if v, ok := s["volume"].(float64); ok && !a.volDrag {
				a.volume = v
			}
			a.mu.Unlock()
			if changed {
				pInvalidateRect.Call(hwnd, 0, 1)
			}
		}
		return 0
	case wmHotkey:
		id := int(wparam)
		if id >= 1 && id <= len(hotkeyCmds) {
			a.dispatch(hotkeyCmds[id-1])
		}
		return 0
	case wmShowCmd:
		switch lparam {
		case 1:
			a.visible = true
			pShowWindow.Call(a.bar, swShow)
			pSetForeground.Call(a.bar)
		case 2:
			a.showPopup("cheat")
		case 3:
			a.showPopup("search")
		case 4:
			if hwnd2, ok := a.popups["auth"]; ok {
				pInvalidateRect.Call(hwnd2, 0, 1)
			}
			a.mu.Lock()
			done := a.authMsg == "connected"
			a.mu.Unlock()
			if done {
				a.hidePopup("auth")
			}
		}
		return 0
	case wmTray:
		if lparam == wmLButtonDown {
			a.dispatch("showhide")
		} else if lparam == wmRButtonUp {
			a.trayMenu()
		}
		return 0
	case wmCommand:
		// search edit change / listbox double-click
		if kind == "search" {
			code := (wparam >> 16) & 0xffff
			if code == 0x0300 { // EN_CHANGE
				a.refreshSearch(windowText(a.editSearch))
			}
			if code == 2 { // LBN_DBLCLK
				sel, _, _ := pSendMessageW.Call(a.listSearch, 0x0188, 0, 0) // LB_GETCURSEL
				a.mu.Lock()
				if int(sel) >= 0 && int(sel) < len(a.results) {
					id := a.results[sel].ID
					a.mu.Unlock()
					a.send("play-track", map[string]any{"track_id": id})
					a.hidePopup("search")
				} else {
					a.mu.Unlock()
				}
			}
		}
		return 0
	case wmKeyDown:
		if wparam == vkEscape {
			if kind == "bar" {
				a.dispatch("hide")
			} else {
				pShowWindow.Call(hwnd, swHide)
			}
		}
		if wparam == vkReturn && kind == "auth" {
			a.doAuth()
		}
		return 0
	case wmLButtonDown:
		alt, _, _ := pGetAsyncKeyState.Call(vkMenu)
		if kind == "bar" && alt&0x8000 != 0 {
			var rc Rect
			pGetWindowRect.Call(hwnd, uintptr(unsafe.Pointer(&rc)))
			a.dragging = true
			a.winStart = rc
			var pt point
			pGetCursorPos.Call(uintptr(unsafe.Pointer(&pt)))
			a.dragStart = pt
			pSetCapture.Call(hwnd)
			return 0
		}
		switch kind {
		case "bar":
			if inRect(Rect{136, 48, 424, 64}, x, y) {
				a.volDrag = true
				pSetCapture.Call(hwnd)
				a.setVolumeFromX(x)
				return 0
			}
			for _, hit := range barHits() {
				if inRect(hit.r, x, y) {
					a.dispatch(hit.cmd)
					return 0
				}
			}
		case "eq":
			if inRect(Rect{12, 8, 90, 32}, x, y) {
				a.mu.Lock()
				a.eqState.On = !a.eqState.On
				a.mu.Unlock()
				a.sendEQ()
				pInvalidateRect.Call(hwnd, 0, 1)
				return 0
			}
			for i, name := range []string{"flat", "bass", "vocal", "lofi"} {
				if inRect(Rect{int32(150 + i*70), 8, int32(210 + i*70), 32}, x, y) {
					a.eqPreset(name)
					pInvalidateRect.Call(hwnd, 0, 1)
					return 0
				}
			}
			a.eqDrag = a.eqBandAt(hwnd, x)
			if a.eqDrag >= 0 {
				pSetCapture.Call(hwnd)
				a.eqSetFromY(hwnd, y)
			}
		case "auth":
			if inRect(Rect{12, 130, 140, 162}, x, y) {
				a.doAuth()
			}
		}
		return 0
	case wmMouseMove:
		if a.dragging && kind == "bar" {
			var pt point
			pGetCursorPos.Call(uintptr(unsafe.Pointer(&pt)))
			nx := a.winStart.L + (pt.X - a.dragStart.X)
			ny := a.winStart.T + (pt.Y - a.dragStart.Y)
			pSetWindowPos.Call(hwnd, hwndTopmost, uintptr(nx), uintptr(ny), 0, 0, swpNoSize)
		} else if a.volDrag {
			a.setVolumeFromX(x)
		} else if a.eqDrag >= 0 && kind == "eq" {
			a.eqSetFromY(hwnd, y)
		}
		return 0
	case wmLButtonUp:
		if a.dragging {
			a.dragging = false
			pReleaseCapture.Call()
			var rc Rect
			pGetWindowRect.Call(hwnd, uintptr(unsafe.Pointer(&rc)))
			sx, sy, anchor := Snap(rc, workArea())
			a.anchor = anchor
			a.cfg.WriteINI("ui", "anchor", anchor)
			pSetWindowPos.Call(hwnd, hwndTopmost, uintptr(sx), uintptr(sy), 0, 0, swpNoSize)
		}
		a.volDrag = false
		if a.eqDrag >= 0 {
			a.eqDrag = -1
			pReleaseCapture.Call()
		}
		return 0
	}
	r, _, _ := pDefWindowProcW.Call(hwnd, uintptr(message), wparam, lparam)
	return r
}

func (a *app) setVolumeFromX(x int32) {
	v := float64(x-136) / 288
	v = minF(1, maxF(0, v))
	a.mu.Lock()
	a.volume = v
	a.mu.Unlock()
	a.send("volume", map[string]any{"level": v})
	pInvalidateRect.Call(a.bar, 0, 1)
}

func (a *app) eqBandAt(hwnd uintptr, x int32) int {
	var rc Rect
	pGetWindowRect.Call(hwnd, uintptr(unsafe.Pointer(&rc)))
	n := len(a.eqState.Graphic.Gains)
	for i := 0; i < n; i++ {
		bx := int32(24 + i*(int(rc.W())-48)/maxI(n, 1))
		if x >= bx-14 && x <= bx+20 {
			return i
		}
	}
	return -1
}

func (a *app) eqSetFromY(hwnd uintptr, y int32) {
	var rc Rect
	pGetWindowRect.Call(hwnd, uintptr(unsafe.Pointer(&rc)))
	top, bot := int32(60), rc.H()-60
	mid := float64(top+bot) / 2
	g := (mid - float64(y)) / (float64(bot-top) / 2) * 12
	g = minF(12, maxF(-12, g))
	a.mu.Lock()
	if a.eqDrag >= 0 && a.eqDrag < len(a.eqState.Graphic.Gains) {
		a.eqState.Graphic.Gains[a.eqDrag] = g
		a.eqState.On = true
	}
	a.mu.Unlock()
	a.sendEQ()
	pInvalidateRect.Call(hwnd, 0, 1)
}

func (a *app) trayMenu() {
	menu, _, _ := pCreatePopupMenu.Call()
	items := []struct {
		id   uintptr
		text string
	}{{1, "show/hide bar"}, {2, "search"}, {3, "keybinds"}, {4, "eq"}, {5, "exit"}}
	for _, it := range items {
		pAppendMenuW.Call(menu, 0, it.id, uintptr(unsafe.Pointer(u16(it.text))))
	}
	var pt point
	pGetCursorPos.Call(uintptr(unsafe.Pointer(&pt)))
	pSetForeground.Call(a.bar)
	cmd, _, _ := pTrackPopupMenu.Call(menu, 0x0100, uintptr(pt.X), uintptr(pt.Y), 0, a.bar, 0)
	pDestroyMenu.Call(menu)
	switch cmd {
	case 1:
		a.dispatch("showhide")
	case 2:
		a.showPopup("search")
	case 3:
		a.showPopup("cheat")
	case 4:
		a.showPopup("eq")
	case 5:
		pDestroyWindow.Call(a.bar)
	}
}

// global hotkeys registered by the bar itself -- ctrl+alt+/ is
// in-process now, never a fresh exe launch that dies.
var hotkeyCmds []string

func (a *app) registerHotkeys() {
	type hk struct {
		mods, vk uint32
		cmd      string
	}
	const (
		kp0, kp4, kp5, kp6 = 0x60, 0x64, 0x65, 0x66
		kpMul, kpAdd       = 0x6A, 0x6B
		kpDot, kpDiv       = 0x6E, 0x6F
		vkReturnKey        = 0x0D
		vkSpace            = 0x20
		vkLeft, vkUp       = 0x25, 0x26
		vkRight, vkDown    = 0x27, 0x28
		vkSlash            = 0xBF // VK_OEM_2, '/' on us layout
	)
	win := uint32(modControl | modWin | modNoRepeat)
	caw := uint32(modControl | modAlt | modWin | modNoRepeat)
	ca := uint32(modControl | modAlt | modNoRepeat)
	keys := []hk{
		{win, kp6, "next"}, {win, kp4, "prev"}, {win, kp5, "toggle"},
		{win, kp0, "stop"}, {win, kpMul, "shuffle"}, {win, kpAdd, "repeat"},
		{win, vkReturnKey, "search"}, {win, kpDiv, "showhide"},
		{ca, kpDot, "mute"}, {ca, vkSlash, "cheatsheet"},
		{caw, vkSpace, "toggle"}, {caw, vkRight, "next"}, {caw, vkLeft, "prev"},
		{caw, vkUp, "volup"}, {caw, vkDown, "voldown"},
		{caw, 'M', "mute"}, {caw, 'F', "search"}, {caw, 'H', "showhide"},
	}
	for _, k := range keys {
		id := len(hotkeyCmds) + 1
		r, _, err := pRegisterHotKey.Call(a.bar, uintptr(id), uintptr(k.mods), uintptr(k.vk))
		if r == 0 {
			a.logf("hotkey %s register failed (already bound?): %v", k.cmd, err)
			hotkeyCmds = append(hotkeyCmds, "") // keep ids aligned
		} else {
			hotkeyCmds = append(hotkeyCmds, k.cmd)
		}
	}
}

// control listener doubles as single-instance guard: second
// `laplaya ui --cheatsheet` signals the running bar and exits.
func (a *app) controlListen() bool {
	ln, err := net.Listen("tcp", fmt.Sprintf("127.0.0.1:%d", a.cfg.ControlPort+1))
	if err != nil {
		return false
	}
	go func() {
		for {
			conn, err := ln.Accept()
			if err != nil {
				return
			}
			go func(c net.Conn) {
				defer c.Close()
				line, _ := bufio.NewReader(c).ReadString('\n')
				switch strings.TrimSpace(line) {
				case "cheatsheet":
					pPostMessageW.Call(a.bar, wmShowCmd, 0, 2)
				case "search":
					pPostMessageW.Call(a.bar, wmShowCmd, 0, 3)
				default:
					pPostMessageW.Call(a.bar, wmShowCmd, 0, 1)
				}
			}(conn)
		}
	}()
	return true
}

func signalExisting(cfg *config.Config, what string) {
	conn, err := net.DialTimeout("tcp",
		fmt.Sprintf("127.0.0.1:%d", cfg.ControlPort+1), 500*time.Millisecond)
	if err == nil {
		conn.Write([]byte(what + "\n"))
		conn.Close()
	}
}

func Run(cfg *config.Config, args []string) int {
	pFreeConsole.Call()
	a := &app{
		cfg: cfg, popups: map[string]uintptr{}, kind: map[uintptr]string{},
		visible: true, volume: 0.8, eqState: eq.Default(), eqDrag: -1,
		xfadeSec: 4, status: map[string]any{},
	}
	a.anchor = cfg.IniValue("ui", "anchor")
	if a.anchor == "" {
		a.anchor = "bottom-right"
	}
	theApp = a
	want := "show"
	for _, arg := range args {
		if arg == "--cheatsheet" {
			want = "cheatsheet"
		}
		if arg == "--search" {
			want = "search"
		}
	}
	if !a.controlListen() {
		signalExisting(cfg, want)
		a.logf("bar already running; signaled %s", want)
		return 0
	}
	hinst, _, _ := pGetModuleHandleW.Call(0)
	cursor, _, _ := pLoadCursorW.Call(0, 32512) // IDC_ARROW
	icon, _, _ := pLoadIconW.Call(0, 32512)     // IDI_APPLICATION
	cls := wndClassEx{
		Style: 0x0003, // CS_HREDRAW|CS_VREDRAW
		WndProc: syscall.NewCallback(wndProc),
		Instance: hinst, Icon: icon, Cursor: cursor, IconSm: icon,
		ClassName: u16("LaplayaBar"),
	}
	cls.Size = uint32(unsafe.Sizeof(cls))
	if r, _, err := pRegisterClassExW.Call(uintptr(unsafe.Pointer(&cls))); r == 0 {
		a.fatal(fmt.Sprintf("RegisterClassEx failed: %v", err))
		return 1
	}
	a.brushBG, _, _ = pCreateSolidBrush.Call(colBG)
	a.brushPanel, _, _ = pCreateSolidBrush.Call(colPanel)
	a.brushAccent, _, _ = pCreateSolidBrush.Call(colAccent)
	a.font, _, _ = pCreateFontW.Call(^uintptr(12), 0, 0, 0, 400, 0, 0, 0, 0, 0, 0, 0, 0,
		uintptr(unsafe.Pointer(u16("Consolas"))))
	a.bar = a.createWindow("bar", "la.playa remote", barW, barH)
	if a.bar == 0 {
		return 1
	}
	work := workArea()
	x, y := AnchorPos(a.anchor, barW, barH, work)
	pSetWindowPos.Call(a.bar, hwndTopmost, uintptr(x), uintptr(y), barW, barH, swpShowWindow)
	pShowWindow.Call(a.bar, swShow)
	pUpdateWindow.Call(a.bar)
	pSetTimer.Call(a.bar, 1, 500, 0)
	a.registerHotkeys()
	// tray
	nid := notifyIconData{Size: uint32(unsafe.Sizeof(notifyIconData{})),
		Hwnd: a.bar, ID: 1, Flags: 0x01 | 0x02 | 0x04,
		CallbackMessage: wmTray, Icon: icon}
	copy(nid.Tip[:], syscall.StringToUTF16("la.playa remote"))
	pShellNotifyIconW.Call(0, uintptr(unsafe.Pointer(&nid))) // NIM_ADD
	defer pShellNotifyIconW.Call(2, uintptr(unsafe.Pointer(&nid))) // NIM_DELETE
	// library in background, status prime
	go func() {
		lib := daemon.LoadLibrary(cfg, false)
		a.mu.Lock()
		a.library = lib
		a.mu.Unlock()
		a.logf("library loaded: %d tracks", len(lib))
	}()
	a.status = driver.Status(cfg)
	if cfg.Token == "" {
		a.showPopup("auth")
	}
	if want == "cheatsheet" {
		a.showPopup("cheat")
	}
	if want == "search" {
		a.showPopup("search")
	}
	a.logf("bar up anchor=%s api=%s", a.anchor, cfg.API)
	var m msg
	for {
		r, _, _ := pGetMessageW.Call(uintptr(unsafe.Pointer(&m)), 0, 0, 0)
		if int32(r) <= 0 {
			break
		}
		pTranslateMessage.Call(uintptr(unsafe.Pointer(&m)))
		pDispatchMessageW.Call(uintptr(unsafe.Pointer(&m)))
	}
	for i := range hotkeyCmds {
		pUnregisterHotKey.Call(a.bar, uintptr(i+1))
	}
	return 0
}
