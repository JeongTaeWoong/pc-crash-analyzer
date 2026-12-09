@echo off
rem PC Crash Analyzer - test PC 10: blue screen with Microsoft's test tool NotMyFault (a person does it once).
rem Same as Hardware-2-BlueScreen.bat, but asks for administrator rights itself (UAC [Yes]) instead of "right-click - Run as administrator".
rem After the restart: sign in and run Hardware-After-Reboot.bat in this folder (UAC [Yes]).
cd /d "%~dp0"
net session >nul 2>&1
if errorlevel 1 (
  echo Asking for administrator rights - press [Yes] in the window that opens.
  powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~dp0Hardware-2-BlueScreen.bat' -Verb RunAs"
  exit /b 0
)
call "%~dp0Hardware-2-BlueScreen.bat"
