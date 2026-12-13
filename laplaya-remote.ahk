#Requires AutoHotkey v2.0
#SingleInstance Force
; laplaya-remote -- global keybinds + big-button window for la.playa.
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
; keybinds (global):
;   ctrl+win+kp6 next        ctrl+win+kp4 previous
;   ctrl+win+kp5 play/pause  ctrl+win+kp0 stop
;   ctrl+win+kp* shuffle     ctrl+win+kp+ repeat
;   ctrl+alt+kp. mute        ctrl+win+kpenter search
;   ctrl+alt+win+space toggle  ctrl+alt+win+left/right prev/next
;   ctrl+alt+win+up/down volume  ctrl+alt+win+m mute
;   ctrl+alt+win+f search
; in the search box: up/down pick, enter plays, shift+enter queues
; next, esc closes the panel. closing the window hides it to tray;
; the keybinds keep working. tray icon exits for real.

global BASE := "https://tunes.casuconsulto.click"
global INI := A_ScriptDir "\laplaya-remote.ini"
global CACHE := A_ScriptDir "\data-cache.json"
global Token := IniRead(INI, "auth", "token", "")
global Volume := Float(IniRead(INI, "state", "volume", "0.8"))
global AlwaysTop := IniRead(INI, "ui", "always_on_top", "0") = "1"
global Library := []          ; [{id, title, artist, hay}]
global Results := []          ; parallel to the listbox rows
global SearchOpen := false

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
    body := '{"cmd":"' cmd '","token":"' JsonEsc(Token) '"' argsJson "}"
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

; ---------------------------------------------------------------- gui

global Win := Gui(, "la.playa remote")
Win.BackColor := "0A0A0A"
Win.MarginX := 14
Win.MarginY := 12
Win.SetFont("s13 c39FF6A", "Consolas")

global NowTitle := Win.AddText("w460 h30", "nothing playing")
NowTitle.SetFont("s16 bold cFF2EC4")
global NowSub := Win.AddText("w460 h24", "waiting for heartbeat...")
NowSub.SetFont("s11 c00E5FF")

Btn(label, fn, opts := "") {
    b := Win.AddButton(opts " h64", label)
    b.SetFont("s14 bold c0A0A0A", "Consolas")
    b.OnEvent("Click", fn)
    return b
}

Btn("|< prev", CmdPrev, "xm w148")
Btn("play/pause", CmdToggle, "x+8 w148")
Btn("next >|", CmdNext, "x+8 w148")
Btn("stop", CmdStop, "xm w148")
Btn("shuffle", CmdShuffle, "x+8 w148")
Btn("repeat", CmdRepeat, "x+8 w148")
Btn("vol -", CmdVolDown, "xm w148")
global VolLabel := Win.AddText("x+8 w148 h64 Center 0x200", "")
VolLabel.SetFont("s14 c39FF6A")
Btn("vol +", CmdVolUp, "x+8 w148")
Btn("mute", CmdMute, "xm w228")
Btn("search", (*) => ToggleSearch(), "x+8 w228")

global SearchEdit := Win.AddEdit("xm w460 h34 Hidden", "")
SearchEdit.SetFont("s13 c39FF6A", "Consolas")
SearchEdit.OnEvent("Change", (*) => RunSearch())
global SearchList := Win.AddListBox("xm w460 h260 Hidden", [])
SearchList.SetFont("s12 c00E5FF", "Consolas")
SearchList.OnEvent("DoubleClick", (*) => PlaySelected(false))
global SearchHint := Win.AddText("xm w460 h22 Hidden",
    "up/down pick - enter play - shift+enter queue next - esc close")
SearchHint.SetFont("s10 c888888")

Win.OnEvent("Close", (*) => (Win.Hide(), true))
UpdateVolumeLabel()
ApplyAlwaysTop()
Win.Show("w488")

UpdateVolumeLabel() {
    VolLabel.Text := "vol " Round(Volume * 100) "%"
}

ApplyAlwaysTop() {
    Win.Opt(AlwaysTop ? "+AlwaysOnTop" : "-AlwaysOnTop")
}

ToggleSearch(show := "") {
    global SearchOpen
    SearchOpen := (show = "") ? !SearchOpen : show
    SearchEdit.Visible := SearchOpen
    SearchList.Visible := SearchOpen
    SearchHint.Visible := SearchOpen
    Win.Show("AutoSize")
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

; ---------------------------------------------------------------- search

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
    if SendCmd(queueNext ? "queue" : "play-track", args)
        TrayTip((queueNext ? "queued next: " : "playing: ")
            . track.title, "laplaya-remote", 1)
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

PollNow() {
    try {
        r := Http("GET", "/api/player/now")
        if (r.status != 200)
            return
        title := JsonStr(r.text, "title")
        if (title = "") {
            NowTitle.Text := "nothing playing"
            NowSub.Text := "no heartbeat yet"
            return
        }
        artist := JsonStr(r.text, "artist")
        playing := InStr(r.text, '"is_playing":true')
        stale := InStr(r.text, '"stale":true')
        pos := 0, dur := 0
        if RegExMatch(r.text, '"position"\s*:\s*([0-9.]+)', &m)
            pos := Float(m[1])
        if RegExMatch(r.text, '"duration"\s*:\s*([0-9.]+)', &m)
            dur := Float(m[1])
        NowTitle.Text := title
        state := stale ? "stale (tab gone?)" : (playing ? "playing" : "paused")
        NowSub.Text := artist " - " state " - "
            . FmtTime(pos) " / " FmtTime(dur)
    } catch {
        ; a missed poll is not news; the next one is 3s away
    }
}
SetTimer(PollNow, 3000)
PollNow()

; ---------------------------------------------------------------- tray

A_TrayMenu.Delete()
A_TrayMenu.Add("show / hide", (*) => DllCall("IsWindowVisible", "Ptr", Win.Hwnd) ? Win.Hide() : Win.Show())
A_TrayMenu.Add("search", OpenSearch)
A_TrayMenu.Add("always on top", (*) => ToggleAlwaysTop())
if (AlwaysTop)
    A_TrayMenu.Check("always on top")
A_TrayMenu.Add("re-login", (*) => Relogin())
A_TrayMenu.Add()
A_TrayMenu.Add("exit", (*) => ExitApp())
A_TrayMenu.Default := "show / hide"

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
    if (AlwaysTop)
        A_TrayMenu.Check("always on top")
    else
        A_TrayMenu.Uncheck("always on top")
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

; search-box keys, only while the edit has focus
#HotIf WinActive("la.playa remote") && SearchFocused()
Enter::PlaySelected(false)
+Enter::PlaySelected(true)
Up::MoveSelection(-1)
Down::MoveSelection(1)
Escape::ToggleSearch(false)
#HotIf
