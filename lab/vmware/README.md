# lab/vmware — 노트북 VMware VM 자동 시험 (2026-11-18, 송민석)

`lab/vm`(Hyper-V, 정태웅)은 Windows Home 노트북에서 못 쓰므로 만든 가벼운 VMware 판. **설치된 참여자용 PC 블랙박스(0.9.0)**가 실제 설치 위치에서 사고를 기록하는지 반복 확인한다.

## 구조

- VM `win11-test` (VMware Workstation, `C:\VMs\win11-test`) — 공유 폴더 `vm-out` = 저장소의 `vm-out\` (쓰기 가능, git 제외)
- VM 안: 예약 작업 `PcaAutoTest` → 로그온 20초 뒤 관리자 권한으로 `C:\autotest\start.ps1` → 공유 폴더의 `vm-out\auto\boot.ps1` 실행
- `boot.ps1`는 `vm-out\auto\next.txt`의 줄을 차례로 실행하고, 새 덤프를 `vm-out\results\<시각>\`로 복사한다. next.txt는 실행 즉시 `next.done-<시각>.txt`로 바뀐다.
- 이 폴더의 `boot.ps1`·`setup-vm.ps1`이 원본이고, `vm-out\auto\`에는 복사본을 둔다(고치면 다시 복사).

## 한 번만 (VM 안)

1. 스냅샷 `01-blackbox-installed`로 되돌리고 켠 뒤 로그인
2. 관리자 PowerShell: `powershell -ExecutionPolicy Bypass -File "\\vmware-host\Shared Folders\vm-out\auto\setup-vm.ps1"`
3. VM 종료 → 스냅샷 `02-autotest-ready`

## 매번

1. 노트북에서 `vm-out\auto\next.txt` 작성 (예: `next.example.txt`)
2. VMware: 스냅샷 `02-autotest-ready`로 되돌리기 → 켜기 (암호화 비밀번호만 입력)
3. 자동 로그인 → 시나리오 → 결과 복사 → (`shutdown` 줄이 있으면) VM 꺼짐
4. 결과: `vm-out\results\<시각>\run.log`, `summary.json`, `<번호-시나리오>--<덤프이름>\`

시나리오: `failfast`(0x80131623) · `av`(0xc0000005) · `stackoverflow`(0xc00000fd) · `hotkey`(Ctrl+Shift+F12 수동 마킹) · `wait N` · 설정 `warmup N`(기본 120) · `gap N`(기본 60) · `shutdown`

되돌리기: VM 안 관리자 PowerShell에서 `setup-vm.ps1 -Remove`

## 추가 (2026-11-23) — 노트북 켤 때 자동 실행

- VM 계정을 로컬 계정으로 바꿈(사용자 이름 `ms864` 그대로, SID 유지) → `setup-vm.ps1`로 자동 로그인 켬 → 스냅샷 `03-autologon-ready`
- 노트북: `register-host-autorun.bat` 한 번 실행 → 예약 작업 `PcaVmAutoRun`(로그온 1분 뒤)
- `host-autorun.ps1`: `vm-out\auto\next.txt`가 있을 때만 `vmrun`으로 03으로 되돌리고 창 없이(nogui) 켬. 없으면 아무것도 안 함. 기록은 `vm-out\auto\host.log`
- VM 암호화 비밀번호: `import-vm-password.bat`이 VMware가 자격 증명 관리자에 기억해 둔 비밀번호를 꺼내 확인 후 DPAPI로 저장(11/23 이렇게 함). 직접 아는 경우 `set-vm-password.bat`
- 이제 순서: `next.txt` 작성 → 노트북 켜기(또는 로그온) → 끝. 결과는 `vm-out\results\`

## 추가 (2026-11-26) — 반복 시험, 은행 보안 6종, 실제 버그

- 노트북 예약 작업이 로그온 1분 뒤 + 30분마다 돈다. `next.txt`가 없으면 `loop.txt` 묶음('---' 구분)을 차례로 하나씩(전원 연결 시에만). 묶음의 `@snapshot 이름`으로 시작 스냅샷을, `@save 이름`으로 끝난 뒤 저장할 스냅샷을 정한다(일시 중단 상태이거나 시험이 끝까지 가지 않았으면 저장 안 함)
- 스냅샷: `05-bank-installed`(은행 5종), `06-bank6-installed`(+nProtect, 6종). `04`는 설치 도중 노트북이 꺼진 상태가 저장된 것이라 쓰지 않는다
- `install bank` / `install <모듈>`: `installers.json`의 은행·제조사 공식 주소에서 받아, 전자서명이 기대한 제조사일 때만 설치. 설치 창은 `auto-click.ps1`(lab/lib 복사본 + 수정 2개: 버튼을 번호+이름으로 기억, 2번 눌러도 안 넘어가면 WM_COMMAND)
- `bug <id>`: `make-bugs.py`가 lab/vm 의 packages.json·scenarios.json 에서 만든 `bugs.json`의 실제 버그 재현(Python 3.13.5, Git 2.47.0, AutoHotkey 2.0.29, Node.js 23.3.0·22.6.0과 고친 판 3종). 공식 압축 파일을 VM이 직접 받아 SHA-256(없으면 전자서명)을 확인
- 시나리오 추가: `cpu N`, `mem N`, `burst`, `reboot`(재부팅 뒤 이어서)

## 추가 (2026-11-26 저녁) — 충돌 감시, 해결 방안 여러 개 시도
- 데이터 수집은 참여자용 블랙박스 0.9.0 그대로. 해결 방안 시도 결과는 노트북 `vm-out\solutions\solutions.csv`(누적, 엑셀) + 결과 폴더 `solve-<id>.json` 에 따로 남김
- `solve bug <id>` / `solve fault <id>`: 다시 실행 → 호환성 모드(Win8) → 같은 판 다시 설치 → 임시 파일 정리 → 고친 판 업데이트(있을 때) → 은행 보안 6종 끄기+재부팅(은행 VM) → 프로그램 지우기. 방안마다 같은 작업을 다시 해서 문제가 다시 생기는지로 효과 판단
- 은행 VM 의 solve 는 한 묶음에 하나만(보안을 끈 뒤 다른 시험이 섞이지 않게)
- 예상 밖 문제(범인 아닌 프로그램 꺼짐·멈춤, 서비스 종료, 블루스크린, 은행 모듈 언급 오류, 고친 판 꺼짐): `conflicts.json` + `vm-out\conflicts.log`. 재현되면 관련 은행 모듈을 끄고 다시 확인
- 노트북: VM 기록이 75분 넘게 멈추면 강제로 끄고 conflicts.log 에 남김. 시험 중 유휴 절전 막기(keep-awake.ps1)

## 추가 (2026-11-29) — 디스크 부족 대응, 배터리, 골드셋
- 노트북 C: 가 꽉 참(VM 변경분 디스크가 한 번에 18GB). 남은 공간 3GB 미만이면 VM 을 끄고 03 으로 되돌림, 20GB 미만이면 새 시험 안 함. VM 안에서는 시험 중 Windows 업데이트를 끔
- 충전 중이 아니어도 돎: 배터리 40% 미만이면 새로 시작 안 함, 시험 중 15% 미만이면 VM 을 끔
- 골드셋: `gold <id>`(정의 `gold.ps1`) — 건호 `engine/data/external/gold-20261125` 와 같은 C·I·F 3번씩. 건호 10건(PCL-001~009, PCS-032)을 VM 에서 다시 하고, 실제 버그(VM-BUG-*)·넣은 문제(VM-FAULT-*)도 같은 기준으로. 단계마다 수동 기록이라 덤프가 있음
- 묶기: `python lab/vmware/make-gold.py` -> `engine/data/external/gold-vm-<날짜>/` (gold_dataset.jsonl + README). 기대와 다른 사례는 README 의 '골드 아님' 표에만
