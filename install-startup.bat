@echo off
rem casu-deck: start with windows, one click.
rem sets the HKCU Run key the shell itself reconciles from
rem [hub] start_on_login (default true) -- normally you do
rem not need this; options > all settings > start on login
rem is the toggle. this is for a fresh unzip before first
rem launch. undo: set start_on_login=false in options, or
rem delete the "casu-deck" value under
rem HKCU\Software\Microsoft\Windows\CurrentVersion\Run
set "EXE=%~dp0casu-deck.exe"
if not exist "%EXE%" set "EXE=%LOCALAPPDATA%\Programs\laplaya\casu-deck.exe"
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v casu-deck /t REG_SZ /d "\"%EXE%\"" /f
echo casu-deck will now start with windows: %EXE%
pause
