@echo off
rem laplaya-remote: start with windows, one click.
rem shortcut in shell:startup runs the wpf ui (which starts the
rem daemon). delete the shortcut to undo, or tray toggle instead.
set "UI=%~dp0laplaya-ui.ps1"
set "LNK=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\laplaya-remote.lnk"
powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut($env:LNK); $s.TargetPath=Join-Path $PSHOME 'powershell.exe'; $s.Arguments='-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File \"' + $env:UI + '\"'; $s.WorkingDirectory=Split-Path $env:UI; $s.Save()"
echo laplaya-remote will now start with windows.
echo shortcut: %LNK%
pause
