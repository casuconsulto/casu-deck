@echo off
rem laplaya-remote: double-click me. clicking a .ps1 just opens
rem an editor, so this is the front door. starts the wpf ui,
rem which starts the daemon behind it.
rem "run-laplaya.bat hidden" is the startup-shortcut form:
rem same launch, no console window left hanging around.
cd /d "%~dp0"
rem wpf ui + go daemon are the player now (oz dec 13-14). the
rem ps1 ui/daemon below are retired: the ps1 daemon running
rem beside the go daemon caused status flicker + 401 spam.
if exist "%~dp0casu-deck.exe" (
  start "" "%~dp0casu-deck.exe"
  exit /b 0
)
if exist "%~dp0laplaya-wpf.exe" (
  start "" "%~dp0laplaya-wpf.exe"
  exit /b 0
)
rem downloaded zips carry mark-of-the-web; without unblocking,
rem powershell shows a run prompt per script -- in a hidden
rem console that prompt is invisible and nothing happens.
powershell -NoProfile -Command "Get-ChildItem -Path '%~dp0' -Filter *.ps1 | Unblock-File" >nul 2>&1
if /i "%~1"=="hidden" (
  start "" powershell -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File "%~dp0laplaya-ui.ps1"
  exit /b 0
)
powershell -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0laplaya-ui.ps1"
if errorlevel 1 (
  echo.
  echo laplaya exited with an error - see above, and
  echo laplaya-daemon.log next to this file if playback failed.
  pause
)
