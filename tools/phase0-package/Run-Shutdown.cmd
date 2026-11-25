@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Run-Phase0.ps1" -Mode ShutdownAcceptance -TimeoutSeconds 3600 -Interactive
set "shutdown_exit=%ERRORLEVEL%"
echo.
pause
exit /b %shutdown_exit%
