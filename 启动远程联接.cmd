@echo off
setlocal
cd /d "%~dp0"
title Remote Hub - Local demo
set "HUB=artifacts\windows\x64\hub\remote-hub.exe"
if not exist "%HUB%" set "HUB=artifacts\windows\x64\archive\legacy-hub\remote-hub.exe"
if not exist "%HUB%" set "HUB=remote-hub.exe"
if not exist "%HUB%" (
  echo remote-hub.exe not found.
  pause
  exit /b 1
)
"%HUB%" -desktop
set "RESULT=%ERRORLEVEL%"
if not "%RESULT%"=="0" (
  echo.
  echo Remote Hub startup failed. Error code: %RESULT%
  pause
)
exit /b %RESULT%
