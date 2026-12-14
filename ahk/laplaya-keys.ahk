; laplaya-keys.ahk -- keybinds only. all driving is done by
; laplaya.exe (go) driver verbs speaking the daemon local
; protocol (docs/local-protocol.md). ahk routes keys, nothing
; else. wpf bar registers these hotkeys itself too; run
; this only if you want ahk routing instead (not both, or
; transport fires twice).
;
; lifecycle: Persistent(true) + OnError dialog/log. a hotkey
; script should stay resident; earlier dialogues "immediately
; dying" were Run launching a ui verb the exe didn't have
; (unknown verb = instant exit) and silent Run failures.
; go gui froze dec 13 2026 and was retired; ui popups now
; launch laplaya-wpf.exe (single-instance forwards intent).
#Requires AutoHotkey v2.0
#SingleInstance Force
Persistent(true)

Exe := A_ScriptDir "\..\laplaya.exe"
if !FileExist(Exe)
    Exe := A_ScriptDir "\laplaya.exe"
LogFile := A_ScriptDir "\laplaya-keys.log"

Log(msg) {
    global LogFile
    try FileAppend(FormatTime(, "HH:mm:ss") " " msg "`n", LogFile)
}

OnError((e, mode) => (Log("error: " e.Message), MsgBox("laplaya-keys error: " e.Message, "la.playa keys", 0x10), 1))

if !FileExist(Exe) {
    MsgBox("laplaya.exe not found next to this script or its parent.`n"
        . "put ahk\ beside laplaya.exe (go artifact layout).", "la.playa keys", 0x10)
    Log("exe not found")
}

Drive(cmd, args := "") {
    global Exe
    try {
        Run('"' Exe '" command ' cmd (args ? ' "' args '"' : ''), , "Hide")
    } catch as e {
        Log("drive " cmd " failed: " e.Message)
        MsgBox("could not run laplaya.exe command " cmd ": " e.Message, "la.playa keys", 0x10)
    }
}

Ui(arg := "") {
    ; wpf client beside daemon exe; second launch forwards
    ; --search/--cheatsheet intent to running instance.
    wpf := RegExReplace(Exe, "laplaya\.exe$", "laplaya-wpf.exe")
    try {
        if !FileExist(wpf)
            throw Error("laplaya-wpf.exe not found beside laplaya.exe")
        Run('"' wpf '"' (arg ? " " arg : ""), , "Hide")
    } catch as e {
        Log("ui " arg " failed: " e.Message)
        MsgBox("could not run laplaya-wpf.exe: " e.Message, "la.playa keys", 0x10)
    }
}

; transport: ctrl+win leader, numpad
^#Numpad6::Drive("next")
^#Numpad4::Drive("prev")
^#Numpad5::Drive("toggle")
^#Numpad0::Drive("stop")
^#NumpadMult::Drive("shuffle")
^#NumpadAdd::Drive("repeat")
^!NumpadDot::Drive("mute")

; semantic: ctrl+alt+win
^!#Space::Drive("toggle")
^!#Right::Drive("next")
^!#Left::Drive("prev")
^!#m::Drive("mute")

; ui popups via wpf bar (signals running instance)
; search is ctrl+alt+win+f only: ctrl+win+enter is windows
; narrator, and numpad-enter is the same key to hotkey apis.
^!#f::Ui("--search")
^!/::Ui("--cheatsheet")
^#Numpad8::Ui("--queue")
^!#q::Ui("--queue")
^!#l::Ui("--library")
^#Numpad9::Ui("--options")
^!#o::Ui("--options")
^!#r::Ui("--pond")

; kill player (wpf + daemon, no confirm): wpf --kill forwards
; to the running bar, which stops the daemon and exits. if the
; bar is not running this launches it just to kill the daemon.
^!#x::Ui("--kill")
