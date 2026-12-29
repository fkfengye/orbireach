@echo off
cd /d "%~dp0"
if not exist "desktop\dist-v0.3.2\RemoteLink.exe" (
 echo Native client has not been built.
 pause
 exit /b 1
)
start "" "desktop\dist-v0.3.2\RemoteLink.exe"
