# lab — 보안 프로그램 영향 실험 (무인 실행)

설계: `docs/security-impact-design.md`(특히 11절). 앱·브라우저를 띄우고 재부팅하는 코드라서 읽기 전용 원칙이 있는 `collector/` 밖에 둔다.

> **상태(11/14):** 세 번째 사례 세션이 끝났다(02:29~05:42, `plans\cases-3.json` 25개 작업 모두 완료). 실행 25개 중 **쓸 수 있는 것 24개**(office1 `disk-hog` 는 빠른 디스크라 피해가 없어 제외). 11/13 에 고친 스크립트는 게스트에서 모두 동작했다. **0x193 은 수집기 탓이 아니다** — GPU 복제본 9개 실행 모두 부팅 후 180~184초에 났고 수집기를 3분 늦게 켜도 같았다. office2 는 디스크 제한 3000 IOPS 에서 문제 없이 두면 디스크 평균 7.6% 이고, `disk-hog` 가 처음으로 사례가 됐다. 지금까지의 사례는 **개발용**이다(`eval\sets\dev-1.txt` 36개). 다음 차례는 **시험용 사례 생산** `plans\test-1.json`(52개 작업, 약 7시간): 끝나면 실행 폴더를 `cases-test` 로 옮기고 `eval\review_cases.py --no-engine` 으로만 본다 — 동결(11/23) 전에는 엔진·모델을 돌리지 않는다. 자세한 것은 `collector/NOTES.md` "11/14" 절.

