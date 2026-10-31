@echo off
rem Double-click to clear Performance\Temporary (Logs, Builds, LiveCapture) into the Recycle Bin.
rem It lists what it found and asks Y/N first. Reports is kept (test reference data).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0CleanTemporary.ps1"
echo.
pause
