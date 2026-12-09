# 테스트컴 준비물 · 가져갈 프로그램 (12/10 컴퓨터실 · 최종 발표 12/11)

정태웅 12/9 — 그대로: "2. 내일 들고갈 프로그램 목록 및 준비물 정리". 테스트컴 10대의 배치와 각 스테이션에서 확인한 것은 `presentation-cases.md` 1절 "12/9 새벽(2)",
돌아보기에서 하는 말은 `final-ppt-prompt.md` 7절. 이 문서는 **챙길 것 · 테스트컴마다 할 것 · 막혔을 때**만 적는다.

## 1. 오늘 밤 · 내일 아침, 이 PC 에서 챙길 것

| # | 챙길 것 | 어디서 | 확인 |
|---|---|---|---|
| 1 | **USB 폴더 `dist\PCA-2026.12.09.7\` 통째로**(12/9 밤 늦게 — 12.09.6 의 2~4번이 보안 프로그램이 많은 PC 에서 막히던 것 · 9 · 10번 시작 파일 이름을 고친 판. 5절 · `handoff.md` 0절 (74). 12/9 밤부터 한 덩어리 zip 은 쓰지 않는다 — 탐색기로 풀면 경로가 260자를 넘어 실패했다): `PCA-2026.12.09.7-core.zip`(모든 PC) · `PCA-2026.12.09.7-blender.zip`(2번 PC 만 — 내용은 12.09.6 의 것과 같은 파일, sha256 도 같다) · `Unpack.bat` · `Unpack-Blender.bat` · `Unpack.ps1` · `SHA256SUMS.txt` · `README-USB.txt`. 안의 프로그램은 묶음 12.09.7(sha256 `4E9DDCCD…B1BA9B96`)과 같은 파일이다 — 다시 빌드하지 않고 짧은 폴더 `PCA\` 아래로 나눠 묶기만 했다(`tools\repack-parts.ps1`) | `dist\` | sha256 은 `Unpack.bat` 이 풀기 전에 스스로 확인한다 |
| 2 | **USB 2개**(각 4GB 이상) — 같은 것을 두 개에 | — | 10대에 돌려 복사하므로 두 개면 반으로 줄어든다 |
| 3 | **NotMyFault** 예비본(10번용) — Microsoft 의 `https://download.sysinternals.com/files/NotMyFault.zip` 을 받아 USB 에 | Microsoft | 컴퓨터실에서 내려받기가 막히면 이것을 풀어 테스트컴의 `tools\sysinternals\` 에 넣는다(묶음에는 넣지 않는다 — Microsoft 의 배포물) |
| 4 | **API 키** — 머리로 · 비밀번호 관리자로. **문서 · USB · 메모장에 적지 않는다** | Claude Console | Console 에서 남은 크레딧 확인. 스테이션 비용은 3절 |
| 5 | (선택) 테스트컴 옆에 둘 **한 장 안내** — 번호 · 무엇이 고장 나는가 · 무엇을 보면 되는가 | 1 의 표를 인쇄 | — |

묶음에 들어 있는 것(따로 가져갈 필요 없음): 앱 · 수집기 · 엔진 · 실행기 · AI 도구(.NET · Visual C++ 런타임 포함 — 테스트컴에 설치할 것 없음),
Godot 4.3(꺼지는 판) · 4.5(고친 판), Blender 5.1.0 · 5.1.1, Notepad++ 8.6.7 · 8.6.8, Python 3.13.5 · 3.13.6(모두 공식 배포판), 시작 파일(`Station-1~8.bat`, `Hardware-*.bat`, `Check.bat`).

## 2. 테스트컴 10대 — 번호마다 필요한 것

