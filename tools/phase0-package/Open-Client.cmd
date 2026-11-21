@echo off
cd /d "%~dp0"
set "DOTNET_ROOT=%~dp0runtime"
set "DOTNET_MULTILEVEL_LOOKUP=0"
"%~dp0runtime\dotnet.exe" "%~dp0apps\PocketEngine.Client\PocketEngine.Client.dll"
