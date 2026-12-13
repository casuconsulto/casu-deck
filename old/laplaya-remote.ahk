#Requires AutoHotkey v2.0
#SingleInstance Force
; laplaya-remote -- display + keybinds for the la.playa desktop
; daemon. pure ascii on purpose: windows tooling and encodings
; have hurt us before.
;
; architecture (oz, dec 13 2026): laplaya-daemon.ps1 is the
; desktop session -- it polls the player api for target=desktop
; commands, heartbeats now-playing, and plays audio locally via
; wpf mediaplayer (in-box windows, no installs, no browser).
; laplaya-driver.ps1 is the api/local cli. this script is only
; the bar, the keybinds, and the search box; every action shells
; out to the driver, which talks to the daemon over a local named
; pipe (instant) or the api queue (daemon down).
;
; auth: first run asks for the la.playa passcode, the driver
; trades it for an oz token (30-day) in laplaya-remote.ini.
; the passcode is never saved; the token is the credential.
;
; the bar: borderless, always on top, anchored to a screen
; corner/edge (bottom-right above the taskbar by default),
; semi-transparent until hovered. alt-drag snaps to anchors only.
; layout=big in the ini brings back the big-button window.
;
; keybinds (global; ctrl+alt+/ lists them all):
;   ctrl+win+kp6 next        ctrl+win+kp4 previous
;   ctrl+win+kp5 play/pause  ctrl+win+kp0 stop
;   ctrl+win+kp* shuffle     ctrl+win+kp+ repeat
;   ctrl+alt+kp. mute        ctrl+win+kpenter search
;   ctrl+win+kp/ show/hide bar  ctrl+win+kp- daemon status
;   ctrl+alt+win+space/left/right/up/down/m/f/h/p semantic set
;   ctrl+alt+/ keybinds list popup
; search box: up/down pick, enter plays, shift+enter queues next,
; esc closes. hiding the bar keeps keybinds + tray alive.

global INI := A_ScriptDir "\laplaya-remote.ini"
global DRIVER := A_ScriptDir "\laplaya-driver.ps1"
global DAEMON := A_ScriptDir "\laplaya-daemon.ps1"
global STATUS := A_ScriptDir "\laplaya-status.json"
global Volume := Float(IniRead(INI, "state", "volume", "0.8"))
global Layout := StrLower(IniRead(INI, "ui", "layout", "sleek"))
global AnchorList := ["bottom-right", "bottom-center", "bottom-left",
    "top-right", "top-center", "top-left",
    "right-center", "left-center"]
global Anchor := NormalizeAnchor(
    StrLower(IniRead(INI, "ui", "anchor", "bottom-right")))
global AlwaysTop := IniRead(INI, "ui", "always_on_top", "1") = "1"
global Fade := IniRead(INI, "ui", "fade", "1") = "1"
global IdleOpacity := Integer(IniRead(INI, "ui", "idle_opacity", "205"))
global SavedX := IniRead(INI, "ui", "x", "")
global SavedY := IniRead(INI, "ui", "y", "")
global Autolaunch := IniRead(INI, "player", "autolaunch", "1") = "1" ; daemon
global DaemonLastLaunch := 0 ; a_tickcount of last spawn attempt
global StartupLnk := A_Startup "\laplaya-remote.lnk"
global Results := []          ; parallel to the listbox rows
global SearchOpen := false
global KeybindWin := "" ; keybinds popup, built lazily on first toggle
global Binds := [] ; populated in the hotkeys section, before registration
global IsPlaying := false

HasVal(arr, val) {
    for v in arr {
        if (v = val)
            return true
    }
    return false
}

; old ini values (right/left/top/bottom) mean the edge centers;
; bottom-center sits horizontally centered just above the taskbar
NormalizeAnchor(a) {
    switch a {
        case "right": return "right-center"
        case "left": return "left-center"
        case "top": return "top-center"
        case "bottom": return "bottom-center"
    }
    return HasVal(AnchorList, a) ? a : "bottom-right"
}

; ---------------------------------------------------------------- driver
; every api/daemon action goes through laplaya-driver.ps1.
; stdout is one json line; parse fields with plain regexes.
; (the old hand-rolled json unicode unescape crashed ahk pcre
; with error -10 on a backslash-u pattern; the driver owns json
; now, and titles arrive as real utf-8 text.)

