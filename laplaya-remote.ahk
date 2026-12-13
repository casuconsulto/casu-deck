#Requires AutoHotkey v2.0
#SingleInstance Force
; laplaya-remote -- global keybinds + sleek anchored bar for la.playa.
; pure ascii on purpose: windows tooling and encodings have hurt us before.
;
; auth: first run asks for the la.playa passcode, exchanges it at
; POST /api/player/auth for an oz session token (30-day), stores the
; token in laplaya-remote.ini beside this script. commands go to
; POST /api/player/command with { cmd, token, ...args } -- the same
; path the /remote/ page uses. no server secret lives in this file.
; now-playing polls GET /api/player/now (public). search filters a
; cached copy of /data.json locally; there is no search api.
;
; the bar (default layout): borderless, always on top, anchored to a
; screen corner/edge (bottom-right, above the taskbar, by default),
; semi-transparent until hovered. alt-drag it by its background/title
; to reposition: a ghost previews the nearest edge/corner anchor and
; it snaps there on release -- anchored locations only, never free-
; floating, and plain drag does nothing so it can't be knocked loose.
; right-click it for stop/shuffle/repeat/mute/anchor/hide.
; layout=big in the ini brings back the big-button window.
;
; keybinds (global):
;   ctrl+win+kp6 next        ctrl+win+kp4 previous
;   ctrl+win+kp5 play/pause  ctrl+win+kp0 stop
;   ctrl+win+kp* shuffle     ctrl+win+kp+ repeat
;   ctrl+alt+kp. mute        ctrl+win+kpenter search
;   ctrl+win+kp/ show/hide bar  ctrl+win+kp- show/hide player window
;   ctrl+alt+win+space toggle  ctrl+alt+win+left/right prev/next
;   ctrl+alt+win+up/down volume  ctrl+alt+win+m mute
;   ctrl+alt+win+f search      ctrl+alt+win+h show/hide bar
;   ctrl+alt+win+p show/hide player window
;
; embedded player: an app-mode edge/chrome window (own profile dir
; beside the script) runs la.playa in the background, so no browser
; tab has to stay open. log in once inside that window -- it IS the
; session the keybinds drive. hiding it keeps audio playing.
; in the search box: up/down pick, enter plays, shift+enter queues
; next, esc closes the panel. hiding the bar keeps keybinds and the
; tray icon alive; tray exits for real.

global BASE := "https://tunes.casuconsulto.click"
global INI := A_ScriptDir "\laplaya-remote.ini"
global CACHE := A_ScriptDir "\data-cache.json"
global Token := IniRead(INI, "auth", "token", "")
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
global Autolaunch := IniRead(INI, "player", "autolaunch", "1") = "1"
global PlayerHwnd := 0
global PlayerPid := 0
global StartupLnk := A_Startup "\laplaya-remote.lnk"
global Library := []          ; [{id, title, artist, hay}]
global Results := []          ; parallel to the listbox rows
global SearchOpen := false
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

; ---------------------------------------------------------------- http

Http(method, path, body := "") {
    req := ComObject("WinHttp.WinHttpRequest.5.1")
    req.SetTimeouts(3000, 3000, 5000, 10000)
    req.Open(method, BASE path, false)
    if (body != "") {
        req.SetRequestHeader("Content-Type", "application/json")
        req.Send(body)
    } else {
        req.Send()
    }
    return { status: req.Status, text: req.ResponseText }
}

