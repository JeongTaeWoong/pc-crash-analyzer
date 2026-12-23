@echo off
rem PC Crash Analyzer - unpack PCA-*-core.zip next to this file into <Desktop>\PCA (every PC except the Blender part).
rem   Unpack.bat          into <Desktop>\PCA
rem   Unpack.bat D:\      into D:\PCA (shorter path, or a drive a restore program does not reset)
cd /d "%~dp0"
if "%~1"=="" (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Unpack.ps1"
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Unpack.ps1" -Dest "%~1\."
)
pause
