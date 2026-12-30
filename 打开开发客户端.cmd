@echo off
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "desktop\launch-dev.ps1"
if errorlevel 1 pause
