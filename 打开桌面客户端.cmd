@echo off
cd /d "%~dp0"
if exist "artifacts\windows\x64\latest-dev.txt" (
 powershell -NoProfile -ExecutionPolicy Bypass -File "clients\desktop\launch-dev.ps1"
 if errorlevel 1 pause
 exit /b
)
if exist "artifacts\windows\x64\archive\dist-v0.3.2\RemoteLink.exe" (
 start "" "artifacts\windows\x64\archive\dist-v0.3.2\RemoteLink.exe"
 exit /b 0
)
if exist "clients\desktop\dist-v0.3.2\RemoteLink.exe" (
 start "" "clients\desktop\dist-v0.3.2\RemoteLink.exe"
 exit /b 0
)
echo Legacy native client has not been built. Use the development launcher for the latest build.
pause
exit /b 1
