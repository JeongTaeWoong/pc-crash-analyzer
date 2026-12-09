@echo off
rem VMware 가 기억해 둔 VM 암호화 비밀번호를 찾아 저장하고, 바로 한 번 실행해 본다
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0import-vm-password.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0host-autorun.ps1"
pause
