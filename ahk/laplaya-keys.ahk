; laplaya-keys.ahk -- keybinds only. all driving is done by
; laplaya.exe driver verbs speaking the daemon local protocol
; (docs/local-protocol.md). ahk routes keys, nothing else.
#Requires AutoHotkey v2.0
#SingleInstance Force

Exe := A_ScriptDir "\..\laplaya.exe"
if !FileExist(Exe)
    Exe := A_ScriptDir "\laplaya.exe"

Drive(cmd, args := "") {
    global Exe
    Run('"' Exe '" command ' cmd (args ? ' "' args '"' : ''), , "Hide")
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

; ui / tui / daemon via the exe itself
^#NumpadEnter::Run('"' Exe '" ui')
^!#f::Run('"' Exe '" ui')
^!/::Run('"' Exe '" ui')
