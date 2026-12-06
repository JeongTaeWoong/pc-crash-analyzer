@echo off
rem PC Crash Analyzer - station: this PC repeats ONE demo case unattended (for the spare PCs in the lab).
rem   Station.bat            asks which case
rem   Station.bat chrome     starts that case (godot | chrome | msedge | whale | brave | hang)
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
echo     5  FREEZE  a test program stops answering while it waits for another program
echo.
set "N="
set /p N=  number (1-5): 
if "%N%"=="1" set "CASE=godot"
if "%N%"=="2" set "CASE=chrome"
if "%N%"=="3" set "CASE=msedge"
if "%N%"=="4" set "CASE=whale"
if "%N%"=="5" set "CASE=hang"
if "%CASE%"=="" (
  echo no case chosen.
  pause
  exit /b 1
)
:run
start "" "app\CrashAnalyzerUI.exe" --station %CASE%
