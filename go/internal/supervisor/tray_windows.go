//go:build windows

package supervisor

// Native win32 tray (lean choice over a ui helper
// process): Shell_NotifyIcon + TrackPopupMenu, no cgo,
// no external deps. The menu renders MenuModel live at
// open time; clicks route back as Actions. The tray
// lives in the supervisor so shell death shrinks the
// menu, never deletes it.

import (
	"path/filepath"
	"runtime"
	"syscall"
	"unsafe"
)

const (
	wmApp          = 0x8000
	wmTrayCallback = wmApp + 1
	wmTrayRefresh  = wmApp + 2
	wmTrayClose    = wmApp + 3
	wmDestroy      = 0x0002
	wmNull         = 0x0000
	wmLButtonUp    = 0x0202
	wmRButtonUp    = 0x0205
	nimAdd         = 0x00000000
	nimModify      = 0x00000001
	nimDelete      = 0x00000002
	nifMessage     = 0x00000001
	nifIcon        = 0x00000002
	nifTip         = 0x00000004
	mfString       = 0x00000000
	mfGrayed       = 0x00000001
	mfChecked      = 0x00000008
	mfSeparator    = 0x00000800
	tpmRightButton = 0x0002
	tpmReturnCmd   = 0x0100
	idiApplication = 32512
	cwUseDefault   = 0x80000000
	wsOverlapped   = 0x00CF0000
)

var (
	user32            = syscall.NewLazyDLL("user32.dll")
	shell32           = syscall.NewLazyDLL("shell32.dll")
	registerClassEx   = user32.NewProc("RegisterClassExW")
	createWindowEx    = user32.NewProc("CreateWindowExW")
	defWindowProc     = user32.NewProc("DefWindowProcW")
	getMessage        = user32.NewProc("GetMessageW")
	translateMessage  = user32.NewProc("TranslateMessage")
	dispatchMessage   = user32.NewProc("DispatchMessageW")
	postMessage       = user32.NewProc("PostMessageW")
	postQuitMessage   = user32.NewProc("PostQuitMessage")
	destroyWindow     = user32.NewProc("DestroyWindow")
	createPopupMenu   = user32.NewProc("CreatePopupMenu")
	appendMenu        = user32.NewProc("AppendMenuW")
	trackPopupMenu    = user32.NewProc("TrackPopupMenu")
	destroyMenu       = user32.NewProc("DestroyMenu")
	getCursorPos      = user32.NewProc("GetCursorPos")
	setForegroundWin  = user32.NewProc("SetForegroundWindow")
	loadIcon          = user32.NewProc("LoadIconW")
	destroyIcon       = user32.NewProc("DestroyIcon")
	registerWindowMsg = user32.NewProc("RegisterWindowMessageW")
	shellNotifyIcon   = shell32.NewProc("Shell_NotifyIconW")
	extractIconEx     = shell32.NewProc("ExtractIconExW")
	getModuleHandle   = kernel32.NewProc("GetModuleHandleW")
)

type wndClassEx struct {
	size       uint32
	style      uint32
	wndProc    uintptr
	clsExtra   int32
	wndExtra   int32
	instance   uintptr
	icon       uintptr
	cursor     uintptr
	background uintptr
	menuName   *uint16
	className  *uint16
	iconSm     uintptr
}

type notifyIconData struct {
	size            uint32
	wnd             uintptr
	id              uint32
	flags           uint32
	callbackMessage uint32
	icon            uintptr
	tip             [128]uint16
	state           uint32
	stateMask       uint32
	info            [256]uint16
	timeoutOrVer    uint32
	infoTitle       [64]uint16
	infoFlags       uint32
	guidItem        [16]byte
	balloonIcon     uintptr
}

type winMsg struct {
	wnd     uintptr
	message uint32
	wParam  uintptr
	lParam  uintptr
	time    uint32
	ptX     int32
	ptY     int32
}

