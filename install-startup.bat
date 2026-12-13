@echo off
rem laplaya-remote: start with windows, one click.
rem shortcut in shell:startup runs run-laplaya.bat hidden (the
rem same double-click launcher, no console) which starts the
rem wpf ui, which starts the daemon. delete the shortcut to
rem undo, or use the tray toggle instead.
set "LAUNCHER=%~dp0run-laplaya.bat"
set "LNK=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\laplaya-remote.lnk"
powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut($env:LNK); $s.TargetPath=$env:LAUNCHER; $s.Arguments='hidden'; $s.WorkingDirectory=Split-Path $env:LAUNCHER; $s.WindowStyle=7; $s.Save()"
echo laplaya-remote will now start with windows.
echo shortcut: %LNK%
pause
