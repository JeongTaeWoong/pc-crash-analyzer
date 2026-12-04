@echo off
rem PC Crash Analyzer - remove the installed copy (%LOCALAPPDATA%\Programs\PcCrashAnalyzer, records included) and its shortcuts.
rem The API key and settings under %LOCALAPPDATA%\PcCrashAnalyzer stay; add -RemoveUserData to delete them too.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1" -Uninstall %*
echo.
pause