> **상태(11/12 밤):** 수집기와 엔진을 고쳤다 — 엔진이 읽는 요약에 "마킹 직전 구간"(`resource_recent`), 디스크 신호, 새로 켜진 프로세스의 CPU. 오늘 사례 13개를 가상 머신 없이 재생한 결과 느려짐 6건 중 4건에서 범인이 1순위가 됐다(전에는 0건). 나머지 2건(video1 CPU, 디스크)은 새 수집기로 만든 덤프가 있어야 확인된다 → `plans\cases-2.json`(17개 작업, 약 5시간)에 넣었다. 테스트 프로그램은 정적으로 다시 빌드해 런타임 DLL 이 필요 없다. 정답 표기 `injected` 는 확정(`docs/conflict-test-plan.md` 3.2). 자세한 것은 `collector/NOTES.md` "11/12 밤" 절.
>
> **상태(11/12 저녁):** 첫 사례 세션이 끝났다(12:28~16:36). 사례 17개 중 **쓸 수 있는 것 13개**, "성공"으로 표시됐지만 덤프에 문제가 담기지 않은 것 3개(`F:\pca-vm\cases\_invalid\`로 옮김), 시간 초과 1개. 원인(느린 프로필에서 마킹이 부하보다 먼저 나감, 시험 프로그램의 DLL 누락, "덤프가 하나라도 있으면 성공")을 고쳤고, 다음 세션 계획은 `plans\cases-2.json`(15개 작업, 약 4.5시간)이다. 자세한 결과는 `collector/NOTES.md` "11/12 저녁" 절과 아래 "사례 만들기".
>
> **상태(11/12 낮):** 첫 무인 세션이 끝났다(03:24~04:08, 44분). 복제본 4개에 묶음이 설치돼 체크포인트로 남아 있다: `office1`(`bundle-office`, 2코어·4GB), `dev1`(`bundle-dev`), `design1`(`bundle-design`, 내장 GPU), `video1`(`bundle-video`, 8코어·16GB, 내장 GPU, DaVinci Resolve 21.2 포함). 카카오톡이 "설치 실패"로 보고된 것은 확인 방법의 오류였고 고쳤다. 게스트 안에서 사례를 만드는 틀(`case.ps1`, 아래 "사례 만들기")을 만들어 office1에서 시험했고, 첫 사례 세션 계획은 `plans\cases.json`(22개 작업)이다.
>
> **상태(11/12 새벽):** 원본을 봉인했고(Windows 11 Enterprise 평가판, 계정 `lab`, 자동 로그온·절전 없음·자동 업데이트 끔) 첫 복제본 `try1`이 동작한다. 게스트 안 명령 실행과 내장 GPU 분할이 실제 게스트에서 확인됐다(체크포인트 `gpu-ready`). 다음은 무인 실행기와 프로그램 설치 묶음이다.
>
> **상태(11/12 밤):** 호스트의 설치 전·후 측정을 **중단**했다(정태웅 결정, `docs/capstone-plan-v2.md` "11/12 밤 결정"). 호스트에는 보안 프로그램을 설치하지 않고, 아래 "사용법"의 호스트 세션은 돌리지 않는다(기록으로 남김). 사례는 가상 머신에서 만들고, 가상 머신 시험도 PC를 쓰지 않는 시간에 돌린다. 원본 가상 머신 `pca-base`에 Windows를 설치하는 중이다.
>
> **상태(11/12):** 가상 머신을 사례 생산에 쓰기로 했고 스크립트를 만들었다(아래 "가상 머신" 절 — 실제 Windows 설치는 ISO를 받은 뒤). 호스트에는 보안 프로그램을 맨 마지막에 한 번만 설치한다(11/24~11/26 시작).
>
> **상태(11/11 저녁):** Hyper-V를 켰다(18:19 재부팅). 그 전에 잰 첫 실험(시범 3블록 + 설치 전 4블록, 재부팅·자동 로그인·자동 재개 동작 확인)은 `runs-before-hyperv-20261111\`에 보관했고, 이후 측정과 섞지 않는다. `runs\`가 비어 있으므로 **다음 세션은 시범부터 새 실험을 시작한다**(시범 약 75분 + 설치 전 최대 6블록, 하룻밤). **관리자 설치 단계는 아직 한 번도 돌리지 않았다.** 보안 프로그램은 설치되지 않았고, 설치는 미뤄 둔 상태다(11/11 결정).

## 한눈에

```
start-session.ps1 ──재부팅──▶ (로그온) run-next.ps1 ──▶ run-block.ps1 한 블록 ──▶ 재부팅 ──▶ … ──▶ 끝낼 시각이 되면 화면 잠금
                                   │
                                   └ 단계: 시범(pilot) → 반복 수 계산 → 설치 전(s0) → [-AllowInstall일 때만] 설치 → 적응 재부팅 → 설치 후(s1) → 완료
```

- **블록** = 부팅 한 번 안에서 하는 측정 전부. 앱마다 워밍업 1회 뒤, 앱 3종 × 배경 4종을 무작위 순서로 돈다.
- **세션** = 한 번의 취침·외출. 끝낼 시각 전에 끝낼 수 있는 블록만 돈다. 세션 사이에는 PC를 평소처럼 쓴다.
- 설치는 `-AllowInstall`을 준 세션에서만, 설치 전 측정이 다 모였을 때만 한다.

## 사용법

### 한 번의 준비 (관리자 PowerShell, 약 10분)

```powershell
powershell -ExecutionPolicy Bypass -File "F:\2026CAU\Capstone2\pc-crash-analyzer\lab\setup-once.ps1"
```

관리자 창은 `C:\WINDOWS\system32`에서 시작하므로 전체 경로로 실행한다. 아래의 다른 명령도 전체 경로를 쓰거나 먼저 `cd F:\2026CAU\Capstone2\pc-crash-analyzer`를 한다.

설치 스크립트를 관리자만 쓸 수 있는 폴더(`C:\Program Files\PcaLab`)에 복사하고, 설치용 예약 작업을 등록한 뒤, 직접 해야 할 일을 체크 목록으로 보여 준다.

1. **자동 로그인 켜기** — Microsoft의 Sysinternals Autologon을 실행해 암호를 넣고 Enable. 이 PC의 계정은 Microsoft 계정이라 **PIN이 아니라 Microsoft 계정 암호**를 넣어야 한다. 암호가 암호화돼 시스템에 저장되므로 실험이 끝나면 Disable.
2. **Windows 업데이트 일시 중지** — 설정 → Windows 업데이트 → 일시 중지
3. Microsoft Store 앱 자동 업데이트 — 이 PC에서는 끌 수 없었다(11/10, "관리자 권한이 필요합니다"). 대신 앱 패키지 설치·업데이트가 끼어든 런을 이벤트 로그로 감지해 제외한다
4. **PC 블랙박스 자동 실행 끄기** — `setup-once.ps1`이 명령을 보여 준다
5. NVIDIA 앱의 드라이버 자동 다운로드 끄기
6. (권장) 로그온 때 저절로 켜지는 프로그램 끄기 — 이 PC에서는 Steam, Discord, KakaoTalk, Wallpaper Engine, OneDrive가 그렇다(11/10 확인). 켜 둬도 측정은 진행되고 설치 전·후에 똑같이 들어가지만, 스스로 업데이트하거나 움직이는 배경화면을 그리면서 잡음을 만든다. 작업 관리자 → 시작 앱에서 끄면 된다. **실험 기간 중간에 바꾸지는 말 것**(처음부터 끄거나, 끝까지 켜 두거나)

### 세션 (자기 전·나가기 전)

게임과 작업 중인 프로그램을 닫고 실행한다. 게임이나 안티치트가 떠 있으면 시작하지 않는다. 런처(Steam, STOVE 등)와 메신저는 경고만 하고 기록한다.

```powershell
powershell -ExecutionPolicy Bypass -File lab\start-session.ps1 -Until 07:30      # 또는 -Hours 4
```

30초 뒤 재부팅하고 측정을 시작한다. 끝나면 화면이 잠긴다. 설치 전 측정이 다 끝나면 세션이 "다음 세션을 `-AllowInstall`로 시작하라"는 메시지를 남기고 멈춘다.

```powershell
powershell -ExecutionPolicy Bypass -File lab\start-session.ps1 -Until 07:30 -AllowInstall   # 이 세션에서 설치까지 진행
```

### 도중에 멈추기, 진행 보기

```powershell
powershell -ExecutionPolicy Bypass -File lab\stop-session.ps1     # 지금 측정 중인 런이 끝나면 멈춘다. 끝난 블록은 유지
powershell -ExecutionPolicy Bypass -File lab\analyze.ps1          # 진행 상황과 지금까지의 결과 (runs\report.md)
```

`runs\lab.log`에 모든 진행이 시간순으로 남는다.

### 실험이 끝난 뒤

```powershell
powershell -ExecutionPolicy Bypass -File lab\setup-once.ps1 -Remove    # 관리자. 예약 작업·복사본 제거
```

자동 로그인 끄기, Windows 업데이트 다시 켜기, 보안 프로그램 제거(구라제거기)는 직접 한다.

## 가상 머신 (Hyper-V) — 11/11 켬, 11/12 사례 생산용으로 확정

가상 머신에서 하는 일(11/12 결정): 보안 프로그램 설치와 설치 창 자동 클릭 예행연습, 공식 충돌 후보 재현과 덤프 확보, 조치 실행기 시험, PC 블랙박스의 실제 설치 위치 업데이트 시험. 체크포인트로 되돌릴 수 있고 호스트는 깨끗하게 남는다. **시간 측정은 호스트에서 한다.** 가상 머신에서 시간을 잰다면 한 번에 한 대만 켠다.

### 구성

| 항목 | 값 (`vm\vm.json`) |
|---|---|
| 저장 위치 | `F:\pca-vm` (NVMe). 원본 `base\base.vhdx`, 복제본 `clones\<이름>\` |
| 한 대 | 2세대, 보안 부팅·가상 TPM, vCPU 4, 메모리 8GB 고정, 디스크 최대 100GB(동적), 기본 스위치 |
| 동시에 | 2~3대 권장(호스트를 쓰면서). 4~6대는 호스트를 비워 둘 때. 4대부터 안내가 뜬다 |
| PC 형태(`-Spec`) | `standard` 4코어·8GB(기본) · `office-low` 2코어·4GB · `office-old` 2코어(50% 제한)·4GB·디스크 3000 IOPS(8KB 단위, 약 24MB/s. 11/13 전에는 500) · `work` 8코어·16GB. 느린 PC를 흉내 낸 것이지 특정 기종의 모형이 아니다 |

복제본은 원본의 차등 디스크라 몇 초에 생기고 처음에는 수 MB다. **봉인한 원본 디스크는 절대 고치지 않는다**(고치면 복제본이 전부 깨진다).

### 한 번: 원본 만들기 (직접 하는 일 약 20분)

아래 명령의 `lab\vm\...`은 저장소 폴더(`F:\2026CAU\Capstone2\pc-crash-analyzer`)에서 실행할 때의 경로다. 다른 폴더(예: `C:\WINDOWS\system32`)에서 연 창이면 `F:\2026CAU\Capstone2\pc-crash-analyzer\lab\vm\base.ps1`처럼 **전체 경로**로 쓴다.

1. Windows 11 Enterprise 평가판 ISO(64비트, 90일)를 받는다 — Microsoft 평가판 센터 `https://www.microsoft.com/evalcenter/evaluate-windows-11-enterprise`. 등록 양식이 있어 직접 받아야 한다. 호스트와 같은 한국어를 권한다.
2. 원본 가상 머신을 만든다. "Press any key to boot from CD or DVD"는 스크립트가 대신 눌러 준다(그 바람에 언어·키보드 화면이 기본값으로 넘어가 있을 수 있다). 열린 창에서 Windows를 설치한다. 파일 복사 뒤 다시 시작할 때 같은 문구가 또 나오는데 **그때는 누르지 않는다**(누르면 설치가 처음부터 다시 시작된다).
   ```powershell
   powershell -ExecutionPolicy Bypass -File lab\vm\base.ps1 -Create -Iso "받은 ISO 경로"
   ```
3. 설치 중 계정은 **가상 머신 전용 로컬 관리자 계정**으로 만든다(예: 이름 `lab`). 암호는 꼭 넣되 실제로 쓰는 암호는 넣지 않는다. Microsoft 계정으로 로그인하지 않는다. (계정 화면의 문구는 평가판에서 확인 전이다 — 보통 "로그인 옵션 → 대신 도메인 가입"이 로컬 계정으로 가는 길이다.)
4. 바탕 화면이 뜨면 봉인한다. 게스트를 종료시키고, ISO를 떼고, 디스크만 남긴다.
   ```powershell
   powershell -ExecutionPolicy Bypass -File lab\vm\base.ps1 -Seal
   ```
5. 게스트 계정을 한 번 저장한다(이 Windows 사용자만 풀 수 있게 암호화해 `%LOCALAPPDATA%\pca-lab`에 둔다. 저장소·명령줄에는 남지 않는다).
   ```powershell
   powershell -ExecutionPolicy Bypass -File lab\vm\guest.ps1 -SetCredential
   ```

### 복제본 쓰기

```powershell
powershell -ExecutionPolicy Bypass -File lab\vm\base.ps1 -Status                              # 원본·복제본·남은 용량
powershell -ExecutionPolicy Bypass -File lab\vm\clone.ps1 -New finsec-a -Boot -Connect        # 만들고(체크포인트 clean) 켜고 창 열기
powershell -ExecutionPolicy Bypass -File lab\vm\clone.ps1 -Save finsec-a -Label installed     # 지금 상태 저장
powershell -ExecutionPolicy Bypass -File lab\vm\clone.ps1 -Restore finsec-a -Label clean -Boot  # 되돌리기(그 뒤의 변경은 사라진다)
powershell -ExecutionPolicy Bypass -File lab\vm\clone.ps1 -Stop finsec-a                      # 게스트 종료(-TurnOff: 전원 끄기)
powershell -ExecutionPolicy Bypass -File lab\vm\clone.ps1 -Remove finsec-a                    # 가상 머신과 파일 삭제
powershell -ExecutionPolicy Bypass -File lab\vm\clone.ps1 -List

powershell -ExecutionPolicy Bypass -File lab\vm\guest.ps1 -Name finsec-a -Wait                # 게스트의 Windows가 응답할 때까지
powershell -ExecutionPolicy Bypass -File lab\vm\guest.ps1 -Name finsec-a -Run "Get-Service | Select-Object -First 5"
powershell -ExecutionPolicy Bypass -File lab\vm\guest.ps1 -Name finsec-a -CopyTo C:\호스트\파일 -Dest C:\lab\파일
powershell -ExecutionPolicy Bypass -File lab\vm\guest.ps1 -Name finsec-a -CopyFrom C:\lab\dumps -Dest F:\pca-vm\out\finsec-a
```

- 이름은 영문 소문자·숫자·`-`만 쓴다. 가상 머신 이름은 앞에 `pca-`가 붙는다.
- 측정 세션 중에는 가상 머신을 켤 수 없다(스크립트가 거부). 반대로 가상 머신이 켜져 있으면 세션이 시작을 거부한다(`lab.json`의 금지 프로세스 `vmwp`, `vmmem`).
- `guest.ps1 -Run`으로 실행한 명령에는 바탕 화면이 없다. 설치 창이나 브라우저처럼 창이 필요한 것은 게스트의 로그온 세션 안에서 실행해야 한다(게스트 안의 예약 작업이나 복사해 넣은 실행 스크립트).



### 프로그램 설치와 무인 실행 (11/12 새벽)

```powershell
powershell -ExecutionPolicy Bypass -File lab\vm\install.ps1 -List                          # 프로그램과 묶음 목록(apps.json)
powershell -ExecutionPolicy Bypass -File lab\vm\install.ps1 -Name try1 -Check              # winget ID·받아 둔 파일이 있는지
powershell -ExecutionPolicy Bypass -File lab\vm\install.ps1 -Name office1 -Bundle office   # 켜져 있는 복제본에 묶음 설치
powershell -ExecutionPolicy Bypass -File lab\vm\install.ps1 -Name office1 -App krita,vlc

powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\bundles.json -Until 07:30    # 무인 세션(자기 전·나가기 전)
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\bundles.json -Hours 3 -DryRun

powershell -ExecutionPolicy Bypass -File lab\vm\guest.ps1 -Name office1 -RunFile C:\호스트\스크립트.ps1 -Desktop   # 게스트의 바탕 화면 세션에서 실행
```

- **묶음**(`apps.json`): `tools`, `office`(브라우저 2종·LibreOffice·카카오톡·VLC + WordCraft·DeckCraft·GridCraft·PdfCraft), `design`(Krita·GIMP·Inkscape·Blender + PhotoCraft·VectorCraft·DesignCraft·FigCraft·AniCraft), `video`(OBS·FilmCraft·EffectCraft·SoundCraft·DaVinci Resolve), `cad`, `dev`, `peripheral`(Logitech G HUB), `artcraft`(Craft 앱 19개 전부). Craft 앱은 호스트의 `F:/ArtCraft`(`vm.json`의 `artcraft_dir`)에서 폴더째 복사한다. 유료 프로그램 대신 무료·평가판과 같은 유형의 프로그램을 쓴다(11/12 결정).
- 설치는 게스트의 **바탕 화면 세션**에서 관리자 권한으로 돈다(예약 작업을 한 번 만들어 실행). 창이 뜨는 프로그램은 이 방식이어야 한다.
- 설치한 프로그램과 **실제 버전**은 복제본 폴더의 `installed.json`에 남는다. 이 값은 **설치 시점**의 버전이다. Chrome 같은 프로그램은 켜 두면 몇 분 안에 스스로 버전을 올리므로(11/12 확인), 사례를 쓸 때는 그 시점의 버전을 게스트에서 다시 읽어 적는다.
- 설치 확인은 게스트의 설치 프로그램 목록에서 이름으로 하고, 이름이 한글로 등록되는 프로그램(카카오톡)은 레지스트리 키 이름으로 찾는다. 이미 설치된 프로그램은 `[have]`로 건너뛰고, 기록이 틀려 있으면 바로잡는다.
- 실패하면 그 순간의 화면을 PNG로 남긴다(클릭을 기다리는 창이 대부분의 원인이다).
- **무인 세션**(`session.ps1`)은 계획 파일의 작업을 하나씩 돈다: 복제본 만들기 → (GPU 붙이기·드라이버 복사·재시작) → 묶음 설치 → 종료 → 체크포인트. 체크포인트가 이미 있는 작업은 건너뛰므로 같은 계획을 다시 돌려도 된다. 남은 시간이 25분보다 적으면 새 작업을 시작하지 않고, 끝나면 가상 머신을 모두 끈다. 도는 동안 호스트가 절전으로 들어가지 않게 한다(설정은 바꾸지 않는다). 기록은 `F:\pca-vm\sessions\<시작 시각>\`.
- 받아 둔 설치 파일(DaVinci Resolve zip 등)은 `vm.json`의 `download_dirs`에서 파일 이름으로 찾는다. 저장소에는 넣지 않는다.

### 사례 만들기 (11/12 낮)

게스트 안에서 수집기(콘솔판)를 돌리면서 시나리오를 재생하고, 덤프와 "무엇을 넣었는지"를 호스트로 가져온다.

```powershell
powershell -ExecutionPolicy Bypass -File lab\vm\payload.ps1                                     # 게스트에 넣을 수집기·FaultLab 빌드(소스가 바뀌면 다시)
powershell -ExecutionPolicy Bypass -File lab\vm\case.ps1 -List                                  # 시나리오 목록(scenarios.json)
powershell -ExecutionPolicy Bypass -File lab\vm\case.ps1 -Name office1 -From bundle-office -Scenario baseline
powershell -ExecutionPolicy Bypass -File lab\vm\case.ps1 -Name office1 -From bundle-office -Scenario mem-pressure -Open chrome,libreoffice
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\cases.json -Until 18:00   # 무인으로 여러 사례 (11/12 낮에 실행함)
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\cases-3.json -Hours 7     # 11/14 새벽에 실행함: 별칭 사례 17 + idle-late 2 + office2 다시
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\test-1.json -Hours 9      # 다음 차례(11/14 작성): 시험용 사례 52개. 끝난 작업은 다시 돌릴 때 건너뛴다
powershell -ExecutionPolicy Bypass -File lab\vm\packages.ps1                                    # 실제 프로그램 꾸러미(packages.json: 알려진 버그가 있는 옛 버전)를 <root>\payload\packages 에 만든다. -List 로 상태 확인
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\real-1.json -Hours 4      # 어려운 사례 첫 시도(11/14, 25개 작업 — 11/14 낮에 돌림: 사례 19): 실제 프로그램 버그 6종·사용자가 돌린 무거운 작업·Windows 와 런처의 자체 작업·두 가지가 동시에
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\real-2.json -Hours 2      # 위에서 실패한 8개를 고쳐 다시(11/15 새벽에 돌림: 사례 6, SteamCMD 2개 실패)
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\real-3.json -Hours 1      # 4개 작업(11/15 저녁에 돌림: 사례 3): SteamCMD(드라이버 스크립트 lab\vm\drivers\steam-update.ps1) 2개 + 새 수집기(process_exits)를 게스트에서 확인한 Blender 2개
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\test-2.json -Hours 4      # 시험용, 어려운 사례 쪽(11/15 작성, 18개 작업, 약 3시간, 게스트 미실행): 개발에 쓰지 않은 버그 6종·Windows 자체 작업 2종·사용자 작업 1종. 끝난 뒤 절차는 test-1 과 같다(split_test.py --auto --move → 시험용 폴더에서 엔진 없이 검토)
# 세션은 낮에 PC 를 쓰는 동안 돌려도 된다(11/14 결정). 게임·안티치트(vm.json host_wait_processes)가 도는 동안에는 새 작업을 시작하지 않고 기다리고,
# 사례마다 호스트 부하를 scenario.json 의 host_load 에 적는다. 세션은 한 번에 하나만(<root>\session.lock) — 두 번째는 시작을 거부한다
```

- **흐름**: 저장 지점으로 되돌림 → 부팅 → 수집기·시험 프로그램 복사 → 수집기 시작 → 준비 시간(90초) → `-Open` 프로그램 열기 → 시나리오 → (수동 마킹) → 덤프 대기 → 수집기 종료 → 결과 복사 → **저장 지점으로 다시 되돌림**. 사례는 복제본에 아무것도 남기지 않는다.
- **시나리오**(`scenarios.json`): `baseline`(문제 없음 — 설치된 프로그램을 하나씩 켜 보고 끝에 수동 마킹. 실행 확인 겸 "정상" 사례), `idle`(아무것도 안 켜고 5분), `crash-dotnet`, `crash-plugin`(서드파티 DLL 안에서 크래시), `hang`(응답 없음), `mem-pressure`(게스트 메모리의 85%를 몇 초 만에 점유), `mem-leak-slow`(14초마다 50MB씩 60%까지), `cpu-hog`(100초), `cpu-hog-long`(13분), `disk-hog`. 11/14 에 시험용 변형을 추가했다(FaultLab 의 기존 방식만 쓴다): `cpu-hog-early`(25초 만에 마킹), `cpu-hog-late`(210초 뒤 마킹), `mem-leak-mid`(3초마다 50MB), `hang-late`, `crash-start`(켜자마자 종료), `crash-failfast`(게스트 미확인), `disk-hog-long`(느린 디스크 프로필용). 느려짐 계열은 부하가 걸린 뒤 사용자가 "느림"으로 마킹한다. 문제는 `collector/experiments/FaultLab`이 자기 프로세스 안에서만 일으킨다.
- **"성공"의 뜻**(11/12 저녁부터): 그 덤프를 시나리오가 말하는 사례로 쓸 수 있다는 뜻이다. ① 마킹은 FaultLab이 "부하 시작"을 출력한 뒤에 보낸다(프로세스를 켠 시각이 아니다). ② 시나리오가 기대한 종류의 덤프가 있어야 한다 — GPU 복제본이 스스로 남기는 `kernel-live` 덤프는 세지 않는다. ③ FaultLab이 문제를 실제로 일으켰다는 종료 코드여야 한다. 안 켜진 배경 프로그램은 경고로 남고, `scenario.json`의 `open`에는 실제로 돌던 것만 적힌다. `scenario.json`의 `usable`이 이 판정이다.
- **느리게 만든 복제본**(`office-old`): 대기와 시간 한도를 3배로 늘린다(설치 포함). 문제의 길이는 늘리지 않는다. 설치 101분, 사례 하나 23~27분이 걸렸다.
- **결과**: `F:\pca-vm\cases\<복제본>-<시나리오>\<시각>\` — `result.json`(게스트에서 일어난 일: 시간표, 프로그램별 실행 결과, 크래시 이벤트, 덤프 목록, **그 시점의 설치 프로그램 버전**), `scenario.json`(넣은 문제 = 정답, 복제본 사양), `dumps\`(수집기 덤프), `collector.log`, `faultlab.log`, `shots\`(30초마다 화면). 쓸 수 없다고 판정한 실행은 `cases\_invalid\`에 이유(`INVALID.txt`)와 함께 둔다.
- **느려짐 사례에서 범인이 남는 곳**(첫 세션 확인): CPU는 `events.json`의 `resources.topCpu`(FaultLab 99%), 디스크는 같은 곳의 프로세스 I/O 값과 `pagesPerSec`, 메모리는 `processes`의 `privMB`. `engine-snapshot.json`의 추세 항목은 프로세스가 10분 이상 살아야 채워지므로 100초짜리 문제에서는 비어 있다 — 그래서 긴 시나리오 두 개를 추가했다.
- **GPU 복제본의 경고 덤프**: `design1`·`video1`은 실행마다 `LiveKernelEvent 0x193`(그래픽 커널 라이브 덤프)을 남기고 수집기가 `kernel-live`로 덤프한다(6번 실행 모두, 원인 미확인). 넣은 문제가 아니므로 이 복제본의 사례에는 항상 이 덤프가 섞여 있다고 보고 읽는다.
- **정답 표시**: 넣은 문제라서 정답을 안다 → `confidence: "injected"`. `docs/conflict-test-plan.md`의 official / user / guess와 따로 센다(11/12 확정). `cause_category` 낱말은 임시이고, 엔진 분류와의 대응표는 엔진 형식으로 내보낼 때 만든다.
- 게스트의 수집기는 관리자 권한으로 돈다(ETW 포함). 콘솔판이라 어디로도 전송하지 않는다. 참여자판은 게스트에 넣지 않는다.
- FaultLab이 일으킨 크래시는 수집기가 시험용 프로그램으로 알아보고 유의성을 낮춘다(`tier: hidden`). 덤프는 그대로 만들어진다.
- 한계: 합성 문제 + 가상 머신이다. 실제 프로그램의 실제 버그 사례(골드셋의 본체)는 이 틀 위에 시나리오를 더해 만든다.

### GPU와 화면 (11/12 밤)

```powershell
powershell -ExecutionPolicy Bypass -File lab\vm\gpu.ps1 -Status                                # 나눠 줄 수 있는 호스트 GPU, GPU가 붙은 가상 머신
powershell -ExecutionPolicy Bypass -File lab\vm\gpu.ps1 -Name design1 -Attach                  # 내장 Radeon 분할을 붙인다(꺼진 상태). -Gpu nvidia 도 가능
powershell -ExecutionPolicy Bypass -File lab\vm\gpu.ps1 -Name design1 -InstallDriver           # 호스트 드라이버 파일을 게스트로 복사(켜진 상태, 게스트 계정 저장 후)
powershell -ExecutionPolicy Bypass -File lab\vm\gpu.ps1 -Name design1 -Detach

powershell -ExecutionPolicy Bypass -File lab\vm\screen.ps1 -Vm pca-design1 -Out F:\pca-vm\shots\design1.png   # 지금 화면을 PNG로
powershell -ExecutionPolicy Bypass -File lab\vm\screen.ps1 -Vm pca-design1 -Key 13                            # 키 누르기(13 = Enter)
```

- **GPU 분할이 붙어 있으면 체크포인트를 만들 수 없다**(Hyper-V가 거부, 11/12 확인). `clone.ps1 -Save`는 꺼진 상태에서만 되고, 분할을 뗀 뒤 저장하고 다시 붙인다. `-Restore`도 복원 뒤 다시 붙인다. 켜진 상태로는 저장할 수 없다.
- 게스트는 **호스트와 같은 드라이버**를 쓴다. "드라이버 버전이 달라서 생기는 문제"는 이 방법으로 재현할 수 없다.
- 기본은 내장 Radeon이다. 화면과 게임에 쓰는 RTX 4070 Ti SUPER에 게스트의 문제가 번지지 않게 하기 위해서다.
- Microsoft가 클라이언트 Windows의 일반 가상 머신에 공식 지원하는 구성이 아니다. 안 되면 "미지원"으로 적고 오래 붙잡지 않는다.
- 화면 캡처와 키 입력은 가상 머신에만 쓴다. 호스트의 프로그램(게임)에는 어떤 입력도 보내지 않는다.
- 스크립트 안에서 상태를 확인할 때 주의: 오래 열어 둔 PowerShell 창은 다른 프로세스가 바꾼 가상 머신 상태를 몇 초 늦게 보여 준다. 새 프로세스에서 읽거나 잠시 기다린다.

### 검증 상태 (11/12)

| 항목 | 상태 | 근거 |
|---|---|---|
| Hyper-V 켜기 (`enable-hyperv.ps1`) | 검증됨 | 11/11 실행, 재부팅 뒤 일반 권한 창에서 `Get-VM` 동작 |
| 일반 권한에서 가상 머신 생성·가상 TPM·차등 디스크·체크포인트·복원·삭제 | 검증됨 | 11/12 스파이크 + `vm\test-vm-scripts.ps1` 24개 확인 통과(OS 없는 시험용 가상 머신, 두 대 동시 실행 포함, 끝나면 모두 삭제) |
| PC 형태 프로필(`-Spec office-old` 등) | 검증됨(설정값 + 체감) | 자체 시험에서 CPU 수·50% 제한·메모리 4GB·디스크 500 IOPS가 적용되고 시작됨(27개 확인). 11/12 `office2`: 묶음 설치 101분(제한 없는 `office1`은 19.5분), 시험 프로그램 하나 읽어 들이는 데 82초 |
| 가상 머신에 키 보내기·화면 캡처(`screen.ps1`) | 검증됨 | 11/12 실제 ISO로 설치 화면까지 부팅시키고 화면을 PNG로 저장해 확인. 설치 창 자동화 예행연습에서 화면을 보는 데 쓴다 |
| 읽을 수 없는 ISO로 원본 만들기 | 검증됨 | 시작 실패 → 가상 머신과 폴더를 지우고 이유를 알려 줌 |
| 상태 값이 늦게 보이는 현상 | 원인 확인(주의) | 오래 열어 둔 PowerShell 창은 다른 프로세스가 바꾼 가상 머신 상태를 몇 초 늦게 보여 준다(복원·시작 직후). 스크립트는 상태가 멈출 때까지 기다린 뒤 보고하고, 시험은 새 프로세스에서 읽는다 |
| 실제 Windows 설치, 봉인 뒤 복제본 부팅 | 검증됨 | 11/12 새벽 복제본 `try1`: 새 가상 TPM으로 부팅, 자동 로그온, 1920×1080 |
| 복제본의 가상 TPM이 원본과 달라도 Windows가 정상 부팅하는지 | 검증됨 | 원본에서 C:를 복호화하고 자동 장치 암호화를 막아 두었다(`base.ps1 -Prepare`) |
| `guest.ps1`(PowerShell Direct) | 검증됨 | 일반 권한 창에서 명령 실행·대기·파일 복사 동작 |
| 게스트에서 GPU 분할 | 검증됨(장치 상태) | 내장 Radeon이 게스트 장치 관리자 기준 정상. 실제 프로그램이 이 GPU로 그리는지는 미확인 |
| 무인 세션, 묶음 4개(`plans\bundles.json`) | 검증됨 | 11/12 03:24~04:08: 복제본 4개 생성·GPU 붙이기·드라이버 복사·설치 34개 항목·체크포인트까지 사람 손 없이, 일반 권한 창에서. 끝난 뒤 켜진 가상 머신 없음 |
| DaVinci Resolve 21.2 조용한 설치(`/i /q /noreboot`) | 검증됨(설치·실행) | 370초, 종료 코드 0, 설치 프로그램 목록에 21.2.00006. `video1`의 `baseline`에서 시작 창("Welcome to DaVinci Resolve")이 90초 안에 뜸, 같은 날 두 번 더 창이 뜬 채로 돌았다. 프로젝트 열기·렌더링은 미확인 |
| GPU 없는 복제본에서 Craft 앱 | 검증됨(사무용 4개) | `office1`에서 WordCraft·DeckCraft·GridCraft·PdfCraft 창이 뜸. 그림·영상·CAD 쪽은 미확인 |
| 설치된 프로그램의 실행 | 검증됨(창까지) | 11/12 `baseline` 4개 복제본: 33개 실행 모두 살아 있고, GIMP만 25초 안에 창이 없음. 프로그램 안에서 작업하는 것은 미확인 |
| 게스트에서 수집기 실행 + 사례 만들기(`case.ps1`) | 검증됨(13개 사례) / 수정분은 부분 | 11/12 첫 세션: 시나리오 7종이 한 번 이상 쓸 수 있는 사례를 냈다(`disk-hog`는 office1만). 무효 3건의 원인을 고쳤고, 고친 부분은 호스트에서 확인한 것(표식 읽기, 플러그인 크래시)과 다음 세션에서 확인할 것(게스트 전체 흐름, 느린 프로필)으로 나뉜다 |
| 느린 프로필에서 사례 만들기 | 검증됨 | 11/13(500 IOPS): `mem-pressure`·`cpu-hog`·`baseline` 완료(24~49분), `disk-hog` 는 원격 세션이 끊겨 실패. 11/14(3000 IOPS): `idle`·`disk-hog`·`cpu-hog`·`mem-pressure` 4/4 완료(7.6~9.5분), 끊김 없음. 문제 없이 두면 디스크 평균 7.6% |
| GPU 복제본의 `LiveKernelEvent 0x193` | 재현됨(원인 미확인) | GPU를 붙인 복제본의 6번 실행 전부, 수집기 시작 111~115초 뒤. GPU 없는 복제본 0건. 호스트에는 없음 |
| 게스트의 센서(온도·전압·팬) | 미지원 | 값이 하나도 나오지 않는다. 센서가 근거인 사례는 가상 머신으로 만들 수 없다 |
| 금융 보안 모듈이 가상 머신에서 실제 PC와 같게 동작하는지 | **미확인** | 첫 설치 예행연습에서 프로세스·드라이버 목록으로 확인 |

### 12/3 새벽에 더한 것 — Windows 10 원본 · 웹 브라우저 시나리오 · 사후 에이전트 비교

세 가지 모두 **개발용**이다(시험용 `cases-test` 는 건드리지 않았다). 이 밤에는 가상 머신 두세 대를 **동시에** 돌렸으므로 이 실행들에서 나온 시간 값은 어디에도 인용하지 않는다(`clone.ps1` 의 규칙: 두 대 이상이 돌 때는 아무것도 재지 않는다). 사례마다 `scenario.json` 의 `host_load` 에 그때의 부하가 적혀 있다.

**① Windows 10 원본 (두 번째 루트 `F:\pca-vm10`)** — "결과가 환경에 독립적인가"(11/26 멘토링 자료 5쪽)에 답하려는 것.

```powershell
powershell -ExecutionPolicy Bypass -File lab\vm\unattend.ps1 -Out F:\pca-vm10\answer.iso                # 응답 파일(autounattend.xml)을 작은 ISO 로. 실험실 계정을 guest.ps1 -SetCredential 저장소에서 읽어 만든다
powershell -ExecutionPolicy Bypass -File lab\vm\base.ps1 -Create -Iso <Windows 10 ISO> -AnswerIso F:\pca-vm10\answer.iso -Root F:\pca-vm10   # 설치가 사람 손 없이 바탕 화면까지 간다
powershell -ExecutionPolicy Bypass -File lab\vm\clone.ps1 -New w10a -Root F:\pca-vm10                   # 복제본(저장 지점 clean)
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\win10-1.json -Hours 4 -Root F:\pca-vm10 -OnlyPlanVms
```

- 모든 스크립트는 `-Root` 로 루트를 고른다. 루트마다 `vm.json`·`payload`·`cases`·`session.lock` 이 따로다.
- `-OnlyPlanVms`: 세션이 끝날 때 **자기 계획에 적힌 복제본만** 끈다. 두 루트에서 세션을 동시에 돌릴 때 서로의 가상 머신을 끄지 않게 하려고 넣었다. 없으면 예전처럼 켜진 실험실 가상 머신을 모두 끈다.
- 응답 ISO 에는 실험실 계정의 암호가 읽을 수 있는 글자로 들어 있다. 루트 밖으로 꺼내지 않고, 원본을 봉인한 뒤 `unattend.ps1 -Out … -Remove` 로 지운다.
- Windows 10 평가판 이미지에 winget 이 있는지 확인하지 않았다 → 묶음 설치(`plans\bundles.json`)는 **미확인**이고, 첫 세션은 설치 프로그램이 필요 없는 시나리오만 골랐다(배경 프로그램 없음 — Windows 11 사례와 조건이 다르다).

**② 웹 브라우저 시나리오 16개** — 배경과 측정값은 `docs/web-programs-study.md`.

```powershell
powershell -ExecutionPolicy Bypass -File lab\vm\packages.ps1 -Only web-pages -Force                     # 실험 페이지 4개 + 드라이버를 꾸러미로(드라이버나 페이지를 고치면 다시)
powershell -ExecutionPolicy Bypass -File lab\vm\case.ps1 -Name office1 -From bundle-office -Scenario web-chrome-tab-oom
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\web-1.json -Hours 3.5 -OnlyPlanVms
```

- 드라이버 `lab\vm\drivers\web-browser.ps1` 이 게스트 안에서 브라우저(Chrome·Edge·Firefox)를 사람이 하듯 연다: 평범한 탭 몇 개 + 문제 탭 하나. 페이지는 `lab\vm\web-pages` 의 로컬 파일이라 네트워크를 쓰지 않는다. 게스트 안에서는 평범한 이름(`stock.html` 등)으로 놓인다 — 수집기가 적는 명령줄에 "무엇을 넣었는지"가 드러나지 않게.
- 방식: `tab-oom`(탭 하나가 메모리를 끝없이 잡음) · `tab-hang`(스크립트가 안 끝남) · `tab-cpu` · `tab-leak` · `many-tabs`(그냥 탭을 많이 엶) · `debug-url`(주소창에 `chrome://crash` 같은 디버그 주소를 **타이핑** — 명령줄로 주면 세 브라우저 모두 무시한다) · `open`(문제 없음).
- **문제 탭은 맨 마지막에 연다(= 사용자가 보고 있는 탭).** 배경 탭은 브라우저가 타이머를 조여서, 첫 사례(12/3 02:23 `web-chrome-tab-oom`)에서 문제 탭이 탭 세 개 뒤에 있었더니 4분 30초 동안 커지지 않았다(크롬 전체 작업 집합 555 MB). 그 뒤로 순서를 바꿨다.
- 크래시 계열은 수집기의 자동 감지가 없을 수 있어서(탭이 죽어도 Windows 이벤트 1000/1001/1002 가 남지 않는다) `expect_dump_kind: manual` + `prefer_dump_kind: crash` 로 적었다: 자동 덤프가 생기면 그것을, 아니면 끝에 누른 수동 마킹을 쓴다.
- 키 입력(`SendKeys`)은 게스트 안에서만 쓴다. 호스트의 프로그램에는 어떤 입력도 보내지 않는다.

**③ 사후 에이전트 비교 (조건 P1)** — "PC 를 그냥 들여다보는 AI 에이전트와 무엇이 다른가"(11/20 피드백)에 답하려는 것. **유료**(예산 단계 `supp`).

```powershell
powershell -ExecutionPolicy Bypass -File lab\vm\agent-session.ps1 -Plan lab\vm\plans\agent-1.json -Hours 3.5      # 사고를 만들고 → 실험실 흔적을 지우고 → 모델이 읽기 전용 도구 하나로 PC 를 살펴본다
powershell -ExecutionPolicy Bypass -File lab\vm\agent-tool.ps1 -Name dev1 -CommandFile <명령이 든 글 파일>          # 그 도구만 따로(읽기 전용 PowerShell 한 줄)
```

- 흐름: `case.ps1`(복원 없이, 복제본을 켜 둔 채 끝냄) → `agent-tool.ps1 -Prepare`(게스트의 `C:\lab` 과 실험 작업 예약을 지워 **수집기 기록과 정답을 못 보게** 한다) → `eval\agent_posthoc.py` 가 모델마다 한 번씩 → 저장 지점으로 복원. 같은 사고에 대한 제품의 답은 호스트로 복사된 사례 폴더에서 읽는다.
- **읽기 전용은 코드로 막는다**(게스트 안에서, 실행 전에): 명령을 파싱해 허용 목록(`Get-*`, 고르기·정렬·서식 명령, 조회 형태만 허용한 `wevtutil qe`·`sc query`·`reg query`·`fltmc`·`schtasks /query` 등)에 없는 것은 `REFUSED` 로 돌려준다. 파일로 내보내기·변수에 든 명령 실행·경로로 프로그램 실행은 거부. 그 다음 `ConstrainedLanguage` 실행 공간에서 시간 한도(60초)·출력 한도(6000자)로 돌린다. 점검 28개(나쁜 명령 23개 포함) 모두 기대대로였고 흔적이 남지 않았다.
- 에이전트에게 주는 것: 사용자의 한 문장(증상)과 "오늘 몇 시쯤 있었던 일"뿐이다. 채점은 제품과 같은 `eval\grade.py`.
- 한계: 사고 **몇 분 뒤**에 본다(실제로는 몇 시간·며칠 뒤일 수 있다 — 에이전트에게 유리한 조건). 8건짜리 예비 실행이라 "어떤 종류의 차이가 나는지"만 말할 수 있다.

### 12/3 낮에 고친 것 — 게스트 작업의 우선순위(결함) · 드라이버 · 웨일 · 두 번째 웹 계획

**① 결함: 실험실이 게스트에서 켠 것은 전부 "보통 미만" 우선순위로 돌았다 (11월 첫 사례부터 12/3 아침까지).**
`VmLib.ps1` 의 `Invoke-GuestDesktop` 은 게스트의 바탕 화면에서 무언가를 켜려고 예약 작업을 만든다. 예약 작업의 우선순위를 정하지 않으면 기본값이 7 이고,
Windows 는 7 을 프로세스 우선순위 등급 "보통 미만"(BELOW_NORMAL)으로 옮긴다. 그 작업이 켠 것(수집기 · 넣은 문제 · `-Open` 으로 연 프로그램 · 드라이버)은 그 등급을 물려받는다.
스스로 등급을 다시 정하는 프로그램(브라우저의 탭 프로세스 = "보통")만 예외였다.

- 찾은 경위: `web-edge-tab-cpu` 가 세 번 연속 기록을 남기지 못했다. 게스트 안을 들여다보니 수집기(보통 미만)가 Edge 의 탭 워커(보통)에 밀려 거의 돌지 못했다.
- 고친 것: `Invoke-GuestDesktop` 의 넷째 인자 `$taskPriority`(기본 4 = "보통"). 예전 조건을 되풀이하려면 7 을 넘긴다.
- **이미 만든 사례에 대하여**: 11/12~12/3 아침의 사례는 수집기와 넣은 문제가 **같은** 등급(보통 미만)에서 돈 것이다. 둘 사이의 상대 관계는 같지만,
  "보통" 등급의 다른 프로그램이 CPU 를 다 쓰는 사례(CPU 를 다투는 시나리오)에서는 수집기 측정 간격과 넣은 문제의 세기가 실제 PC 와 다를 수 있다.
  다시 만들지는 정태웅이 정한다(`docs/handoff.md` 7절). 12/3 낮의 `web-2` 에 예전 시나리오 다섯 개를 새 조건으로 넣어 견줘 볼 수 있게 했다.
- 수집기 쪽: 콘솔판이 스스로 "보통 초과"로 올린다(`--normal-priority` 로 끈다. `collector/NOTES.md` 12/3 낮).

**② 드라이버 `drivers\web-browser.ps1`**
- 비정상 종료는 **예외 등급의 종료 코드(0x80000000 이상)**만 센다. 그 아래의 0 이 아닌 코드(1, 2 …)는 `ENDED_MINOR … (not counted)` 로 적기만 한다 —
  브라우저의 도우미 프로세스는 평소에도 1 로 끝난다(웨일 첫 시도에서 이것을 "문제 발생"으로 잘못 셌다).
- Firefox: 실행 전에 설치 폴더의 `distribution\policies.json` 에 `SkipTermsOfUse` · `DontCheckDefaultBrowser` 를 적는다. "Firefox 에 오신 것을 환영합니다" 창이 주소창 입력을
  가로채 `web-1` 의 Firefox 크래시 두 건이 만들어지지 않았다. 게스트 안의 파일이고 저장 지점으로 되돌리면 사라진다.

- 시나리오의 `stop_also`(프로세스 이름 목록): 드라이버를 끝낼 때 그 이름의 프로세스도 함께 끝낸다(`guest-case.ps1` 의 `Stop-RecipeExtras`). 드라이버의 프로세스 트리만 끝내면
  브라우저가 남는다 — 브라우저는 새 탭을 **이미 떠 있던 브라우저 프로세스**에 넘기므로 드라이버의 자식이 아니다. `web-2` 첫 작업(Edge 의 모든 코어를 쓰는 탭)에서 기록은 써졌는데
  남은 탭이 게스트 스크립트를 굶겨 결과를 가져오지 못했다. `stop_at_end` 가 있는 웹 시나리오 7개에 넣었다. 실험실의 뒷정리일 뿐이고 수집기 · 제품과는 무관하다.

**③ 네이버 웨일** — 시나리오 `web-whale-tab-oom` · `web-whale-tab-crash`. 웨일은 어느 체크포인트에도 없다. 켜 둔 복제본에 넣고 `-From` 없이 돌린다:

```powershell
powershell -ExecutionPolicy Bypass -File lab\vm\clone.ps1 -Restore try1 -Label clean -Boot               # 깨끗한 복제본을 켠다
powershell -ExecutionPolicy Bypass -File lab\vm\guest.ps1 -Name try1 -RunFile <아래 한 줄이 든 .ps1> -Desktop   # 게스트의 바탕 화면 세션에서 설치
#   winget install --id NAVER.Whale -e --source winget --silent --accept-package-agreements --accept-source-agreements
powershell -ExecutionPolicy Bypass -File lab\vm\case.ps1 -Name try1 -Scenario web-whale-tab-oom          # -From 이 없으면 켜진 복제본을 그대로 쓰고, 끝나도 끄지 않는다
powershell -ExecutionPolicy Bypass -File lab\vm\clone.ps1 -Stop try1 -TurnOff
powershell -ExecutionPolicy Bypass -File lab\vm\clone.ps1 -Restore try1 -Label clean                     # 웨일이 없는 상태로 되돌린다
```

12/3 에 쓴 설치 스크립트는 일회용이라 저장소에 넣지 않았다(위 한 줄과 설치 위치 확인뿐이다). 설치된 판은 5.41.429.8 이었다 — 받을 때마다 최신판이 온다.

**④ 사후 에이전트 — 프로그램 이름을 알려 주는 조건 P1t** (`agent-session.ps1 -TellTarget`, `eval\agent_posthoc.py --tell-target`): 사용자의 한 문장에 "어느 프로그램이었는지"를 더한다.
`plans\agent-2.json` 은 사고 6건에 모델 둘 × 조건 둘(P1 · P1t)을 돌린다. 결과는 `docs/evaluation-design-v3.md` 12/3 항목.

**④-2 사후 조사를 실제 Claude Code 로 — `agent-session.ps1 -Runner claude-code`** (12/6): API 로 만든 에이전트 대신 이 PC 의 `claude.exe` 를 게스트에 복사해 머리 없이 돌린다
(`lab\vm\cc-run.ps1` — 지시문은 파일로 넘기고 표준 입력으로 읽힌다, 결과는 `stream.jsonl`; API 키는 원격 세션의 인자로만 가고 게스트의 파일에 쓰지 않는다; Git 이 없는 게스트에서도 PowerShell 도구로 돈다).
`eval\cc_posthoc.py` 가 사람의 문장 + 시각(조건 CC), `-TellTarget both` 면 프로그램 이름을 더해 한 번 더(CCt) 묻고 같은 코드로 채점한다. 비용은 Claude Code 가 스스로 보고한 값을 장부에 적는다.
`plans\agent-3.json` 은 가상 PC 4종 × 사고 3건이다. 같은 사고에 증상만 들은 AI · 엔진 · 제품을 붙이는 것은 `eval\three_way.py`. 12건에 1시간 34분 · 1.77달러가 들었다 — 결과는 `docs/evaluation-design-v3.md` 12/6 밤.
게스트는 저장 지점에서 켜진 지 몇 분 뒤에 사고를 겪는다 — 조사하는 쪽이 "방금 부팅했다"를 보게 된다는 점을 결과를 읽을 때 적는다.

**④-3 반복 · 느린 중에 묻기 · 켜 둔 PC · 디스크 측정** (12/6 낮 — 결과는 `docs/evaluation-design-v3.md` 12/6 낮):
- **반복**: `plans\agent-4.json` · `plans\agent-5.json` 은 `agent-3.json` 의 12건을 다시 만든다. 작업 id 만 다르다 — 끝난 작업은 `cases\_done\<id>.txt` 로 건너뛰므로 반복에는 새 id 가 필요하다.
  `-Runner claude-code -TellTarget both -Models claude-sonnet-5-5,claude-haiku-5-5` 로 돌렸다(12건에 약 2시간 · 약 2달러).
- **느린 중에 묻기 — 작업의 `"live": true`**(조건 CCl, `eval\cc_posthoc.py --live`): 사고를 평소처럼 만들어 기록을 옮긴 뒤, `lab\vm\live-fault.ps1` 이 같은 가명 프로그램을 같은 종류의 부하로 다시 켜서 20분 동안 돌게 두고,
  60초 뒤에 "지금도 그런 상태입니다"라고 묻는다. 계속 걸어 둘 수 있는 부하만 된다(`cpu` · `disk` · `leak` — 누수는 한 번에 채운다). 프로그램은 `case.ps1` 과 같은 방법(게스트 바탕 화면의 예약 작업, 인자 없이, 할 일은 옆의 `task.cfg`)으로 켜고,
  켠 직후 `task.cfg` 와 `C:\lab` 을 지운다 — 게스트에 남는 것은 평범한 이름으로 도는 프로그램뿐이다. 조사 앞뒤로 그 프로그램이 살아 있는지 확인해 `config.json` 의 `live` 에 적고, 살아 있지 않으면 묻지 않는다.
  둘째 모델은 같은 프로그램이 도는 채로 이어서 묻는다. `plans\agent-7.json`(메모리 · CPU · 디스크 점유 2건씩) — 12번 모두 조사 앞뒤로 살아 있었다.
- **켜 둔 PC — 작업의 `"idle_min": N`**: 복제본을 켠 뒤 사고를 만들기 전에 N분 그대로 둔다(조사하는 쪽이 "방금 부팅했다"를 보지 않게). `plans\agent-6.json`(느려짐 5건, 15~30분).
- **`lab\vm\disk-contention-check.ps1`**: 디스크를 계속 읽고 쓰는 프로그램(`FaultLab disk`)이 도는 동안 다른 프로그램의 쓰기가 느려지는지 잰다 — 256MB 를 디스크까지 쓰기 · 4KB 를 쓰고 flush 하기 300번을, 한가할 때 3번 · 도는 동안 3번 · 끝난 뒤 3번.
  잴 때마다 디스크 바쁨(수집기와 같은 카운터)을 먼저 읽는다. 다른 가상 PC 가 켜져 있으면 거부한다. 끝나면 저장 지점으로 되돌리고 끈다. 결과: `<root>\spikes\disk-contention-<시각>.json`. 12/6 14:36 의 값은 `engine/docs/rules_rationale.md` D2.
세 계획을 한 표로 모으려면 `eval/three_way.py --plan a.json,b.json,c.json` 이고, 그 표에서 발표용 문장(건수 · 요금 · 시간 · 사고별 격자)을 뽑는 것은 `eval/three_way_md.py` 다(읽기만 — 요금 없음).
**꾸러미는 스스로 다시 만들어지지 않는다**: `agent-session.ps1` · `case.ps1` 은 `<vm root>\payload\case-payload.zip` 을 있는 그대로 게스트에 넣는다. 12/6 의 42건은 12/4 11:14 에 만든 꾸러미(= 12/4 의 수집기)로 기록됐다. 수집기나 시험 프로그램을 고친 뒤에는 `lab\vm\payload.ps1` 을 먼저 돌린다 — 단, 한 실험의 반복 중간에 바꾸면 반복끼리 수집기가 달라진다.

**⑤ 두 번째 웹 계획 `plans\web-2.json`** (14개 작업, office1 한 대): `web-1` 에서 만들어지지 않은 4건, 새 기록 항목(`top_memory_by_name` · `host.logical_cpus`)이 실제로 써지는지 볼 3건,
우선순위를 바꾼 뒤에도 예전 시나리오가 그대로 되는지 볼 5건, 그리고 Chrome 2건. **한 대만** 돌린다.

```powershell
powershell -ExecutionPolicy Bypass -File lab\vm\payload.ps1 -Force                                       # 수집기를 고쳤으면 먼저 (Windows 10 루트는 -Root F:\pca-vm10 로 따로)
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\web-2.json -Hours 2.5 -OnlyPlanVms
```

**⑥ 옛 기록에 CPU 수 채우기**: `eval\replay.py` 가 기록에 `host.logical_cpus` 가 없으면 사례의 `scenario.json`(`cpus`)에서 채우고 `logical_cpus_from: "scenario.json"` 으로 표시한다.

**⑦ 세 번째(짧은) 웹 계획 `plans\web-3.json`** (12/3 오후, 4개 작업, office1 한 대): 수집기가 새로 적는 `modules[].signer`(파일에 박힌 서명의 서명자 이름)가 실제 기록에 나오는지 —
Edge 의 `ffmpeg.dll`, Firefox 폴더의 제조사 정보 없는 DLL, Chrome — 와, `stop_also` 를 넣은 뒤의 `web-edge-tab-cpu` 재실행. 수집기를 고쳤으므로 **페이로드를 먼저 다시 만든다**
(`payload.ps1 -Force`). `case.ps1` 은 있는 페이로드를 그대로 쓴다 — 소스를 고쳐도 스스로 다시 만들지 않는다(세션 도중에 소스를 고쳐도 그 세션의 기록은 바뀌지 않는다).
결과(13:50~14:10, 4건 모두 만들어짐): 서명자 이름이 기록에 남았다(Chrome "Google LLC", Edge "Microsoft Corporation" — `ffmpeg.dll` 포함, Firefox 의 제조사 없는 DLL 3개는 "Microsoft Corporation").
**`web-edge-tab-cpu` 가 여섯 번째 시도에 처음으로 끝까지 갔다**(6.8분): `stop_also` 로 탭을 연 브라우저까지 닫았고, 수집기는 "보통 초과"였다. 그 전의 실패는 `collector/NOTES.md` 12/3 낮의 실험 표.

**⑧ 네 번째(짧은) 웹 계획 `plans\web-4.json`** (12/3 오후, 2개 작업, office1 한 대): 새 시나리오 `web-chrome-tab-hang-late` · `web-firefox-tab-hang-late` — 탭을 연 지 150초 뒤에 스크립트가 멈추고
(`web-browser.ps1 -StartSec 150`), 표시는 그로부터 약 70초 뒤(`mark.after_sec` 228). 앞의 `…-tab-hang` 은 탭을 연 지 12초 만에 멈춰서 그 프로세스가 CPU 목록에 새로 나타나는 모양이었다.
실제 탭은 보통 한동안 열려 있다가 멈춘다. 수집기가 새로 적는 `top_cpu[].cpu_prev` 와 엔진 규칙 E3 의 보강을 게스트 기록으로 확인하려는 것이다(페이로드 14:12).
결과(14:15~14:30, 2건 모두 만들어짐): **만들려던 모양이 아니었다.** 가만히 열려 있는 탭은 CPU 를 쓰지 않아 수집기의 CPU 목록에 없고, 멈춘 뒤의 측정만 잡혔다(37.4 · 49.7 · 49.3%).
"오래 열어 둠"이 아니라 "멈추기 전에 조금씩 일함"이 있어야 평균이 묽어진다 → ⑨.

**⑨ 다섯 번째(짧은) 웹 계획 `plans\web-5.json`** (12/3 오후, 2개 작업, office1 한 대): 새 시나리오 `web-chrome-tab-hang-warm` · `web-firefox-tab-hang-warm` — ⑧과 같되 페이지가 멈추기 전까지
100 ms 마다 8 ms 씩 일한다(`web-browser.ps1 -WarmMs 8` → `hang.html?warm=8`). 페이지를 고쳤으므로 **웹 페이지 꾸러미를 먼저 다시 만든다**(`packages.ps1 -Only web-pages -Force`).
결과(14:31~14:47, 2건 모두 만들어짐): 탭 프로세스가 멈추기 전부터 CPU 목록에 3~4% 로 잡혔고(2.8 · 4.5 · 3.8 · 4.0 · 3.7 · 36.5 · 49.4 · 49.4%), 잡힌 동안 평균은 19%(코어 하나의 39%),
마지막 두 측정은 코어 하나였다. 엔진은 "마지막 두 번의 측정"으로 근거를 켰다(`engine/docs/rules_rationale.md` 13절 ⑪의 확인 줄).

**⑩ 스파이크 — 브라우저의 크래시 보고서 폴더** (12/3 오후, 기록으로 쓰지 않는다): 탭이 죽은 뒤 브라우저가 자기 폴더에 새 파일을 남기는지를 본 것. office1 을 `bundle-office` 로 되돌려 켠 채로
`web-chrome-tab-crash` · `web-edge-tab-oom` · `web-firefox-tab-crash` 를 이어서 돌리고, 시작 전과 각 사례 뒤에 게스트의 폴더 목록(이름 · 크기 · 시각만, 내용은 열지 않음)을 읽었다.
**사례 사이에 되돌리지 않았으므로 표준 조건이 아니다** — 이때 만들어진 사례 폴더는 개발용 묶음에서 빼서 `F:\pca-vm\spikes\crash-folders-20261203\` 로 옮겼다. 결과는 `collector/NOTES.md` 12/3 오후.

**⑪ 스파이크 2 — 크래시 보고서 폴더의 빈칸** (12/3 밤 22:53~23:30, 기록으로 쓰지 않는다): ⑩에서 모르던 것 — 창 전체 · 그래픽 프로세스 크래시, "보고서 보내기" 설정, 웨일.
스크립트와 출력은 `F:\pca-vm\spikes\crash-folders-2-20261203\` 에 있다(저장소에 넣지 않았다 — 한 번 쓰는 것). 네 단계, **한 번에 한 대**:

| 단계 | 무엇 | 게스트에서 바꾼 것 |
|---|---|---|
| `phase1.ps1` | office1(`bundle-office`)에서 `web-chrome-browser-crash` · `web-chrome-gpu-crash` · `web-edge-browser-crash`(새 시나리오) · `web-firefox-browser-crash` 를 이어서, 사이사이 `probe.ps1`(폴더 목록 + 설정 값 읽기) | 없음 |
| `phase2.ps1` | 같은 켜진 복제본에서 정책으로 "보내기"를 켜고 `web-chrome-tab-crash` · `web-edge-tab-crash` | **네트워크 어댑터 끔**(먼저) → 정책 값 셋 |
| `phase3.ps1` | office1 을 되돌려 켜고 Chrome 의 `usagestats` = 1 로 `web-chrome-tab-crash` | **네트워크 어댑터 끔**(먼저) → 레지스트리 값 둘 |
| `whale.ps1` | try1(`clean`)에 웨일을 넣고(③) `web-whale-tab-crash`, 끝나면 `clean` 으로 되돌림 | 웨일 설치 |

- "보내기"를 켜는 단계는 **반드시 네트워크를 먼저 끈다**(`consent-on*.ps1` 은 어댑터가 하나라도 켜져 있으면 값을 쓰지 않고 끝난다). 켠 채로 크래시를 내면 실험실의 덤프가 제조사로 전송된다.
  PowerShell Direct 는 네트워크 없이 동작하므로 `case.ps1` 은 그대로 돈다. 바꾼 값은 복제본을 저장 지점으로 되돌리면 사라진다 — 이 단계 뒤에는 그 복제본을 되돌리지 않고 켜지 않는다.
- 이때 만들어진 사례 폴더 8개는 표준 조건이 아니라 `F:\pca-vm\cases` 에서 빼서 같은 스파이크 폴더로 옮겼다. `web-edge-browser-crash` 의 표준 기록은 ⑬의 세션이 만든다.
- 결과: `collector/NOTES.md` 12/3 밤. 한 줄로 — Chrome · Edge · Firefox 는 창 전체 · 그래픽 프로세스 크래시에도, 보내기를 꺼 두어도 파일을 남긴다. **웨일은 남기지 않았다.**

**⑫ 드라이버의 `-Extension <폴더>` 와 실험용 확장 프로그램** (12/3 밤): `lab\vm\web-pages\ext\`(`manifest.json` · `bg.js` · `cs.js`) — 이름 "Page Helper", 배경 워커가 켜진 지 20초 뒤부터 코어 하나를 쓴다
(900 ms 일하고 한 번씩 손을 놓는다 — 브라우저의 생존 확인에 답하지 않는 워커는 브라우저가 끝낸다). 페이지에서 아무것도 읽지 않고 네트워크를 쓰지 않는다.
웹 페이지 꾸러미에 함께 들어가 게스트의 `C:\Work\tools\pagehelper` 에 놓인다(꾸러미를 다시 만든다: `packages.ps1 -Only web-pages -Force`).
드라이버는 `-Extension` 을 받으면 브라우저를 `--load-extension=<폴더>` 로 켜고, 25초 안에 `--extension-process` 가 붙은 프로세스가 생기지 않으면 종료 코드 5 로 끝난다(사례는 "쓸 수 없음"이 된다).

| 브라우저 | 명령줄로 확장을 올릴 수 있나 (스파이크 12/3 23:09, office1) |
|---|---|
| Edge 158.0.4370.45 | **된다** — 확장 프로세스 1개, 10초 동안 코어 하나의 69% |
| Chrome 158.0.8127.107 | **안 된다** — 스위치를 무시한다(확장 프로세스 0개). `--disable-features=DisableLoadExtensionCommandLineSwitch` 를 붙여도 같다 |
| Firefox | 그런 스위치가 없다(서명 안 된 확장은 `about:debugging` 화면으로만) — 하지 않았다 |

- 시나리오 `web-edge-ext-cpu`(사용자는 "느리다"만 표시) · `web-edge-ext-cpu-named`("느리다 + msedge"). **실험실이 남기는 흔적 하나**: 기록에 든 브라우저의 명령줄에 `--load-extension=…` 이 있다.
  상점에서 설치한 확장은 그렇게 보이지 않는다 — 그 스위치에 기댄 답은 세지 않는다(시나리오의 `note`). 제품의 AI 입력에는 명령줄이 들어가지 않는다.
- `--extension-process` 는 확장 프로세스에 브라우저가 스스로 붙이는 스위치지만 **사용자가 깐 확장만의 표지가 아니다**: 확장을 하나도 넣지 않은 Chrome 기록의 `events.json` 에도 5번 나온다(브라우저에 든 기본 구성요소).
- 스파이크 스크립트와 출력: `F:\pca-vm\spikes\ext-load-20261203\`.

**⑬ 여섯 번째 웹 계획 `plans\web-6.json`** (12/3 23:29~12/4 00:30, 10개 작업, **한 번에 한 대**, 페이로드 14:12): 세 가지를 한 계획에 넣었다.

| 무엇을 보려고 | 작업 | 결과 |
|---|---|---|
| 엔진의 "바쁜 멈춤" 규칙이 코어 수가 달라도 켜지는가(그때까지 본 것은 2 CPU 뿐) | 새 시나리오 `web-edge-tab-hang` · `web-edge-tab-hang-warm` 을 office1(2 CPU) · dev1(4) · video1(8)에서 한 번씩 — Edge 는 모든 묶음에 있다 | 6건 모두 만들어짐, 6건 모두 규칙이 켜지고 `msedge.exe` 1순위(`engine/docs/rules_rationale.md` 13절 "웹 6차") |
| 확장 프로그램이 원인인 사례(⑫) | office1 에서 `web-edge-ext-cpu` · `web-edge-ext-cpu-named` | 2건 모두 만들어짐. 확장 프로세스가 CPU 목록 1위(코어 하나의 0.92~0.97배). **엔진은 둘 다 틀렸다** — 13절 "확장 프로그램" 줄 |
| ⑪에서 뺀 `web-edge-browser-crash` 의 표준 기록, 모듈이 많은 기록(서명자 읽기의 덤프 시간) | office1 에서 `web-edge-browser-crash`, `hang`(`"repeat": true` — 이미 한 번 만든 사례를 다시) | Edge 창 크래시: `msedge.exe` 82% 1순위. `hang`: 모듈 목록이 30개가 아니라 **6개**였다 → ⑭ |

- video1 의 두 기록에는 `kernel-live` 덤프가 1~2개 더 있다(GPU 복제본에서 늘 보던 LiveKernelEvent — 사례의 덤프는 `manual` 쪽이다).
- 세션 기록: `F:\pca-vm\sessions\20261203-232956\`, 출력 `F:\pca-vm\web-6.session.out.txt`. 10개 작업 모두 `ok`.

**⑭ 멈춤 기록의 모듈 목록 6개 — 수집기를 고치고 페이로드를 다시 만들었다** (12/4 00:33~01:01): ⑬의 `hang` 기록(`office1-hang/20261204-002635`)에서 대상 프로그램의 모듈이 30개 중 6개만 적혀 있었다.
실험실의 잘못이 아니라 수집기의 것이다 — PID 를 모르는 기록(멈춤 · 단축키 표시)은 10초 틱의 스냅샷만 보았고, 틱이 프로그램 시작 1초 안에 걸리면 DLL 이 덜 올라온 목록이 적힌다(11월부터의 멈춤 기록 11건 중 4건).
원인 · 고친 내용 · 확인은 `collector/NOTES.md` "12/4 새벽" 절. 실험실 쪽에서 달라진 것만 적는다.

| 무엇 | 내용 |
|---|---|
| 페이로드 | `payload.ps1 -Force` 로 **12/4 00:44:15** 에 다시 만들었다("commit bf152fd, collector sources modified" — 커밋되지 않은 수집기 소스로 만든 것이다). 그 전 것(12/3 14:12)은 `F:\pca-vm\payload\case-payload-20261203-1412.zip` · `payload-20261203-1412.json` 으로 남겼다. **00:44 뒤에 만든 사례는 새 수집기의 기록이다** — 수집기 수정을 되돌리면 이 zip 도 되돌린다 |
| 고치기 전 페이로드로 하나 더 | `office1-crash-dotnet/20261204-003405`(00:34, 페이로드 14:12): 모듈 25개 · 서명자 23개, 표시 뒤 덤프 0.30초 — 서명자 읽기의 덤프 시간을 잰 기록(`collector/NOTES.md` 12/3 밤 절의 표) |
| 고친 페이로드로 확인 3건(한 번에 한 대, 로그 `F:\pca-vm\night-lastmods.out.txt`) | `office1-hang/20261204-004738` · `office1-hang/20261204-005720`: 둘 다 30개 — 다만 스냅샷만으로 30개였다(틱이 늦게 걸렸다. 6개가 되는 타이밍은 다시 나오지 않았다). `dev1-real-blender-bgscene/20261204-005154`: 스냅샷 40개 + ETW 20개 = **60개**(`crashProcessLastModules.source` = `snapshot+etw-imageload`) |
| 같은 시나리오를 또 돌리려면 | 계획 파일이면 작업에 `"repeat": true`(⑬), 손으로는 `case.ps1 -Name office1 -From bundle-office -Scenario hang` 을 그대로 다시 실행한다(사례 폴더는 실행 시각으로 따로 생긴다) |

- 멈춤 사례의 모듈 수는 **틱이 언제 걸리느냐**에 달려 있어 같은 시나리오라도 실행마다 다르다(고치기 전: 6개 또는 30개). 사례를 비교할 때 모듈 수가 다르면 먼저 `snapshot.json` 의 `crashProcessLastModules`(`snapshotAt` · `source`)를 본다.
- 이 네 건은 개발용이다(`F:\pca-vm\cases`). 같은 시나리오의 기록이 여럿이 되었으므로(`office1-hang` 은 4건: 11/12 하나와 12/4 셋) 사례 수를 셀 때 "시나리오 수"와 "기록 수"를 섞지 않는다.

**⑮ 다른 프로그램을 기다리다 멈추는 사례 — 상대(partner) 역할 · 시험 프로그램의 `hang-wait` / `hold` · 계획 `plans\wait-1.json`** (12/4 02:56~04:21, 15개 작업, **한 번에 한 대**, 페이로드 02:52)

그때까지의 멈춤 사례는 전부 "혼자 멈춘 프로그램"이었다(`hang` — 창 스레드가 `Sleep`). 실제 PC 의 멈춤은 다른 프로그램을 기다리다 서는 경우가 많고, 그때 원인은 멈춘 쪽이 아니라 **기다리게 한 쪽**이다.
그 사례를 만들 수 있게 시험 프로그램(`collector/experiments/FaultLab`)에 모드 둘을 더했다.

| 모드 | 하는 일 |
|---|---|
| `hang-wait <message\|mutex\|process> [멈춤 초] [보고까지 초] [상대\|-] [풀린 뒤 초]` | 창 스레드가 **다른 프로그램**을 기다리며 멈춘다: `message` = 상대의 창에 보낸 메시지의 답, `mutex` = 상대가 쥔 이름 있는 잠금, `process` = 상대 프로세스의 종료. "보고까지"가 0 보다 크면 그만큼 뒤에 스스로 응답 없음을 보고한다(`WerReportHang` — 사람이 창을 닫을 때 Windows 가 남기는 기록을 사람 없이 만든다). "풀린 뒤"는 멈춤이 끝난 뒤 떠 있는 시간(한 바퀴 시나리오 ⑯에서 조치 뒤의 회복을 보려고) |
| `hold <idle\|mutex\|window> [초]` | 상대 역할. 자기는 멀쩡히 떠 있다: `window` = 창을 하나 열어 두고 받은 메시지에 답하지 않는다, `mutex` = 이름 있는 잠금을 쥔 채로 있다, `idle` = 그냥 떠 있다(종료를 기다리게 할 대상) |

- 시나리오에 `partner: { "run": "hold window 7200" }` 를 적으면 **미끼(decoy) 프로그램 가운데 하나가 상대 역할**을 맡는다. 미끼는 원래 `idle 7200` 으로 떠 있기만 하던 가명 프로그램이다(가명 이름 · 제조사 · 설치 경로를 가진 FaultLab 사본).
  멈추는 쪽도 가명이므로 기록에는 "`InvoiceExport` 가 `UpdateNotifier` 를 기다렸다"로 남고 `FaultLab` 이라는 이름은 나오지 않는다. 그래서 이 시나리오들은 `alias: auto` + `decoys: 2` 이상으로 돌린다.
- 정답(`truth`): `cause_category: blocked_by_other`, `culprit` = 상대, `victim` = 멈춘 프로그램. 채점 도구(`eval/engine_rank.py` · `review_cases.py`)는 `victim` 이 있으면 가명 프로그램(멈춘 쪽)을 정답으로 세지 않는다.
- 시나리오 넷: `hang-wait-message` · `hang-wait-mutex` · `hang-wait-process`(셋 다 120초 멈춤 + 30초 뒤 응답 없음 보고 → 수집기가 스스로 표시, 덤프 종류 `hang-1001`), `hang-wait-message-mark`(보고 없이 100초 멈춤, 40초째에 사용자가 "멈췄다"만 표시 — 프로그램을 적지 않는다).

계획 `wait-1` 에는 같은 날의 수집기 새 칸 둘을 처음 실제 기록에서 보는 작업을 같이 넣었다(`collector/NOTES.md` "12/4 02시~아침" 1 · 2번).

| 무엇을 보려고 | 작업 | 결과 |
|---|---|---|
| 응답 없는 창의 대기 사슬(`hang_waits`)이 상대를 적는가 | office1 에서 위 네 시나리오, dev1 에서 `hang-wait-message`, video1 에서 `hang-wait-process` | office1 · dev1 의 5건: 사슬의 끝이 전부 상대(이름 · pid)였고 엔진 1순위 = 상대 47.1 · 47.1 · 50.9 · 53.6 · 47.1%(`engine/docs/rules_rationale.md` 14절 ⑭). **video1 은 실패**(`ok=False`) — 멈춤 보고가 `kernel-live` 덤프에 합쳐졌다 → ⑰ |
| 프로세스의 종류 칸(`role`)과 코어 수가 달라도 규칙 E4 가 켜지는가 | `web-edge-ext-cpu`(지목 없음)를 office1(2 CPU) · dev1(4) · video1(8)에서, `-named` 를 dev1 · video1 에서 | 5건 모두 CPU 1위 줄에 `role: renderer+extension`, 그 줄의 마지막 측정은 PC 전체의 42.5%(2 CPU) · 24.3%(4) · 12.3%(8) — 어느 쪽이나 코어 하나다. 엔진: office1 41.0% · dev1 34.7% 1순위, `-named` 55.6 · 62.9% 1순위. **video1 의 지목 없는 1건은 2순위**(29.8%, 백신 31.5%) → 규칙 F1(14절 ⑱) |
| 다른 브라우저 · 다른 사례의 `role` | office1 에서 `web-edge-tab-cpu` · `web-chrome-tab-hang` · `web-firefox-tab-hang` · `hang` 을 다시(`"repeat": true`) | Edge · Chrome 의 탭 = `renderer`, Firefox 의 탭 = `contentproc/tab`(그래픽은 `contentproc/gpu`). 엔진 1순위 43.3 · 62.4 · 54.0%("…의 탭(페이지)"). `hang`: 멈춘 프로그램 자신 51.7% |

- 세션 기록: `F:\pca-vm\sessions\20261204-025646\`, 출력 `F:\pca-vm\wait-1.session.out.txt` — 14개 완료 · 1개 실패.
- 페이로드: `payload.ps1 -Force` 로 02:52 에 다시 만들었다(수집기에 `hung-windows` 소스와 종류 칸). 그 전 것(00:44)은 `F:\pca-vm\payload\case-payload-20261204-0044.zip` · `payload-20261204-0044.json`.
- video1 의 `web-edge-ext-cpu` 두 기록에도 `kernel-live` 덤프가 하나씩 더 있다(⑰의 같은 일 — 사례의 덤프는 `manual` 쪽이다).

**⑯ 게스트 안에서 한 바퀴 — 시나리오의 `loop` · `collector_args`, 페이로드의 `engine\` · `exec\`, 단축키 없는 탭 크래시, 계획 `plans\wait-2.json`** (12/4 05:04~06:06, 12개 작업, **한 번에 한 대**, 페이로드 05:01)

⑮까지의 사례는 "기록을 만들고 끝"이었다 — 엔진은 나중에 호스트에서 돌렸다. 12/4 에 실행기(`executor/CeExec`, `ce-exec`)가 생기면서 **표시 → 덤프 → 엔진 진단 → (추가 관찰) → 조치 → 확인**을 게스트 안에서 사람 없이 끝까지 돌릴 수 있게 됐다.
실행기는 PC 를 바꾸는 프로그램이라 **게스트 안에서만** 돌린다(호스트에서 실행한 적 없다 — `executor/README.md`).

| 시나리오에 적는 것 | 하는 일 |
|---|---|
| `"loop": { "level": N, "expect": "…", "expect_observe": "…", "driver": "exec" }` | 표시의 덤프가 생긴 뒤 게스트 스크립트(`guest-case.ps1`)가 그 덤프의 `engine-snapshot.json` 을 `C:\lab\engine\crash_engine.exe` 에 넘기고, 진단이 관찰을 청하면 `ce-exec observe`, 다시 진단, 마지막 진단의 첫 단계를 `ce-exec run --level N` 으로 실행한다. `expect` = 실행기의 결과(`recovered` · `level_too_low` · `nothing_to_fix` · `weak_evidence`), `expect_observe` = 관찰의 결과(`observed` · `nothing_seen`). 맞지 않으면 사례가 `ok=False`. `driver: "exec"` 이면 그 순서 전체를 `ce-exec loop` 한 명령이 한다(⑰) |
| `"collector_args": "--no-hung-windows"` | 그 사례의 수집기를 이 인자로 켠다. 창 감시를 끈 수집기 = 12/4 전의 모든 기록과 참여자판의 상태 — "기록에 대기 사슬이 없을 때"를 만든다 |
| `hang-wait` 의 다섯째 인자(풀린 뒤 초) | 멈춤이 풀린 뒤에도 창을 띄워 둔다 — 실행기가 "다시 응답하는가"를 밖에서 볼 수 있게 |

- 사례 폴더에 `loop\` 가 생긴다: `diagnosis.json`(첫 진단) · `observe.json` · `snapshot-observed.json`(관찰을 더한 스냅샷 사본) · `diagnosis-2.json` · `result.json` · `restore-point.json` · `actions.log.jsonl`. 요약은 `result.json`(사례의 것)의 `loop` 에 들어간다.
- 페이로드에 둘이 더 들어간다(108 → 135 MB): `engine\crash_engine.exe`(정적 링크 — 게스트에는 VC++ 런타임이 없다. `engine\build-static` 에서 가져오고 **`payload.ps1` 이 다시 빌드하지 않는다** — 엔진을 고쳤으면 먼저 `cmake --build engine\build-static --config Release --target crash_engine`. 소스보다 오래됐으면 경고가 나온다), `exec\`(`ce-exec`, 자체 포함 게시).
- 상대(partner)가 실행기의 조치로 끝난 것은 "미끼가 죽었다"로 세지 않는다(사례 검사에서 제외).

**단축키 없는 탭 크래시**(`web-<브라우저>-tab-crash-auto`): `web-…-tab-crash` 에서 사용자의 표시를 뺀 것. 수집기의 새 소스 `browser-crash-reports`(`collector/NOTES.md` "12/4 02시~아침" 4번)가 스스로 표시해야 덤프가 생긴다 — `expect_dump_kind: crash-browser-report`.

| 무엇을 보려고 | 작업 | 결과 |
|---|---|---|
| 기록에 대기 사슬이 있을 때 한 바퀴 — 조치 수준 1 | office1 `loop-wait-message`(메시지의 답) · `loop-wait-process`(프로세스 종료) | 엔진 1순위 = 기다리던 상대 49.4 · 49.5% → 원복 지점 기록 → 상대를 끝냄 → **2초 뒤 멈췄던 창이 다시 응답**(`recovered`), 상대를 다시 켜지 않음. 표시부터 39초. 전 · 후 그림: `office1-loop-wait-process+alias\20261204-053724\shots\054114.png`("(응답 없음)") · `054216.png` |
| 같은 진단, 조치 수준 0 | office1 `loop-wait-message-lv0` | 엔진 1순위 = 상대 49.5%, 실행기 `level_too_low` — 아무것도 끝내지 않았고 프로그램은 자기 대기가 끝날 때까지 멈춰 있었다 |
| 기록에 대기 사슬이 **없을** 때 — 엔진이 관찰을 청하는가, 그 관찰로 가려지는가 | office1 `loop-observe-wait-message` · `loop-observe-wait-mutex`(이름 있는 잠금), dev1 `loop-observe-wait-message` | office1 둘: 첫 진단은 가리키는 기록 없음(백신 56.9 · 43.4%, 약한 진단) + `follow_up.observe = observe:hung_windows` → 실행기가 13초 읽음(1행) → 둘째 진단 = 상대 53.6 · 49.5% → 끝냄 → 2초 뒤 `recovered`. 표시부터 52초. dev1(4 CPU, 다른 프로그램 묶음)도 같았다: 첫 진단 백신 43.5%(약한 진단, 첫 단계는 "Microsoft Edge 끝내기") → 관찰 1행 → 둘째 진단 = 상대 49.5% → 끝냄 → 2초 뒤 `recovered`, 52초 |
| 탭이 죽으면 수집기가 스스로 표시하는가 | office1 `web-chrome-tab-crash-auto` · `web-firefox-tab-crash-auto` · `web-edge-tab-crash-auto` | 세 브라우저 모두 덤프 `crash-browser-report`, 대상 = 그 브라우저. 보고서 파일이 생긴 뒤 표시까지 0.6 · 2.8 · 1.0초. Edge 는 그 순간 파일 크기가 0 KB 로 읽혔다(쓰는 중) |
| 자동 표시와 사용자의 표시가 둘 다 올 때 | office1 `web-chrome-tab-crash`(다시) | **덤프 둘**: `…055436-crash-browser-report` · `…055443-manual`(7초 차). 둘 다 `app_crash` · `chrome.exe`. 수집기는 사용자의 표시를 자동 표시에 합치지 않는다(합치는 것은 10초 안의 자동 표시끼리). 사례의 검사는 통과(`manual` 덤프가 있다) — 한 사건으로 묶을지는 `docs/handoff.md` 7절 |
| 혼자 멈춘 프로그램에서 창 스레드의 상태(`thread_seen`)가 적히는가 | office1 `hang`(다시) | 덤프 `hang-1001`, `thread_seen [{Wait, ExecutionDelay}]` → 엔진: 멈춘 프로그램 자신 64.3%(약한 진단 아님), 첫 단계 `app_hang_retry`(안내) |
| GPU 게스트에서 멈춤 보고가 `kernel-live` 에 묻히는 일(⑮의 실패)이 그대로인가 — 이 페이로드에는 그 수정이 없다 | video1 `hang-wait-process` | 그대로다 — 덤프 둘: `…060435-kernel-live`(부팅 뒤의 재보고가 만든 것) · `…060544-hang-1001`. 이번에는 멈춤 보고가 69초 뒤에 와서 합쳐지지 않았고 사례는 통과했다(⑮의 실패는 10초 안에 겹친 경우). `hang-1001` 의 대기 사슬: `LabelPrintAgent → process-wait → FontPreviewHost`, `thread_seen [{Wait, UserRequest} ×3]`. 수정이 든 페이로드로는 ⑰ |

- 세션 기록: `F:\pca-vm\sessions\20261204-050442\`, 출력 `F:\pca-vm\wait-2.session.out.txt` — 12개 완료 · 실패 0.
- 페이로드: 05:01 에 다시 만들었다(수집기에 `thread_seen` · `browser-crash-reports`, `engine\` · `exec\`). 그 전 것(02:52)은 `F:\pca-vm\payload\case-payload-20261204-0255.zip` · `payload-20261204-0255.json`.
- 이 페이로드의 실행기에는 05:07 뒤에 쓴 것이 없다: "이미 풀린 창이면 끝내지 않는다"(`nothing_to_fix`) · "약한 진단은 스스로 실행하지 않는다"(`weak_evidence`) · `ce-exec loop`. 위 결과는 그것들 없이 나온 것이고, 그것들의 게스트 확인은 ⑰이다.
- `loop-observe-wait-mutex` 의 첫 진단은 첫 단계가 `stop_process:Google Chrome`(자동)이었다 — 관찰 없이 수준 1 의 실행기에 넘겼다면 원인이 아닌 Chrome 을 끝내려 했을 진단이다. 이 사례에서는 관찰이 먼저라 그 단계가 실행기에 가지 않았지만, 관찰이 아무것도 못 읽으면 갔을 것이다. 그래서 실행기에 약한 진단 차단을 넣었다(`executor/README.md` 8번, 게스트 확인 ⑰의 `loop-weak-no-action`).

**⑰ GPU 게스트의 "예전 덤프 파일 재보고" · 05:07 뒤에 쓴 코드의 게스트 확인 — 계획 `plans\wait-3.json`** (12/4 06:11~06:52, 7개 작업, **한 번에 한 대**, 페이로드 06:11)

⑮의 실패(video1 `hang-wait-process`)를 읽다 찾은 **실험실 쪽 사실**: GPU 를 붙인 게스트 두 대(design1 · video1)의 복제본에는 11/12 에 생긴 라이브 커널 덤프 파일이 하나씩 들어 있고
(`…\LiveKernelReports\WATCHDOG\WATCHDOG-20261112-0347.dmp` · `-0356.dmp`), Windows 가 부팅 몇 분 뒤마다 그것을 **다시 보고**한다(WER 1001 `LiveKernelEvent`, 코드 0x193, 같은 보고서 ID).
수집기는 그 보고를 "방금 시스템이 멈췄다"로 받아 자동 표시했다. 11/12~12/4 의 44회 실행에 55건 — GPU 게스트의 사례 폴더마다 `kernel-live` 덤프가 1~2개 더 있는 까닭이고,
그 표시 뒤 10초 안에 진짜 사건이 오면 한 덤프로 합쳐져 증상이 "시스템 전체 멈춤"으로 바뀌었다(⑮의 실패 1건).

- 고친 것은 수집기다(`collector/NOTES.md` "12/4 02시~아침" 6번): 보고에 붙은 파일의 이름에 든 날짜가 이벤트보다 24시간 넘게 앞서면 자동 표시하지 않는다(버퍼에는 `staleReport: true` 로 남고 엔진은 그 행을 세지 않는다).
- **복제본의 저장 지점은 그대로 두었다.** 그 파일을 지우면 11월의 기록과 조건이 달라지고, 이 재보고는 실제 PC 에서도 있을 수 있는 일의 표본이다. 지울지는 `docs/handoff.md` 7절 20번.
- 이미 만든 GPU 게스트의 기록: 사례의 덤프는 시나리오의 `expect_dump_kind` 쪽이다(평가 도구가 그것을 고른다). 남은 `kernel-live` 덤프는 사례가 아니다. 합쳐진 1건(`video1-hang-wait-process+alias/20261204-041347`)은 `ok=False` 라 개발용 묶음에 들어가지 않는다.

계획 `wait-3` 은 ⑯의 페이로드(05:01)에 없던 코드 — 수집기 5~7번(`waiting_on` · 재보고 가리기 · `foreground`), 엔진 규칙 H3 · F1, 실행기의 `nothing_to_fix` · `weak_evidence` · `ce-exec loop` — 를 게스트에서 본다.

| 무엇을 보려고 | 작업 | 결과 |
|---|---|---|
| 창 감시가 꺼진 수집기(참여자판의 상태)에서, Windows 의 응답 없음 보고서만으로 상대가 나오는가 | office1 `hang-wait-message-report-only`(`--no-hung-windows`) | 덤프 `hang-1001` 의 이벤트에 수집기가 스스로 `waitingOnProcess: MediaIndexer.exe`(정답)를 적었다. `hang_waits` 없음. 엔진 1순위 = 기다리던 상대 45.9%(약한 진단 아님), 첫 단계 `wait_partner_release`. 속성 자리로 읽혔는지 메시지 글로 읽혔는지는 덤프에 남지 않는다 |
| 창이 이미 풀렸으면 실행기가 끝내지 않는가 | office1 `loop-wait-recovered`(22초만 기다리다 스스로 풀림, 표시는 35초째) | 엔진 1순위 = 기다리던 상대 53.6%(약한 진단 아님, 첫 단계 "상대 끝내기" 자동). 실행기 **`nothing_to_fix`** — "멈췄던 프로그램이 지금은 응답합니다 — 끝낼 이유가 없어 실행하지 않았습니다." 아무것도 끝내지 않음. `hang_waits` 의 `state: recovered` · `hung_sec: 22`. 36초 |
| 약한 진단 + 관찰이 아무것도 못 읽을 때 실행기가 끝내지 않는가 | office1 `loop-weak-no-action`(위와 같되 창 감시 끔) | 첫 진단 백신 43.6%(약한 진단), 첫 단계는 "Google Chrome 끝내기"(자동). 관찰 13초 `nothing_seen` → 실행기 **`weak_evidence`**, 아무것도 끝내지 않음. 50초 |
| 한 바퀴를 실행기의 한 명령(`ce-exec loop`)으로 | office1 `loop-exec-observe-wait-message`(`loop.driver: "exec"`) | 첫 진단 백신 56.9%(약한 진단) → 관찰 1행(`hung_when_observation_began: true`) → 둘째 진단 = 상대 53.6% → 끝냄(pid 9164) → 2초 뒤 `recovered`. 명령 16.6초, 표시부터 52초. 사례 폴더 `loop\` 에 `loop.json` · 진단 2개 · 관찰 · 원복 지점 · 조치 로그 11줄 |
| GPU 게스트에서 `kernel-live` 덤프가 더 생기지 않는가, 멈춤 보고가 제 덤프를 갖는가 | video1 `hang-wait-process`, design1 `hang` | 둘 다 **덤프 하나**(`hang-1001`), `kernel-live` 덤프 없음. 재보고 2행씩이 이벤트에 `staleReport: true` 로 남았다. video1: 같은 덤프에 대기 사슬(`LabelPrintAgent → process-wait → PrintQueueHelper`)과 보고서의 `waiting_on: PrintQueueHelper.exe`(정답). design1(혼자 멈춘 프로그램): 창 스레드 `Wait`/`ExecutionDelay` → 엔진 1순위 프로그램 자체 56.3%(약한 진단 아님) |
| 8 CPU 게스트의 확장 프로그램 사례(⑮에서 2순위)가 `foreground` 로 1순위가 되는가 | video1 `web-edge-ext-cpu` | 스냅샷 `foreground.at_mark`: `msedge`, 표시 7초 전에 읽음, 97초 동안 계속 앞. 엔진 1순위 = `app_busy`(msedge 의 확장 프로그램) **44.3%**(약한 진단 아님), 백신 25.3%. 03:28 의 기록(같은 게스트, `foreground` 가 없던 수집기)은 29.8% 로 2순위였다 |

- 세션 기록: `F:\pca-vm\sessions\20261204-061106\`, 출력 `F:\pca-vm\wait-3.session.out.txt` — 7개 끝, 실패 0.
- 페이로드: 06:11 에 다시 만들었다(정적 엔진도 06:07 에 다시 빌드). 그 전 것(05:01)은 `F:\pca-vm\payload\case-payload-20261204-0501.zip` · `payload-20261204-0501.json`.

**⑱ 브라우저 프로세스의 크래시 종료 코드로 자동 표시 — 웨일 · 메모리 부족 탭, 계획 `plans\wait-4.json` · `plans\wait-5.json`** (12/4 07:00~07:42, **한 번에 한 대**, 페이로드 06:59 · 07:23)

⑯의 폴더 감시는 보고서 파일을 남기는 브라우저만 본다. 수집기가 "네 브라우저의 프로세스가 크래시의 종료 코드로 끝났다"도 자동 표시 조건으로 삼게 했다(`collector/NOTES.md` "12/4 02시~아침" 8번 — 개발용 197건의 종료 기록을 다시 읽어 정한 조건).

- 새 시나리오 셋: `web-whale-tab-crash-auto` · `web-whale-tab-oom-auto`(`expect_dump_kind: crash-exit-code`), `web-edge-tab-oom-auto`. 먼저 있던 `web-<브라우저>-tab-crash-auto` 셋은 `expect_dump_kind` 를 `crash-` 로 바꿨다 — 두 표지 가운데 **먼저 온 쪽이 덤프의 종류가 되기 때문이다**(앞글자 비교라 `crash-browser-report` · `crash-exit-code` 둘 다 맞는다). 넣을 때는 "종료 코드가 먼저 온다"고 적었는데 게스트에서 틀린 것으로 나와 시나리오의 설명문도 고쳤다.
- 웨일은 어느 체크포인트에도 없다 — 12/3 낮 ③의 절차대로 try1(`clean`)에 넣고 `-From` 없이 두 사례를 돌린 뒤 `clean` 으로 되돌렸다(스크립트는 일회용: 스크래치패드 `whale-auto.ps1`).

| 무엇을 보려고 | 작업 | 결과 |
|---|---|---|
| 표지 둘(종료 코드 · 보고서 파일)이 한 덤프가 되는가 | office1 `web-chrome-tab-crash-auto` · `web-firefox-tab-crash-auto` | Chrome(`…/20261204-065957`): **덤프 하나** `crash-browser-report` — 보고서 표지 07:03:17.516, 종료 코드 표지(`c0000005`)는 13밀리초 뒤 "같은 사건 — 직전 마킹에 병합"으로 스냅샷 `merged_triggers` 에 적혔다. 엔진 1순위 `chrome.exe`(프로그램 자체의 문제) 84.1%. Firefox(`…/20261204-070842`): **덤프 하나** `crash-exit-code` — 종료 코드(`80000003`)가 먼저, 보고서 표지는 1.0초 뒤 병합. 1순위 `firefox.exe` 82.1%. 둘 다 약한 진단 아님 |
| 메모리 부족으로 죽은 탭을 단축키 없이 | office1 `web-edge-tab-oom-auto` | `…/20261204-070410`: **덤프 하나** `crash-browser-report`, 대상 `msedge.exe`. 메모리 부족으로 죽은 탭도 보고서 파일을 남겼고(처음 쟀다) 파일이 프로세스 종료(`0xE0000008`)보다 5초 먼저 왔다 — 종료 코드 표지는 그 덤프에 병합. 1순위 `msedge.exe` 78.7%(약한 진단 아님) |
| 대조: 브라우저를 평소처럼 쓰고 닫을 때 자동 표시가 없는가 | office1 `web-chrome-open` | `…/20261204-071300`: 자동 표시 0건 — 덤프는 사용자의 표시 하나(`manual`). 그 구간에 끝난 Chrome 프로세스 55개가 전부 종료 코드 0 |
| 보고서 파일을 남기지 않는 웨일 | try1 `web-whale-tab-crash-auto` · `web-whale-tab-oom-auto`(웨일 5.41.429.8) | 탭 크래시(`try1-web-whale-tab-crash-auto/20261204-073521`): `0xC0000005` → 덤프 `crash-exit-code`, 대상 `whale.exe`, 병합된 표지 없음. 엔진 1순위 `whale.exe` 85.0%. 탭 메모리 부족(`try1-web-whale-tab-oom-auto/20261204-073859`): `0xE0000008` → 덤프 하나, 1순위 85.0%. 둘 다 단축키 없음 · 약한 진단 아님. 첫 사례의 폴더에는 `kernel-live` 덤프가 둘 더 있다 — try1 은 GPU 를 나눠 받는 복제본이라 부팅 약 3분 뒤 `LiveKernelEvent 0x193` 이 온다(11/14 부터 아는 성질, ⑰의 재보고와 달리 새 보고다). 사례가 아니다 |
| **게스트 기록에서 찾은 결함** — 같은 사건의 유의성 등급이 표지의 순서로 갈렸다 | 위 Firefox 기록 → 수집기 수정(07:20) → `plans\wait-5.json` 의 office1 `web-firefox-tab-crash-auto` | 07:12 의 덤프는 유의성 **20 · `hidden`** 이었다(종료 코드 `80000003` 이 WER 기록을 위한 "디버그 중단점" 감점에 걸렸다. 보고서 파일이 먼저였으면 30 · `minor`). 고친 수집기로 다시(`…/20261204-072407`): 같은 순서(종료 코드가 0.7초 먼저) · 덤프 하나 · **30 · `minor`**, 1순위 `firefox.exe` 82.1% |
| 수집기가 스스로 적은 `wer_event_type` 이 든 "보고서만 있는 기록" | office1 `hang-wait-message-report-only`(wait-5) | `office1-hang-wait-message-report-only+alias/20261204-072825`: 덤프 `hang-1001`, 이벤트 행에 `wer_event_type: AppHangXProcB1` · `waiting_on: ChartRenderHost.exe`(정답). 엔진 1순위 = 기다리던 상대 49.6%(규칙 H3, 약한 진단 아님). 이 기록으로 Haiku 에게 다시 물었다(`docs/evaluation-design-v3.md` 12/4 02시~아침 ⑨) |

- 세션 기록: `F:\pca-vm\sessions\20261204-065956\`(wait-4 — 4개 끝, **1개 실패**: 다섯째 작업 `hang-wait-message-report-only` 에 `alias` · `decoys` 를 빠뜨려 게스트를 켜기 전에 멈췄다. 계획 파일을 고치고 wait-5 에서 돌렸다) · `F:\pca-vm\sessions\20261204-072406\`(wait-5 — 2개 끝, 실패 0). 출력 `F:\pca-vm\wait-4.session.out.txt` · `wait-5.session.out.txt` · `whale-auto.out.txt`.
- 페이로드: 06:59(수집기 8 · 9번 + 엔진의 안내 문장 수정)와 07:23(유의성 점수 수정)에 다시 만들었다. 그 전 것들은 `F:\pca-vm\payload\case-payload-20261204-0611.zip` · `-0659.zip`(`payload-….json` 이 짝).
- 같은 사건의 두 표지가 10초 넘게 떨어져 오면 둘째는 덤프에 적히지 않고 로그에만 "덤프 생략"으로 남는다(180초 안). 이번에 본 가장 긴 간격은 Edge 의 5초라 그 경우는 게스트에서 보지 못했다.
- 끝난 뒤 가상 머신은 전부 꺼져 있고 try1 은 `clean` 으로 되돌렸다(07:42).

**⑲ 정태웅의 결정(12/4 08시) 뒤의 확인 — 같은 사건의 표시 둘 · 확장 목록을 허락 있음 · 없음으로, 계획 `plans\wait-6.json`** (12/4 11:17~11:35, 3개 작업, **한 번에 한 대**, 페이로드 11:17)

- 새로 한 것: `guest-case.ps1` 이 **레시피 사례에서도** 실행기의 한 바퀴(`loop.driver: "exec"`)를 돌리고, `loop.allow_observe` 를 `ce-exec --allow-observe` 로 넘긴다(사용자의 허락을 실험실에서 흉내 — `docs/handoff.md` 7절 13번).
  새 시나리오 `web-edge-ext-cpu-ask`(허락 있음, `expect_observe: observed`) · `web-edge-ext-cpu-noask`(허락 없음, `expect_observe: not_allowed`) — `web-edge-ext-cpu` 에 수준 0 의 한 바퀴를 붙인 것. 수준 0 이라 아무것도 끝내지 않는다.

| 무엇을 보려고 | 작업 | 결과 |
|---|---|---|
| 자동 표시 뒤 사용자의 표시가 오면 둘 다 남고 서로를 적는가(7절 19번) | office1 `web-chrome-tab-crash` | 덤프 **둘**: `…-112100-crash-exit-code`(`incident_role: auto_with_user_mark`) · 7.2초 뒤 `…-112108-manual`(`user_mark`). 서로를 `related_marks` 에 — 종류 · 사용자의 표시인지 · `chrome.exe` · 초 · 폴더 이름 |
| 허락이 있으면 확장 목록을 읽고 엔진이 그 확장을 짚는가(13번) | office1 `web-edge-ext-cpu-ask` | 첫 진단 1순위 `msedge 의 확장 프로그램` 60.7%(약한 진단 아님) + `observe:browser_extensions:edge` 요청 → 관찰 `observed`(확장 2개 · 내장 22개는 셈만): **"Page Helper" `command_line` 켜짐** · "Google Docs 오프라인" `external` 꺼짐. 순위 · 확률 그대로. **결함 하나**: 두 확장 모두 프로필에 설치 시각이 없어 안내가 "14일 안에 설치된 확장은 없습니다"라고 했다 → 11:30 에 고쳐(`collector/NOTES.md` "12/4 낮" 13번) 같은 기록을 다시 진단: "설치 시각이 프로필에 남지 않은 켜진 확장이 1개 있습니다: Page Helper (명령줄로 올림)" |
| 허락이 없으면 읽지 않는가 | office1 `web-edge-ext-cpu-noask` | 같은 요청 → 관찰 `not_allowed`, 실행기 로그에 수집기 호출 없음(`loop_started` · `diagnosis` · `not_allowed` · `requested` · `guide` · `loop_done`), 관찰을 더한 스냅샷 없음 |

- 세션 기록: `F:\pca-vm\sessions\20261204-111739\`, 출력 `F:\pca-vm\wait-6.session.out.txt` — 3개 끝, 실패 0. 끝난 뒤 가상 머신은 전부 꺼져 있다.
- 페이로드: 11:17(수집기 · 실행기 · 11:02 의 정적 엔진 — 확장 요청 규칙까지). 11:30 의 고침(설치 시각)은 이 페이로드에 없다 — 정적 엔진은 11:36 에 다시 빌드했고 페이로드는 다음에 `payload.ps1 -Force` 로. 그 전 것: `case-payload-20261204-0723.zip`.
- 세션 도중(11:30) 이 PC 에서 엔진을 증분 빌드했다(파일 둘). 그때 돌던 사례(`-noask`)는 시간을 재는 사례가 아니다.
- 같은 날 이 PC 에서(실험실 밖, 7절 16번): 묶음 2026.12.04 의 실행기로 "기다리다 멈춘 프로그램"을 한 바퀴 — `executor/README.md` "이 PC 에서".

### 12/5 저녁 — 실행기 수준 2 · 3 의 시험 장치 · 실제 앱 누르기 (`docs/handoff.md` 0절 (55))

- **`lab/vm/driver-test/`**: `build.ps1` 이 INF 전용 시험 드라이버 1.0 · 2.0(ROOT\PCATEST, 커널 코드 없음)과 도구 둘을 만든다 — `PcaDevTool.exe`(장치 만들기 · 강제로 붙이기, devcon 예제와 같은 순서),
  `PcaDeviceApp.exe`(드라이버 2.x 면 죽는 증상 앱). 카탈로그는 실험실 시험 인증서(`CN=PCA Lab Driver Test (lab VMs only)`, 이 PC 계정의 CurrentUser\My 에 내보낼 수 없게)로 서명하고, 그 인증서는 **게스트에서만** 신뢰한다(`guest-setup.ps1 -Step trust` — `certutil`).
  결과물 `F:\pca-vm\driver-test\`. 시험: `guest-exec-test.ps1`(T2~T7: 승인 없음 · 업데이트 뒤 나빠짐 → 스스로 원복 · 엔진의 롤백 단계 · restore · 강제 종료 뒤 restore · 진짜 장치 Lv4) ·
  `guest-uninstall-test.ps1`(Node.js 22.6.0 공식 MSI — 제거 뒤 나빠짐 → 재설치 · restore · Microsoft 구성 요소 거부). 둘 다 게스트의 바탕 화면 세션에서 관리자로(`guest.ps1 -RunFile … -Desktop`).
- 체크포인트 **`try1` 의 `drvtest-v1`** = 시험 장치 1.0 · 시험 인증서 신뢰(그 뒤 `clean` 으로 되돌려 두었다).
- **`lab/vm/ui-test/guest-ui-test.ps1`**: 게스트에서 실제 앱을 UI Automation 으로 누른다 — A(수집 켬 → 증상 앱 4초 간격 3번 → 무엇이 몇 번 뜨는가, 자동 검진 끄기) · B(원인 추적 창 → 단계 목록 → Lv3 승인 취소 / 승인 → 되돌리기).
  알아 둘 것: UI Automation 에서 소유된 창(승인 창 · 알림 창)은 바탕 화면 바로 아래가 아니라 주인 창 아래에 있다 · `Click` 처리기를 쓰는 라디오 단추는 "선택"으로 눌리지 않는다(초점 + 스페이스) ·
  막 뜬 알림 창의 단추는 잠깐 UI Automation 에 없을 수 있다(기다리고, 없으면 Enter).

### Hyper-V 켜기 (11/11에 끝남 — 기록)

```powershell
powershell -ExecutionPolicy Bypass -File lab\vm\enable-hyperv.ps1 -Check                  # 지금 상태만 본다(바꾸는 것 없음)
powershell -ExecutionPolicy Bypass -File lab\vm\enable-hyperv.ps1 -AddMeToHyperVAdmins    # 켠다: UAC 창에서 "예" 한 번. 재부팅은 하지 않는다
```

- 일반 PowerShell 창에서 실행해도 된다. 스크립트가 관리자 권한을 직접 요청한다(창이 `C:\WINDOWS\system32`에서 시작해도 관리자 창이 아닐 수 있다 — 제목에 "관리자:"가 있어야 관리자 창이다).
- `-AddMeToHyperVAdmins`는 지금 계정을 "Hyper-V Administrators" 그룹에 넣는다. 그래야 가상 머신을 일반 권한 창에서 만들고 다룰 수 있다.
- 켜면 호스트의 드라이버·서비스가 바뀐다. **그 전에 잰 자료와 그 뒤에 잰 자료는 다른 실험이다.** 그 전 자료는 `runs-before-hyperv-20261111\`에 보관했고 시범부터 다시 잰다.

## 폴더

| 경로 | 내용 | git |
|---|---|---|
| `lab.json` | 고정 설정: 반복 수, 대기 시간, 배경 페이지, 금지 프로세스. 첫 측정 뒤에는 바꾸지 않는다 | 포함 |
| `tools.lock.json` | 받은 앱의 버전·해시·서명 고정값. 다르면 실행을 거부한다 | 포함 |
| `start-session.ps1` `stop-session.ps1` `run-next.ps1` `run-block.ps1` `analyze.ps1` | 세션·상태 기계·블록·분석 | 포함 |
| `setup-once.ps1` `install-elevated.ps1` | 관리자 준비, 설치 단계 | 포함 |
| `lib/` | 공용: 프로세스 샘플러, UI 응답 탐침, 입력, 작업 드라이버, 배경 브라우저, 상태·지문·분석, 설치 창 자동 클릭 | 포함 |
| `tasks/` | 고정 작업: `blender/bench.py`, `godot/make-project.ps1`·`bench.gd` | 포함 |
| `spikes/` | 사전 확인과 모의 실행 테스트 | 포함 |
| `vm/` | Hyper-V 켜기(`enable-hyperv.ps1`), 원본(`base.ps1`), 복제본·체크포인트(`clone.ps1`), 게스트 안 실행(`guest.ps1`), 설정(`vm.json`), 자체 시험(`test-vm-scripts.ps1`). 가상 머신 파일은 저장소 밖 `F:\pca-vm` | 포함 |
| `tools/` | 측정에 쓰는 포터블 앱(Blender 5.2.3 LTS, Godot 4.7.2, Notepad++ 8.9.9) | 제외 |
| `runs/` | 원자료(`boots\<블록>\run-NNN.json`), 상태(`state.json`), 로그, 보고서 | 제외 |

## 무엇을 재나

| 앱 | 지표 |
|---|---|
| Blender | 창이 뜰 때까지(`gui_start_ms`), 창 없는 작업 전체(`bench_wall_s`: CPU 렌더·물리·저장 40회) |
| Godot | 프로젝트 임포트(`import_s`), 스크립트 계산·파일 3,000개 입출력, 에디터 창이 뜰 때까지(`gui_start_ms`) |
| Notepad++ | 시작(`start_ms`), 300자 입력 지연(`type.p50/p95`), 50MB 파일 열기(`big_open_ms`)·저장(`big_save_ms`) |
| 공통 | 창 응답 지연(0.1초마다 확인, 100ms·200ms 이상 횟수), PC 전체 CPU, 감시 프로세스별 CPU·메모리 |

배경: `B0` 없음 · `B1` 유튜브 영상 · `B2` 은행 로그인 페이지 2곳(열어 두기만 함) · `B3` 문서 페이지 10개를 20초마다.

측정에서 빼는 런(사전 등록): 스크립트가 보내지 않은 입력이 있었음 · Defender 검사 시작 · Windows 업데이트 설치 · 앱 패키지(Store·MSIX) 설치나 업데이트 · Defender 정의 업데이트 뒤 각 앱의 첫 실행(11/11 시범 자료를 보고 추가) · 금지 프로세스 등장 · 배경이 뜨지 않음.

## 검증한 것 / 못 한 것 (11/10)

| 항목 | 상태 |
|---|---|
| 받은 앱 3종의 공식 체크섬·서명 | 검증됨 |
| 작업 3종 실행과 지표 | 검증됨 — 같은 부팅 안 흔들림 0.2~1% 수준 |
| 배경 3종: 유튜브 재생, 은행 페이지 로드, 문서 순환, 종료 시 실험용 브라우저만 정리 | 검증됨 |
| 블록 하나 전체 | 검증됨 — 시험용 짧은 대기 15런 5.8분, **실제 대기 시간 33런 43.8분**(오류 0, 제외 0). 리허설 원자료: `runs-rehearsal-20261110\` |
| 상태 기계: 시범 → 계획 → 설치 전 → (허락 없으면 멈춤) → 설치 실패 시 멈춤 → 설치(모의) → 적응 → 설치 후 → 완료, 시간 부족 시 종료, 도중 정지 후 재개 | 검증됨 — **재부팅 없는 모의 실행**, 31개 항목 통과(`spikes/test-statemachine.ps1`) |
| 실제 모드의 시작 거부(게임 실행 중, 자동 로그인 꺼짐) | 검증됨 — 재부팅·상태 변경 없이 거부 |
| 설치 창 자동 클릭 | 시험용 3쪽 마법사로만 검증. **실제 보안 프로그램 설치 창에서는 미확인** |
| 세션 끝 화면 잠금 | 검증됨 — 잠금 호출이 동작함(11/10 16:07) |
| 실제 재부팅 후 자동 재개, 자동 로그인 | 검증됨 — 11/11 첫 세션(02:22~07:25): 재부팅 6번, 시범 3블록 + 설치 전 4블록, 201런 중 오류 1·제외 1. 블록 하나는 부팅부터 다음 부팅까지 56분 |
| 환경 지문 비교(세션 시작, 블록 간) | 검증됨 — 11/11 고침. 처음 기준이 재부팅 전 상태여서 측정한 부팅과 달랐다. 지금은 최근 블록과 비교하며, 실제 상태 사본으로 모의 시작해 차단 0건 확인 |
| `setup-once.ps1`, 관리자 예약 작업 등록 | 검증됨 — 11/10 저녁 실행. 복사본 8개의 해시가 원본과 일치, 일반 권한으로는 쓰기 거부, 작업은 트리거 없이 최고 권한으로 등록 |
| `install-elevated.ps1`(설치 단계 본체) | **미확인** — `-AllowInstall` 세션에서 처음 동작 |
| 설치 후 은행 페이지에서 보안 모듈이 실제로 깨어나는지 | 미확인 — 설치 후에만 확인 가능. 런마다 기록한다 |

## 점검 스크립트

```powershell
powershell -ExecutionPolicy Bypass -File lab\spikes\spike-probes.ps1        # 샘플러·응답 탐침·입력·이벤트 (30초)
powershell -ExecutionPolicy Bypass -File lab\spikes\spike-tasks.ps1         # Blender·Godot 반복 실행 흔들림 (2분)
powershell -ExecutionPolicy Bypass -File lab\spikes\test-tasks.ps1 -Backgrounds   # 작업·배경 한 번씩 (창이 앞으로 나옴)
powershell -ExecutionPolicy Bypass -File lab\spikes\test-autoclick.ps1      # 설치 창 자동 클릭 (10초)
powershell -ExecutionPolicy Bypass -File lab\spikes\test-statemachine.ps1   # 세션 전체 모의 실행 (약 25분)
```

창이 앞으로 나오는 테스트는 PC를 쓰지 않을 때 돌린다. Notepad++에 스크립트가 글자를 입력하기 때문이다.
- (12/5 밤) **`lab/vm/ui-test/guest-ui-test2.ps1`**: D(기록을 연 채 크래시 · 단축키 표시 → 화면 그대로 · 알림 줄 · "새 N", 저절로 뜬 창 없음 · [열기]를 눌러야 증상 창) ·
  C(수집기의 실제 크래시 기록 → 엔진의 드라이버 단계 → [드라이버 업그레이드] → 2.0 꾸러미 → 승인 → 앱을 다시 켜 꺼짐 → 실행기가 스스로 1.0 복원). `-Only C` 로 C 만.
  Windows 11 파일 고르기 창의 이름 칸은 콤보 상자 1148 안에 있다 — 마지막 편집 칸은 검색 칸이다(처음에 거기 넣었다). 못 찾으면 Alt+N · 입력 · Enter.
