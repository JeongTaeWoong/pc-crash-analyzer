@echo off
rem VM 암호화 비밀번호를 이 노트북 계정만 풀 수 있게 저장하고, 바로 한 번 실행해 본다
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0host-autorun.ps1" -SetPassword
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0host-autorun.ps1"
pause
