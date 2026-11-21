@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Run-Phase0.ps1" -Mode Diagnostics -Interactive
set "phase0_exit=%ERRORLEVEL%"
echo.
pause
exit /b %phase0_exit%
