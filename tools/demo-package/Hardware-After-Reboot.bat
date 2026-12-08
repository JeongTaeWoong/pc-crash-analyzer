@echo off
rem PC Crash Analyzer - after a power cut or a blue screen: start the app; the collector reads what Windows wrote at boot
rem (Kernel-Power 41, BugCheck) and the app shows the trace screen: Windows records -> engine -> AI -> guidance.
cd /d "%~dp0"
if not exist "app\CrashAnalyzerUI.exe" (
  echo app\CrashAnalyzerUI.exe is missing. Unpack the whole folder again.
  pause
  exit /b 1
)
start "" "app\CrashAnalyzerUI.exe" --station after-reboot %*
