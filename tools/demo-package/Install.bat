@echo off
rem PC Crash Analyzer - install for this Windows user: copies this folder to %LOCALAPPDATA%\Programs\PcCrashAnalyzer
rem and makes Start menu and desktop shortcuts. No administrator rights, no registry, no autostart (see Install.ps1).
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1" %*
echo.
pause
