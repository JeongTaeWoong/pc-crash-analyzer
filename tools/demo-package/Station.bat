@echo off
rem PC Crash Analyzer - station: this PC repeats ONE demo case unattended (for the spare PCs in the lab).
rem   Station.bat            asks which case
rem   Station.bat blender    starts that case directly - real programs only:
rem     godot | blender | npp | python          a real program's known bug: crash -> diagnosis -> AI + web -> update -> rollback
rem     chrome-web | msedge-web                  a real public web page (WebGL Aquarium) slows the PC -> end the browser -> restart it
rem     chrome-crash | msedge-crash              the browser's own test address chrome://crash ends a tab
rem     chrome | msedge | whale | brave          our own test page keeps the CPU busy (the earlier case)
rem   9 power cut and 10 blue screen are one-shot steps a person does: Station-9-PowerCut.bat, Station-10-BlueScreen.bat
rem   Station.bat godot --no-ai                  without the AI step (no API key or no internet on this PC)
rem   Station.bat godot --ai-model claude-sonnet-5-5   another model for the AI step (default claude-haiku-5-5)
rem The app asks once before it starts (that question is where you choose the action level). After that nothing asks:
rem a round that cannot finish is written to the round list as "blocked" and a new round starts. Three blocked rounds
rem in a row stop the station. Stop it yourself with the [stop] button on the band; F8 pauses, F9 goes one step.
cd /d "%~dp0"
if not exist "app\CrashAnalyzerUI.exe" (
  echo app\CrashAnalyzerUI.exe is missing. Unpack the whole folder again.
  pause
  exit /b 1
)
set "CASE=%~1"
if not "%CASE%"=="" goto run
echo.
echo   Which case should this PC repeat?
echo.
echo     1  CRASH   Godot 4.3 closes while importing a picture (known bug, fixed in 4.5)
echo     2  CRASH   Blender 5.1.0 closes when rendering a scene with a background scene (fixed in 5.1.1)
echo     3  CRASH   Notepad++ 8.6.7 closes in the Column Editor (fixed in 8.6.8)
echo     4  CRASH   Python 3.13.5 closes on a long locale name (fixed in 3.13.6)
echo     5  SLOW    Chrome - a real public web page (WebGL Aquarium, needs internet)
echo     6  CRASH   Chrome - the browser's own test address chrome://crash ends a tab
echo     7  SLOW    Edge   - a real public web page (WebGL Aquarium)
echo     8  SLOW    Chrome - our own test page keeps the CPU busy
echo     9  POWER   power cut - a person pulls the plug once (then Hardware-After-Reboot.bat)
echo    10  BSOD    blue screen with Microsoft's NotMyFault - once, needs administrator (then Hardware-After-Reboot.bat)
echo.
set "N="
set /p N=  number (1-10):
if "%N%"=="9" (
  call "%~dp0Station-9-PowerCut.bat"
  exit /b 0
)
if "%N%"=="10" (
  call "%~dp0Station-10-BlueScreen.bat"
  exit /b 0
)
if "%N%"=="1" set "CASE=godot"
if "%N%"=="2" set "CASE=blender"
if "%N%"=="3" set "CASE=npp"
if "%N%"=="4" set "CASE=python"
if "%N%"=="5" set "CASE=chrome-web"
if "%N%"=="6" set "CASE=chrome-crash"
if "%N%"=="7" set "CASE=msedge-web"
if "%N%"=="8" set "CASE=chrome"
if "%CASE%"=="" (
  echo no case chosen.
  pause
  exit /b 1
)
:run
start "" "app\CrashAnalyzerUI.exe" --station %CASE% %2 %3 %4 %5