| 번호 | 사고 | 시작 파일 | 테스트컴에 있어야 하는 것 | 첫 바퀴에서 볼 것 |
|---|---|---|---|---|
| 1 | Godot 4.3 → 4.5 꺼짐 | `Station-1-Crash-Godot.bat` | 인터넷(AI · 웹 검색) | ② 칸이 "Windows 오류 기록"인지 · ③+ 칸에 AI 의 답 · "해결" |
| 2 | Blender 5.1.0 → 5.1.1 꺼짐 | `Station-2-Crash-Blender.bat` | 인터넷 | 꺼짐 → 5.1.1 로 다시 렌더(이 PC 26초 — 느린 PC 는 더 걸림) · "해결" |
| 3 | Notepad++ 8.6.7 → 8.6.8 꺼짐 | `Station-3-Crash-NotepadPP.bat` | 인터넷 | 스스로 감지 · 1순위 notepad++ |
| 4 | Python 3.13.5 → 3.13.6 꺼짐 | `Station-4-Crash-Python.bat` | 인터넷 | 스스로 감지 · 1순위 python |
| 5 | Chrome + 실제 웹 페이지(WebGL Aquarium) 느려짐 | `Station-5-Slow-Chrome-RealPage.bat` | **Chrome 설치** · 인터넷 | **PC 가 '바쁨'(CPU 또는 GPU 50%)이 되는지** — 안 되면 그 PC 는 8번으로 바꾼다 |
| 6 | Chrome 탭 꺼짐(chrome://crash) | `Station-6-TabCrash-Chrome.bat` | **Chrome 설치** | 탭이 꺼지고 '꺼졌어요' 표시 → 진단 → 다시 열기 |
| 7 | Edge + 실제 웹 페이지 느려짐 | `Station-7-Slow-Edge-RealPage.bat` | Edge(Windows 기본) · 인터넷 | 5 와 같음 |
| 8 | Chrome + 우리 시험 페이지 느려짐 | `Station-8-Slow-Chrome-OwnPage.bat` | **Chrome 설치** | PC 전체 CPU 가 높아졌다 끝낸 뒤 내려가는지 |
| 9 | 전원 차단(발표자가) | `Station-9-PowerCut.bat`(12.09.7 부터 — 순서 안내, 예전 이름 `Hardware-1-PowerCut.bat` 도 있음) → 다시 켠 뒤 `Hardware-After-Reboot.bat` | 플러그에 손이 닿는지(아니면 전원 버튼 4초) | 다시 켠 뒤 ① ~ ⑥ 칸 · 1순위 '전원 · 전력 공급' |
| 10 | 블루스크린(Microsoft NotMyFault) | `Station-10-BlueScreen.bat`(12.09.7 부터 — 두 번 누르면 스스로 관리자 권한을 청함: **UAC [예]** → "Show the blue screen now" 에 Y. 12.09.6 은 `Hardware-2-BlueScreen.bat` 을 **마우스 오른쪽 → 관리자 권한으로 실행**) → 다시 켠 뒤 `Hardware-After-Reboot.bat`(**UAC 창에서 [예]**) | 관리자 권한 · 인터넷(또는 1절 3 의 예비본) | ② 칸의 "미니덤프 판독 — 블루스크린 코드 0xD1 · 원인 드라이버 myfault.sys" · ③ 1순위 myfault.sys · ④ 칸의 점검 순서(먼저 2분짜리 전원 점검, 다음이 myfault.sys 롤백 — 엔진은 해결까지의 시간 기댓값이 짧은 순서로 늘어놓는다) |

- 9 · 10 은 계속 도는 것이 아니라 **사람이 하는 한 번짜리**다. 리허설로 한 번 해 보고, 보일 때 다시 한다(그때마다 재부팅 약 1~2분).
- 10 의 다시 켠 뒤 검진은 **관리자 권한이 있어야 원인 드라이버 이름이 나온다**(블루스크린 파일 `C:\Windows\Minidump` 는 관리자만 읽는다). UAC 에서 [아니요]를 누르면 앱이 켜지지 않는다 — 다시 실행해 [예].
  관리자 없이 켜면(예: 앱을 직접 열면) ② 칸에 "미니덤프 못 읽음 — 권한 필요"가 나오고 1순위는 이름 없는 '커널 드라이버'가 된다.
- 10 은 그 PC 가 블루스크린 때 **작은 메모리 덤프를 남기게 되어 있어야** 이름이 나온다. 읽기만 하는 확인(PowerShell):
  `Get-CimInstance Win32_OSRecoveryConfiguration | Select-Object DebugInfoType, MiniDumpDirectory` — `DebugInfoType` 이 0 이면 덤프를 남기지 않는 PC 다(그 PC 는 9 로 쓰거나 이름 없이 보인다).
  설정은 바꾸지 않는다(학교 PC).

## 3. 테스트컴 한 대에 할 것(약 5분)

1. USB 의 **`Unpack.bat`**(2번 PC 는 `Unpack-Blender.bat`)을 두 번 누른다 → sha256 확인 → 경로 길이 확인 → **바탕 화면\PCA** 에 풀림(설치는 하지 않는다). 탐색기의 "압축 풀기"는 쓰지 않는다 — 느리고, 대상 폴더를 바꾸지 않으면 zip 마다 다른 폴더에 풀린다.
   9 · 10번처럼 재부팅하는 PC 에 복원 프로그램이 있으면 `Unpack.bat D:\`(D:\PCA). `Unpack.bat` 이 실행 정책으로 막히면 zip 을 오른쪽 클릭 → 압축 풀기 → 대상 "바탕 화면".
2. `Check.bat` → 두 줄 모두 OK. FAIL 이면 그 PC 는 쓰지 않는다(학교 보안 프로그램이 막았을 수 있음).
3. `Start.bat` → [AI 설정]에 API 키 → 닫기(그 Windows 계정으로 암호화되어 저장). 인터넷이 되는지 본다.
4. 2 · 5 · 6 · 8 은 Chrome 이 깔려 있는지, 같은 브라우저 창이 떠 있지 않은지.
5. 시작 파일 → 확인 창 [예](이것이 조치 수준 1 을 고르는 것) → **첫 바퀴가 "해결"로 끝나는 것을 보고** 다음 PC 로.
6. 10분쯤 두고 화면이 잠기지 않는지. 잠기면 그 PC 의 화면 보호기 · 잠금 시간을 사람이 바꾼다(앱은 Windows 에 '잠들지 말라'고만 요청한다).

**비용(Haiku 5.5, 추정)**: 꺼짐 스테이션(1~4) 한 바퀴 약 0.1달러, 브라우저(5~8) 0.01달러 미만. 한 바퀴를 2~3분으로 잡으면 1~4 네 대가 한 시간에 **약 8~10달러**.
리허설은 첫 바퀴만 보고 [■ 멈추기] — 발표 당일에 다시 켠다. 키 없이 돌리면 ③+ 칸만 "건너뜀"이고 나머지는 돈다(비용 0).

## 3-1. 발표컴(성능이 매우 낮음 — 정태웅 12/9 밤)

- **core 만** 푼다(`Unpack.bat`). Blender(2번) · 브라우저 느려짐(5 · 7 · 8)은 느린 PC 에 맞지 않는다.
- 가벼운 순서: 앱 화면만(`Start.bat`) < 4번 Python(명령줄 프로그램 — 그래픽 없음) < 3번 Notepad++ < 1번 Godot(편집기 창 — 그래픽 카드를 쓴다).
  Godot 을 창 없이: PCA 폴더에서 명령 창 → `Station.bat godot-headless`.
- **USB 로 전달할 수 없다(정태웅 12/9 밤 늦게) — GitHub 릴리스로 받는다**: `https://github.com/JeongTaeWoong/pc-crash-analyzer/releases/tag/demo-2026.12.09.7`(12/9 23시 올림 — `docs/handoff.md` 0절 (74)). Windows PowerShell 에 한 줄(core 402 MB — 이 PC 에서 45초):
  `[Net.ServicePointManager]::SecurityProtocol='Tls12'; iex (irm 'https://github.com/JeongTaeWoong/pc-crash-analyzer/releases/download/demo-2026.12.09.7/Get-PCA.ps1')`
  2번(Blender) PC 는 릴리스 화면에서 core · blender zip · `Unpack.bat` · `Unpack-Blender.bat` · `Unpack.ps1` · `SHA256SUMS.txt` 를 한 폴더에 받아 `Unpack-Blender.bat`. 앞의 `demo-2026.12.09.6` 은 쓰지 않는다(2~4번이 막힘).
- 발표컴에서 돌려 본 적은 없다 — 12/10 리허설에서 `Check.bat` 과 고른 번호 한 바퀴를 본다.

## 4. 발표 당일 · 끝난 뒤

- 발표 시작 전에 1~8 을 켜 두고, 맺음 뒤 돌아보기: [⏸ 일시정지](F8) → 추적 화면 칸 짚기 → [바퀴 기록 보기] → [▶ 계속].
- 9 · 10 은 사람이 모였을 때: 끄기 / 블루스크린 → 켜고 로그인 → `Hardware-After-Reboot.bat` → 약 1분 뒤 추적 화면.
- 끝나면 테스트컴마다: [■ 멈추기] → 앱 닫기 → [AI 설정]의 [키 지우기](또는 `tools\ce-ai\ce-ai.exe key delete`) → 바탕 화면의 폴더 지우기.
  10 을 한 PC 에는 Windows 의 블루스크린 기록(이벤트 · `C:\Windows\Minidump`)이 남는다 — 우리 것이 아니라 Windows 의 것이므로 지우지 않는다. 필요하면 학교 담당자에게 알린다.

## 5. 막혔을 때

| 증상 | 할 것 |
|---|---|
| 5 · 7 에서 PC 가 '바쁨'이 되지 않음(빠른 PC) | 그 PC 를 8 로(우리 페이지는 코어마다 계산해 어느 PC 든 바쁘다) |
| 1~4 에서 ② 칸이 "'꺼졌어요' 표시를 대신"으로 나옴 | 그 PC 의 Windows 가 꺼짐을 기록하지 않는 것. 진단은 되지만 1순위가 달라질 수 있다 — 그대로 두거나 그 PC 를 브라우저 번호로 |
| ③+ 칸이 "건너뜀" | 키 · 인터넷 · API 접속(학교 방화벽) 중 하나. 나머지는 돈다 |
| 같은 바퀴가 세 번 막혀 멈춤 | 앱을 닫고 시작 파일을 다시. 그래도 막히면 그 PC 는 쓰지 않는다. 까닭은 띠의 [바퀴 기록]과 기록 파일 `%LOCALAPPDATA%\PcCrashAnalyzer\demo\station-<번호>-<시각>.txt`(가져와서 보여 주면 원인을 찾을 수 있다) |
| 2~4 에서 ④ 가 백신(V3 · 알약) 점검을 넘기다 바퀴가 '막힘' — 12.09.6 (12/9 밤 컴퓨터실 4번) | **12.09.7 로 바꾼다.** 12.09.6 은 엔진의 점검을 넷만 넘겼다 — 보안 프로그램 · 오늘 설치된 프로그램이 많은 PC 는 업데이트 점검이 5~6번째로 밀려 바퀴마다 같은 자리에서 막혔다. 12.09.7 은 20개까지 넘기고 넘긴 점검과 까닭을 ④ 칸에 적는다. 엔진이 1순위(python)보다 백신 점검을 먼저 내는 것은 설계다 — 확률 순이 아니라 '걸리는 시간 대비 원인을 가릴 가능성' 순(백신 잠시 멈춤 2분 · 업데이트 7분). 시연은 보안 프로그램을 건드리지 않는다 |
| 10 에서 NotMyFault 를 못 받음 | 1절 3 의 예비본을 `tools\sysinternals\` 에 풀기 |
| 10 에서 블루스크린 뒤 원인 드라이버가 '모름' | ② 칸의 까닭을 본다: 권한 필요(UAC [예]) · 덤프 파일 없음(2절의 `DebugInfoType`) · 구조가 다른 판(이 Windows 판에서 확인 안 됨 — 엔진은 '커널 드라이버'로 보인다) |

## 6. 확인하지 못한 것(내일 리허설에서 처음 보는 것)

- 컴퓨터실 PC 의 모든 것: 깔린 브라우저 · 보안 프로그램 · 화면 잠금 · 인터넷과 API 접속 · 1920 보다 좁은 화면 · 관리자 권한에서 UAC 가 뜨는 방식.
- 5 · 7 이 그 PC 를 바쁘게 하는가. 6 에서 수집기가 스스로 감지하는가.
- 9 · 10 을 실제 PC 로(실험실 가상 PC 에서만 해 봤다). 10 의 미니덤프 구조는 Windows 11 26300 의 덤프 하나로 확인했다 — 다른 판에서는 '모름'으로 나올 수 있다(지어내지는 않는다).
- 그 PC 에서 키를 [AI 설정]에 넣는 흐름.
