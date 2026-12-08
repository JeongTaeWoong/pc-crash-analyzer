@echo off
rem PC Crash Analyzer - station: this PC repeats ONE demo case unattended (for the spare PCs in the lab).
rem   Station.bat            asks which case
rem   Station.bat chrome     starts that case (godot | chrome | msedge | whale | brave) - real programs only
rem   Station.bat godot --no-ai                  without the AI step (no API key or no internet on this PC)
rem   Station.bat godot --ai-model claude-sonnet-5-5   another model for the AI step (default claude-haiku-5-5)
rem The app asks once before it starts (that question is where you choose action level 1). After that nothing asks:
rem a round that cannot finish is written to the round list as "blocked" and a new round starts. Three blocked rounds
rem in a row stop the station. Stop it yourself with the [stop] button on the green band; F8 pauses, F9 goes one step.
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
echo     1  CRASH   Godot 4.3 closes while importing a picture (a known bug of a real program)
echo     2  SLOW    Chrome - one tab keeps using the CPU
echo     3  SLOW    Edge   - one tab keeps using the CPU
echo     4  SLOW    Whale  - one tab keeps using the CPU
echo.
set "N="
set /p N=  number (1-4): 
if "%N%"=="1" set "CASE=godot"
if "%N%"=="2" set "CASE=chrome"
if "%N%"=="3" set "CASE=msedge"
if "%N%"=="4" set "CASE=whale"
if "%CASE%"=="" (
  echo no case chosen.
  pause
  exit /b 1
)
:run
start "" "app\CrashAnalyzerUI.exe" --station %CASE% %2 %3 %4 %5
