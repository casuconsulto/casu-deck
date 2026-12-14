; laplaya-keys.ahk -- keybinds only. all driving is done by
; laplaya.exe (go) driver verbs speaking the daemon local
; protocol (docs/local-protocol.md). ahk routes keys, nothing
; else. go gui bar registers these hotkeys itself too; run
; this only if you want ahk routing instead (not both, or
; transport fires twice).
;
; lifecycle: Persistent(true) + OnError dialog/log. a hotkey
; script should stay resident; earlier dialogues "immediately
; dying" were Run launching `laplaya.exe ui` when the go exe
; had no ui verb (unknown verb = instant exit) and silent
; Run failures. both fixed: go exe has ui, failures dialog.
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
    global Exe
    try {
        ; second launch signals the running bar (single-instance
        ; control port) instead of spawning a dying duplicate
        Run('"' Exe '" ui' (arg ? " " arg : ""), , "Hide")
    } catch as e {
        Log("ui " arg " failed: " e.Message)
        MsgBox("could not run laplaya.exe ui: " e.Message, "la.playa keys", 0x10)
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

; ui popups via the go bar (signals running instance)
^#NumpadEnter::Ui("--search")
^!#f::Ui("--search")
^!/::Ui("--cheatsheet")
