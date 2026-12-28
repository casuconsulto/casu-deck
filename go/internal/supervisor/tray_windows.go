//go:build windows

package supervisor

import (
	"path/filepath"
	"runtime"
	"syscall"
	"unsafe"
)

// Native win32 rescue tray (lean choice over a ui
// helper process): Shell_NotifyIcon + TrackPopupMenu,
// no cgo, no external deps. The shell keeps its tray
// always; this icon is visible only while the shell
// is not running or does not report tray_present
// (TrayVisible), so shell death shrinks the menu,
// never deletes it. The menu renders MenuModel live
// at open time, owner-drawn to match the shell
// TrayService styling (dark bg, Consolas); clicks
// route back as Actions.

const (
	wmApp          = 0x8000
	wmTrayCallback = wmApp + 1
	wmTrayRefresh  = wmApp + 2
	wmTrayClose    = wmApp + 3
	wmDestroy      = 0x0002
	wmNull         = 0x0000
	wmDrawItem     = 0x002B
	wmMeasureItem  = 0x002C
	wmLButtonUp    = 0x0202
	wmRButtonUp    = 0x0205
	nimAdd         = 0x00000000
	nimModify      = 0x00000001
	nimDelete      = 0x00000002
	nifMessage     = 0x00000001
	nifIcon        = 0x00000002
	nifTip         = 0x00000004
	mfGrayed       = 0x00000001
	mfChecked      = 0x00000008
	mfOwnerDraw    = 0x00000100
	mfSeparator    = 0x00000800
	tpmRightButton = 0x0002
	tpmReturnCmd   = 0x0100
	idiApplication = 32512
	cwUseDefault   = 0x80000000
	wsOverlapped   = 0x00CF0000

	// owner-draw menu (shell TrayService palette)
	odtMenu           = 1
	odsSelected       = 0x0001
	odsGrayed         = 0x0002
	odsDisabled       = 0x0004
	odsChecked        = 0x0008
	dtLeft            = 0x0000
	dtVCenter         = 0x0004
	dtSingleLine      = 0x0020
	dtNoPrefix        = 0x0800
	bkTransparent     = 1
	fwNormal          = 400
	defaultCharset    = 1
	outDefaultPrecis  = 0
	clipDefaultPrecis = 0
	cleartypeQuality  = 5
	fixedPitchModern  = 0x01 | 0x30 // FIXED_PITCH|FF_MODERN
)

// colorRef packs RGB into a win32 COLORREF.
func colorRef(r, g, b uint32) uintptr {
	return uintptr(r | g<<8 | b<<16)
}

var (
	menuBg         = colorRef(18, 18, 22)
	menuFg         = colorRef(232, 232, 232)
	menuSelectedBg = colorRef(45, 45, 58)
	menuDisabledFg = colorRef(140, 140, 148)
	menuAccent     = colorRef(124, 252, 154)
	menuSeparator  = colorRef(60, 60, 70)
)