JsonEsc(s) {
    s := StrReplace(s, "\", "\\")
    s := StrReplace(s, '"', '\"')
    s := StrReplace(s, "`n", "\n")
    s := StrReplace(s, "`r", "\r")
    s := StrReplace(s, "`t", "\t")
    return s
}

; pull one string field out of a flat-ish json response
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
    ; \uXXXX, basic plane only; good enough for titles
    while RegExMatch(s, "\\u([0-9a-fA-F]{4})", &m)
        s := StrReplace(s, m[0], Chr("0x" m[1]))
    s := StrReplace(s, "\\", "\")
    return s
}

; ---------------------------------------------------------------- auth

Login() {
    global Token
    ib := InputBox("la.playa passcode:", "laplaya-remote login", "Password w320 h130")
    if (ib.Result != "OK" || ib.Value = "")
        return false
    try {
        r := Http("POST", "/api/player/auth",
            '{"passcode":"' JsonEsc(ib.Value) '"}')
    } catch as e {
        TrayTip("login failed: " e.Message, "laplaya-remote", 3)
        return false
    }
    if (r.status != 200) {
        TrayTip("login failed (" r.status ") -- wrong passcode?", "laplaya-remote", 3)
        return false
    }
    Token := JsonStr(r.text, "token")
    if (Token = "") {
        TrayTip("login failed: no token in response", "laplaya-remote", 3)
        return false
    }
    IniWrite(Token, INI, "auth", "token")
    TrayTip("logged in. token good for 30 days.", "laplaya-remote", 1)
    return true
}

EnsureToken() {
    global Token
    if (Token != "")
        return true
    return Login()
}

; ---------------------------------------------------------------- commands

; argsJson is a raw json fragment like ',"level":0.5' or ""
SendCmd(cmd, argsJson := "", retry := true) {
    global Token
    if !EnsureToken()
        return false
    body := '{"cmd":"' cmd '","target":"desktop","token":"' JsonEsc(Token) '"' argsJson "}"
    try {
        r := Http("POST", "/api/player/command", body)
    } catch as e {
        TrayTip(cmd " failed: " e.Message, "laplaya-remote", 3)
        return false
    }
    if (r.status = 401 && retry) {
        ; token expired or revoked: forget it, ask again, retry once
        Token := ""
        IniDelete(INI, "auth", "token")
        if Login()
            return SendCmd(cmd, argsJson, false)
        return false
    }
    if (r.status != 200) {
        TrayTip(cmd " failed (" r.status ")", "laplaya-remote", 3)
        return false
    }
    ; nudge the readout soon; the session polls every ~5s anyway
    SetTimer(PollNow, -1200)
    return true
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
    ; the api takes an absolute level and there is no readback, so
    ; this tracks a local guess, persisted across runs. if the
    ; player volume was changed elsewhere, we drift until the
    ; guess hits a rail (0 or 1), where it resyncs by force.
    SendCmd("volume", ',"level":' Round(Volume, 2))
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
BarMenu.Add("player window (ctrl+win+kp-)", TogglePlayer)
BarMenu.Add("hide bar (ctrl+win+kp/)", ToggleBar)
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

; ------------------------------------------------------- embedded player
; app-mode window with its own profile: separate login/session from
; the main browser, persists across runs. edge preferred, chrome
; fallback, plain browser window if neither exists.

FindBrowser() {
    candidates := [
        A_ProgramFiles "\Microsoft\Edge\Application\msedge.exe",
        EnvGet("ProgramFiles(x86)") "\Microsoft\Edge\Application\msedge.exe",
        A_ProgramFiles "\Google\Chrome\Application\chrome.exe",
        EnvGet("ProgramFiles(x86)") "\Google\Chrome\Application\chrome.exe",
        EnvGet("LOCALAPPDATA") "\Google\Chrome\Application\chrome.exe"]
    for path in candidates {
        if (path != "" && FileExist(path))
            return path
    }
    return ""
}

LaunchPlayer(show := true) {
    global PlayerHwnd, PlayerPid
    browser := FindBrowser()
    if (browser = "") {
        ; no app-mode available: normal window, untracked
        Run(BASE "/?device=desktop&label=desktop-remote")
        return
    }
    profile := A_ScriptDir "\profile"
    cmd := '"' browser '" --app=' BASE '/?device=desktop&label=desktop-remote --user-data-dir="'
        . profile '" --no-first-run'
    try {
        Run(cmd, , , &pid)
    } catch as e {
        TrayTip("player launch failed: " e.Message, "laplaya-remote", 3)
        return
    }
    PlayerPid := pid
    PlayerHwnd := 0
    ; the window takes a moment; find it by pid, then show or hide
    SetTimer(FindPlayerWindow.Bind(show), -800)
}

FindPlayerWindow(show) {
    global PlayerHwnd, PlayerPid
    static tries := 0
    tries++
    for hwnd in WinGetList("ahk_pid " PlayerPid) {
        if DllCall("IsWindowVisible", "Ptr", hwnd) {
            PlayerHwnd := hwnd
            tries := 0
            if (show) {
                WinShow(hwnd)
                WinActivate(hwnd)
            } else {
                WinHide(hwnd) ; background: audio keeps playing
            }
            return
        }
    }
    if (tries < 20)
        SetTimer(FindPlayerWindow.Bind(show), -500)
    else
        tries := 0
}

PlayerAlive() {
    return PlayerHwnd && WinExist("ahk_id " PlayerHwnd)
}

TogglePlayer(*) {
    if !PlayerAlive() {
        LaunchPlayer(true)
        return
    }
    if DllCall("IsWindowVisible", "Ptr", PlayerHwnd) {
        WinHide(PlayerHwnd)
    } else {
        WinShow(PlayerHwnd)
        WinRestore(PlayerHwnd)
        WinActivate(PlayerHwnd)
    }
}

; autolaunch: first ever launch shows the window (log in there once);
; after that it starts hidden in the background. if the window gets
; closed outright, relaunch it hidden -- hide, don't close, is the
; intended gesture, and the session must survive for keybinds.
if (Autolaunch) {
    first := IniRead(INI, "player", "launched_once", "0") != "1"
    IniWrite("1", INI, "player", "launched_once")
    LaunchPlayer(first)
    SetTimer(PlayerWatchdog, 5000)
}
PlayerWatchdog() {
    if (Autolaunch && PlayerPid && !PlayerAlive())
        LaunchPlayer(false)
}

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

ToggleSearch(show := "") {
    global SearchOpen
    SearchOpen := (show = "") ? !SearchOpen : show
    SearchEdit.Visible := SearchOpen
    SearchList.Visible := SearchOpen
    SearchHint.Visible := SearchOpen
    Win.Show("AutoSize")
    if (Layout != "big")
        AnchorBar(Anchor, false) ; re-seat: height changed, anchor holds
    if (SearchOpen) {
        EnsureLibrary()
        SearchEdit.Focus()
        RunSearch()
    }
}

OpenSearch(*) {
    Win.Show()
    ToggleSearch(true)
}

EnsureLibrary() {
    global Library
    if (Library.Length)
        return
    ; refresh the cache if it is missing or older than a day
    stale := true
    if FileExist(CACHE) {
        age := DateDiff(A_Now, FileGetTime(CACHE, "M"), "Hours")
        stale := age >= 24
    }
    if (stale) {
        TrayTip("fetching library (one-time, ~4mb)...", "laplaya-remote", 1)
        try {
            r := Http("GET", "/data.json")
            if (r.status = 200 && StrLen(r.text) > 1000) {
                f := FileOpen(CACHE, "w", "UTF-8-RAW")
                f.Write(r.text)
                f.Close()
            }
        } catch {
            ; fall through to whatever cache exists
        }
    }
    if !FileExist(CACHE) {
        TrayTip("no library cache and fetch failed", "laplaya-remote", 3)
        return
    }
    text := FileRead(CACHE, "UTF-8")
    ; data.json rows are id, slug, title, artist in that order;
    ; lyrics and friends come later and are none of our business
    pos := 1
    pat := '"id"\s*:\s*"([^"]+)"\s*,\s*"slug"\s*:\s*"[^"]*"\s*,\s*"title"\s*:\s*"((?:[^"\\]|\\.)*)"\s*,\s*"artist"\s*:\s*"((?:[^"\\]|\\.)*)"'
    while (pos := RegExMatch(text, pat, &m, pos)) {
        title := JsonUnesc(m[2])
        artist := JsonUnesc(m[3])
        Library.Push({ id: m[1], title: title, artist: artist,
            hay: StrLower(title " " artist) })
        pos += StrLen(m[0])
    }
    SearchHint.Text := Library.Length " tracks - up/down pick - enter play"
        . " - shift+enter queue next - esc close"
}

RunSearch() {
    global Results
    q := StrLower(Trim(SearchEdit.Value))
    words := (q = "") ? [] : StrSplit(q, " ")
    Results := []
    rows := []
    for track in Library {
        ok := true
        for w in words {
            if (w != "" && !InStr(track.hay, w)) {
                ok := false
                break
            }
        }
        if (ok) {
            Results.Push(track)
            rows.Push(track.title " -- " track.artist)
            if (Results.Length >= 50)
                break
        }
    }
    SearchList.Delete()
    if (rows.Length) {
        SearchList.Add(rows)
        SearchList.Choose(1)
    }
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
    args := ',"track_id":"' JsonEsc(track.id)
        . '","title":"' JsonEsc(track.title) '"'
    if (queueNext)
        args .= ',"next":true'
    if SendCmd(queueNext ? "queue" : "play-track", args) {
        TrayTip((queueNext ? "queued next: " : "playing: ")
            . track.title, "laplaya-remote", 1)
        ToggleSearch(false) ; panel collapses, bar goes back to sleek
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
    try {
        r := Http("GET", "/api/player/now?target=desktop")
        if (r.status != 200)
            return
        title := JsonStr(r.text, "title")
        if (title = "") {
            NowTitle.Text := "nothing playing"
            if (NowSub != "")
                NowSub.Text := "no heartbeat yet"
            IsPlaying := false
            UpdatePlayBtn()
            return
        }
        artist := JsonStr(r.text, "artist")
        playing := InStr(r.text, '"is_playing":true') > 0
        stale := InStr(r.text, '"stale":true') > 0
        pos := 0, dur := 0
        if RegExMatch(r.text, '"position"\s*:\s*([0-9.]+)', &m)
            pos := Float(m[1])
        if RegExMatch(r.text, '"duration"\s*:\s*([0-9.]+)', &m)
            dur := Float(m[1])
        IsPlaying := playing && !stale
        UpdatePlayBtn()
        if (Layout = "big") {
            NowTitle.Text := title
            state := stale ? "stale (tab gone?)" : (playing ? "playing" : "paused")
            NowSub.Text := artist " - " state " - "
                . FmtTime(pos) " / " FmtTime(dur)
        } else {
            glyph := stale ? "? " : (playing ? "|> " : "|| ")
            NowTitle.Text := glyph Trunc(title " -- " artist, 34)
                . " " FmtTime(pos)
        }
    } catch {
        ; a missed poll is not news; the next one is 3s away
    }
}

UpdatePlayBtn() {
    if (PlayBtn = "")
        return
    PlayBtn.Text := (Layout = "big") ? "play/pause"
        : (IsPlaying ? "||" : "|>")
}

SetTimer(PollNow, 3000)
PollNow()

; ---------------------------------------------------------------- tray

A_TrayMenu.Delete()
A_TrayMenu.Add("player window", TogglePlayer)
A_TrayMenu.Add("show / hide bar", ToggleBar)
A_TrayMenu.Add("search", OpenSearch)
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
A_TrayMenu.Default := "player window" ; tray double-click
RefreshAnchorChecks()
RefreshStartupCheck()

Relogin() {
    global Token
    Token := ""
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

if (Token = "")
    Login()

; ---------------------------------------------------------------- hotkeys

; keypad set, ctrl+win leader (oz's usual, plus a leader)
^#Numpad6::CmdNext()
^#Numpad4::CmdPrev()
^#Numpad5::CmdToggle()
^#Numpad0::CmdStop()
^#NumpadMult::CmdShuffle()
^#NumpadAdd::CmdRepeat()
^#NumpadEnter::OpenSearch()
^#NumpadDiv::ToggleBar()
^#NumpadSub::TogglePlayer()
; mute keeps its own leader, as specified
^!NumpadDot::CmdMute()

; semantic set, ctrl+alt+win leader
^!#Space::CmdToggle()
^!#Left::CmdPrev()
^!#Right::CmdNext()
^!#Up::CmdVolUp()
^!#Down::CmdVolDown()
^!#m::CmdMute()
^!#f::OpenSearch()
^!#h::ToggleBar()
^!#p::TogglePlayer()

; search-box keys, only while the edit has focus
#HotIf WinActive("la.playa remote") && SearchFocused()
Enter::PlaySelected(false)
+Enter::PlaySelected(true)
Up::MoveSelection(-1)
Down::MoveSelection(1)
Escape::ToggleSearch(false)
#HotIf
