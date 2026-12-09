@echo off
rem 노트북 로그온 때 VM 자동 시험을 켜는 예약 작업 등록 (관리자 권한 필요 없음). 해제: host-autorun.ps1 -Unregister
rem 등록한 뒤 한 번 바로 실행해 본다 (vm-out\auto\next.txt 가 없으면 아무것도 안 함)
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0host-autorun.ps1" -Register
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0host-autorun.ps1"
pause
