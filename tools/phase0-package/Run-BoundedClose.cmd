@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Run-Phase0.ps1" -Mode BoundedClose -Interactive
set "bounded_exit=%ERRORLEVEL%"
echo.
pause
exit /b %bounded_exit%
