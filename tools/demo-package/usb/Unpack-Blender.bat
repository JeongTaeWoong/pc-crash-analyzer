@echo off
rem PC Crash Analyzer - unpack the core part AND the Blender part into <Desktop>\PCA (only the PC that runs station 2).
rem   Unpack-Blender.bat          into <Desktop>\PCA
rem   Unpack-Blender.bat D:\      into D:\PCA
cd /d "%~dp0"
if "%~1"=="" (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Unpack.ps1" -Blender
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Unpack.ps1" -Blender -Dest "%~1\."
)
pause
