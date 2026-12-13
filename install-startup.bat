@echo off
rem laplaya-remote: start with windows, one click.
rem creates a shortcut in shell:startup pointing at the .ahk
rem beside this file. delete the shortcut to undo, or use the
rem tray menu "start with windows" toggle instead.
set "TARGET=%~dp0laplaya-remote.ahk"
set "LNK=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\laplaya-remote.lnk"
powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut($env:LNK); $s.TargetPath=$env:TARGET; $s.WorkingDirectory=Split-Path $env:TARGET; $s.Save()"
echo laplaya-remote will now start with windows.
echo shortcut: %LNK%
pause
