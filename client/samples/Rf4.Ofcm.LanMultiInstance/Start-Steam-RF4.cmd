@echo off
setlocal
pwsh.exe -NoLogo -NoProfile -File "%~dp0Start-Steam-RF4.ps1" %*
if errorlevel 1 (
  pause
  exit /b 1
)