var (
	user32            = syscall.NewLazyDLL("user32.dll")
	shell32           = syscall.NewLazyDLL("shell32.dll")
	gdi32             = syscall.NewLazyDLL("gdi32.dll")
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
	setMenuInfo       = user32.NewProc("SetMenuInfo")
	appendMenu        = user32.NewProc("AppendMenuW")
	trackPopupMenu    = user32.NewProc("TrackPopupMenu")
	destroyMenu       = user32.NewProc("DestroyMenu")
	getCursorPos      = user32.NewProc("GetCursorPos")
	setForegroundWin  = user32.NewProc("SetForegroundWindow")
	loadIcon          = user32.NewProc("LoadIconW")
	destroyIcon       = user32.NewProc("DestroyIcon")
	registerWindowMsg = user32.NewProc("RegisterWindowMessageW")
	getDpiForSystem   = user32.NewProc("GetDpiForSystem")
	getDC             = user32.NewProc("GetDC")
	releaseDC         = user32.NewProc("ReleaseDC")
	fillRect          = user32.NewProc("FillRect")
	drawText          = user32.NewProc("DrawTextW")
	shellNotifyIcon   = shell32.NewProc("Shell_NotifyIconW")
	extractIconEx     = shell32.NewProc("ExtractIconExW")
	getModuleHandle   = kernel32.NewProc("GetModuleHandleW")
	createFont        = gdi32.NewProc("CreateFontW")
	createSolidBrush  = gdi32.NewProc("CreateSolidBrush")
	deleteObject      = gdi32.NewProc("DeleteObject")
	selectObject      = gdi32.NewProc("SelectObject")
	setBkMode         = gdi32.NewProc("SetBkMode")
	setTextColor      = gdi32.NewProc("SetTextColor")
	getTextExtent     = gdi32.NewProc("GetTextExtentPoint32W")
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

type winRect struct{ left, top, right, bottom int32 }

// menuInfo mirrors MENUINFO; only hbrBack is set, so
// the menu frame/gaps paint menuBg instead of the
// system light frame around owner-drawn dark rows.
type menuInfo struct {
	cbSize          uint32
	fMask           uint32
	dwStyle         uint32
	cyMax           uint32
	hbrBack         uintptr
	dwContextHelpID uint32
	_               uint32
	dwMenuData      uintptr
}

const mimBackground = 0x00000002

type winSize struct{ cx, cy int32 }

// measureItemStruct / drawItemStruct mirror
// MEASUREITEMSTRUCT / DRAWITEMSTRUCT. amd64 layout:
// five UINTs, padding, then pointer-sized fields;
// itemData carries the menuEntries index.
type measureItemStruct struct {
	ctlType    uint32
	ctlID      uint32
	itemID     uint32
	itemWidth  uint32
	itemHeight uint32
	itemData   uintptr
}

type drawItemStruct struct {
	ctlType    uint32
	ctlID      uint32
	itemID     uint32
	itemAction uint32
	itemState  uint32
	hwndItem   uintptr
	hDC        uintptr
	rcItem     winRect
	itemData   uintptr
}

// amd64 layout assertions (compile-time): a size drift
// here corrupts measure/draw silently at runtime.
var (
	_ = [1]struct{}{}[unsafe.Sizeof(measureItemStruct{})-32]
	_ = [1]struct{}{}[unsafe.Sizeof(drawItemStruct{})-64]
)

// menuEntry is one owner-drawn row: a MenuItem, or the
// separator before quit (separator=true, item unused).
type menuEntry struct {
	item      MenuItem
	separator bool
}

type tray struct {
	sup        *Supervisor
	hwnd       uintptr
	icon       uintptr
	taskbarMsg uintptr
	visible    bool // rescue icon currently in the tray
	lastTip    string
	ready      chan struct{}
	// menu render state, tray thread only, live only
	// while showMenu's TrackPopupMenu is modal.
	menuEntries []menuEntry
	menuFont    uintptr
	menuDPI     int32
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
	// initial add only if the rescue icon should show;
	// Run refreshes again after the first reconcile.
	t.refresh()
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
	t.visible = true
}

func (t *tray) removeIcon() {
	nid := t.notifyData(t.lastTip)
	shellNotifyIcon.Call(nimDelete,
		uintptr(unsafe.Pointer(&nid)))
	t.visible = false
}

// refresh settles rescue visibility against the shell
// snapshot: add on becoming visible, delete on
// becoming hidden (shell running with its tray), tip
// modify only while visible and only on change
// (NIM_MODIFY churns explorer).
func (t *tray) refresh() {
	shell, daemon, flagOff := t.sup.Snapshot()
	want := TrayVisible(shell)
	switch {
	case want && !t.visible:
		t.addIcon()
	case !want && t.visible:
		t.removeIcon()
	case want && t.visible:
		tip := Tooltip(shell, daemon, flagOff)
		if tip != t.lastTip {
			t.lastTip = tip
			nid := t.notifyData(tip)
			shellNotifyIcon.Call(nimModify,
				uintptr(unsafe.Pointer(&nid)))
		}
	}
}

func (t *tray) wndProc(hwnd uintptr, msg uint32,
	wParam, lParam uintptr) uintptr {
	switch {
	case msg == wmTrayCallback:
		// callbacks only arrive while the icon exists,
		// i.e. while visible: left-click toggle-bar and
		// the menu never fire under the shell tray.
		switch uint32(lParam) {
		case wmLButtonUp:
			t.sup.actions <- ActionToggleBar
		case wmRButtonUp:
			t.showMenu()
		}
		return 0
	case msg == wmTrayRefresh:
		t.refresh()
		return 0
	case msg == wmTrayClose:
		if t.visible {
			t.removeIcon()
		}
		destroyWindow.Call(hwnd)
		return 0
	case t.taskbarMsg != 0 && uintptr(msg) == t.taskbarMsg:
		if t.visible {
			t.addIcon() // explorer restarted
		}
		return 0
	case msg == wmMeasureItem:
		if t.measureItem(lParam) {
			return 1
		}
	case msg == wmDrawItem:
		if t.drawItem(lParam) {
			return 1
		}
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
	entries := make([]menuEntry, 0, len(items)+1)
	for _, item := range items {
		if item.ID == "quit" {
			entries = append(entries,
				menuEntry{separator: true})
		}
		entries = append(entries, menuEntry{item: item})
	}
	menu, _, _ := createPopupMenu.Call()
	if menu == 0 {
		return
	}
	defer destroyMenu.Call(menu)
	if brush, _, _ := createSolidBrush.Call(menuBg); brush != 0 {
		defer deleteObject.Call(brush)
		info := menuInfo{
			cbSize:  uint32(unsafe.Sizeof(menuInfo{})),
			fMask:   mimBackground,
			hbrBack: brush,
		}
		setMenuInfo.Call(menu,
			uintptr(unsafe.Pointer(&info)))
	}
	// render state for WM_MEASUREITEM/WM_DRAWITEM,
	// which arrive inside the modal TrackPopupMenu.
	t.menuEntries = entries
	t.menuDPI = systemDPI()
	t.menuFont = menuFontAt(t.menuDPI)
	defer func() {
		if t.menuFont != 0 {
			deleteObject.Call(t.menuFont)
			t.menuFont = 0
		}
		t.menuEntries = nil
	}()
	for i, entry := range entries {
		flags := uintptr(mfOwnerDraw)
		id := uintptr(i + 1)
		if entry.separator {
			flags |= mfSeparator
			id = 0 // never returned as a command
		} else {
			if !entry.item.Enabled {
				flags |= mfGrayed
			}
			if entry.item.Checked {
				flags |= mfChecked
			}
		}
		// owner-draw: lParam is itemData (entry index),
		// not a label pointer; measure/draw read it back.
		appendMenu.Call(menu, flags, id, uintptr(i))
	}
	var pt winPoint
	getCursorPos.Call(uintptr(unsafe.Pointer(&pt)))
	setForegroundWin.Call(t.hwnd)
	cmd, _, _ := trackPopupMenu.Call(menu,
		tpmRightButton|tpmReturnCmd,
		uintptr(pt.x), uintptr(pt.y), 0, t.hwnd, 0)
	postMessage.Call(t.hwnd, wmNull, 0, 0)
	if cmd == 0 || int(cmd) > len(entries) {
		return
	}
	switch entries[cmd-1].item.ID {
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

// systemDPI: GetDpiForSystem (win10 1607+), 96 fallback.
func systemDPI() int32 {
	if err := getDpiForSystem.Find(); err != nil {
		return 96
	}
	dpi, _, _ := getDpiForSystem.Call()
	if dpi == 0 {
		return 96
	}
	return int32(dpi)
}

// scaleDPI scales a 96-dpi design value to dpi.
func scaleDPI(v, dpi int32) int32 {
	return (v*dpi + 48) / 96
}

// menuFontAt: Consolas 9.5pt at dpi, matching the
// shell TrayService menu font. Negative height =
// character height in pixels.
func menuFontAt(dpi int32) uintptr {
	height := -((95*dpi + 360) / 720) // 9.5pt -> px
	font, _, _ := createFont.Call(
		uintptr(uint32(height)), 0, 0, 0,
		fwNormal, 0, 0, 0,
		defaultCharset, outDefaultPrecis,
		clipDefaultPrecis, cleartypeQuality,
		fixedPitchModern,
		uintptr(unsafe.Pointer(mustUTF16("Consolas"))))
	return font
}

func (t *tray) menuEntryAt(itemData uintptr) (menuEntry, bool) {
	if int(itemData) >= len(t.menuEntries) {
		return menuEntry{}, false
	}
	return t.menuEntries[itemData], true
}

func (t *tray) measureItem(lParam uintptr) bool {
	// lParam is a win32-owned struct pointer; the
	// double conversion is the vet-clean form for
	// syscall callback params.
	mis := (*measureItemStruct)(
		*(*unsafe.Pointer)(unsafe.Pointer(&lParam)))
	if mis.ctlType != odtMenu {
		return false
	}
	entry, ok := t.menuEntryAt(mis.itemData)
	if !ok {
		return false
	}
	dpi := t.menuDPI
	if dpi == 0 {
		dpi = 96
	}
	if entry.separator {
		mis.itemWidth = 0
		mis.itemHeight = uint32(scaleDPI(9, dpi))
		return true
	}
	// width = check gutter + text extent + right pad;
	// height fixed row. status line is the widest row
	// and sizes the menu, same as the shell tray.
	textWidth := int32(0)
	if dc, _, _ := getDC.Call(t.hwnd); dc != 0 {
		oldFont, _, _ := selectObject.Call(dc, t.menuFont)
		label := syscall.StringToUTF16(entry.item.Label)
		if len(label) > 0 {
			var size winSize
			getTextExtent.Call(dc,
				uintptr(unsafe.Pointer(&label[0])),
				uintptr(len(label)-1), // sans NUL
				uintptr(unsafe.Pointer(&size)))
			textWidth = size.cx
		}
		if oldFont != 0 {
			selectObject.Call(dc, oldFont)
		}
		releaseDC.Call(t.hwnd, dc)
	}
	mis.itemWidth = uint32(scaleDPI(28, dpi) + textWidth +
		scaleDPI(18, dpi))
	mis.itemHeight = uint32(scaleDPI(24, dpi))
	return true
}

func fillRectColor(dc uintptr, rect winRect, color uintptr) {
	brush, _, _ := createSolidBrush.Call(color)
	if brush == 0 {
		return
	}
	fillRect.Call(dc, uintptr(unsafe.Pointer(&rect)), brush)
	deleteObject.Call(brush)
}

func (t *tray) drawItem(lParam uintptr) bool {
	dis := (*drawItemStruct)(
		*(*unsafe.Pointer)(unsafe.Pointer(&lParam)))
	if dis.ctlType != odtMenu {
		return false
	}
	entry, ok := t.menuEntryAt(dis.itemData)
	if !ok {
		return false
	}
	dpi := t.menuDPI
	if dpi == 0 {
		dpi = 96
	}
	rect := dis.rcItem
	selected := dis.itemState&odsSelected != 0 &&
		dis.itemState&(odsGrayed|odsDisabled) == 0
	bg := menuBg
	if selected {
		bg = menuSelectedBg
	}
	fillRectColor(dis.hDC, rect, bg)
	if entry.separator {
		line := winRect{
			left:   rect.left + scaleDPI(10, dpi),
			right:  rect.right - scaleDPI(10, dpi),
			top:    (rect.top + rect.bottom) / 2,
			bottom: (rect.top+rect.bottom)/2 + 1,
		}
		if h := scaleDPI(1, dpi); h > 1 {
			line.bottom = line.top + h
		}
		fillRectColor(dis.hDC, line, menuSeparator)
		return true
	}
	oldFont, _, _ := selectObject.Call(dis.hDC, t.menuFont)
	setBkMode.Call(dis.hDC, bkTransparent)
	gutter := scaleDPI(28, dpi)
	if dis.itemState&odsChecked != 0 {
		setTextColor.Call(dis.hDC, menuAccent)
		checkRect := winRect{
			left:   rect.left + scaleDPI(7, dpi),
			top:    rect.top,
			right:  rect.left + gutter,
			bottom: rect.bottom,
		}
		drawText.Call(dis.hDC,
			uintptr(unsafe.Pointer(mustUTF16("✓"))),
			^uintptr(0), // -1: NUL-terminated
			uintptr(unsafe.Pointer(&checkRect)),
			dtLeft|dtVCenter|dtSingleLine|dtNoPrefix)
	}
	fg := menuFg
	if dis.itemState&(odsGrayed|odsDisabled) != 0 {
		fg = menuDisabledFg
	}
	setTextColor.Call(dis.hDC, fg)
	textRect := winRect{
		left:   rect.left + gutter,
		top:    rect.top,
		right:  rect.right - scaleDPI(6, dpi),
		bottom: rect.bottom,
	}
	drawText.Call(dis.hDC,
		uintptr(unsafe.Pointer(mustUTF16(entry.item.Label))),
		^uintptr(0),
		uintptr(unsafe.Pointer(&textRect)),
		dtLeft|dtVCenter|dtSingleLine|dtNoPrefix)
	if oldFont != 0 {
		selectObject.Call(dis.hDC, oldFont)
	}
	return true
}
