@echo off
rem PC Crash Analyzer - hardware demo 2: blue screen with Microsoft's test tool NotMyFault (Sysinternals).
rem It loads Microsoft's test driver myfault.sys and makes it fail on purpose: the PC shows a blue screen and restarts.
rem Needs administrator rights. NotMyFault is downloaded from Microsoft (download.sysinternals.com) the first time.
cd /d "%~dp0"
net session >nul 2>&1
if errorlevel 1 (
  echo Run this file as administrator: right-click - Run as administrator.
  pause
  exit /b 1
)
set "NMF=tools\sysinternals\notmyfaultc64.exe"
if not exist "%NMF%" (
  echo Downloading NotMyFault from Microsoft ...
  mkdir tools\sysinternals 2>nul
  powershell -NoProfile -ExecutionPolicy Bypass -Command "Invoke-WebRequest -UseBasicParsing https://download.sysinternals.com/files/NotMyFault.zip -OutFile tools\sysinternals\NotMyFault.zip; Expand-Archive tools\sysinternals\NotMyFault.zip tools\sysinternals -Force"
)
if not exist "%NMF%" (
  echo NotMyFault could not be downloaded. Check the internet connection.
  pause
  exit /b 1
)
echo.
echo   This PC will show a BLUE SCREEN now and restart by itself.
echo   Close every program with unsaved work first.
echo   After the restart: sign in and run Hardware-After-Reboot.bat in this folder.
echo.
choice /M "Show the blue screen now"
if errorlevel 2 exit /b 0
"%NMF%" /accepteula crash 0x01