type winPoint struct{ x, y int32 }

type tray struct {
	sup        *Supervisor
	hwnd       uintptr
	icon       uintptr
	taskbarMsg uintptr
	lastTip    string
	ready      chan struct{}
}

type trayHandle interface {
	Refresh()
	Close()
}

func startTray(s *Supervisor) trayHandle {
	t := &tray{sup: s, ready: make(chan struct{})}
	go t.loop()
	<-t.ready
	return t
}

func (t *tray) Refresh() {
	if t.hwnd != 0 {
		postMessage.Call(t.hwnd, wmTrayRefresh, 0, 0)
	}
}

func (t *tray) Close() {
	if t.hwnd != 0 {
		postMessage.Call(t.hwnd, wmTrayClose, 0, 0)
	}
}

func (t *tray) loop() {
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	className, _ := syscall.UTF16PtrFromString(
		"casu-supervisor-tray")
	instance, _, _ := getModuleHandle.Call(0)
	t.icon = t.loadIcon()
	proc := syscall.NewCallback(t.wndProc)
	cls := wndClassEx{
		size:      uint32(unsafe.Sizeof(wndClassEx{})),
		wndProc:   proc,
		instance:  instance,
		icon:      t.icon,
		className: className,
		iconSm:    t.icon,
	}
	registerClassEx.Call(uintptr(unsafe.Pointer(&cls)))
	title, _ := syscall.UTF16PtrFromString("casu-deck")
	hwnd, _, _ := createWindowEx.Call(0,
		uintptr(unsafe.Pointer(className)),
		uintptr(unsafe.Pointer(title)),
		wsOverlapped,
		uintptr(uint32(cwUseDefault)),
		uintptr(uint32(cwUseDefault)), 0, 0, 0, 0,
		instance, 0)
	t.hwnd = hwnd
	t.taskbarMsg, _, _ = registerWindowMsg.Call(
		uintptr(unsafe.Pointer(mustUTF16("TaskbarCreated"))))
	t.addIcon()
	close(t.ready)
	var msg winMsg
	for {
		r, _, _ := getMessage.Call(
			uintptr(unsafe.Pointer(&msg)), 0, 0, 0)
		if int32(r) <= 0 {
			return
		}
		translateMessage.Call(uintptr(unsafe.Pointer(&msg)))
		dispatchMessage.Call(uintptr(unsafe.Pointer(&msg)))
	}
}

func mustUTF16(s string) *uint16 {
	p, _ := syscall.UTF16PtrFromString(s)
	return p
}

// loadIcon: the deck icon extracted from the shell exe
// beside the supervisor (TrayIconSources), stock icon
// only when no source yields one. Same identity as the
// shell tray it replaces at cutover. The source (or the
// fallback) is logged: a silent stock icon is how this
// shipped wrong the first time.
func (t *tray) loadIcon() uintptr {
	for _, name := range TrayIconSources {
		exe := filepath.Join(t.sup.cfg.Dir, name)
		p, err := syscall.UTF16PtrFromString(exe)
		if err != nil {
			continue
		}
		var large, small uintptr
		n, _, _ := extractIconEx.Call(
			uintptr(unsafe.Pointer(p)), 0,
			uintptr(unsafe.Pointer(&large)),
			uintptr(unsafe.Pointer(&small)), 1)
		if n == 0 || (small == 0 && large == 0) {
			continue
		}
		keep, drop := small, large
		if keep == 0 {
			keep, drop = large, small
		}
		if drop != 0 {
			destroyIcon.Call(drop)
		}
		t.sup.Log("supervisor: tray icon from %s", name)
		return keep
	}
	t.sup.Log("supervisor: tray icon: no icon in %v "+
		"beside supervisor, stock icon", TrayIconSources)
	icon, _, _ := loadIcon.Call(0, idiApplication)
	return icon
}

