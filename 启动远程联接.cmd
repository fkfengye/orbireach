@echo off
setlocal
cd /d "%~dp0"
title Remote Hub - Local demo
if not exist "remote-hub.exe" (
  echo remote-hub.exe not found.
  pause
  exit /b 1
)
"remote-hub.exe" -desktop
set "RESULT=%ERRORLEVEL%"
if not "%RESULT%"=="0" (
  echo.
  echo Remote Hub startup failed. Error code: %RESULT%
  pause
)
exit /b %RESULT%
