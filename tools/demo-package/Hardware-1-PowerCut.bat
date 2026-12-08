@echo off
rem PC Crash Analyzer - hardware demo 1: power cut. Nothing here changes the PC; it only tells you the steps.
echo.
echo   POWER CUT DEMO (one shot)
echo.
echo   1. Close every program on this PC that holds unsaved work.
echo   2. Pull the power plug (or hold the power button for 4 seconds).
echo        - plug pulled          : Windows later records "shut down without a clean shutdown"  -> power / hardware suspected
echo        - power button 4 sec   : Windows records that the button was held                    -> forced shutdown by a person
echo   3. Switch the PC on again and sign in.
echo   4. Run Hardware-After-Reboot.bat in this folder. The collector reads what Windows wrote at boot and the app diagnoses it.
echo.
echo   The collector's memory (the 5 minutes before) is lost with the power - only what Windows wrote to disk is left.
echo.
pause