Driver(args) {
    tmp := A_Temp "\laplaya-driver-out.txt"
    cmd := A_ComSpec ' /c powershell -NoProfile -ExecutionPolicy Bypass -File "'
        . DRIVER '" ' args ' > "' tmp '" 2>nul'
    RunWait(cmd, , "Hide")
    out := ""
    try out := FileRead(tmp, "UTF-8")
    try FileDelete(tmp)
    return out
}

QuoteArg(s) {
    return '"' StrReplace(s, '"', '\"') '"'
}

JsonStr(text, field) {
    if RegExMatch(text, '"' field '"\s*:\s*"((?:[^"\\]|\\.)*)"', &m)
        return JsonUnesc(m[1])
    return ""
}

JsonUnesc(s) {
    s := StrReplace(s, '\"', '"')
    s := StrReplace(s, "\/", "/")
    s := StrReplace(s, "\n", "`n")
    s := StrReplace(s, "\r", "")
    s := StrReplace(s, "\t", " ")
    s := StrReplace(s, "\\", "\")
    return s
}

JsonOk(text) {
    return RegExMatch(text, '"ok"\s*:\s*true') > 0
}

; ---------------------------------------------------------------- auth

Login() {
    ib := InputBox("la.playa passcode:", "laplaya-remote login", "Password w320 h130")
    if (ib.Result != "OK" || ib.Value = "")
        return false
    ; passcode travels via env to the driver child only, never
    ; saved, never on a command line
    EnvSet("LAPLAYA_PASSCODE", ib.Value)
    out := Driver("auth")
    EnvSet("LAPLAYA_PASSCODE", "")
    if !JsonOk(out) {
        TrayTip("login failed -- wrong passcode?", "laplaya-remote", 3)
        return false
    }
    TrayTip("logged in. token good for 30 days.", "laplaya-remote", 1)
    EnsureDaemon(true)
    return true
}

HasToken() {
    return RegExMatch(Driver("auth-status"), '"has_token"\s*:\s*true') > 0
}

; ---------------------------------------------------------------- commands

SendCmd(cmd, arg := "", retry := true) {
    out := Driver("command " cmd (arg = "" ? "" : " " arg))
    if JsonOk(out) {
        SetTimer(PollNow, -600)
        return true
    }
    if (InStr(out, "unauthorized") && retry) {
        if Login()
            return SendCmd(cmd, arg, false)
        return false
    }
    TrayTip(cmd " failed: " JsonStr(out, "error"), "laplaya-remote", 3)
    return false
}

CmdToggle(*) => SendCmd("toggle")
CmdNext(*) => SendCmd("next")
CmdPrev(*) => SendCmd("prev")
CmdStop(*) => SendCmd("stop")
CmdShuffle(*) => SendCmd("shuffle")
CmdRepeat(*) => SendCmd("repeat")
CmdMute(*) => SendCmd("mute")

CmdVolume(delta) {
    global Volume
    Volume := Max(0.0, Min(1.0, Volume + delta))
    IniWrite(Round(Volume, 2), INI, "state", "volume")
    SendCmd("volume", Round(Volume, 2))
    UpdateVolumeLabel()
}
CmdVolUp(*) => CmdVolume(0.05)
CmdVolDown(*) => CmdVolume(-0.05)

; ---------------------------------------------------------------- menus
; built before the gui on purpose: PlaceBar -> AnchorBar ->
; RefreshAnchorChecks runs at first show, and an unassigned
; AnchorMenu there is exactly the crash oz hit on first launch.
; every top-level global assignment stays above Win.Show().

global AnchorMenu := Menu()
for edge in AnchorList
    AnchorMenu.Add(edge, MakeAnchorFn(edge))
MakeAnchorFn(edge) => (*) => AnchorBar(edge)

global BarMenu := Menu()
BarMenu.Add("stop", CmdStop)
BarMenu.Add("shuffle", CmdShuffle)
BarMenu.Add("repeat", CmdRepeat)
BarMenu.Add("mute", CmdMute)
BarMenu.Add()
BarMenu.Add("anchor", AnchorMenu)
BarMenu.Add("always on top", (*) => ToggleAlwaysTop())
BarMenu.Add("daemon status (ctrl+win+kp-)", DaemonStatus)
BarMenu.Add("start daemon", (*) => EnsureDaemon(true))
BarMenu.Add("hide bar (ctrl+win+kp/)", ToggleBar)
BarMenu.Add("keybinds (ctrl+alt+/)", ToggleKeybinds)
BarMenu.Add()
BarMenu.Add("exit", (*) => ExitApp())

RefreshAnchorChecks() {
    if !IsSet(AnchorMenu)
        return
    for edge in AnchorList {
        if (edge = Anchor)
            AnchorMenu.Check(edge)
        else
            AnchorMenu.Uncheck(edge)
    }
}

; ---------------------------------------------------------------- gui

global Win := Gui(, "la.playa remote")
Win.BackColor := "0A0A0A"
global NowTitle := ""
global NowSub := ""
global VolLabel := ""
global PlayBtn := ""
global SearchEdit := ""
global SearchList := ""
global SearchHint := ""
global Dragging := false
; snap preview shown while alt-dragging: click-through, translucent
global Ghost := Gui("+ToolWindow -Caption +AlwaysOnTop +E0x20 +Border")
Ghost.BackColor := "00E5FF"

Btn(label, fn, opts := "") {
    b := Win.AddButton(opts, label)
    b.SetFont("s11 bold c0A0A0A", "Consolas")
    b.OnEvent("Click", fn)
    return b
}

BuildSleek() {
    global NowTitle, VolLabel, PlayBtn, SearchEdit, SearchList, SearchHint
    Win.Opt("-Caption +ToolWindow +Border")
    Win.MarginX := 6
    Win.MarginY := 5
    Win.SetFont("s11 c39FF6A", "Consolas")
    Btn("|<", CmdPrev, "xm w36 h30")
    PlayBtn := Btn("|>", CmdToggle, "x+4 w42 h30")
    Btn(">|", CmdNext, "x+4 w36 h30")
    ; 0x100 = SS_NOTIFY so the title can be a drag handle
    NowTitle := Win.AddText("x+8 w238 h30 0x100 0x200", "nothing playing")
    NowTitle.SetFont("s11 cFF2EC4", "Consolas")
    Btn("-", CmdVolDown, "x+4 w28 h30")
    VolLabel := Win.AddText("x+2 w44 h30 Center 0x200", "")
    VolLabel.SetFont("s10 c39FF6A", "Consolas")
    Btn("+", CmdVolUp, "x+2 w28 h30")
    Btn("find", (*) => ToggleSearch(), "x+4 w48 h30")
    SearchEdit := Win.AddEdit("xm w522 h30 Hidden", "")
    SearchEdit.SetFont("s12 c39FF6A", "Consolas")
    SearchEdit.OnEvent("Change", (*) => RunSearch())
    SearchList := Win.AddListBox("xm w522 h220 Hidden", [])
    SearchList.SetFont("s11 c00E5FF", "Consolas")
    SearchList.OnEvent("DoubleClick", (*) => PlaySelected(false))
    SearchHint := Win.AddText("xm w522 h20 Hidden",
        "up/down pick - enter play - shift+enter queue next - esc close")
    SearchHint.SetFont("s9 c888888", "Consolas")
}

BuildBig() {
    global NowTitle, NowSub, VolLabel, PlayBtn
    global SearchEdit, SearchList, SearchHint
    Win.MarginX := 14
    Win.MarginY := 12
    Win.SetFont("s13 c39FF6A", "Consolas")
    NowTitle := Win.AddText("w460 h30", "nothing playing")
    NowTitle.SetFont("s16 bold cFF2EC4")
    NowSub := Win.AddText("w460 h24", "waiting for heartbeat...")
    NowSub.SetFont("s11 c00E5FF")
    BigBtn(label, fn, opts := "") {
        b := Win.AddButton(opts " h64", label)
        b.SetFont("s14 bold c0A0A0A", "Consolas")
        b.OnEvent("Click", fn)
        return b
    }
    BigBtn("|< prev", CmdPrev, "xm w148")
    PlayBtn := BigBtn("play/pause", CmdToggle, "x+8 w148")
    BigBtn("next >|", CmdNext, "x+8 w148")
    BigBtn("stop", CmdStop, "xm w148")
    BigBtn("shuffle", CmdShuffle, "x+8 w148")
    BigBtn("repeat", CmdRepeat, "x+8 w148")
    BigBtn("vol -", CmdVolDown, "xm w148")
    VolLabel := Win.AddText("x+8 w148 h64 Center 0x200", "")
    VolLabel.SetFont("s14 c39FF6A")
    BigBtn("vol +", CmdVolUp, "x+8 w148")
    BigBtn("mute", CmdMute, "xm w228")
    BigBtn("search", (*) => ToggleSearch(), "x+8 w228")
    SearchEdit := Win.AddEdit("xm w460 h34 Hidden", "")
    SearchEdit.SetFont("s13 c39FF6A", "Consolas")
    SearchEdit.OnEvent("Change", (*) => RunSearch())
    SearchList := Win.AddListBox("xm w460 h260 Hidden", [])
    SearchList.SetFont("s12 c00E5FF", "Consolas")
    SearchList.OnEvent("DoubleClick", (*) => PlaySelected(false))
    SearchHint := Win.AddText("xm w460 h22 Hidden",
        "up/down pick - enter play - shift+enter queue next - esc close")
    SearchHint.SetFont("s10 c888888")
}

if (Layout = "big")
    BuildBig()
else
    BuildSleek()

Win.OnEvent("Close", (*) => (Win.Hide(), true))
Win.OnEvent("ContextMenu", (*) => BarMenu.Show())
UpdateVolumeLabel()
ApplyAlwaysTop()

; show once to learn our size, then park it where it belongs
Win.Show("AutoSize NoActivate")
if (Layout != "big")
    PlaceBar()
else if (SavedX != "" && SavedY != "")
    Win.Move(Integer(SavedX), Integer(SavedY))

UpdateVolumeLabel() {
    if (VolLabel != "")
        VolLabel.Text := (Layout = "big" ? "vol " : "")
            . Round(Volume * 100) "%"
}

ApplyAlwaysTop() {
    Win.Opt(AlwaysTop ? "+AlwaysOnTop" : "-AlwaysOnTop")
}

; ------------------------------------------------------- anchor / drag

WorkArea(&l, &t, &r, &b) {
    ; primary monitor work area: excludes the taskbar
    MonitorGetWorkArea(1, &l, &t, &r, &b)
}

PlaceBar() {
    ; anchored locations only -- a saved free-floating position from
    ; an older version is ignored, the anchor is the position
    AnchorBar(Anchor, false)
}

; top-left for an anchor, inside the work area (above the taskbar):
; 4 corners + 4 edge-centers, bottom-center included
AnchorPos(edge, w, h, &x, &y) {
    WorkArea(&l, &t, &r, &b)
    switch NormalizeAnchor(edge) {
        case "bottom-right": x := r - w, y := b - h
        case "bottom-left": x := l, y := b - h
        case "bottom-center": x := l + (r - l - w) // 2, y := b - h
        case "top-right": x := r - w, y := t
        case "top-left": x := l, y := t
        case "top-center": x := l + (r - l - w) // 2, y := t
        case "left-center": x := l, y := t + (b - t - h) // 2
        default: x := r - w, y := t + (b - t - h) // 2 ; right-center
    }
}

NearestAnchor(w, h, curX, curY) {
    nearest := "bottom-right", best := -1
    for edge in AnchorList {
        AnchorPos(edge, w, h, &x, &y)
        d := (x - curX) ** 2 + (y - curY) ** 2
        if (best < 0 || d < best)
            best := d, nearest := edge
    }
    return nearest
}

AnchorBar(edge, save := true) {
    global Anchor
    Anchor := NormalizeAnchor(edge)
    WinGetPos(, , &w, &h, Win.Hwnd)
    AnchorPos(Anchor, w, h, &x, &y)
    Win.Move(x, y)
    if (save) {
        IniWrite(Anchor, INI, "ui", "anchor")
        SavePos()
    }
    RefreshAnchorChecks()
}

SavePos() {
    global SavedX, SavedY
    WinGetPos(&x, &y, , , Win.Hwnd)
    SavedX := x, SavedY := y
    IniWrite(x, INI, "ui", "x")
    IniWrite(y, INI, "ui", "y")
}

; reposition by alt-drag only, and only to an anchored location.
; plain drag does nothing: the bar cannot be knocked loose.
OnMessage(0x0201, DragStart) ; WM_LBUTTONDOWN
DragStart(wParam, lParam, msg, hwnd) {
    global Dragging
    if (Layout = "big")
        return
    if (hwnd != Win.Hwnd && (NowTitle = "" || hwnd != NowTitle.Hwnd))
        return
    if !GetKeyState("Alt", "P")
        return
    Dragging := true
    SetTimer(GhostTick, 50)
    DllCall("ReleaseCapture")
    SendMessage(0x00A1, 2, 0, , Win.Hwnd) ; WM_NCLBUTTONDOWN, HTCAPTION
}

; ghost preview of the anchor the bar will snap to
GhostTick() {
    if !Dragging {
        SetTimer(GhostTick, 0)
        Ghost.Hide()
        return
    }
    WinGetPos(&x, &y, &w, &h, Win.Hwnd)
    AnchorPos(NearestAnchor(w, h, x, y), w, h, &gx, &gy)
    Ghost.Show("x" gx " y" gy " w" w " h" h " NoActivate")
    WinSetTransparent(70, Ghost.Hwnd)
}

OnMessage(0x0232, DragEnd) ; WM_EXITSIZEMOVE
DragEnd(wParam, lParam, msg, hwnd) {
    global Dragging
    if (hwnd != Win.Hwnd)
        return
    if (Layout = "big") {
        SavePos()
        return
    }
    if !Dragging
        return
    Dragging := false
    SetTimer(GhostTick, 0)
    Ghost.Hide()
    WinGetPos(&x, &y, &w, &h, Win.Hwnd)
    AnchorBar(NearestAnchor(w, h, x, y))
}

; semi-transparent until hovered (sleek only, ini fade=0 disables)
if (Layout != "big" && Fade)
    SetTimer(HoverFade, 250)
HoverFade() {
    if !DllCall("IsWindowVisible", "Ptr", Win.Hwnd)
        return
    MouseGetPos(&mx, &my)
    WinGetPos(&x, &y, &w, &h, Win.Hwnd)
    inside := (mx >= x && mx < x + w && my >= y && my < y + h)
    WinSetTransparent(inside ? 255 : IdleOpacity, Win.Hwnd)
}

ToggleBar(*) {
    if DllCall("IsWindowVisible", "Ptr", Win.Hwnd)
        Win.Hide()
    else
        Win.Show("NoActivate")
}

; ------------------------------------------------------- daemon
; the daemon is the desktop session. this wrapper only makes
; sure it is running (status file fresh = running; the daemon's
; own mutex makes double-spawn impossible) and reports status.
; rate-limited: at most one spawn attempt per 30s unless forced.
; search/find never launches anything.

DaemonFresh() {
    if !FileExist(STATUS)
        return false
    age := DateDiff(A_Now, FileGetTime(STATUS, "M"), "Seconds")
    return age < 10
}

EnsureDaemon(force := false) {
    global DaemonLastLaunch
    if DaemonFresh()
        return true
    if (!force && A_TickCount - DaemonLastLaunch < 30000)
        return false
    DaemonLastLaunch := A_TickCount
    Run('powershell -NoProfile -STA -WindowStyle Hidden '
        . '-ExecutionPolicy Bypass -File "' DAEMON '"', , "Hide")
    return true
}

DaemonStatus(*) {
    EnsureDaemon()
    out := Driver("now")
    title := JsonStr(out, "title")
    if (title = "")
        TrayTip(DaemonFresh() ? "daemon up, nothing playing"
            : "daemon starting...", "laplaya-remote", 1)
    else
        TrayTip((InStr(out, '"is_playing":true') ? "playing: " : "paused: ")
            . title " -- " JsonStr(out, "artist"), "laplaya-remote", 1)
}

if (Autolaunch)
    EnsureDaemon(true)

; ------------------------------------------------------------- startup

ToggleStartup(*) {
    if FileExist(StartupLnk) {
        FileDelete(StartupLnk)
    } else {
        FileCreateShortcut(A_AhkPath, StartupLnk, A_ScriptDir,
            '"' A_ScriptFullPath '"', "laplaya-remote")
    }
    RefreshStartupCheck()
}

RefreshStartupCheck() {
    if FileExist(StartupLnk)
        A_TrayMenu.Check("start with windows")
    else
        A_TrayMenu.Uncheck("start with windows")
}

; ---------------------------------------------------------------- search
; the driver filters the cached library; debounce keystrokes so
; powershell spawns stay sane. find never launches the daemon.

ToggleSearch(show := "") {
    global SearchOpen
    SearchOpen := (show = "") ? !SearchOpen : show
    SearchEdit.Visible := SearchOpen
    SearchList.Visible := SearchOpen
    SearchHint.Visible := SearchOpen
    Win.Show("AutoSize")
    if (Layout != "big")
        AnchorBar(Anchor, false)
    if (SearchOpen) {
        SearchEdit.Focus()
        RunSearch()
    }
}

OpenSearch(*) {
    Win.Show()
    ToggleSearch(true)
}

RunSearch() {
    SetTimer(DoSearch, -300)
}

DoSearch() {
    global Results
    if !SearchOpen
        return
    out := Driver("search " QuoteArg(SearchEdit.Value))
    Results := []
    rows := []
    pos := 1
    pat := '\{"id"\s*:\s*"((?:[^"\\]|\\.)*)"[^}]*?"title"\s*:\s*"((?:[^"\\]|\\.)*)"[^}]*?"artist"\s*:\s*"((?:[^"\\]|\\.)*)"'
    while (pos := RegExMatch(out, pat, &m, pos)) {
        track := { id: JsonUnesc(m[1]), title: JsonUnesc(m[2]),
                   artist: JsonUnesc(m[3]) }
        Results.Push(track)
        rows.Push(track.title " -- " track.artist)
        pos += StrLen(m[0])
    }
    SearchList.Delete()
    if (rows.Length) {
        SearchList.Add(rows)
        SearchList.Choose(1)
    }
    SearchHint.Text := Results.Length " results - up/down pick"
        . " - enter play - shift+enter queue next - esc close"
}

MoveSelection(delta) {
    n := Results.Length
    if (!n)
        return
    i := SearchList.Value
    i := (i = 0) ? 1 : Max(1, Min(n, i + delta))
    SearchList.Choose(i)
}

PlaySelected(queueNext) {
    i := SearchList.Value
    if (i < 1 || i > Results.Length)
        return
    track := Results[i]
    out := Driver((queueNext ? "queue " : "play ") QuoteArg(track.id)
        . (queueNext ? " -Next" : ""))
    if JsonOk(out) {
        TrayTip((queueNext ? "queued next: " : "playing: ")
            . track.title, "laplaya-remote", 1)
        ToggleSearch(false)
        SetTimer(PollNow, -600)
    } else if InStr(out, "unauthorized") {
        if Login()
            PlaySelected(queueNext)
    } else {
        TrayTip("failed: " JsonStr(out, "error"), "laplaya-remote", 3)
    }
}

SearchFocused() {
    try {
        return ControlGetFocus("A") = SearchEdit.ClassNN
    } catch {
        return false
    }
}

; ---------------------------------------------------------------- now playing

FmtTime(sec) {
    sec := Floor(sec)
    return Floor(sec / 60) ":" Format("{:02}", Mod(sec, 60))
}

Trunc(s, n) {
    return StrLen(s) > n ? SubStr(s, 1, n - 2) ".." : s
}

PollNow() {
    global IsPlaying
    out := Driver("now")
    title := JsonStr(out, "title")
    if (title = "") {
        NowTitle.Text := DaemonFresh() ? "nothing playing" : "daemon starting..."
        if (NowSub != "")
            NowSub.Text := "ctrl+win+kpenter to search"
        IsPlaying := false
        UpdatePlayBtn()
        return
    }
    artist := JsonStr(out, "artist")
    playing := RegExMatch(out, '"is_playing"\s*:\s*true') > 0
    stale := RegExMatch(out, '"stale"\s*:\s*true') > 0
    pos := 0
    if RegExMatch(out, '"position"\s*:\s*([0-9.]+)', &m)
        pos := Float(m[1])
    dur := 0
    if RegExMatch(out, '"duration"\s*:\s*([0-9.]+)', &m)
        dur := Float(m[1])
    IsPlaying := playing && !stale
    UpdatePlayBtn()
    if (Layout = "big") {
        NowTitle.Text := title
        state := stale ? "stale" : (playing ? "playing" : "paused")
        NowSub.Text := artist " - " state " - " FmtTime(pos) " / " FmtTime(dur)
    } else {
        glyph := stale ? "? " : (playing ? "|> " : "|| ")
        NowTitle.Text := glyph Trunc(title " -- " artist, 34) " " FmtTime(pos)
    }
}

UpdatePlayBtn() {
    if (PlayBtn = "")
        return
    PlayBtn.Text := (Layout = "big") ? "play/pause"
        : (IsPlaying ? "||" : "|>")
}

SetTimer(PollNow, Integer(IniRead(INI, "ui", "poll_ms", "3000")))
PollNow()

; ---------------------------------------------------------------- tray

A_TrayMenu.Delete()
A_TrayMenu.Add("daemon status", DaemonStatus)
A_TrayMenu.Add("start daemon", (*) => EnsureDaemon(true))
A_TrayMenu.Add("show / hide bar", ToggleBar)
A_TrayMenu.Add("search", OpenSearch)
A_TrayMenu.Add("keybinds (ctrl+alt+/)", ToggleKeybinds)
A_TrayMenu.Add("anchor", AnchorMenu)
A_TrayMenu.Add("always on top", (*) => ToggleAlwaysTop())
if (AlwaysTop) {
    A_TrayMenu.Check("always on top")
    BarMenu.Check("always on top")
}
A_TrayMenu.Add("start with windows", ToggleStartup)
A_TrayMenu.Add("re-login", (*) => Relogin())
A_TrayMenu.Add()
A_TrayMenu.Add("exit", (*) => ExitApp())
A_TrayMenu.Default := "daemon status" ; tray double-click
RefreshAnchorChecks()
RefreshStartupCheck()

Relogin() {
    IniDelete(INI, "auth", "token")
    Login()
}

ToggleAlwaysTop() {
    global AlwaysTop
    AlwaysTop := !AlwaysTop
    IniWrite(AlwaysTop ? "1" : "0", INI, "ui", "always_on_top")
    ApplyAlwaysTop()
    if (AlwaysTop) {
        A_TrayMenu.Check("always on top")
        BarMenu.Check("always on top")
    } else {
        A_TrayMenu.Uncheck("always on top")
        BarMenu.Uncheck("always on top")
    }
}

; first run: which la.playa instance? default is oz's; self-
; hosters point it at their own. written to ini [config], the
; driver/daemon read it from there (env LAPLAYA_BASE overrides).
if (IniRead(INI, "config", "player_base_url", "") = "") {
    ib := InputBox("la.playa base url:", "laplaya-remote setup",
        "w420 h130", "https://tunes.casuconsulto.click")
    url := (ib.Result = "OK" && ib.Value != "")
        ? ib.Value : "https://tunes.casuconsulto.click"
    IniWrite(url, INI, "config", "player_base_url")
}
; no token yet -> passcode prompt once, then daemon
if !HasToken()
    Login()

; ---------------------------------------------------------------- hotkeys
; one data structure registers the binds AND renders the keybinds
; popup (ctrl+alt+/), so the list cannot drift from reality.
; entries without fn are context keys (search box), listed only.

ToggleKeybinds(*) {
    global KeybindWin
    if (KeybindWin != "" && DllCall("IsWindowVisible", "Ptr", KeybindWin.Hwnd)) {
        KeybindWin.Hide()
        return
    }
    if (KeybindWin = "") {
        KeybindWin := Gui("+AlwaysOnTop -Caption +ToolWindow +Border",
            "la.playa keybinds")
        KeybindWin.BackColor := "0A0A0A"
        KeybindWin.MarginX := 18
        KeybindWin.MarginY := 14
        KeybindWin.SetFont("s13 bold cFF2EC4", "Consolas")
        KeybindWin.AddText("w520", "la.playa keybinds")
        group := ""
        for b in Binds {
            if (b.group != group) {
                group := b.group
                t := KeybindWin.AddText("xm w520 y+12", group)
                t.SetFont("s11 bold cFF2EC4", "Consolas")
            }
            row := KeybindWin.AddText("xm w520 y+2",
                Format("{:-24} {}", b.display, b.action))
            row.SetFont("s11 c39FF6A", "Consolas")
        }
        hint := KeybindWin.AddText("xm w520 y+14",
            "esc or ctrl+alt+/ closes")
        hint.SetFont("s9 c888888", "Consolas")
        KeybindWin.OnEvent("Close", (*) => KeybindWin.Hide())
    }
    KeybindWin.Show("Center")
}
HideKeybinds(*) {
    if (KeybindWin != "")
        KeybindWin.Hide()
}

Binds := [
    { group: "transport", keys: "^#Numpad6", display: "ctrl+win+kp6", action: "next", fn: CmdNext },
    { group: "transport", keys: "^#Numpad4", display: "ctrl+win+kp4", action: "previous", fn: CmdPrev },
    { group: "transport", keys: "^#Numpad5", display: "ctrl+win+kp5", action: "play / pause", fn: CmdToggle },
    { group: "transport", keys: "^#Numpad0", display: "ctrl+win+kp0", action: "stop", fn: CmdStop },
    { group: "transport", keys: "^#NumpadMult", display: "ctrl+win+kp*", action: "shuffle", fn: CmdShuffle },
    { group: "transport", keys: "^#NumpadAdd", display: "ctrl+win+kp+", action: "repeat", fn: CmdRepeat },
    { group: "transport", keys: "^!NumpadDot", display: "ctrl+alt+kp.", action: "mute", fn: CmdMute },
    { group: "search", keys: "^#NumpadEnter", display: "ctrl+win+kpenter", action: "search tracks", fn: OpenSearch },
    { group: "search", keys: "", display: "enter", action: "play selected (in search)" },
    { group: "search", keys: "", display: "shift+enter", action: "queue selected next (in search)" },
    { group: "search", keys: "", display: "up / down", action: "pick result (in search)" },
    { group: "search", keys: "", display: "esc", action: "close search (in search)" },
    { group: "bar + player", keys: "^#NumpadDiv", display: "ctrl+win+kp/", action: "show / hide bar", fn: ToggleBar },
    { group: "bar + player", keys: "^#NumpadSub", display: "ctrl+win+kp-", action: "daemon status", fn: DaemonStatus },
    { group: "bar + player", keys: "^!/", display: "ctrl+alt+/", action: "this keybinds list", fn: ToggleKeybinds },
    { group: "semantic (ctrl+alt+win)", keys: "^!#Space", display: "ctrl+alt+win+space", action: "play / pause", fn: CmdToggle },
    { group: "semantic (ctrl+alt+win)", keys: "^!#Left", display: "ctrl+alt+win+left", action: "previous", fn: CmdPrev },
    { group: "semantic (ctrl+alt+win)", keys: "^!#Right", display: "ctrl+alt+win+right", action: "next", fn: CmdNext },
    { group: "semantic (ctrl+alt+win)", keys: "^!#Up", display: "ctrl+alt+win+up", action: "volume up", fn: CmdVolUp },
    { group: "semantic (ctrl+alt+win)", keys: "^!#Down", display: "ctrl+alt+win+down", action: "volume down", fn: CmdVolDown },
    { group: "semantic (ctrl+alt+win)", keys: "^!#m", display: "ctrl+alt+win+m", action: "mute", fn: CmdMute },
    { group: "semantic (ctrl+alt+win)", keys: "^!#f", display: "ctrl+alt+win+f", action: "search tracks", fn: OpenSearch },
    { group: "semantic (ctrl+alt+win)", keys: "^!#h", display: "ctrl+alt+win+h", action: "show / hide bar", fn: ToggleBar },
    { group: "semantic (ctrl+alt+win)", keys: "^!#p", display: "ctrl+alt+win+p", action: "daemon status", fn: DaemonStatus },
]
; keybind overrides: ini [keybinds] <slug>=<ahk keys>, e.g.
; next=^#Numpad6. slugs: next previous toggle stop shuffle repeat
; mute search bar daemon keybinds, semantic set prefixed sem-.
SlugFor(b) {
    sem := InStr(b.group, "semantic") ? "sem-" : ""
    switch b.action {
        case "next": return sem "next"
        case "previous": return sem "previous"
        case "play / pause": return sem "toggle"
        case "stop": return sem "stop"
        case "shuffle": return sem "shuffle"
        case "repeat": return sem "repeat"
        case "mute": return sem "mute"
        case "search tracks": return sem "search"
        case "show / hide bar": return sem "bar"
        case "daemon status": return sem "daemon"
        case "this keybinds list": return "keybinds"
        case "volume up": return "sem-volume-up"
        case "volume down": return "sem-volume-down"
    }
    return ""
}
for b in Binds {
    if b.HasOwnProp("fn") {
        slug := SlugFor(b)
        override := (slug = "") ? "" : IniRead(INI, "keybinds", slug, "")
        if (override != "") {
            b.keys := override
            b.display := override
        }
        Hotkey(b.keys, b.fn)
    }
}

; search-box keys, only while the edit has focus
#HotIf WinActive("la.playa remote") && SearchFocused()
Enter::PlaySelected(false)
+Enter::PlaySelected(true)
Up::MoveSelection(-1)
Down::MoveSelection(1)
Escape::ToggleSearch(false)
#HotIf

; esc closes the keybinds popup
#HotIf WinActive("la.playa keybinds")
Escape::HideKeybinds()
#HotIf