func (t *tray) notifyData(tip string) notifyIconData {
	nid := notifyIconData{
		size: uint32(unsafe.Sizeof(notifyIconData{})),
		wnd:  t.hwnd, id: 1,
		flags:           nifMessage | nifIcon | nifTip,
		callbackMessage: wmTrayCallback,
		icon:            t.icon,
	}
	copy(nid.tip[:], syscall.StringToUTF16(tip))
	return nid
}

func (t *tray) addIcon() {
	shell, daemon, flagOff := t.sup.Snapshot()
	tip := Tooltip(shell, daemon, flagOff)
	t.lastTip = tip
	nid := t.notifyData(tip)
	shellNotifyIcon.Call(nimAdd,
		uintptr(unsafe.Pointer(&nid)))
}

func (t *tray) refreshTip() {
	shell, daemon, flagOff := t.sup.Snapshot()
	tip := Tooltip(shell, daemon, flagOff)
	if tip == t.lastTip {
		return // change-only: NIM_MODIFY churns explorer
	}
	t.lastTip = tip
	nid := t.notifyData(tip)
	shellNotifyIcon.Call(nimModify,
		uintptr(unsafe.Pointer(&nid)))
}

func (t *tray) wndProc(hwnd uintptr, msg uint32,
	wParam, lParam uintptr) uintptr {
	switch {
	case msg == wmTrayCallback:
		switch uint32(lParam) {
		case wmLButtonUp:
			t.sup.actions <- ActionToggleBar
		case wmRButtonUp:
			t.showMenu()
		}
		return 0
	case msg == wmTrayRefresh:
		t.refreshTip()
		return 0
	case msg == wmTrayClose:
		nid := t.notifyData(t.lastTip)
		shellNotifyIcon.Call(nimDelete,
			uintptr(unsafe.Pointer(&nid)))
		destroyWindow.Call(hwnd)
		return 0
	case t.taskbarMsg != 0 && uintptr(msg) == t.taskbarMsg:
		t.addIcon() // explorer restarted
		return 0
	case msg == wmDestroy:
		postQuitMessage.Call(0)
		return 0
	}
	r, _, _ := defWindowProc.Call(hwnd, uintptr(msg),
		wParam, lParam)
	return r
}

func (t *tray) showMenu() {
	shell, daemon, flagOff := t.sup.Snapshot()
	items := MenuModel(shell, daemon, flagOff)
	menu, _, _ := createPopupMenu.Call()
	if menu == 0 {
		return
	}
	defer destroyMenu.Call(menu)
	for i, item := range items {
		if item.ID == "quit" {
			appendMenu.Call(menu, mfSeparator, 0, 0)
		}
		flags := uintptr(mfString)
		if !item.Enabled {
			flags |= mfGrayed
		}
		if item.Checked {
			flags |= mfChecked
		}
		label, _ := syscall.UTF16PtrFromString(item.Label)
		appendMenu.Call(menu, flags, uintptr(i+1),
			uintptr(unsafe.Pointer(label)))
	}
	var pt winPoint
	getCursorPos.Call(uintptr(unsafe.Pointer(&pt)))
	setForegroundWin.Call(t.hwnd)
	cmd, _, _ := trackPopupMenu.Call(menu,
		tpmRightButton|tpmReturnCmd,
		uintptr(pt.x), uintptr(pt.y), 0, t.hwnd, 0)
	postMessage.Call(t.hwnd, wmNull, 0, 0)
	if cmd == 0 || int(cmd) > len(items) {
		return
	}
	switch items[cmd-1].ID {
	case "toggle-shell":
		t.sup.actions <- ActionToggleShell
	case "toggle-daemon":
		t.sup.actions <- ActionToggleDaemon
	case "restart-shell":
		t.sup.actions <- ActionRestartShell
	case "restart-daemon":
		t.sup.actions <- ActionRestartDaemon
	case "quit":
		t.sup.actions <- ActionQuit
	}
}
