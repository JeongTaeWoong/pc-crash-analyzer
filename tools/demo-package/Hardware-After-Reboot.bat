@echo off
rem PC Crash Analyzer - after a power cut or a blue screen: start the app; the collector reads what Windows wrote at boot
rem (Kernel-Power 41, BugCheck) and the app shows the trace screen: Windows records -> engine -> AI -> guidance.
cd /d "%~dp0"
if not exist "app\CrashAnalyzerUI.exe" (
  echo app\CrashAnalyzerUI.exe is missing. Unpack the whole folder again.
  pause
  exit /b 1
)
net session >nul 2>&1
if errorlevel 1 (
  rem the blue-screen file (C:\Windows\Minidump) can be read by administrators only - ask for the rights once (UAC)
  powershell -NoProfile -Command "Start-Process -FilePath '%~dp0app\CrashAnalyzerUI.exe' -ArgumentList '--station','after-reboot' -Verb RunAs"
  exit /b 0
)
start "" "app\CrashAnalyzerUI.exe" --station after-reboot %*
