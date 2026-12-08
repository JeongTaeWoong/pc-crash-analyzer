@echo off
rem PC Crash Analyzer - station: this PC repeats the "chrome-crash" case unattended. See Station.bat.
call "%~dp0Station.bat" chrome-crash %*
