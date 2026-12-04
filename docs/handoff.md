# 인수인계 — 지금 상태와 이어서 할 일

**이 문서를 먼저 읽는다.** 계정이나 모델이 바뀌어도 여기서 이어 갈 수 있게 적는다. 마지막 고침: 2026-12-04 23:20(Claude 세션 — 12/3 새벽 · 낮 · 오후 · 밤, 12/4 새벽 · 02시~아침 · 낮에 이어 **12/4 오후 · 저녁: 커밋 · 병합 · 동결 · 시험용 66건 실행과 결과 · 화면 병합(두 실행기를 둘 다) · 원본 입력 압축과 제품의 크기 재기 · 사람 채점 화면 · 푸시**, **12/4 밤: main 병합 · 에이전트 방식(원본을 도구로 골라 읽기 — 개발용) · 원본에 남은 실험 장치의 흔적**. 12/4 낮 세션 도중 모델이 Fable 5.2 → Opus 5.5 로 바뀌었다).
끝난 일의 자세한 기록은 `collector/NOTES.md`(수집기·묶음 — 12/3 새벽 · 낮 · 오후 · 밤, 12/4 새벽, 12/4 02시~아침, 12/4 낮 일곱 절), `lab/README.md`(가상 머신 — 12/3 새벽 · 낮 두 절, 오후 것은 낮 절 끝의 ⑦~⑩, 밤 ~ 12/4 새벽은 ⑪~⑭, 12/4 02시~아침은 ⑮~⑱, 낮은 ⑲), `engine/docs/rules_rationale.md` 11~14절(엔진 규칙 — 14절이 12/4 02시~아침), `executor/README.md`(실행기 — 12/4 에 새로 만든 프로그램),
`docs/evaluation-design-v3.md` 변경 기록 12/3 · 12/4(평가·비용)에 있다. 발표 준비는 `docs/final-presentation-plan.md`(9절이 12/3~12/4 연구에서 나온 재료 — 밤의 것은 9.7, 12/4 02시~아침의 것은 9.8), 웹 프로그램 연구는 `docs/web-programs-study.md`(밤의 것은 5.8). 발표용 모션그래픽의 제작 프롬프트는 `docs/motion-graphics-prompt.md`(12/4).

## 0. 한눈에

- 최종 발표: **2026-12-11(금)**. 오늘은 12/4(빌드 고정을 계획한 날).
- 12/3 새벽: ① 통합 묶음(앱+수집기+엔진+AI+시연 키트+설치 스크립트)을 만들어 이 PC 에 설치 ② Windows 10 가상 머신을 만들어 제품과 사례 15건을 돌림
  ③ 한글 Windows 에서 필터 드라이버 이름이 "����" 로 기록되던 수집기 결함을 찾아 고침 ④ 발표 아이디어 문서 ⑤ 웹 브라우저 사례 16건 ⑥ 사후 조사 에이전트와의 비교 13건.
- 12/3 낮: ⑦ 웹 사례를 읽고 **엔진 규칙 4개**(같은 이름 프로세스의 메모리 합계, 제조사 첫 낱말, 바쁜 멈춤, 자기 자신의 설치 기록)와 **수집기 항목 3개**(같은 이름 합계, 논리 프로세서 수, 자기 우선순위)를 더함
  ⑧ **실험실 결함**을 찾아 고침 — 실험실이 게스트에서 켠 것이 11월부터 전부 "보통 미만" 우선순위로 돌았다 ⑨ 네이버 웨일 사례 ⑩ 두 번째 웹 세션 ⑪ 묶음 2026.12.03.4 를 다시 만들어 설치.
- 12/3 오후: ⑫ **수집기 칸 2개**(모듈의 서명자 이름, 마지막 바로 앞 CPU 측정)와 **엔진 규칙 3개**(13절 ⑨ 서명자 이름으로 자기 부품 가림 ⑩ "근거 부족"을 값으로 ⑪ 바쁜 멈춤의 "연달아 두 번")
  ⑬ 세 번째 ~ 다섯 번째 웹 세션 — Edge 의 `ffmpeg.dll` 문제가 실제 기록에서 풀린 것을 확인, Edge "모든 코어 탭" 기록을 여섯 번째 시도에 처음 회수,
  ⑪의 새 조건이 일부러 만든 기록(조금씩 일하던 탭이 멈춤)에서 켜지는 것을 확인
  ⑭ **AI 입력에 수집기의 새 칸이 말없이 섞여 들어가던 것을 찾아 막음**(7절 8번) ⑮ 화면 제안안("근거 부족" 표시 — 설치하지 않음, 7절 10번)
  ⑯ 문서의 틀린 말을 바로잡음(아래 "바로잡은 것") ⑰ 묶음 **2026.12.03.5** 를 만들어 이 PC 에 설치(14:31 — 오후의 수집기 · 엔진이 든 판, 2절)
  ⑱ 스파이크: 탭이 죽으면 Chrome · Edge · Firefox 가 자기 크래시 보고서 폴더에 새 파일을 남긴다 — 자동 감지의 재료(7절 12번, 본 코드에는 넣지 않음)
  ⑲ 제품의 AI 설명을 오후의 21건에(5절).
- **12/3 밤 ~ 12/4 새벽**(정태웅의 "계속" — 남은 연구 1 → 2 → 3. 엔진은 고치지 않았다):
  ⑳ **크래시 보고서 폴더의 빈칸**: Chrome · Edge · Firefox 는 창 전체 · 그래픽 프로세스가 죽어도, "보고서 보내기"를 꺼 두어도 새 파일을 남긴다. **네이버 웨일은 남기지 않았다**(7절 12번)
  ㉑ 여섯 번째 웹 세션 `web-6`(10건 모두 완료): **"바쁜 멈춤" 규칙이 2 · 4 · 8 CPU 에서 모두 켜졌다**(6건 중 6건 `msedge.exe` 1순위)
  ㉒ **확장 프로그램이 원인인 사례를 처음 만들었고 엔진이 둘 다 틀렸다**(Defender 1순위, 첫 점검 "Chrome 을 끄라") — 고치지 않았다(7절 13번) **→ 그날 02시~아침에 고쳤다(㉖ · ㉗)**
  ㉓ **수집기 결함 하나를 찾아 고쳤다(코드 변경 1건 — 12/4 00:40)**: PID 를 모르는 기록(멈춤 · 단축키 표시)의 모듈 목록이 30개 중 6개로 잘릴 수 있었다(11월부터, 멈춤 기록 11건 중 4건).
  실험실 페이로드를 00:44 에 다시 만들었다. **빌드 고정 날에 한 수집기 변경이라 둘지 되돌릴지는 정태웅이 정한다**(7절 14번 — 되돌리는 법도 거기)
  ㉔ 제품의 AI 설명을 밤의 9건에 — 그리고 답을 알려 주지 않는 확장 사례 1건을 다섯 번 물어 **답이 갈리는 것**을 봤다(Edge 3 · 지목 안 함 2, 5절)
  ㉕ 서명자 이름 읽기가 덤프를 늦추는지 재서 닫았다(모듈 25 · 30개에서 0.30 · 0.31초 — 늘었다 해도 0.1초쯤).
- **12/4 02시~아침**(정태웅의 방향, 12/4 02시: "정할 것을 '근거 부족 · 해결 불가 · 이후 개발'로 닫지 않는다. 모델 셋이 다 못 맞히면 수집하는 정보가 모자란 것으로 보고 그쪽을 넓힌다. 프롬프트 수정만이 아니라 에이전트 · 하네스가 발전해야 한다"):
  ㉖ **수집기가 더 적는다(코드 변경 9건 + 아침의 수정 1건, 시험 145 → 227개)**: 프로세스의 종류(`role` — 탭 · 확장 · 그래픽 · 서비스 이름), 응답 없는 창의 대기 사슬과 창 스레드의 상태(`hang_waits`),
  브라우저의 크래시 보고서 폴더(자동 표시), 그리고 **이미 받고 있던 기록에서 읽지 않던 칸 다섯** — Windows 의 응답 없음 보고서가 적은 "기다리던 상대", 예전 덤프 파일의 재보고 가리기,
  표시한 순간 맨 앞에 있던 프로그램, 브라우저 프로세스의 크래시 종료 코드(자동 표시), 오류 보고의 유형 이름. 새 소스와 자동 표시는 콘솔판(제품)에서만 켜지고 **참여자판은 그대로다**(`collector/NOTES.md` "12/4 02시~아침")
  ㉗ **엔진이 그 칸을 읽는다(규칙 14절 ⑫~⑲ + 둘, 시험 246 → 319개)**: `app_busy`(프로그램 안에서 끝나지 않는 작업) · E4 · **H1 `wait_other`(멈춘 프로그램이 기다리던 상대)** · H2 · H3 · F1 · 재보고 건너뛰기 ·
  멈춘 프로그램 자신(`app_self`) · 방금 켜진 프로세스, 그리고 약한 진단에 붙는 **`follow_up`(이번 기록에서 확인한 것 / 더 읽으면 가릴 수 있는 것)**. 12/4 01:05 에 1순위가 아니던 4건이 전부 1순위가 됐고 나빠진 것은 0(개발용 189건, 06:57)
  ㉘ **실행기 `ce-exec` 를 새로 만들었다**(`executor/` — 수집기와 별개의 프로그램, 시험 48개): 조치 수준 0~4 를 코드로 강제 · 허용 목록 · 실행 전 원복 지점 · 실행 후 확인 · 나아지지 않으면 스스로 원복 · 전부 로그.
  명령: `observe`(엔진이 청한 추가 관찰 — 읽기 전용, 수준 0) · `run` · `restore` · **`loop`(진단 → 관찰 → 다시 진단 → 조치 → 확인을 한 명령으로)**. **실험실 게스트 안에서만 실행했다**(7절 16번)
  ㉙ **게스트에서 한 바퀴가 돌았다**(사람 손 없음, `lab/README.md` ⑯ · ⑰): 프로그램이 다른 프로그램을 기다리다 멈춤 → 표시 → 엔진 "기다리던 상대" → 수준 1 → 실행기가 상대를 끝냄 → **2초 뒤 멈췄던 창이 다시 응답** — 기다림의 종류 셋 · 게스트 2대에서 여섯 번 모두.
  기록에 대기 사슬이 없으면 엔진이 관찰을 청하고 실행기가 읽어 온 뒤의 둘째 진단으로 같은 결과(표시부터 52초 — `ce-exec loop` 한 명령으로도). 막는 쪽도 게스트에서 봤다: 수준 0 이면 아무것도 끝내지 않음 ·
  창이 이미 풀렸으면 끝내지 않음(`nothing_to_fix`) · 약한 진단이고 관찰이 아무것도 못 읽으면 끝내지 않음(`weak_evidence`)
  ㉚ **모델 셋이 다 틀리던 사례가 기록의 칸 하나로 풀렸다**(`docs/evaluation-design-v3.md` 12/4 02시~아침): 기다리다 멈춘 사례 5건을 지금 제품의 입력(b3)으로 물으면 Haiku 15번 · Sonnet 10번 · Opus 5번 **전부 틀리고**,
  대기 사슬을 넣은 입력(b4)으로는 **30번 전부 맞는다.** 관찰 도구 하나를 준 모델(방법 P2)은 필요한 사례에서만 청했다(답이 없는 기록 3건 18번 중 18번, 답이 있는 대조 9번 중 0번).
  **엔진이 읽은 칸을 모델에게 주지 않으면 모델이 엔진의 옳은 진단을 뒤집는다**(엔진의 진단 + b3: Haiku 21번 중 2 · 같은 것 + b4: 세 모델 40번 중 40 — ⑧). 그래서 제품 쪽 b4 를 만들어 두었다(쓰지 않는 선택지 — 7절 17번). 보고서만 있는 기록에서는 **보고의 유형 이름** 칸 하나가 Haiku 의 답을 10번 중 4 → 10번 중 10 으로 바꿨다(같은 기록에서 그 칸만 지운 사본과 견줌 — ⑨). 개발용 · 한 종류의 사례다 — 성능 숫자가 아니다
  ㉛ **탭이 죽으면 단축키 없이 기록한다**: Chrome · Firefox · Edge 는 보고서 파일이 생긴 지 0.6 · 2.8 · 1.0초 뒤 수집기가 스스로 표시(게스트 각 1회). 보고서를 남기지 않는 **네이버 웨일**과 메모리 부족으로 죽은 탭은 프로세스의 종료 코드로: 웨일의 탭 크래시 · 탭 메모리 부족, Edge 의 탭 메모리 부족 모두 단축키 없이 덤프 하나 · 엔진 1순위 = 그 브라우저(각 1회, 07시).
  두 표지(종료 코드 · 보고서 파일)가 같이 온 네 번은 모두 덤프 하나였고, 평소처럼 쓰고 닫은 대조에서는 자동 표시 0건(`lab/README.md` ⑱)
  ㉜ **우리 쪽 결함 넷을 찾아 고쳤다**: (가) 실험실 GPU 게스트 두 대가 11/12 의 덤프 파일 하나를 부팅마다 다시 보고했고 수집기가 그것을 "방금 시스템이 멈췄다"로 받아 왔다(55건 · 44회 실행 — 진짜 사건 하나를 덮었다. 고친 뒤 게스트 2대에서 확인)
  (나) 약한 진단의 첫 단계("Chrome 끝내기")를 실행기가 수준만 맞으면 실행하게 돼 있었다 — 게스트 기록을 읽다 찾아 같은 날 막았고 게스트에서 확인했다(`executor/README.md` 8번)
  (다) 엔진의 안내 문장 둘이 기록과 어긋났다("대기 사슬 기록" · "오류 위치를 짚었다" — 보고서만 있는 기록에는 둘 다 없다). 엔진의 진단을 같이 읽은 모델이 그 문장을 들어 엔진을 낮췄다 — 고쳤다(`engine/docs/rules_rationale.md` 14-2절)
  (라) 그날 아침에 넣은 자동 표시(종료 코드)의 기록이 Firefox 에서는 화면이 숨기는 등급(`hidden`)이 됐다 — 같은 사건인데 표지의 순서로 등급이 갈렸다. 07:12 의 게스트 기록에서 찾아 07:20 에 고치고 게스트에서 다시 봤다(`collector/NOTES.md` "12/4 02시~아침" 8번).
  **빌드 고정을 계획한 날에 한 변경이다 — 08시에 정태웅이 넣기로 정했다(7절 머리 · 아래 "12/4 낮").**
- **12/4 낮 — 정태웅의 결정(08시) 뒤**(7절 머리에 그대로 옮겨 적은 결정 열 가지를 차례로 했다. 전부 커밋 전):
  ㉝ **제품의 AI 입력 = 묶음 b4 · 지시문 p6 · 엔진의 진단(A4)**(17번): AI 창이 평가 도구와 같은 명령으로 엔진의 진단을 얻어 같이 보낸다. 같은 스냅샷 · 같은 진단에서 평가 도구와 글자까지 같다는 시험(기준 6건).
  개발용 118건(Haiku, 1회): 범인 있는 97건 1순위 **97**(엔진 없이 96) · 범인 없는 21건 "문제 없음" 9(10) · 억지 지목 5(6). **엔진이 틀린 6건에서 따라 틀리지 않았다**(약한 1순위 Defender 를 따라 지목 0/15, 2순위가 정답인 확장 사례 3/3) —
  다만 엔진이 강하게 틀린 기록은 개발용에 없다(`docs/evaluation-design-v3.md` ⑪~⑭)
  ㉞ **실행기를 화면에 붙였고 이 PC 에서 돌렸다**(16번): 검진 결과 화면의 [원인 추적 · 조치…] 창 — 먼저 살펴보기(수준 0) → 수준 고르기 → 실행(확인 창) → 결과 · 되돌리기 · 기록 폴더.
  **이 PC 에서 우리 시험 프로그램으로 한 바퀴**(11:13, 관리자 아님): 기다리다 멈춘 프로그램 → 엔진 1순위 = 기다리게 한 상대 33.8% → 수준 0 은 "Lv1 필요"만 → 수준 1 → 상대를 끝냄 → **2초 뒤 다시 응답**(`executor/README.md` "이 PC 에서").
  창 자체를 사람이 눌러 본 것은 아직 없다(스크립트로 같은 명령을 불렀다)
  ㉟ **묶음 `PcCrashAnalyzer-2026.12.04.1` 을 만들어 이 PC 에 설치했다**(15 · 16번): 빌드용 작업 트리에 12/4 02시~낮의 변경을 넣고(패치 `work-20261204.patch`) 화면 변경을 더해 만들었다. 실행기 · 보조 프로그램 포함, 자체 확인 통과(295.6 MB).
  이 PC 의 설치본 2026.12.03.5 → **2026.12.04.1**(11:37 — 11:10 의 2026.12.04 는 확장 설치 시각 고침 전)(기록 · 키는 그대로. 되돌리려면 `F:\pca-build\product\dist\PcCrashAnalyzer-2026.12.03.5-win-x64\Install.bat`)
  ㊱ **시연 메뉴에 사건 6 "다른 프로그램을 기다리다 멈춤"**(11번) — 대본은 `docs/final-presentation-plan.md` 4.2-b. 사전 가중치는 지금 값으로 **고정**(추가 연구 뒤 고칠 수 있음 — `engine/docs/rules_rationale.md` 14절 머리)
  ㊲ **같은 사건에 사용자의 표시와 자동 표시가 같이 오면 둘 다 남기고 서로를 적는다**(19번 — `related_marks` · `incident_role`). 화면은 사용자의 기록을 먼저 연다. 게스트에서 확인(`lab/README.md` ⑲ — 탭 크래시를 수집기가 표시하고 7.2초 뒤 사용자가 표시: 덤프 둘이 서로를 적었다)
  ㊳ **받는 범위를 넓혔다**(12번): 크래시 종료 코드 여섯 · Brave · Vivaldi · Opera · 브라우저 구조의 자식 프로세스(Electron · WebView2) · Crashpad 보고서 폴더를 찾아서(이 PC 에 16곳). 넓힌 조건은 개발용 213건에서 더 걸리는 것 0 — 넓힌 쪽의 진짜 사례는 아직 없다
  ㊴ **확장 목록은 허락을 받고 읽는다**(13번 — 기술적으로 됐다): 엔진이 확장 사례에서 "확장 목록을 읽으면 좁힐 수 있다(허락 필요)"를 청하고, 화면이 묻고, 허락하면 실행기가 수집기의 읽기 전용 모드를 부른다. 허락이 없으면 수집기를 부르지 않는다(`not_allowed`). 게스트에서 둘 다 확인(⑲): 허락하면 실제 Edge 프로필에서 실험용 확장 "Page Helper"(명령줄로 올림)를 읽어 엔진이 "이것부터 꺼 보라"고 짚는다 — 그 프로필에 설치 시각이 없어 처음엔 "최근 것 없음"이라고 말했고, 11:30 에 고쳤다. 허락하지 않으면 수집기를 부르지 않는다
  ㊵ **참여자판 0.9.2 를 만들어 두었다 — 배포하지 않았다**(18번): 새 소스 · 자동 표시를 켬, 자동 실행 우선순위 7 → 4, 동의문 2판. 참여가 끝난 뒤 정태웅이 `tools/publish-participant.ps1` 로 낸다. 이 PC 의 0.9.1 은 그대로
  ㊶ GPU 게스트의 저장 지점은 그대로 둔다(20번). 시험: 수집기 264 · 엔진 329 · 실행기 55 · AI 라이브러리 73 · 참여자판 StudyCore 90 — 전부 통과. 개발용 회귀 나빠진 것 0(11:03).
- **12/4 오후 — 정태웅의 지시**(그대로: "1. 자세한 내용 설명 필요 2. 커밋 머지 진행 3. 발표 노트북 설치 및 리허설은 추가 연구 및 발표 시뮬까지 내 컴퓨터에서 실행하고 난 후 4. 일단 실행
  5. 퍼포먼스 느낌으로 발표 위치가 학교컴퓨터실. 발표중에 발표 컴퓨터만 사용하는데, 미리 컴퓨터에 깔아놓고 케이스별로 시연하게 하는 방식에 대한 의견" — 1은 아래 ㊸의 화면 변경, 4는 동결과 시험용):
  ㊷ **커밋 · 병합을 했다**(통합 브랜치 `integrate/collector-engine`, **푸시하지 않았다**): 영역별 커밋 8개(엔진 · 수집기 · 실행기 · AI 라이브러리 · 평가 · 실험실 · 참여자판 · 문서와 도구) →
  송민석 UI 브랜치 병합(`9b6504d` — 충돌 10개는 이쪽 것: UI 브랜치의 엔진 · 수집기 · 실험실 파일은 11/17 수정본이고 이쪽에 그 줄이 다 있다) → 정답 사례 브랜치 병합(`c3fe479` — 남건호 10건 · 송민석 16건) →
  12/3 묶음 스크립트 패치(`aed5e3d`) → 동결 기록(`79afbb8`). 병합 뒤 화면 빌드 오류 0 · 엔진 시험 329 통과. 수집기 · 엔진 · 실행기 · AI 라이브러리 소스는 빌드용 작업 트리(설치본 2026.12.04.1)와 글자까지 같다(줄 끝 문자만 다름).
  ㊸ **12/4 의 화면 변경은 통합 브랜치에 넣지 않았다** — 별도 브랜치 **`proposal/ui-20261204`**(커밋 `a5373ee` 하나, `aed5e3d` 위)에 두었다. 원인 추적 · 조치 창, AI 창의 엔진 진단, 사건 6, 같은 사건의 자동 기록, 묶음 스크립트의 실행기 · 보조 프로그램.
  받기로 하면 `git merge proposal/ui-20261204`(7절 "새로 정할 것" ①). 설치본 2026.12.04.1 의 화면이 이 브랜치다.
  ㊹ **동결**: 태그 `freeze-20261204`(`79afbb8`) — 지시문 p6 · 묶음 b4 · 채점표 r5 · 엔진 빌드 sha256 `C27F5A0AA6EBAA52…`. 동결 직전에 시험용의 수집기 요약을 다시 계산했다(`replay.py`, 개발용과 같은 도구).
  사전 등록에서 바뀐 것과 실행 순서는 `docs/evaluation-design-v3.md` 변경 기록 "12/4 15시 — 동결".
  ㊺ **시험용 66건 실행 중**(15:11~, 단계 `exp_a`): A0 · A3 · A4 × Haiku 3회 · Sonnet 3회 · Opus 1회, 모델 · 방법마다 따로 돌린다(실행 폴더 `eval/runs/20261204-15*`). **A1(엔진만, 무료)은 끝났다: 범인 있는 55건 중 1순위 53**(놓친 2건: `office1-real-tsc-lodash` 의 node.exe · `office1-sys-search-index` 의 SearchIndexer — 둘 다 후보에 없음).
  범인 없는 11건에서 엔진 1순위는 늘 Defender 45~65%(11건 중 7건이 50% 이상 — 7절 10번의 약점 그대로). A2(원본 전체)는 Haiku 만 해도 어림 16.5달러라 다른 방법의 실제 지출을 본 뒤에 정한다.
  ㊼ **정태웅의 두 번째 답(같은 오후)**: "1. 관리자 권한은 필요함. 게임 및 프로그램들도 실행 시 관리자 호출하는 경우가 허다한데, 이미 블랙박스도 관리자로 실행함 2. 화면은 옵션별로 둘다 운영하는 방향이고 실제 프로그램을 실행하든 사진을 찍든 해서 보여줘"
  → ① 발표 · 모의 실행은 관리자 권한이 기본(`docs/final-presentation-plan.md` 4.1-b 첫 확인 항목) ② `proposal/ui-20261204` 를 통합 브랜치에 병합했다(`693c396`). 송민석의 화면 안 실행기(점검 진행 — 직접 할게요 / 자동으로 해 주세요)와
  원인 추적 · 조치 창(ce-exec)을 **둘 다 선택지로** 둔다 — 원인 추적 창 머리에 다른 방식을 알리는 한 줄. 같이 고친 것: 원인 추적 창이 ⓐ 허락을 받고 읽은 확장의 이름 · 켜짐 · 어디서 왔는지 ⓑ 관찰 뒤 엔진이 새로 적은 말 ⓒ 할 일을 엔진의 점검 계획에 적힌 이름으로 보인다
  (전에는 확장을 읽어도 "읽어 옴"뿐이었고, 사람이 하는 조치는 "할 일:"이 비었다). 앱에 `--shot-trace`(저장된 한 바퀴를 창이 그리는 그대로 PNG 로) · `--page` 를 더했다.
  **화면 7장**: `F:\pca-vm\shots\ui-20261204\`(이 PC 의 11:13 기록 — 메인 · 점검 진행 · 원인 추적 살펴보기 · Lv1 실행, 실험실 확장 사례 — 허락 없음 · 허락함, AI 창). 이 PC 기록의 그림에는 이 PC 의 프로그램 이름이 보인다 — 발표 자료에 쓰지 않는다.
  묶음: 2026.12.04.2(15:51 — ⓐ~ⓒ, 사건 1 의 Godot 4.5 다시 포함) → **2026.12.04.3(16:53 — 보내기 전 크기 재기 · 원본의 짧은 표기, 0절 ㊿)을 이 PC 에 설치**. 만든 곳 `F:\pca-build\product\dist\`, 자체 확인 통과.
  ㊽ **시험용 결과(동결 뒤 한 번 — 발표 · 보고서에 쓸 숫자, `docs/evaluation-design-v3.md` 변경 기록 "12/4 15~16시")**: 범인 1순위 — 엔진만 55건 중 53, 제품 방법(A4) Haiku 159/165 · Sonnet 159/165 · Opus 53/55,
  원본 전체(A2, Haiku) 36/55(6건은 입력 한도 초과로 못 보냄). 같은 사례에서 A4 47 대 A2 36(p ≈ 0.001), 요금 약 1/90 — 주장 C2 를 시험용으로 뒷받침한다. 깨끗한 PC 8건에서 A3 · A4 의 답은 모두 "문제 없음"(엔진만이면 Defender 45~65%).
  A3 대 A4 는 구분 못 함. 채점표(AI 채점): 첫 조치 적절 66/66, 삭제 · 보안 끄기 권유 0. **사람 채점 30개는 아직**. 지출 `exp_a` 43.23 · `judge` 8.90달러.
  ㊾ **원본 입력의 압축**(정태웅: "입력 토큰 초과는 프로그램 내에서 압축이 필요해보임. 방안모색" · "멈춤 선을 올리고 Haiku로 66건 전부 돌린다"): 무손실로 짧게 적는 도구 `eval/raw_compact.py` — 개발용 278개 되돌리기 확인, 토큰 1/3.6~1/4,
  시험용 한도 초과 6 → 0. 사후 조건 A2c 로 같은 66건: 44/52, 원본보다 구분 못 할 만큼 낫고 A4 보다 못하다, 답 1개 0.051달러. 제품에 넣는 순서(크기 재기 → 무손실 표기 → 나누기 → 에이전트 도구)는 `docs/input-compaction.md`.
  ㊿ **12/4 저녁**(정태웅: "1. 채점화면 제작 2. 권장대로 보내기 전 크기 재기 + 무손실 표기 진행 3. 진행"):
  · **사람 채점 화면**: `eval/human/test-1/label.html`(로컬 파일, 저장소 밖 — `eval/human/` 은 커밋하지 않는다). 시험용 답 30개(채점표 채점을 받은 A3 · A4 첫 답에서, 종류별 층화 · 모델 × 방법 5개씩), 방법 · 모델 · 실행 이름은 화면에 없다(답 열쇠는 `_key/key.json` — 채점을 저장하기 전에 열지 않는다).
    만든 명령 `eval\.venv\Scripts\python.exe eval\human_labels.py make --round test-1 --test --seed 20261204`. 채점을 저장하면 `human_labels.py compare --round test-1 --labels <저장한 json> --judgements eval\judgements\20261204-155053-judge-sonnet-5-5 eval\judgements\20261204-155053-judge-opus-5-5`.
  · **보내기 전 크기 재기 + 무손실 표기를 제품에 넣었다**(`docs/input-compaction.md` 4절): `RawCompact.cs`(평가 도구와 글자까지 같은 글 — 기준 4건), `InputSize`(입력 한도 · Haiku 5배 요금 구간), 요청 전 크기 검사(`too_large` 면 보내지 않음),
    AI 창의 [원본 기록도 함께 보내기](기본 꺼짐), `ce-ai --raw`. AI 라이브러리 시험 90개 통과. 개발용 최대 덤프: 원본 396만 자 → 102만 자 → 622,849 토큰(한도 안).
    같이 고친 평가 도구의 결함 셋(시험용 A2c 의 결과에는 시각 표기 한 가지만 다르다 — 같은 문서 4절).
  · **푸시**: `integrate/collector-engine` 과 태그 `freeze-20261204` 를 origin 에 올렸다(12/4 저녁, 그 뒤의 커밋도 같이 올림). main 병합은 하지 않았다.
  (51) **12/4 밤**(정태웅: "채점 진행중. 에이전트 방식 고려. 병합 진행"):
  · **main 병합**: 통합 브랜치(`779d87d`)를 main 으로 — 병합 커밋 `cc0742e`(11/16 의 `52597ee` 와 같은 모양. main 이 통합 브랜치의 조상이라 충돌이 없고 내용은 `779d87d` 와 같다)를 origin 에 올렸다.
    올리기 전에 `*.dmp` · `*.etl` · `logs/` · `dumps/` · API 키 · 비밀번호가 차이에 없는지 확인했다. 그 뒤의 커밋(아래 에이전트 방식과 문서)은 통합 브랜치에만 있고 **푸시하지 않았다**.
  · **사람 채점 30개**: 정태웅이 하는 중.
  · **에이전트 방식 — 원본을 도구로 골라 읽기**(`docs/input-compaction.md` 5절, `eval/agent_raw.py` 판 r1, 개발용 23건 `eval/sets/dev-agent-1204.txt`, Haiku 1회):
    P3(= 제품의 A4 + 원본을 읽는 도구 넷): 범인 13/13 — A4 와 같고, **원본을 읽은 답은 23 중 10**(범인이 분명한 13건 중 10건은 읽지 않음), 답 1개 0.0042달러(A4 0.0020).
    P3r(= 증상 + 목차 + 도구, 요약 · 엔진 없음): 범인 11/13, 0.0074달러 — 같은 사례의 원본 전체(A2c) 11/11 · 0.0413달러와 비슷하게 맞히고 약 1/5.6, 요청 하나가 늘 10만 토큰 아래(입력 한도와 상관없음).
    기록에 대기 사슬이 없는 2건은 네 방법 모두 못 풀었다 — 원본에도 없는 사실이라 관찰 도구(P2)의 몫. **에이전트에게는 기록을 읽는 도구와 지금 PC 를 보는 관찰 도구가 둘 다 필요하다.** 제품에는 넣지 않았다(7절 "12/4 밤에 생긴 것").
  · **원본에 남은 실험 장치의 흔적(새로 찾음)**: 실험실이 사람 대신 브라우저 · 파일을 다룬 스크립트의 명령줄(`C:\%USERNAME%\case\drivers\*.ps1`)이 개발용 덤프 274개 중 83개, 시험용 105개 중 6개의 원본에 있다.
    원본을 읽는 방법이 그것을 범인으로 짚었다: 개발용 P3r 의 Chrome 2건, **시험용 A2 · A2c 의 `office2-sys-search-index`**. 시험용 숫자는 그대로 두고 단서를 붙였다(`docs/evaluation-design-v3.md` "12/4 15~16시" — A4 도 놓친 사례라 짝 비교의 결론은 같다). 요약(A3 · A4)에는 명령줄이 없다.
    지출 1.21달러(단계 `supp`, 누계 14.41 — 멈춤 선 16). 전체 90.96달러.
  ㊻ **발표 장소는 학교 컴퓨터실, 발표 중에는 그 컴퓨터만 쓴다**(정태웅). 시연 노트북 설치 · 리허설은 이 PC 에서 추가 연구 · 발표 모의 실행을 한 뒤(3번). Claude 의 의견은 `docs/final-presentation-plan.md` 4.1 의 "학교 컴퓨터실" 줄.
- **사람이 정해야 하는 것**은 7절에 모았다. 새로 생긴 것 가운데 급한 것: **참여자판의 자동 실행 작업도 우선순위 7(보통 미만)이다**(7절 5번). 12/4 아침에 생긴 것은 7절 15~20번이고 그중 **고정 판에 무엇을 넣을지(15번)** 가 먼저다. 7절 11~13번은 "만든 것 · 잰 것 · 남은 결정"으로 다시 적었다.
- API 지출(예산 단계 `supp`, 한도 20달러): **12.40달러**(12/4 11:02 기준 — 02시~아침에 7.60달러, 낮에 0.53달러. 스스로 정한 멈춤 선 16달러. 마지막 값은 `eval\.venv\Scripts\python.exe eval\ledger.py`).
- 가상 머신은 전부 꺼져 있다(12/4 11:35 확인 — try1 은 `clean` 그대로). 시험용 66건(`F:\pca-vm\cases-test`)은 **12/4 15시에 동결하고 한 번 쓰는 중**이다(㊹ · ㊺) — 그 결과를 보고 무엇도 고치지 않는다.

**12/3 · 12/4 새벽에 Claude 가 자기 글에서 바로잡은 것**(같은 말을 다른 문서 · 발표 자료에 옮겨 적었다면 같이 고친다):

| 틀리게 적었던 것 | 맞는 것 | 어디에 적혀 있나 |
|---|---|---|
| 12/3 낮의 모델 실행을 "엔진 + Haiku"라고 부름 | 방법 A3 — 수집기 요약 + 모델. **엔진의 판단은 모델 입력에 없다** | `evaluation-design-v3.md` 12/3 낮 "이름을 바로잡음" |
| "화면에 '근거 부족' 경고가 함께 나온다" | 제품 화면은 엔진의 경고를 **어디에도 보여 주지 않는다** | `web-programs-study.md` 5.7, 7절 10번 |
| 브라우저 사고에 "Windows 이벤트 0건" | **그 브라우저를 가리키는** 이벤트가 0건. 배경의 `MicrosoftEdgeUpdate.exe` 오류 보고(1001)는 웹 기록 대부분에 2건씩 있다 | `web-programs-study.md` 5.1 "바로잡음" |
| 탭 · 창이 죽은 기록 "11건(Chrome 4 …)" | 그때 기준 10건(Chrome 3). 오후까지 16건(Chrome 5 · Edge 6 · Firefox 3 · 웨일 2) | `collector/NOTES.md` 12/3 오후 |
| "Firefox 창 크래시는 종료 코드 2 와 1 을 남긴다" | 코드 2 는 표지가 아니다 — Firefox 가 죽지 않은 기록 4건에도 있다. 그 사례에만 있던 것은 코드 1(1회) | `web-programs-study.md` 5.6, `collector/NOTES.md` 12/3 오후 |
| 문서의 몫(예: Edge 79%)을 화면의 숫자처럼 적음 | 화면은 엔진 점검 세션의 값이라 조금 높다(79 → 81%, 62 → 69%). 순위는 같다. 화면을 말할 때는 화면의 숫자로 | `web-programs-study.md` 5.6 끝 |
| (12/4 새벽) 확장 프로그램 사례에서 "AI 설명은 Edge 를 짚었다(2건 중 2건)" · "밤의 9건 모두 1순위"를 한 번 돌린 결과로 적음 | 9건 중 8건은 표시가 이미 Edge 를 적은 사례다. 답을 알려 주지 않는 1건을 다섯 번 물으면 **Edge 3 · 지목 안 함 2**. 맞힌 답도 "확장"이라고는 못 한다 | `web-programs-study.md` 5.8 (3), `evaluation-design-v3.md` 12/4 새벽 |
| (12/4 새벽) 수집기 코드의 주석과 메모에 멈춤 기록 "11건 중 3건" | 4건이다(`design1-hang+alias/20261114-041209` 을 처음 셀 때 놓쳤다) | `collector/NOTES.md` 12/4 새벽 |
| "같은 이름 합계는 AI 입력에 들어가지 않는다"를 새 칸 전부에 대한 말처럼 둠 | `host.logical_cpus` 는 12/3 12:19~12:40 의 A3 실행 입력에 **들어가 있었다**. 14시에 막았다 | 7절 8번, `evaluation-design-v3.md` "입력에 대해 두 가지" |
| (12/4 아침) 브라우저 크래시의 두 표지는 "종료 코드가 먼저 온다"(수집기 주석 · 시나리오의 설명문 · 계획 `wait-4.json`) | 어느 쪽이 먼저 올지는 정해져 있지 않다 — 게스트에서 Chrome · Edge 는 보고서 파일이, Firefox 는 종료 코드가 먼저였다. 처리는 순서와 상관없이 덤프 하나다 | `collector/NOTES.md` "12/4 02시~아침" 8번, `lab/README.md` ⑱ |
| (12/4 아침) "보고서만 있는 기록은 묶음 b4 만으로는 Haiku 가 못 맞힌다"를 끝난 말처럼 적음(평가 문서 ⑧) | 그때의 수집기 기록에서 3번 중 0 이었다. 보고의 유형 이름을 행에 넣은 뒤의 기록에서는 10번 중 10(그 칸만 지우면 10번 중 4) | `evaluation-design-v3.md` 12/4 02시~아침 ⑨ |

## 1. 저장소와 브랜치 (12/3 기준 — 12/4 오후에 커밋 · 병합했다: 0절 ㊷ · ㊸)

- 저장소: `F:\2026CAU\Capstone2\pc-crash-analyzer`. git 명령에는 `-c safe.directory=F:/2026CAU/Capstone2/pc-crash-analyzer` 가 필요하다("dubious ownership").
- **12/4 밤**: main = `cc0742e`(통합 브랜치 `779d87d` 를 병합해 origin 에 올림 — 0절 (51)). 통합 브랜치에는 그 뒤의 커밋(에이전트 방식 · 문서)이 더 있고 푸시하지 않았다.
- **12/4 오후 현재**: `integrate/collector-engine` @ `79afbb8`(태그 `freeze-20261204`) — 아래 표의 세 브랜치를 모두 병합했고 작업 폴더에 커밋 안 된 것이 없다. 화면 제안은 `proposal/ui-20261204`. 푸시하지 않았다.
- (12/3 기준의 글) 지금 브랜치: `integrate/collector-engine` @ `bf152fd`(11/16). **커밋하지 않은 작업이 많다** — 11/17 엔진 수정(app_self, Windows 기본 드라이버),
  평가 p6·r5·사람 채점, 문서, 수집기 CreateNoWindow 수정(11/20), 참여자판 0.9.1(11/27), 그리고 12/3 · 12/4 의 변경(아래 6절).
- 원격에만 있는 팀원 작업(아직 합치지 않음):

| 브랜치 | 누가 | 내용 |
|---|---|---|
| `origin/feat/ui-executor-apikey` @ `92e5c89` | 송민석 | UI: 실행기(연습 실행 기본), AI 설정 창, 쉬운 말, 시연 메뉴(FaultLab 5종 + Godot 4.3→4.5). 엔진은 **11/17 의** 로컬 엔진과 같다(12/3 의 엔진 수정은 없다) |
| `origin/data/gold-thispc` @ `1eeed80` | 남건호 | 실제 PC 정답 사례 10건 (`engine/data/external/gold-20261125`) |
| `origin/data/gold-vm` @ `c8405d2` | 송민석 (12/2) | 가상 머신 정답 사례 16건 |

- 12/3 새벽에 미리 해 본 병합(`git stash create` + `git merge-tree --write-tree`): 세 브랜치를 합칠 때 **충돌은 `collector/NOTES.md` 한 파일뿐**이었다.
  12/3 낮에 엔진 소스(`candidates.cpp` · `signals.cpp` · `snapshot.cpp` · `engine.cpp` · `test_main.cpp`)를 더 고쳤다 — UI 브랜치가 엔진 파일을 건드렸다면 충돌이 늘 수 있다(**다시 해 보지 않았다**).
  로컬의 추적 안 된 파일(`tools/package-demo.ps1`, `tools/demo-package/`, `eval/engine_rank.py` 등)은 UI 브랜치에 같은 내용으로 커밋돼 있으므로,
  **로컬 작업을 먼저 커밋한 뒤** 병합해야 "추적 안 된 파일을 덮어쓴다"는 오류가 나지 않는다.

## 2. 통합 묶음 (제품) — 만드는 법과 설치

- 빌드용 작업 트리: `F:\pca-build\product` (git worktree, `92e5c89` 에서 떼어 낸 상태 + 로컬 수집기·엔진 수정 + 묶음 스크립트 수정). 저장소 본 폴더는 건드리지 않고 여기서 빌드했다.
  **수집기(`collector/`) · 엔진(`engine/`) · AI 라이브러리(`ui/wpf/CrashAnalyzer.Ai*`)의 소스는 12/4 00:45 현재 저장소 본 폴더와 같다**(줄 끝 문자만 다르다. `diff -rq --strip-trailing-cr` 로 확인 — 12/4 의 수집기 수정 `MarkService.cs` · `LastModulesTests.cs` 도 복사해 두었다. 엔진 문서 `engine/docs/rules_rationale.md` 도 01:10 에 복사).
  즉 **다음에 묶음을 만들면 12/4 의 수집기 수정이 들어간다** — 넣지 않으려면 먼저 7절 14번의 되돌리기를 저장소와 작업 트리 양쪽에 한다.
  화면(`ui/wpf/CrashAnalyzer.UI`)은 작업 트리에서 고친 것이 없다 — "근거 부족" 제안안은 패치 파일로만 있다(7절 10번). UI · 묶음 도구는 작업 트리 쪽이 팀원 브랜치의 것이다.
  저장소에서 수집기·엔진을 고치면 그 파일을 작업 트리의 같은 자리에 복사한 뒤 빌드한다.
- 만드는 명령:
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File F:\pca-build\product\tools\package-demo.ps1 -Version 2026.12.03.5 -DemoKit -FixedGodot F:\pca-vm\payload\packages\src\godot-4.5
  ```
  결과: `F:\pca-build\product\dist\PcCrashAnalyzer-<판>-win-x64\` 와 같은 이름의 zip(약 336 MB). 자체 점검 3개(앱+엔진, 수집기, ce-ai)가 빌드 끝에 돈다 —
  **수집기 점검은 이 PC 에서 수집기를 몇 초 켰다 끈다**(관리자 권한 아님. 게임 중에는 빌드하지 않는 편이 낫다).
  `cmake` 는 Visual Studio 안의 것을 스크립트가 찾는다. 이 PC 의 .NET SDK 는 11.0.100 하나이고 net8.0 대상을 빌드한다.
- 12/3 에 묶음 스크립트에 더한 것(**작업 트리에만 있다** — 본 폴더에는 패치 `docs/handoff/2026-12-03-package-install.patch` 로 남김. UI 브랜치를 합친 뒤 `git apply` 한다):
  FaultLab 을 묶음에 넣음(앱의 시연 메뉴가 쓴다) · 시연 키트 폴더를 앱이 찾는 `demo-godot\` 로 · `Install.bat`/`Uninstall.bat`/`Install.ps1`
  (현재 사용자용 설치: `%LOCALAPPDATA%\Programs\PcCrashAnalyzer` 로 복사 + 시작 메뉴·바탕 화면 바로 가기. 관리자 권한·레지스트리·시작 프로그램 없음).
- 12/3 에 만든 판:

| 판 | 언제 | 무엇이 들었나 |
|---|---|---|
| 2026.12.03 | 01시대 | 첫 묶음(fltmc 결함이 있는 수집기) |
| 2026.12.03.1 | 02:20 무렵 | fltmc 수정 |
| 2026.12.03.2 | 02:52 | + 엔진 11절(자기 부품 · 종료 코드의 뜻 · 혼자 절반 · 깨진 필터 이름) |
| 2026.12.03.3 | 12:41 | + 엔진 12절 ⑤⑥⑦, 수집기 항목 3개(같은 이름 합계 · 논리 프로세서 수 · 자기 우선순위) |
| 2026.12.03.4 | 12:50 | + 엔진 12절 ⑧(자기 자신의 설치 기록). zip sha256 `FC8544045686F17F…` |
| **2026.12.03.5** | 14:25 | + 엔진 13절 ⑨⑩⑪, 수집기 칸 2개(`modules[].signer` · `top_cpu[].cpu_prev`), AI 묶음의 새 칸 막기(7절 8번). 화면(UI)은 팀원 브랜치 그대로 · 지시문은 p5 그대로. zip sha256 `EE1E31B47739D576…`(336.3 MB, 파일 1375개) |

- **이 PC 에 설치됨: 2026.12.03.5 (12/3 14:31)** — 12/4 의 수집기 수정은 **들어 있지 않다**(밤에는 묶음을 다시 만들지 않았다). `%LOCALAPPDATA%\Programs\PcCrashAnalyzer`, 시작 메뉴 "PC Crash Analyzer" / "PC Crash Analyzer (Administrator)".
  설치본에서 앱+엔진 자체 점검 통과(`app\CrashAnalyzerUI.exe --selftest`, 종료 코드 0), 웹 사례의 기록을 열어 화면을 그림(`--open <engine-snapshot.json> --shot <png>` →
  `F:\pca-vm\shots\product-web\*.png` 은 .2~.4 판의 화면, **`F:\pca-vm\shots\product-web\v5\` 의 6장이 지금 설치본(.5)의 화면**). 아무것도 저절로 켜지지 않는다. 지울 때는 그 폴더의 `Uninstall.bat`.
  **12/3 낮 · 오후에는 이 PC 에서 제품의 수집기를 켜 보지 않았다 — 묶음 빌드 끝의 자체 점검이 몇 초 켰다 끈 것 말고는**(Riot 클라이언트가 09:06 부터 떠 있었다 — 안티치트 서비스는 꺼져 있었지만 삼갔다). 새 수집기는 가상 머신에서만 돌려 봤다.
- 이 PC 에는 참여자용 **PC 블랙박스 0.9.1** 이 11/27 부터 관리자 권한으로 돌고 있다(실제 전송 설정, pid 41924). 제품의 수집기를 같이 켜면 같은 사건을 둘 다 기록하고,
  Ctrl+Shift+F12 는 먼저 뜬 쪽만 받는다(ETW 세션 이름은 달라서 서로 빼앗지는 않는다). 참여자용을 끌지는 정태웅이 정한다 — Claude 는 건드리지 않았다.

## 3. 12/4 빌드 고정까지의 순서 (안)

1. 로컬 작업 커밋 → UI 브랜치·정답 사례 브랜치 병합(충돌: `collector/NOTES.md`, 엔진 파일은 1절 주의) → 패치 적용(2절).
2. 제품의 지시문을 p6 로: `eval/export_prompt.py`(지금은 `--check` 가 2개 파일 차이를 보고 — 제품은 p5, 평가는 p6).
3. `package-demo.ps1` 로 다시 빌드 → 시연 노트북에 `Install.bat` → `Check.bat`.
4. 참여자판 수정본 배포 여부 결정(fltmc 수정 + 예약 작업 우선순위 — 7절 4 · 5번).
5. 동결 → 시험용 한 번(7절 2번).

12/4 낮 현재: 2번(지시문 p6)은 했다 — 제품이 p6 · b4 · A4 를 보낸다(7절 17번). 3번의 묶음은 만들었다 — **`PcCrashAnalyzer-2026.12.04.1`** 을 빌드용 작업 트리에서 만들었고(작업 트리에 `F:\pca-build\patches\work-20261204.patch` 를 넣은 뒤),
이 PC 에 설치했다. 남은 것: 1번(커밋 · 병합 — 화면 변경은 송민석의 브랜치에 받을지 7절 "새로 정할 것 둘" ①), 3번의 시연 노트북 설치 · 리허설, 4번(참여자판 0.9.2 — 만들어 두었고 배포는 참여가 끝난 뒤), 5번(동결 → 시험용).
12/4 새벽의 수집기 수정(7절 14번 — 모듈 목록)은 이 묶음에 들어 있다(15번 "넣기"가 그것을 포함한다).
12/4 오후: 1번(커밋 · 병합)과 5번(동결)을 했다 — 화면 변경만 `proposal/ui-20261204` 에 남았다. 5번의 시험용 실행이 돌고 있다(0절 ㊺). 3번은 시연 장소가 학교 컴퓨터실로 정해져 바뀐다(0절 ㊻).

## 4. Windows 10 가상 머신 (12/3)

- 목적: 11/26 자료 5쪽 "환경에 독립적인가" — 실험실의 Windows 가 한 종(11 26H2)뿐이었다.
- 둘째 실험실 루트 `F:\pca-vm10` (모든 `lab\vm\*.ps1` 에 `-Root F:\pca-vm10`). 원본: Windows 10 Enterprise 22H2 평가판 **19045.2006**, 한글, 평가 기간 2027-03-03 까지.
  ISO: `F:\2026CAU\Capstone2\19045.2006.220908-0225.22h2_release_svc_refresh_CLIENTENTERPRISEEVAL_OEMRET_x64FRE_ko-kr.iso`
  (5,545,535,488 바이트, SHA-256 `A2497BDFFE4028BD468A68BECCEF7F8AA2B0F16406F05DE988A5E95CA1170A4A`, Microsoft 평가판 센터에서 받음).
- **무인 설치를 만들었다**: `lab\vm\unattend.ps1` 이 응답 파일(autounattend.xml)이 든 작은 ISO 를 만들고, `base.ps1 -Create -Iso … -AnswerIso …` 가 둘째 DVD 로 붙인다.
  계정은 `guest.ps1 -SetCredential` 로 저장해 둔 실험실 계정을 그대로 쓴다(암호는 화면·저장소에 나오지 않는다. 응답 ISO 는 봉인 뒤 지웠다).
  12/3 실측: 만들기부터 바탕 화면까지 **약 12분, 클릭 0번** → `-Prepare` → `-Seal`(12.3GB).
- 게스트 사실: winget **없음**(App Installer 1.0 자리 표시뿐) → 묶음 설치(`install.ps1`, winget)는 이 원본에서 못 쓴다. .NET 없음, VC++ 런타임 없음, Defender 실시간 켜짐, UAC 기본.
- 복제본 `w10a`(표준: 4코어·8GB, 체크포인트 `clean`). 계획 `lab\vm\plans\win10-1.json`(15개 작업: 넣은 문제 6, 실제 버그 7, 문제 없음 1, 고친 판 1 — 프로그램을 열어 두지 않는 실행).
- **깨끗한 Windows 10 에서 제품 확인(12/3, 묶음 2026.12.03 을 복제본에 복사)**:
  압축 풀기 → 앱+엔진 자체 점검 OK → 수집기 시작 OK → 엔진·ce-ai 시작 OK → `Install.ps1` 설치와 바로 가기 OK → 설치본 자체 점검 OK.
  이어서 설치본으로 실제 버그 한 번: 수집기(관리자) 75초 → Godot 4.3 이 SVG 를 가져오다 **4.7초 만에 0xC0000005 로 종료** → **33초 뒤 기록 저장**(자동 감지 `crash-1000`)
  → 수집기 `q` 로 정상 종료 → 앱이 검진 화면을 그림: **1순위 Godot 자신 66%**. 결과물: `F:\pca-vm10\product-check\`.
- 그 화면에서 결함 하나를 찾았다 → 6절 "fltmc".
- **사례 세션 결과(12/3 01:54~03:02, 고친 수집기)**: 15건 모두 완료, 깨진 필터 이름 0건. 엔진: 범인 있는 13건 중 1순위 12건(빠진 1건 `disk-hog` 는 이 복제본의 디스크가 포화되지 않아서 — 규칙 문제 아님),
  범인 없는 2건의 1순위 몫 34·35%. 제품의 AI 설명(A3: 수집기 요약 + Haiku — 엔진 판단은 넣지 않는다. 이름이 답을 알려 주지 않는 9건, 1회): 실제 버그 7건 모두 1순위, 범인 없는 2건 모두 "문제 없음".
  Windows 11 과 달랐던 것은 `mem-pressure` 한 건(배경 프로그램이 없어 전체 커밋 83.5%) — 엔진 규칙 A2 에 조건 (나)를 더해 풀었다.
  **말할 수 있는 것**: "Windows 10 에서도 같은 흐름이 돈다"까지. "환경에 독립적"이라고는 하지 않는다(같은 호스트의 가상 머신 한 종을 더한 것).
- **Windows 10 루트의 실험실 페이로드는 12/3 02시의 수집기다**(낮의 수집기 변경이 없다). Windows 10 을 다시 돌리려면 먼저 `lab\vm\payload.ps1 -Force -Root F:\pca-vm10`.

## 5. 웹 브라우저 사례 연구 (12/3) — 자세한 것은 `docs/web-programs-study.md` 5 · 6절

- **본 것**: Chrome · Edge · Firefox · 네이버 웨일의 탭 · 그래픽 프로세스 · 창이 죽어도 Windows 는 **그 브라우저에 대한** 이벤트 1000/1001/1002 를 남기지 않는다(기록 16건 중 0건 —
  배경의 Edge 업데이트 도우미 오류 보고 1001 은 기록 대부분에 있다). 수집기의 `process_exits` 에는
  종료 코드가 남는다(0xE0000008 = 화면의 "Out of Memory"). 다만 **자동 감지는 안 된다** — 사용자가 단축키로 표시해야 기록된다
  (자동 감지의 재료는 찾았다: 브라우저가 스스로 남기는 크래시 보고서 파일 — 7절 12번).
- **고친 것**: 엔진 규칙 11가지(11절 ①~④, 12절 ⑤~⑧, 13절 ⑨~⑪), 수집기 항목 5개. 회귀는 매번 `eval/engine_rank.py` 로 확인했다(낮까지: Windows 11 개발용 122건 · Windows 10 15건, 나빠진 것 0.
  오후 14:50: Windows 11 개발용 142건 — 범인 있는 109건 중 1순위 107 · 3순위 안 108, 범인 없는 33건의 1순위 몫 중앙값 45% · 최대 65%. 직전 결과와 맞대어 순위가 바뀐 사례 0).
- **세션**: `web-1`(새벽, 16건 중 12건 만들어짐) · 웨일 2건 · `web-2`(낮, 14건 중 13건) · `web-3`(오후, 4건 모두) · `web-4`(오후, 2건 — 만들려던 모양이 안 나옴) · `web-5`(오후, 2건 — 나옴). 결과는 `web-programs-study.md` 5.6.
- **제품의 AI 설명(A3: 수집기 요약 + 모델. 엔진의 판단은 모델 입력에 없다 — 개발용, 1회)**: 12/3 에 만든 27건(`eval/sets/dev-1203.txt`)에서 Haiku · Sonnet 모두 범인 있는 25건 1순위 25, 문제 없는 2건은 "문제 없음" 1 · "근거 부족" 1.
  오후의 21건(`eval/sets/dev-1203b.txt`, Haiku 만): 범인 있는 19건 1순위 19(표시가 답을 알려 주지 않는 것은 그중 6건), 문제 없는 2건은 "문제 없음" 1 · "근거 부족" 1 — 엔진은 같은 두 기록에 "Defender 65% · 63%"를 낸다.
- **풀린 것(오후)**: Edge 사례의 첫 점검이 "의심 프로그램 종료 → ffmpeg.dll"(Edge 의 자기 DLL)이던 문제 — 새 수집기의 기록에서는 `msedge.exe` 79%(화면 81%), 첫 점검 "프로그램 업데이트". 옛 기록은 그대로다.
- **밤 ~ 12/4 새벽(`web-programs-study.md` 5.8)**: 세션 `web-6`(10건 모두 완료, 한 번에 한 대) —
  ① 코어 수: Edge 탭 멈춤을 2 · 4 · 8 CPU 게스트에서 2건씩, **6건 모두 "바쁜 멈춤" 규칙이 켜지고 `msedge.exe` 1순위**(다만 Edge 에서는 1 · 2순위 차이가 4 %p 로 좁다 — 규칙 문서 13절)
  ② **확장 프로그램 사례 2건(Edge 에 실험용 확장 — 배경 워커가 코어 하나를 쓴다)에서 엔진이 둘 다 틀렸다**: Defender 45 · 52% 1순위, `msedge` 는 후보에 없음, 첫 점검 "의심 프로그램 종료 → Google Chrome"(켜져 있지도 않았다).
  범인 프로세스는 CPU 목록 1위로 기록돼 있다(코어 하나의 0.92~0.97배). 엔진은 둘 다 `weak_evidence` 참. 고치지 않았다(7절 13번)
  ③ Edge 창 전체 크래시의 표준 기록: `msedge.exe` 82% 1순위.
- **회귀(12/4 01:03, 엔진은 12/3 오후 그대로)**: Windows 11 개발용 **156건** — 범인 있는 123건 중 1순위 119 · 3순위 안 120, 범인 없는 33건의 1순위 몫 중앙값 45% · 최대 65%.
  1순위가 아닌 4건(예전 2 + 확장 2)은 모두 엔진이 "근거 부족"이라고 한 기록이다(표시가 꺼진 103건은 103건 모두 1순위).
- **제품의 AI 설명, 밤의 9건**(`eval/sets/dev-1203c.txt`, Haiku · 1회): 9건 모두 1순위 — **그러나 8건은 표시가 이미 Edge 를 적은 사례다.** 답을 알려 주지 않는 확장 사례 1건을 다섯 번 물으면
  Edge 를 첫 후보로 든 것 3 · 아무도 지목하지 않은 것 2. **"AI 는 맞혔다"고 쓰지 않는다.** 엔진도 모델도 "확장"이라고는 못 한다 — 그 프로세스가 확장 프로세스라는 것은 원시 기록의 명령줄에만 있고 요약에는 없다.
- **남은 것**: 보안 프로그램이 탭에 끼어드는 사례는 만들지 못했다. Chrome 의 확장 사례도 없다(Chrome 158 은 명령줄로 확장을 올리는 스위치를 무시한다 — `lab/README.md` ⑫). Firefox 의 창 전체 크래시는 평범한 종료 코드(1)만 남긴다 —
  종료 코드만으로는 안 보이지만 **크래시 보고서 폴더로는 보인다**(밤의 스파이크).
  별일 없는 PC 에서 증상을 골라 검진하면 화면이 "Defender 63%"를 보여 준다(7절 10번이 급해진 이유).
- **12/4 02시~아침에 바뀐 것**(이 절의 위 문장들은 그때의 기록으로 둔다): "자동 감지는 안 된다" → 수집기가 브라우저의 보고서 폴더와 프로세스의 종료 코드로 스스로 표시한다(Chrome · Edge · Firefox · 웨일, 탭 크래시와 탭 메모리 부족 — 콘솔판만). 확장 프로그램 사례 "고치지 않았다" → 수집기의 `role` 칸과 엔진 규칙 `app_busy` · E4 · F1 로 2 · 4 · 8 CPU 게스트에서 1순위.
  회귀(06:57): 개발용 189건 — 범인 있는 156건 중 1순위 150 · 3순위 안 151, 직전과 맞대어 나빠진 것 0. 자세한 것은 0절 ㉖~㉜ · 7절 12 · 13 · 15번.

## 6. 12/3 · 12/4 새벽 · 12/4 02시~아침 · 12/4 낮에 바꾼 코드 (모두 커밋 전)

**새벽**

| 파일 | 무엇을 |
|---|---|
| `collector/BlackBox/Marking/FltmcOutput.cs`(새 파일), `StateSnapshotter.cs` | **fltmc 출력 읽기 수정.** 한글 Windows 의 `fltmc filters` 는 제목 줄("필터 이름 …")을 CP949 로 쓴다. 수집기는 그것을 UTF-8 로 읽어 제목 줄이 "����" 가 됐고, "필터"로 시작하는 줄을 거르는 검사에 걸리지 않아 **제목 줄이 필터 드라이버 하나로 기록**됐다. 엔진은 그것을 모르는 커널 필터로 보고 원인 후보 2순위(12%)와 **첫 점검 단계**("의심 프로그램 종료 → ����")에 올렸다. 이제 바이트로 받아 직접 읽고, 제목은 구분선(---) 다음 줄부터 읽는 식으로 건너뛴다 |
| `collector/BlackBox.Tests/FltmcOutputTests.cs`(새 파일) | 위의 시험 6개(Windows 10 게스트의 실제 바이트 포함). 이 PC 에는 .NET 8 런타임이 없어 `$env:DOTNET_ROLL_FORWARD='LatestMajor'` 를 주고 `C:\Program Files\dotnet\dotnet.exe test` 로 돌린다(bash 의 PATH 는 x86 dotnet 을 먼저 잡는다) |
| `engine/src/signals.cpp` · `candidates.cpp` · `layer.cpp` · `snapshot.cpp` | 규칙 11절: 자기 부품(`isOwnComponent`), 종료 코드의 뜻(`exitCodeMeaning`), 메모리 규칙 A2 (나), 깨진 필터 이름 건너뛰기 |
| `lab/vm/unattend.ps1`(새 파일), `lab/vm/base.ps1`(`-AnswerIso`) | Windows 무인 설치 |
| `lab/vm/session.ps1`(`-OnlyPlanVms`) | 세션이 끝날 때 그 계획의 복제본만 끈다(두 루트의 세션을 나란히 돌릴 때) |
| `lab/vm/drivers/web-browser.ps1`, `lab/vm/web-pages/`, `lab/vm/scenarios.json`(`web-*` 16개), `lab/vm/packages.json`, `lab/vm/plans/web-1.json` · `win10-1.json` | 웹 브라우저 시나리오, Windows 10 첫 계획 |
| `lab/vm/agent-session.ps1` · `agent-tool.ps1`, `eval/agent_posthoc.py`, `lab/vm/plans/agent-1.json` · `agent-2.json` | 사후 조사 에이전트 비교(읽기 전용 도구를 코드로 강제) |
| `eval/budget.json` | 단계 `supp`(보충 실험, 20달러 — `exp_a` 에서 옮김, 예비 120 은 그대로). 근거와 쓴 돈은 `docs/evaluation-design-v3.md` 변경 기록 12/3 |
| 빌드용 작업 트리의 `tools/package-demo.ps1`, `tools/demo-package/*` | 2절 (패치로 보관) |

**낮**

| 파일 | 무엇을 |
|---|---|
| `collector/BlackBox/Core/RecentResources.cs`, `BlackBox.Tests/RecentResourcesTests.cs` | `resource_recent.top_memory_by_name`(같은 이름 프로세스의 메모리 합계). 수집기 시험 123개 통과 |
| `collector/BlackBox/Marking/EngineSnapshotBuilder.cs` | `host.logical_cpus` |
| `collector/BlackBox/Hosting/CollectorHost.cs`, `Program.cs` | `RaiseOwnPriority`: 수집기가 **자기 프로세스의** 우선순위를 "보통 초과"로. 콘솔판(제품)은 기본 켬(`--normal-priority` 로 끔), **참여자판은 그대로(꺼짐)** |
| `engine/include/ce/snapshot.hpp` · `signals.hpp`, `engine/src/snapshot.cpp` · `signals.cpp` · `candidates.cpp` · `engine.cpp`, `engine/tests/test_main.cpp` | 규칙 12절 ⑤ 같은 이름 합계(A2 (다)) ⑥ 제조사 첫 낱말(`sameVendor`) ⑦ 바쁜 멈춤(E3, `addFromBusyHang`) ⑧ 자기 자신의 설치 기록(`isTargetOwnChange`). 엔진 시험 226개 통과. `rules.json` 값은 바꾸지 않았다 |
| `lab/vm/VmLib.ps1` | `Invoke-GuestDesktop` 의 예약 작업 우선순위 4(보통). **그 전에는 7 = 보통 미만이었다**(11월의 실험실 기록 전부가 그 조건 — `lab/README.md` 12/3 낮 ①) |
| `lab/vm/guest-case.ps1`, `lab/vm/scenarios.json` | `recipe.stop_also`: 문제 프로그램을 멈출 때 그것이 연 브라우저도 닫는다(Edge 는 이미 떠 있던 브라우저 프로세스에 탭을 넘겨서, 드라이버만 멈추면 탭이 계속 돌았다). 웨일 시나리오 2개 |
| `lab/vm/drivers/web-browser.ps1` | 비정상 종료 = 예외 등급의 종료 코드(0x80000000 이상)만. Firefox 는 정책 파일로 "환영" 창을 넘김. 꾸러미 `web-pages` 를 다시 만들었다 |
| `lab/vm/plans/web-2.json`(새 파일) | 두 번째 웹 계획 |
| `eval/replay.py` | 옛 기록에 `host.logical_cpus` 를 사례의 `scenario.json` 에서 채움(`logical_cpus_from` 으로 표시) |
| `eval/sets/dev-1203.txt`(새 파일) | 12/3 에 만든 개발용 27건 |
| 실험실 페이로드 `F:\pca-vm\payload\case-payload.zip` | 12/3 12:06 에 새 수집기로 다시 만듦. **Windows 10 루트는 아직 옛 것**(4절 끝) |

**오후**

| 파일 | 무엇을 |
|---|---|
| `collector/BlackBox/Marking/ModuleSigner.cs`(새 파일), `EngineSnapshotBuilder.cs`, `BlackBox.Tests/ModuleSignerTests.cs`(새 파일) | **새 신호 `modules[].signer`**: 대상 프로세스의 모듈 파일에 박힌 서명의 서명자 이름. 이름만 읽고 서명을 검증하지 않는다. 스파이크(호스트): Edge 의 `ffmpeg.dll` 은 버전 정보가 없고 서명자는 "Microsoft Corporation". 수집기 시험 127개 통과 |
| `engine/src/signals.cpp`(`isOwnComponent`) · `snapshot.cpp`(`looksMicrosoft`) · `engine.cpp` · `engine/include/ce/engine.hpp` · `signals.hpp`, `engine/tests/test_main.cpp` | 규칙 13절 ⑨ 제조사 이름이 없는 모듈은 서명자 이름으로 자기 부품인지 가림 ⑩ 진단 결과에 `weak_evidence`(엔진이 "근거 부족"이라고 한 진단인가) + 기록된 멈춤의 경고 문장. 엔진 시험 241개 통과. 옛 기록의 순위는 그대로(좋아진 것 0 · 나빠진 것 0) |
| `collector/BlackBox/Core/RecentResources.cs`, `BlackBox.Tests/RecentResourcesTests.cs` | `top_cpu[].cpu_prev`: 마지막 측정의 바로 앞 측정 값(두 측정에 연달아 잡혔을 때만). 수집기 시험 129개 통과 |
| `engine/src/candidates.cpp`(`addFromBusyHang`) · `snapshot.cpp` · `engine/include/ce/snapshot.hpp`, `engine/tests/test_main.cpp` | 규칙 13절 ⑪: 바쁜 멈춤(E3)이 "잡힌 동안의 평균" 말고 "마지막 두 측정이 연달아 코어 하나"로도 켜진다. 엔진 시험 246개 통과. 옛 기록을 다시 계산해 보니 3순위까지의 표시가 바뀐 사례는 겨냥한 1건뿐 |
| `eval/cases.py`(`HELD_BACK`), `ui/wpf/CrashAnalyzer.Ai/EvidenceBundle.cs`, `ui/wpf/CrashAnalyzer.Ai.Tests/AiLibraryTests.cs`, `…/golden/*.snapshot.json` | **AI 입력에서 새 칸 셋을 뺌**(7절 8번). 기준 묶음의 스냅샷 5개는 새 칸이 생겨 바뀌었고 묶음 글(`*.bundle.txt`)은 그대로다. AI 라이브러리 시험 23개 통과 |
| `eval/export_prompt.py`(`--golden`) | 기준 묶음만 다시 쓰는 스위치. 스위치 없이 돌리면 **제품의 지시문까지 p6 로 덮는다** — 그것은 3절 2번에서 정태웅이 할 일이다(12/3 에 한 번 실수로 덮었다가 git 에서 되돌렸다. 지금 제품 파일은 p5) |
| `lab/vm/plans/web-3.json` · `web-4.json`(새 파일), `lab/vm/scenarios.json`(`web-chrome-tab-hang-late` · `web-firefox-tab-hang-late`) | 세 번째(서명자 이름 확인, Edge 재실행) · 네 번째(열어 둔 지 2분 반 된 탭이 멈춤) 웹 계획 |
| 실험실 페이로드 `case-payload.zip` | 12/3 14:12 에 다시 만듦(서명자 이름 + 앞 측정을 적는 수집기). Windows 10 루트는 여전히 02시의 것 |
| `eval/sets/dev-1203b.txt`(새 파일) | 오후에 만든 개발용 21건(`web-2`~`web-5`) |
| 저장소 밖: `F:\pca-vm\spikes\crash-folders-20261203\` | 크래시 보고서 폴더 스파이크의 기록 3건 · 폴더 목록 원문 · 스크립트 2개(7절 12번). 사례 사이에 되돌리지 않은 기록이라 **개발용 묶음(`F:\pca-vm\cases`)에 넣지 않는다** |
| `lab/vm/plans/web-5.json`(새 파일), `lab/vm/scenarios.json`(`web-chrome-tab-hang-warm` · `web-firefox-tab-hang-warm`), `lab/vm/web-pages/hang.html`(`?warm=`), `lab/vm/drivers/web-browser.ps1`(`-WarmMs`) | 다섯 번째 웹 계획: 멈추기 전에 조금씩 일하는 탭. 꾸러미 `web-pages` 를 14:30 에 다시 만들었다 |
| 저장소 밖: `F:\pca-build\patches\ui-weak-evidence-20261203.patch` | **화면 제안안**(7절 10번). UI 파일 3개를 고치는 패치다. **지금 작업 트리에는 적용돼 있지 않다**(.5 를 만들 때 `git apply -R` 로 뺐다 — 설치본의 화면은 팀원 브랜치 그대로). 제안안이 든 빌드는 `dist\PcCrashAnalyzer-2026.12.03.5-weakui-win-x64\`(13:08 — 그 안의 수집기 · 엔진은 오후 변경 전의 것이라 **화면을 그리는 데만** 쓴다, 설치하지 않는다). 저장소의 `ui/` 와 송민석의 브랜치는 건드리지 않았다 |

**밤 ~ 12/4 새벽** (엔진 소스는 바꾸지 않았다. 수집기 소스 1건)

| 파일 | 무엇을 |
|---|---|
| `collector/BlackBox/Marking/MarkService.cs`(`FindLastModules` — 12/4 00:40) | **대상 프로세스의 모듈 목록을 고르는 순서를 고침.** PID 를 모르는 기록(멈춤 `hang-1001` · 단축키 표시)은 10초 틱의 스냅샷만 보았다 — 틱이 프로그램 시작 1초 안에 걸리면 DLL 이 덜 올라온 목록이 적혔다(30개 중 6개). 이제 스냅샷에서 찾은 그 PID 의 ETW 로드 가운데 **스냅샷 뒤에 받은 것**을 덧붙인다(같은 파일 이름은 넣지 않음, 60개에서 자름). 덧붙인 것이 없으면 출력은 예전과 글자까지 같다. 새 신호가 아니고 이미 버퍼에 있는 두 재료의 합치는 순서다. **둘지 되돌릴지는 7절 14번** |
| `collector/BlackBox.Tests/LastModulesTests.cs`(새 파일) | 위의 시험 16개. 수집기 시험 129 → 145개 통과 |
| 저장소 밖: `F:\pca-build\patches\collector-last-modules-20261204.patch` | 위 `MarkService.cs` 변경의 diff(되돌릴 때 `git apply -R`). 시험 파일은 추적 안 된 새 파일이라 패치에 없다 — 되돌릴 때는 지운다 |
| 실험실 페이로드 `F:\pca-vm\payload\case-payload.zip` | **12/4 00:44 에 고친 수집기로 다시 만듦.** 그 전 것(12/3 14:12)은 같은 폴더의 `case-payload-20261203-1412.zip` · `payload-20261203-1412.json`. Windows 10 루트는 여전히 12/3 02시의 것 |
| `lab/vm/drivers/web-browser.ps1`(`-Extension <폴더>`), `lab/vm/web-pages/ext/`(`manifest.json` · `bg.js` · `cs.js` — 새 폴더) | 실험용 확장 프로그램 "Page Helper"(배경 워커가 20초 뒤부터 코어 하나를 쓴다. 페이지를 읽지 않고 네트워크를 쓰지 않는다)와 그것을 올려 브라우저를 켜는 스위치. Edge 에서만 된다(`lab/README.md` ⑫). 꾸러미 `web-pages` 를 다시 만들었다 |
| `lab/vm/scenarios.json`(73개가 됨), `lab/vm/plans/web-6.json`(새 파일) | 새 시나리오: `web-edge-tab-hang` · `web-edge-tab-hang-warm` · `web-edge-ext-cpu` · `web-edge-ext-cpu-named` · `web-edge-browser-crash`. 여섯 번째 웹 계획(작업에 `"repeat": true` 를 쓰면 이미 만든 사례를 다시 돌린다) |
| `eval/sets/dev-1203c.txt`(새 파일) | 밤에 만든 웹 9건 |
| 저장소 밖: `F:\pca-vm\spikes\crash-folders-2-20261203\` · `F:\pca-vm\spikes\ext-load-20261203\` | 크래시 보고서 폴더 스파이크 2(사례 폴더 8개 · 출력 원문 · 스크립트 — "보내기"를 켜는 단계는 게스트 네트워크를 먼저 끈다), 확장 올리기 스파이크. 개발용 묶음에 넣지 않는다 |
| 문서만 | `docs/web-programs-study.md` 5.8 · 6절 7번, `engine/docs/rules_rationale.md` 13절 끝의 다섯 줄(웹 6차 2줄 · 확장 프로그램 · Blender · 회귀)과 9절 E2 "약한 점"의 가리킴 한 줄, `collector/NOTES.md` 12/3 밤 · 12/4 새벽, `lab/README.md` ⑪~⑭, `docs/final-presentation-plan.md` 9.3 끝 · 9.6 끝 · 9.7, `docs/evaluation-design-v3.md` 12/4 새벽 |

**12/4 02시~아침** (수집기 9건 · 엔진 규칙 · 실행기 새 프로그램 · AI 라이브러리의 b4 — 전부 커밋 전. 고정 판에 넣을지는 7절 15번)

| 파일 | 무엇을 |
|---|---|
| `collector/BlackBox/Core/ProcessRole.cs` · `ProcessDetail.cs` · `Marking/LiveProcessDetails.cs`(새 파일), `Core/RecentResources.cs`, `Sources/EtwKernelSource.cs` | **프로세스의 종류** `role` · `parent` · `started_sec_before_mark`: 시작 명령줄에서 정해진 낱말만 꺼낸다(`--type=` · `--extension-process` · svchost 의 서비스 이름 등). 덤프 창 전에 켜진 프로세스는 덤프 시점에 WMI 로 한 번 조회 |
| `collector/BlackBox/Sources/HungWindowSource.cs` · `Core/WaitChain.cs` · `Core/HangWaits.cs`(새 파일), `collector/experiments/WaitChainSpike/`(스파이크) | **새 소스 `hung-windows`**: 2초마다 보이는 창을 훑어 응답 없는 창이 있으면 그 창 스레드의 대기 사슬(`GetThreadWaitChain`)과 스레드 상태를 읽는다. 창에 아무것도 보내지 않고 제목은 읽지 않는다. 스냅샷 `hang_waits`. 읽기 전용 모드 `BlackBox --watch-hung-windows <초> --json`(실행기가 부른다) |
| `collector/BlackBox/Sources/BrowserCrashReportSource.cs`(새 파일) | **새 소스 `browser-crash-reports`** + 자동 표시 `crash-browser-report`: 세 브라우저의 보고서 폴더에 새 `.dmp` 가 생기면 표시. 파일은 열지 않는다 |
| `collector/BlackBox/Core/CrashExitCodes.cs`(새 파일), `Sources/EtwKernelSource.cs`, `Marking/MarkService.cs` | **자동 표시 `crash-exit-code`**(06:15): 네 브라우저의 프로세스가 크래시 종료 코드 셋 중 하나로 끝나면 표시. 종료 코드와 보고서 파일이 같은 사건에 같이 오면 어느 쪽이 먼저든 덤프 하나(`MarkService` 의 같은 사건 처리). 07:20 수정: 종료 코드는 유의성 점수에 쓰지 않는다(같은 사건의 등급이 표지의 순서로 갈리던 것 — 게스트 기록에서 찾았다) |
| `collector/BlackBox/Sources/EventLogSource.cs`, `Core/TriggerClassifier.cs`, `Core/EventLogTrigger.cs` | 이벤트의 `waitingOnProcess`(응답 없음 보고서 `AppHangXProc…` 의 여섯째 칸) · `reportFileAt` · `staleReport`(라이브 커널 덤프 보고에 붙은 파일이 24시간 넘게 오래됐으면 **자동 표시하지 않는다** — 자동 표시 조건을 좁힌 1건) |
| `collector/BlackBox/Marking/ForegroundSeen.cs`(새 파일), `EngineSnapshotBuilder.cs` | 스냅샷 `foreground`: 표시 순간 맨 앞에 있던 프로그램(이미 버퍼에 있던 `fgPid` 를 이름과 횟수로 요약). 이벤트 행의 `wer_event_type`(06:45 — 오류 보고의 유형 이름. 이미 이벤트 기록에 있던 값을 스냅샷 행에 옮긴다) |
| `collector/BlackBox/Hosting/CollectorHost.cs`, `Program.cs` | 옵션 `WatchHungWindows` · `WatchBrowserCrashReports` · `MarkOnCrashExitCodes` — 기본 끔, **콘솔판만 켠다**(끄는 스위치 `--no-hung-windows` · `--no-browser-crash-reports` · `--no-crash-exit-codes`). 참여자판은 그대로 |
| `collector/BlackBox.Tests/*`(새 파일 6개 + 고친 것 2개) | 수집기 시험 145 → **227개** |
| `engine/src/candidates.cpp` · `engine.cpp` · `snapshot.cpp` · `rules.cpp` · `rules_default.cpp`, `engine/include/ce/candidates.hpp` · `engine.hpp` · `snapshot.hpp`, `engine/data/rules.json`(새 점검 · 조치 · 사전 가중치), `engine/tests/test_main.cpp` | 규칙 14절 ⑫~⑲ + "멈춘 프로그램 자신" · "방금 켜진 프로세스", 진단 결과의 `follow_up`. 새 범주 `app_busy` · `wait_other`, 새 점검 `app_busy_inspect` · `wait_partner_release` · `app_hang_retry`. **`rules.json` 에 새 사전 가중치가 들어갔다**(잠정값 — 7절 11번 ①). 안내 문장 둘을 고쳤다(06:20 · 06:37). 엔진 시험 246 → **319개** |
| `engine/docs/rules_rationale.md` 14절 · 14-2절, `tool_api.md`, `snapshot_schema.md`, `engine/.gitignore`(`build-static/`) | 규칙의 근거 · 진단 결과의 새 칸(`follow_up` · `weak_evidence` 와 실행기의 관계) · 스냅샷의 새 칸. 게스트용 정적 엔진의 빌드 폴더는 커밋하지 않는다 |
| `executor/CeExec/*`(새 폴더: `Program.cs` · `Requests.cs` · `Executor.cs` · `Observer.cs` · `Loop.cs` · `WindowsOps.cs`), `executor/CeExec.Tests/*`, `executor/README.md` | **실행기 `ce-exec`** — 수집기와 별개의 프로그램. 지키는 것 11가지(`executor/README.md`). 시험 **48개**(PC 를 건드리지 않는다 — 가짜 시스템을 끼운다). **실험실 게스트 안에서만 실행했다** |
| `collector/experiments/FaultLab/*` | 시험 프로그램의 모드 `hang-wait <message\|mutex\|process>`(다른 프로그램을 기다리며 멈춤) · `hold <window\|mutex\|idle>`(상대 역할) |
| `lab/vm/guest-case.ps1` · `case.ps1` · `payload.ps1`, `lab/vm/scenarios.json`(73 → 92개), `lab/vm/plans/wait-1.json` ~ `wait-5.json`(새 파일) | 시나리오의 `partner` · `loop`(게스트 안에서 진단 → 관찰 → 조치 → 확인) · `collector_args`. 페이로드에 `engine\`(정적 링크 엔진 — **`payload.ps1` 이 다시 빌드하지 않는다**) · `exec\` |
| `eval/cases.py`(`--bundle b4`, `HELD_BACK` 에 새 칸) · `engine_rank.py` · `review_cases.py`(`victim`), `eval/agent_observe.py`(새 파일 — 방법 P2), `eval/export_prompt.py`(`--golden-b4`) | 실험용 묶음 b4, 관찰 도구 하나를 준 모델 실행, b4 의 기준 묶음 쓰기. **`export_prompt.py` 를 옵션 없이 돌리지 않는다**(제품의 지시문이 p6 로 바뀐다 — 12/3 에 한 번 그랬다) |
| `ui/wpf/CrashAnalyzer.Ai/EvidenceBundle.cs`, `ui/wpf/CrashAnalyzer.Ai.Tests/AiLibraryTests.cs` · `CrashAnalyzer.Ai.Tests.csproj` · `golden-b4/`(새 폴더) | ① 새 칸을 제품의 AI 입력(b3)에서 뺀다 — 기준 묶음 글이 글자까지 같다 ② **쓰지 않는 선택지 b4**: `Build(snapshot, EvidenceBundle.VersionB4)` 가 평가 도구의 b4 와 글자까지 같은 글을 만든다(기준 묶음 6건). **제품이 부르는 `Build(snapshot)` 은 b3 · 지시문은 p5 그대로다.** AI 라이브러리 시험 23 → **42개** |
| 실험실 페이로드 `F:\pca-vm\payload\case-payload.zip` | 12/4 02시~아침에 다섯 번 다시 만들었다: 02:52 · 05:01 · 06:11 · 06:59 · **07:23(지금 것** — 수집기 9건 + 유의성 점수 수정, 정적 엔진 06:53). 07:23 뒤에 수집기에서 바뀐 것은 주석 한 곳뿐이다. 그 전 것들은 같은 폴더의 `case-payload-20261204-0044.zip` · `-0255.zip` · `-0501.zip` · `-0611.zip` · `-0659.zip` (`payload-….json` 이 짝). Windows 10 루트는 여전히 12/3 02시의 것 |
| 저장소 밖: `F:\pca-build\patches\work-20261204-morning.patch` · `work-20261204-morning.files.txt` | 제품 묶음에 들어가는 폴더(수집기 · 엔진 · AI 라이브러리)의 **12/4 02시 전 상태 → 지금**의 패치 하나(고친 파일 29개 · 새 파일 27개)와 그 목록. **두 방향으로 쓴다**: 저장소에서 `git apply -R`(02시 전으로 되돌림 — 새 파일은 지워진다) · 빌드용 작업 트리에서 `git apply`(다음 묶음에 넣음). 두 방향 모두 `--check` 로 걸리는 것이 없음을 봤다(12/4 07:52 — 적용하지는 않았다). 기준은 빌드용 작업 트리다(그 폴더들은 02시 전까지 저장소와 글자까지 같았고 그날 밤 건드리지 않았다). `executor/` · `eval/` · `lab/` 은 제품 묶음에 들어가지 않아 목록에만 적었다 |
| 저장소 밖: `F:\pca-vm\spikes\wer-type-ablation-20261204\` | 보고서만 있는 기록 1건(`…/20261204-072825`)에서 이벤트 행의 `wer_event_type` 만 지운 사본 — 평가 문서 ⑨의 대조. 사례 폴더가 아니다 |
| 문서만 | `collector/NOTES.md` "12/4 02시~아침"(9소절), `lab/README.md` ⑮~⑱, `docs/evaluation-design-v3.md` 12/4 02시~아침(①~⑩), `docs/final-presentation-plan.md` 9.8, 이 문서 |

**12/4 낮 — 정태웅의 결정(08시) 뒤** (전부 커밋 전. 빌드용 작업 트리에는 넣었다 — 7절 15번)

| 파일 | 무엇을 |
|---|---|
| `ui/wpf/CrashAnalyzer.Ai/EvidenceBundle.cs` · `AiPrompt.cs` · `Resources/*`(`eval/export_prompt.py` 가 씀), `CrashAnalyzer.Ai.Tests/*`(`golden-b4/` 에 `*.engine.json` · `*.bundle-a4.txt`) | **제품의 AI 입력 = 묶음 b4 · 지시문 p6 · 엔진의 진단(A4)**(7절 17번). `versions.json` 에 `"input": "A4"`. 엔진 진단 부분(`[englayer]` · `[engN]` · `[engwarnN]` · `[engnoteN]`)을 C# 으로 옮겼고 숫자는 Python 이 다시 쓴 모양으로(`PyRepr` · `PyRound3`). 기준 묶음 6건에서 평가 도구와 글자까지 같다. AI 라이브러리 시험 42 → **73개** |
| `eval/export_prompt.py`(`PRODUCT_BUNDLE` · `PRODUCT_INPUT`, `--golden-b4` 가 엔진 진단과 A4 글도 씀) | 옵션 없이 돌리면 이제 **p6 · b4 · A4** 를 쓴다(그것이 제품의 판이다) |
| 빌드용 작업 트리 `ui/wpf/CrashAnalyzer.UI/AiWindow.xaml.cs` | AI 창이 평가 도구와 같은 명령(`crash_engine diagnose <스냅샷> --json`)으로 엔진의 진단을 얻어 같이 보낸다. 엔진이 돌지 못하면 기록 요약만 보내고 그렇다고 알린다 |
| 빌드용 작업 트리 `TraceFixWindow.xaml(.cs)`(새 파일), `MainWindow.xaml(.cs)`, `Services/RepoPaths.cs` | **[원인 추적 · 조치…] 창**(7절 16번): 실행기 `ce-exec loop` 를 부른다 — [먼저 살펴보기](수준 0, 아무것도 바꾸지 않음) → 수준 고르기 → [이 수준으로 실행](확인 창) → 결과 · [되돌리기] · [기록 폴더 열기]. 엔진이 확장 목록을 읽자고 하면 체크 상자로 허락을 받는다(13번). 기록 폴더 `%LOCALAPPDATA%\PcCrashAnalyzer\ce-exec\` |
| 빌드용 작업 트리 `MainWindow.xaml.cs`(`OnNewDump`) | 사용자의 표시 곁에 생긴 자동 기록(`incident_role: auto_with_user_mark`)은 자동으로 열지 않는다(19번) |
| 빌드용 작업 트리 `Services/DemoFaults.cs` | 시연 메뉴에 **사건 6 "다른 프로그램을 기다리다 멈춤"**(11번): 보조 프로그램 `PrintQueueHelper.exe hold window` → `FaultLab.exe hang-wait message 240 0 PrintQueueHelper 30` → 10초 뒤 앱이 기록. Windows 의 응답 없음 보고서는 만들지 않는다 |
| 빌드용 작업 트리 `tools/package-demo.ps1` | 묶음에 실행기(`executor\CeExec\bin\Release\net8.0-windows\ce-exec.exe`)와 `PrintQueueHelper.exe`(시험 프로그램을 다른 이름으로)를 넣는다. 자체 확인에 "실행기 수준 0 으로 예제 기록 진단 — 아무것도 실행하지 않음"을 더했다 |
| 저장소 밖: `F:\pca-build\patches\ui-20261204.patch` | 위 화면 · 묶음 파일의 변경을 송민석의 커밋(`92e5c89`) 기준으로 한 패치(줄 끝 LF — `git apply --ignore-whitespace`). 송민석이 자기 브랜치에서 볼 것 |
| `collector/BlackBox/Marking/MarkService.cs`(`RelatedMarks`, `DumpRecord.IncidentRole`), `BlackBox.Tests/RelatedMarksTests.cs`(새 파일) | **같은 사건의 표시 묶기**(19번): 덤프 둘은 그대로, 60초 안의 다른 표시를 `related_marks` 에, 역할을 `incident_role` 에 |
| `collector/BlackBox/Core/CrashExitCodes.cs`, `Sources/BrowserCrashReportSource.cs`(`Discover`), `BlackBox.Tests/CrashExitCodesTests.cs` · `CrashpadDiscoveryTests.cs`(새 파일) · `BrowserCrashReportSourceTests.cs` | **받는 범위를 넓힘**(12번): 크래시 코드 여섯 · Brave · Vivaldi · Opera · 브라우저 구조의 자식 프로세스(Electron · WebView2) — 점수 20. Crashpad 보고서 폴더를 사용자 폴더 두 단계 아래에서 찾아 같이 본다 |
| `collector/BlackBox/Core/BrowserExtensions.cs`(새 파일), `Program.cs`(`--list-browser-extensions`), `BlackBox.Tests/BrowserExtensionsTests.cs`(새 파일) | **확장 목록을 읽는 읽기 전용 모드**(13번 — 실행기가 사용자의 허락을 받은 뒤에만 부른다, 파일을 쓰지 않는다). 11:30 에 설치 시각 필드를 고침(게스트에서 찾음). 수집기 시험 222 → **264개** |
| `executor/CeExec/Observer.cs` · `Program.cs`(`--allow-observe`), `CeExec.Tests/ExecutorTests.cs` | 허락이 필요한 관찰 `browser_extensions` — 허락이 없으면 `not_allowed`, 수집기를 부르지 않는다. 실행기 시험 48 → **55개** |
| `engine/include/ce/snapshot.hpp` · `engine.hpp`, `engine/src/snapshot.cpp` · `engine.cpp`, `engine/tests/test_main.cpp` | 규칙 ⑳: 확장 사례에서 확장 목록 읽기를 청함(`needs_permission`), 읽었으면 최근 · 시각 모름의 켜진 확장을 안내에. 순위 · 확률은 그대로. 엔진 시험 319 → **329개**, 개발용 회귀 나빠진 것 0 |
| `participant/BlackBox.Participant/*`(`TrayApp.cs` · `Autostart.cs` · `ParticipantState.cs` · `Texts.cs` · csproj) | **참여자판 0.9.2 준비 — 배포하지 않음**(18번): 새 소스 · 자동 표시를 켬, 자동 실행 우선순위 7 → 4, 동의문 2판(기록하는 것 네 줄), 사용자의 표시 곁 자동 기록은 알림 생략. StudyCore 시험 90개 통과 |
| `lab/vm/guest-case.ps1`, `lab/vm/scenarios.json`(94개), `lab/vm/plans/wait-6.json`(새 파일) | 레시피 사례에서도 `ce-exec loop` 를 돌림 · `loop.allow_observe`(사용자의 허락을 실험실에서 흉내). 새 시나리오 `web-edge-ext-cpu-ask` · `-noask` |
| `engine/docs/rules_rationale.md` 14절 머리 | 사전 가중치를 고정한다는 결정(11번) |
| `tools/mk-build-patch.py` · `tools/mk-ui-patch.py`(새 파일) | 위 두 패치를 만드는 스크립트(읽기만 하고 `F:\pca-build\patches` 에만 쓴다) |
| 저장소 밖: `F:\pca-build\patches\work-20261204.patch` · `work-20261204.files.txt` | 제품 묶음에 들어가는 폴더의 **12/4 02시 전 → 지금** 패치 하나(아침의 `work-20261204-morning.patch` 를 대신한다 — 실행기 · 시험 프로그램 · AI 명령줄 도구 폴더를 더했다). 빌드용 작업 트리에 **적용했다**(11:35 — 묶음 2026.12.04.1 은 이 상태로 만들었다). 그 전 작업 트리의 상태는 `build-tree-before-20261204.diff` · `.status.txt` |
| 저장소 밖: `F:\pca-vm\spikes\wer-type-ablation-20261204\` | 평가 문서 ⑨의 대조(칸 하나를 지운 사본) |

**fltmc 결함의 범위 (12/3 02:40 실험으로 확정 — 처음 적은 "Windows 10 에서만"은 틀렸다).**
- 원인은 Windows 판이 아니라 **11/20 의 수정**이다. 그날 `fltmc` 를 `CreateNoWindow = true` 로 띄우게 바꿨다(참여자판에서 콘솔 창이 깜빡이는 문제). 그 전에는 fltmc 가
  수집기의 콘솔(UTF-8)을 물려받아 제목을 UTF-8 로 썼고, 그 뒤로는 자기만의 숨은 콘솔(한글 Windows 의 기본 CP949)에 쓴다. 수집기는 계속 UTF-8 로 읽었다.
- 확인: 한글 Windows 11 26300 복제본(`try1`)에서 **고치기 전 수집기(묶음 2026.12.03)** 를 두 가지 방법(직접 실행 / 실험실 방식 `cmd /c BlackBox.exe > log`)으로 켜고
  한 번씩 기록 → 둘 다 미니필터 15개 가운데 첫 항목이 `����`(U+FFFD 4개). **고친 수집기(2026.12.03.1)** 는 14개, 깨진 이름 0.
  스크립트: 스크래치패드 `fltmc-scope.ps1`(저장소 밖). Windows 10 19045 게스트에서도 같은 결과였다(4절).
- 그래서 깨끗한 것: 11/20 전에 빌드한 수집기로 만든 기록(실험실 Windows 11 덤프 153건은 11/15 페이로드 — 깨끗함을 확인).
  해당하는 것: **11/20 뒤에 빌드한 수집기를 한글 Windows 에서 관리자 권한으로 돌린 기록 전부** — 참여자판 0.9.1(11/27) 과 12/3 첫 묶음.
- **참여자 PC 의 실제 기록은 열어 보지 않았다(미확인).** 0.9.1 로 받은 기록이면 `engine-snapshot.json` 의 `drivers[].name` 에 `�` 가 있을 것으로 예상한다.
  11/17 에 본 "실제 PC 기록 56건"은 11/20 전이라 해당하지 않을 것이다(이것도 열어 확인한 것은 아니다).
- 엔진 쪽 방어(12/3): 이름에 U+FFFD 가 든 드라이버 항목은 읽을 때 건너뛰고 경고로 알린다(`engine/src/snapshot.cpp`). 이미 받은 기록을 다시 분석해도 가짜 후보가 생기지 않는다.

## 7. 사람이 정할 것

**정태웅이 12/4 08시에 정한 것**(아래 11~20번에 대한 답 — 그대로 옮김. 진행 상황은 0절 "12/4 08시~" 와 각 번호):
- 15 **넣는다**(12/4 02시~아침의 변경을 고정 판에).
- 16 **둘 다** — 실행기를 실험실 밖에서도 돌리고 화면에도 붙인다. **먼저 이 PC 에서.**
- 17 **넣고 · 올리고 · 넣는 방향** — AI 입력을 묶음 b4 로, 지시문을 p6 로, 엔진의 진단을 AI 입력에(A4).
- 18 참여자의 참여가 끝난 뒤 **동료 3인**에게 진행할 예정. **수집 항목이 늘어도 된다.**
- 19 같은 사건에 둘 다 표시돼도 사용자가 느낀 문제가 다를 수 있으므로 **둘 다 수집한다.** 다만 목적은 소프트웨어가 알 수 없는 정보를 예측하고 모으는 것이므로 **사용자의 표시를 먼저 처리한다.**
- 20 Claude 의 권장대로(GPU 게스트의 저장 지점은 그대로 둔다).
- 11 사전 가중치는 **고정한다 — 추가 연구 뒤 고칠 수 있다.** "기다리다 멈춘 프로그램"을 **시연에 넣는다.**
- 12 받는 범위를 **넓히는 방향.**
- 13 기본은 읽지 않는다. **브라우저(Chrome) 문제가 생겼을 때 확장 목록을 읽어도 되는지 사용자에게 묻는다.** 그것이 기술적으로 안 되면 상시 허용의 동의 내용을 알린 뒤 읽는다.

**결정 뒤에 한 것(12/4 낮 — 0절 ㉝~㊶)과 남은 것**
- 15 넣기 → 빌드용 작업 트리에 넣고(`F:\pca-build\patches\work-20261204.patch` — 아침의 `work-20261204-morning.patch` 를 대신한다, 실행기 · 시험 프로그램 포함) 묶음 **2026.12.04** 를 만들어 **이 PC 에 설치**했다.
  남은 것: 커밋 · 병합(1번), 시연 노트북에 설치 · 리허설(3절 3번), 동결과 시험용 66건(2번).
- 16 둘 다 → [원인 추적 · 조치…] 창, 이 PC 에서 한 바퀴(스크립트로 — 우리 시험 프로그램만). 남은 것: **창을 사람이 한 번 눌러 보기**(이 PC 또는 시연 노트북), 수준 2 동작(설정 변경)은 아직 판정만이다 — 원복 지점의 모양을 정해야 구현한다.
- 17 → 제품이 b4 · p6 · A4 를 보낸다. 개발용 118건 다시 잼 · 엔진이 틀린 6건 확인. 남은 것: Sonnet · Opus 로는 이 조합을 기다리다 멈춘 8건에서만 쟀다.
- 18 → 0.9.2 를 만들어 두었다(빌드 · 시험만). **배포는 참여가 끝난 뒤 정태웅이**(`tools/publish-participant.ps1 -Version 0.9.2` — 연구 설정의 열쇠와 업데이트 채널을 쓴다).
- 19 → `related_marks` · `incident_role`, 화면은 사용자의 기록을 먼저, 참여자판 0.9.2 는 곁의 자동 기록에 알림을 띄우지 않는다.
- 20 → 그대로 둔다. 11 → 고정 · 사건 6 을 시연 메뉴와 대본(4.2-b)에. 12 → 넓혔다. 13 → 허락 흐름(기술적으로 됐다 — 상시 동의는 필요 없다).
- **새로 정할 것 둘**: ① 화면의 변경(`F:\pca-build\patches\ui-20261204.patch` — AI 창 · 원인 추적 창 · 사건 6 · 묶음 스크립트)을 송민석의 브랜치에 받을지. 지금은 빌드용 작업 트리에만 있다
  ② 시연을 이 PC 의 설치본(2026.12.04)으로 할지 시연 노트북으로 할지(4절 4.1 — 권장은 노트북. 그 노트북에 2026.12.04 묶음을 설치하고 리허설).

**12/4 오후의 지시**(0절 ㊷~㊻): 커밋 · 병합 진행 → 했다(푸시는 하지 않았다). 동결 · 시험용 → "일단 실행" → 동결하고 돌리는 중. 시연 노트북 설치 · 리허설 → 이 PC 에서 추가 연구 · 발표 모의 실행 뒤.
발표 장소 = 학교 컴퓨터실(발표 컴퓨터만 씀). 화면 변경 → "옵션별로 둘다 운영" → 통합 브랜치에 병합했다(0절 ㊼). 관리자 권한은 필요하다(발표도 관리자로).

**12/4 밤의 지시**(0절 (51)): "병합 진행" → main 에 병합해 올렸다(`cc0742e`). "에이전트 방식 고려" → 평가 도구로 만들어 개발용에서 쟀다. "채점 진행중" → 사람 채점은 정태웅이 하는 중.
**12/4 밤에 생긴 것(정할 것)**:
- ㉠ **에이전트 방식(P3)을 제품에 넣을지, 넣으면 기본값(켬 · 끔)**: AI 창에 [AI 가 필요하면 원본의 일부를 더 읽게 하기]. 읽은 조각은 답 아래 목록으로 보인다. 원본 조각에는 **명령줄 · 파일 경로**가 들어 있다(사용자 폴더는 이미 `%USERPROFILE%`) — 그래서 기본값은 사람이 정한다.
  일은 도구 넷의 C# 판(약 300줄) + `ClaudeDiagnosis` 의 도구 고리(약 150줄) + 평가 도구와 같은 글인지 보는 시험. 표시 직후라면 관찰 도구(P2)를 같은 고리에 넣는 것이 다음 단계다.
- ㉡ **원본을 읽는 방법을 다시 잴 때 실험 장치의 행을 가리는 규칙**(사람이 손으로 한 것처럼 — 그 스크립트의 프로세스를 원본에서 뺀다 등). 지금은 가리지 않았고, 시험용 A2 · A2c 숫자는 그대로 두고 단서만 붙였다.

1. **커밋·병합·푸시** — **12/4 오후에 커밋 · 병합했고, 저녁에 정태웅의 "진행"으로 푸시했다(0절 ㊿).** 아래는 그 전의 글이다. 푸시는 정태웅이 정한다: `git push origin integrate/collector-engine` 과 태그 `git push origin freeze-20261204`. main 으로의 병합도 아직이다(11/16 의 0.9.0 때처럼 릴리스 기준을 main 에 둘지) **→ 12/4 밤 정태웅의 "병합 진행"으로 했다(`cc0742e`, 0절 (51)).** 커밋 메시지 규칙은 `collector: <무엇을>`.
2. **동결과 시험용 66건 실행** — **12/4 오후 "일단 실행" → 15시에 동결하고 돌렸다. 결과는 0절 ㊽ · ㊾.** 남은 것: **사람 채점 30개 — 화면이 준비돼 있다**(`eval/human/test-1/label.html`, 0절 ㊿), 정답 검사 10건(5절). 아래는 그 전의 글이다. 12/3 새벽에 정태웅이 "테스트와 API 를 모든 방향에서 허락"했지만, Claude 는 시험용을 돌리지 **않았다**.
   이유: 시험용은 한 번만 쓸 수 있고, 12/3 하루에 수집기 결함 하나와 엔진 규칙 열한 가지를 고쳤다(고친 뒤에 동결해야 한다). 더 고칠 것이 없다고 보면 지금이 동결할 때다.
   동결 전에 정할 것이 하나 더 생겼다: **AI 입력에 새 칸을 넣을지**(8번 — 지금은 뺀 상태, 즉 11/19 에 잰 입력 그대로).
   동결하겠다는 한마디가 있으면 바로 돌릴 수 있다. 어림 요금: Haiku 66건×3회 ≈ 0.36달러, Sonnet 66건×1회 ≈ 1.85달러(11/26 자료의 답 1개 요금 기준, 채점 제외).
   **주의**: 시험용 66건은 11월의 수집기로, 실험실이 "보통 미만" 우선순위로 켠 조건에서 만든 것이다(7번). 다시 만들지 않고 그대로 쓰면 그 사실을 보고에 적는다.
3. **이 PC 의 PC 블랙박스 0.9.1** 을 끌지(제품 수집기를 이 PC 에서 관리자 권한으로 써 보려면).
4. **참여자판 수정본(0.9.2)을 낼지** — 들어갈 것: ① fltmc 제목 줄 수정(6절) ② 아래 5번.
5. **(새로) 참여자판의 관리자 자동 실행 작업이 우선순위 7이다** — `participant/BlackBox.Participant/Autostart.cs` 252행 `<Priority>7</Priority>`. 실험실에서 본 대로라면 그 작업으로 켜진
   참여자판은 "보통 미만"으로 돌고, PC 가 CPU 로 꽉 찬 순간에 수집기도 같이 밀린다(실험실의 Edge 사례에서는 기록이 아예 써지지 않았다). **실제 PC 에서 확인한 것은 아니다** —
   이 PC 의 참여자판은 손으로 켠 것이라 "보통"이다. 고치려면 그 줄을 4 로 바꾸고(필요하면 `RaiseOwnPriority` 도 켜고) 0.9.2 를 낸다. 배포판이라 Claude 는 손대지 않았다.
   이미 받은 참여자 기록에 대해서는 "CPU 가 꽉 찬 구간에서 측정이 성기지 않았는지"를 한 번 세어 볼 만하다(참여자 자료는 저장소 밖 — 열지 않았다).
6. **(새로) 수집기가 자기 우선순위를 올리는 것을 제품 기본으로 둘지** — 지금 콘솔판(제품)은 기본으로 "보통 초과"다. 근거는 실험 한 번(Edge 사례에서 올리면 기록이 남고 안 올리면 안 남았다).
   게임 옆에서의 부담은 재지 않았다. 원치 않으면 `Program.cs` 의 한 줄(`RaiseOwnPriority = …`)을 `false` 로.
7. **(새로) 11월의 실험실 사례를 새 조건으로 다시 만들지** — 수집기와 넣은 문제가 둘 다 "보통 미만"에서 돈 사례들이다(개발용 약 120건, 시험용 66건).
   `web-2` 의 예전 시나리오 5건(새 조건)이 같은 답을 내는지가 첫 판단 자료다(`web-programs-study.md` 5.6). 다시 만들지 않는다면 발표에서 조건을 한 줄로 밝힌다.
8. **(새로) AI 에 보내는 근거 묶음에 "같은 이름 합계"를 넣을지** — 지금은 엔진의 근거 글(화면)에만 나오고 **AI 입력에는 없다**(제품의 AI 설명은 A3: 수집기 요약만 받고 엔진의 판단은 받지 않는다).
   넣으면 묶음 판이 b4 가 되고 지난 결과와 나란히 놓을 수 없다.
   **12/3 에 수집기가 새로 적기 시작한 칸 셋도 같은 결정이다 — 지금은 셋 다 AI 입력에서 뺀다**: `host.logical_cpus`, `modules[].signer`, `top_cpu[].cpu_prev`.
   묶음은 스냅샷의 행을 통째로 옮겨 적으므로 가만두면 새 칸이 말없이 AI 입력에 들어간다(실제로 12/3 12:19~12:40 의 A3 실행에는 논리 프로세서 수 한 줄이 들어 있었다 — 14시에 발견).
   그래서 `eval/cases.py` 의 `HELD_BACK` 과 제품의 `CrashAnalyzer.Ai/EvidenceBundle.cs` 에 "잰 뒤에 생긴 칸은 넣지 않는다"는 목록을 두었다(두 곳이 같아야 한다 — 시험이 본다).
   그 결과 옛 기록의 묶음 글은 11/16 커밋의 기준 묶음과 글자까지 같다. **수집기에 칸을 더할 때는 이 목록에도 더한다.** AI 에도 보여 주기로 하면 목록에서 빼고 b4 로 올려 개발용을 다시 잰다.
9. 발표 구성과 시연 환경 — `docs/final-presentation-plan.md` 8 · 9절. 웹 시연("Out of Memory" 탭)을 넣을지도 여기.
   **(12/4) 발표용 모션그래픽의 제작 프롬프트**: `docs/motion-graphics-prompt.md`(정태웅 요청으로 작성 — 장면 11개 + 영상 생성 AI 용 4개. 색 · 글꼴은 11/26 자료의 것). 어느 도구로 만들지, 어느 장면까지 만들지는 정하지 않았고 **만든 영상은 아직 없다.**
   숫자는 11/20 · 11/26 자료에 이미 나간 것만 썼다(12/3~12/4 의 개발용 숫자는 넣지 않았다).
10. **(새로, 12/3 오후) 화면이 엔진의 "근거 부족"을 보여 주게 할지** — 지금 제품 화면은 엔진의 경고(`warnings`)를 어디에도 보여 주지 않는다. 그래서 아무 문제 없는 기록도
    "가장 의심되는 원인 45% Microsoft Defender"로 보인다. 엔진이 같은 조건을 값(`weak_evidence`)으로 내게 했고(엔진 쪽 — 끝남), 화면이 그 값을 쓰는 **제안안**을 만들어
    캡처했다(화면 쪽 — 제안일 뿐, 설치본에는 없다). 전 · 후 그림과 이 표시가 뜨는 범위(문제 없는 29건 중 28건, 범인 있는 107건 중 16건)는 `docs/final-presentation-plan.md` 9.6.
    UI 는 송민석의 브랜치 것이라 글귀와 채택 여부는 팀이 정한다. 넣으려면 `git apply F:\pca-build\patches\ui-weak-evidence-20261203.patch`, 빼려면 같은 명령에 `-R`
    (빌드용 작업 트리에는 지금 **빠져 있다**).
    **오후에 더 급해졌다** — 같은 기록(아무 문제 없이 Chrome 만 열어 둔 12/3 13:46 기록)의 전 · 후 그림:
    지금 설치본(.5)은 "가장 의심되는 원인 **63%** Microsoft Defender · 소프트웨어 **주의**"(`F:\pca-vm\shots\product-web\v5\chrome-open-nofault-63.png`),
    제안안은 "근거가 부족해요 · 63% · 정황뿐" + 노란 안내 줄(`…\proposal-weak\chrome-open-nofault-63.png`). 몫이 45% 에서 63% 로 커진 까닭은 최근 설치 이력이 없으면 후보가 줄기 때문이다
    (`web-programs-study.md` 5.6) — 실제 PC 의 보통 상태가 그렇다.
    **제안안도 바꾸지 않는 것**: 두 그림 모두 오른쪽의 첫 점검은 "백신 실시간 감시 일시 중지 → Microsoft Defender"다. 근거가 없을 때 첫 점검으로 무엇을 권할지는 엔진의 점검 계획 쪽 결정이고 손대지 않았다.
    **12/4 01:05 에 다시 셈**(개발용 156건): 표시는 문제 없는 PC 29건 중 28건, 범인 있는 123건 중 20건(그중 16건은 범인 1순위)에 뜬다. **엔진이 1순위를 놓친 4건(밤의 확장 사례 2건 포함)은 전부 그 20건 안에 있다** — 표시가 꺼진 103건은 모두 1순위.
    같이 잰 것: 화면이 보여 주는 숫자(몫)는 맞힌 사례와 문제 없는 PC 를 잘 가르지 못한다(가르는 정도 0.71 — 맞힌 119건 중 84건의 몫이 문제 없는 PC 의 최대 65% 이하). 엔진이 이미 내는 다른 값 `confidence` 로는 0.98 이다.
    화면이 "얼마나 확실한가"에 어느 값을 쓸지도 이 결정에 붙는다(`docs/final-presentation-plan.md` 9.6 끝 — 개발용에서 본 성질이고 발표 숫자가 아니다).
11. **멈춤 사례 — 12/4 에 만든 것 · 잰 것 · 남은 결정** (12/3 오후에 적은 "첫 점검이 '멈춘 프로그램 자신을 끝내라'로 나온다 — 새 숫자가 필요해 손대지 않았다"는 12/4 02시~아침에 풀었다)
    - **만든 것**: 수집기의 `hung-windows`(응답 없는 창의 대기 사슬 · 창 스레드의 상태)와 이벤트의 `waiting_on`. 엔진 규칙 H1 · H2 · H3 와 멈춘 프로그램 자신(`app_self` — 첫 점검 `app_hang_retry`, 사람이 하는 점검).
      기다리던 상대가 있으면 첫 점검이 `wait_partner_release`(조치 `stop_process:<상대>`, 수준 1)다. 약한 진단에는 `follow_up`(확인한 것 / 더 읽을 것)이 붙고, 실행기 `ce-exec` 가 그것을 읽어 온다.
    - **잰 것**(개발용 · 실험실): 다른 프로그램을 기다리다 멈춘 기록 8건에서 엔진 1순위 = 기다리게 한 상대 8건(46~54%, 약한 진단 아님). 혼자 멈춘 프로그램은 창 스레드의 상태가 적힌 기록에서 자기 자신 56.3 · 64.3%(약한 진단 아님, 게스트 2대).
      창 감시가 꺼진 수집기(참여자판의 상태)에서도 Windows 의 응답 없음 보고서만으로 상대가 1순위였다(45.9%, 게스트 1건). 게스트에서 끝까지 돌린 것은 0절 ㉙, 모델은 ㉚.
    - **남은 결정**: ① 새 사전 가중치(`freeze.app_self` · `freeze.wait_other` · `slow.wait_other` · `freeze.app_busy` 0.08, `slow.app_busy` 0.10)와 근거의 눈금은 다른 범주와 같은 자리에 둔 **잠정값**이다 — 그대로 고정할지
      ② 시연 메뉴에 "기다리다 멈춘 프로그램"(사건 6)을 넣을지(`docs/final-presentation-plan.md` 9.8) ③ 대기 사슬이 따라가지 않는 기다림(COM 호출 · 파일 · 네트워크 응답)을 다음에 어떻게 읽을지 —
      COM 은 Windows 가 주는 길이 있고(콜백 등록) 아직 쓰지 않았다. 나머지는 창 스레드의 상태(`thread_seen`)까지만 적힌다(`collector/NOTES.md` "12/4 02시~아침" 2 · 3번).
12. **브라우저 크래시의 자동 감지 — 12/4 에 넣었다. 남은 결정은 "어느 판에 켤지"와 "받는 범위"** (12/3 의 스파이크 기록은 `collector/NOTES.md` 12/3 오후 · 밤)
    - **만든 것**: ① 소스 `browser-crash-reports` — Chrome · Edge · Firefox 의 보고서 폴더를 5초마다 목록으로 보고(감시가 아니라 주기적 목록으로 정했다) 새 파일이 생기면 자동 표시한다.
      적는 것은 브라우저 · 새 파일 수 · 가장 큰 것의 크기 · 만든 시각뿐이고 파일은 열지 않는다 ② 자동 표시 `crash-exit-code` — 네 브라우저(Chrome · Edge · Firefox · 웨일)의 프로세스가
      실험실 기록에서 본 크래시 종료 코드 셋 가운데 하나로 끝나면 표시한다(이미 버퍼에 있던 값이다). 두 표지가 같은 사건에 같이 오면 덤프는 하나다.
    - **잰 것**: 게스트에서 단축키 없이 — Chrome · Firefox · Edge 탭 크래시: 보고서 파일이 생긴 지 0.6 · 2.8 · 1.0초 뒤 표시, 대상 = 그 브라우저(각 1회). 보고서를 남기지 않는 웨일의 탭 크래시 · 탭 메모리 부족과 Edge 의 탭 메모리 부족도 종료 코드로 단축키 없이 기록됐다
      (덤프 하나씩, 엔진 1순위 = 그 브라우저 85.0 · 85.0 · 78.7%). 두 표지가 같이 온 네 번은 모두 덤프 하나였고 어느 쪽이 먼저 올지는 정해져 있지 않았다(Chrome · Edge 는 보고서 파일, Firefox 는 종료 코드).
      대조(Chrome 을 평소처럼 쓰고 닫음)에서는 자동 표시 0건(`lab/README.md` ⑱). **아침에 찾아 고친 결함**: Firefox 의 탭 크래시가 종료 코드로 먼저 기록되면 유의성이 20 · `hidden` 이었다 — 고친 뒤 게스트에서 30 · `minor`.
      종료 코드 조건의 근거: 개발용 197건을 다시 읽으면 브라우저 크래시 · 메모리 부족 기록 24건 중 20건에 그 코드가 있고, 그 밖의 173건(문제 없는 PC 34건 포함)에는 0건이다.
    - **남은 결정**: ① 제품 묶음의 다음 판 · 참여자판에 켤지(15 · 18번) ② 받는 코드 셋 · 브라우저 넷을 넓힐지 — 같은 구조의 다른 프로그램(Electron 계열)과 다른 예외 코드는 재지 않아 받지 않는다
      ③ 프로필이 여럿이거나 휴대용 설치일 때의 폴더 위치, Windows 종료 · 로그오프 때 브라우저 프로세스가 남기는 코드는 재지 않았다 ④ 사용자의 표시가 자동 표시 몇 초 뒤에 오면 덤프가 둘 생긴다(19번).
13. **확장 프로그램 사례 — 12/4 에 고쳤다. 남은 결정은 "확장의 이름"과 "AI 입력"** (12/4 새벽에 적은 "엔진이 2건 중 2건 틀린다 — 고정 날에 넣지 않는다"는 정태웅의 방향에 따라 02시~아침에 넣었다)
    - **만든 것**: 수집기가 프로세스 줄에 `role`(탭 · 확장 · 그래픽) · `parent` · `started_sec_before_mark` 를 적는다(명령줄에서 정해진 낱말만 꺼낸다). 엔진 규칙 `app_busy` · E4 · F1 —
      프로세스 하나가 코어 하나를 계속 쓰면 그 프로그램을 "프로그램 안에서 끝나지 않는 작업"으로 올리고, 첫 점검이 "Chrome 을 끄라"가 아니라 **"그 프로그램 안에서 CPU 를 쓰는 것을 찾아 그것만 끄기"** 가 된다.
    - **잰 것**(개발용): 새 수집기의 기록 6건 — 2 · 4 CPU 게스트에서 1순위(41.0 · 34.7%, "msedge 의 확장 프로그램"), 사용자가 Edge 를 지목한 2건 55.6 · 62.9%. 8 CPU 게스트의 지목 없는 1건은 03:28 에 2순위였고(29.8% 대 백신 31.5%),
      "표시한 순간 쓰고 있던 프로그램"을 읽는 규칙 F1 을 더한 뒤 같은 게스트에서 다시 만든 기록(06:40)은 **1순위 44.3%**(약한 진단 아님 — `lab/README.md` ⑰). 모델(답을 알려 주지 않는 사례): 지금 제품의 입력으로 Haiku 3번 중 1 · Sonnet 3번 중 2 → `role` 이 든 입력으로 5번 중 5 · 3번 중 3.
    - **남은 결정**: ① **어느 확장인지** — 명령줄에는 없다. 읽을 곳은 정해져 있다(브라우저 프로필의 확장 목록). 읽으면 "이 사용자가 설치한 확장 목록"이 기록에 남으므로, 설치된 프로그램 목록과 같은 수준의 정보로 볼지(`CLAUDE.md` 원칙 6)를
      정태웅이 정한다. 그 전까지 제품의 안내는 "브라우저 작업 관리자에서 CPU 가 높은 줄"이다 — 그 화면이 확장의 이름을 보여 준다 ② 새 칸을 AI 입력에 넣을지(17번) ③ `app_busy` 의 눈금(잠정값 — 11번 ①과 같이).
14. **(새로, 12/4 새벽) 12/4 에 고친 수집기 코드(모듈 목록)를 둘지 되돌릴지** — 빌드 고정을 계획한 날에 Claude 가 넣은 수집기 변경이다(6절 "밤 ~ 12/4 새벽" 첫 줄, 자세한 것은 `collector/NOTES.md` 12/4 새벽).
    - **두는 쪽의 근거**: 11월부터 있던 결함이고(멈춤 기록 11건 중 4건이 30개 중 6개), 빠지는 것에 프로그램 자신의 DLL 이 들어 있었다. 단위 시험 16개 + 저장된 덤프 218개 재생(대상이 있는 134건 중 바뀐 것 6건 — 전부 설명됨, 나머지는 글자까지 같음).
      게스트에서 덧붙이는 경로가 실제로 돈 것을 1회 봤다(Blender: 40 + 20 = 60개, 덤프 1.00초).
    - **되돌리는 쪽의 근거**: ① 고정 날의 변경이다 ② 그 4건에서 **엔진의 답은 달라지지 않는다**(빠진 것이 Microsoft 런타임과 자기 부품이라) — 급하지 않다 ③ 게스트에서 "6 → 30"을 직접 다시 보지 못했다(그 타이밍이 다시 나오지 않았다)
      ④ **값이 하나 있다**: 제 폴더에 남의 라이브러리를 수십 개 싣는 프로그램은 목록이 길어질수록 엔진의 몫이 묽어진다 — 같은 Blender 기록에서 40개일 때 `blender.exe` 11.2%(후보 39), 60개일 때 7.7%(후보 56). 순위는 1위 그대로다.
      이것은 고치기 전부터 있던 엔진 쪽 약점이고(규칙 문서 13절 끝의 "Blender" 줄) 개발용 156건 중 2건뿐이지만, 화면의 숫자가 더 작아진다 ⑤ PID 를 아는 크래시에서 프로세스가 5분보다 오래 켜져 있던 경우의 처리도 바뀌는데 그 경우는 실험실 기록에 없어 **코드와 단위 시험으로만** 확인했다.
    - **되돌리는 법**: 저장소에서 `git apply -R F:\pca-build\patches\collector-last-modules-20261204.patch` + `collector/BlackBox.Tests/LastModulesTests.cs` 삭제. 빌드용 작업 트리(`F:\pca-build\product`)에서도 같은 두 가지.
      실험실 페이로드는 `F:\pca-vm\payload\case-payload-20261203-1412.zip` 을 `case-payload.zip` 으로(또는 `payload.ps1 -Force`). 00:44 뒤에 만든 개발용 3건(`office1-hang/20261204-004738` · `-005720`, `dev1-real-blender-bgscene/20261204-005154`)은 새 수집기의 기록이라는 것을 적어 둔다(되돌려도 지울 필요는 없다 — 멈춤 2건은 예전 출력과 같은 모양이고, Blender 1건만 `source` 칸이 있다).
    - Claude 의 의견: 둔다 — 다만 **이 PC 의 설치본(.5)은 그대로 두고**, 시연 노트북에 올릴 묶음을 만들 때 함께 넣는다(그 묶음으로 시연 대본을 한 번 돌려 본 뒤에). 시험용 66건은 11월의 수집기로 만든 기록이라 이 변경과 무관하다.
15. **(새로, 12/4 아침) 12/4 02시~아침의 변경을 고정 판에 넣을지** — 수집기 9건 · 엔진 규칙 열 가지 · 실행기(새 프로그램) · AI 라이브러리의 b4(쓰지 않는 선택지). 14번과 같은 종류의 결정이고 범위가 훨씬 크다(6절 "12/4 02시~아침").
    - **넣는 쪽의 근거**: 개발용 회귀에서 나빠진 것 0(06:57, 189건: 범인 있는 156건 중 1순위 150 · 3순위 안 151, 05:30 과 맞대어 좋아진 것 0 · 나빠진 것 0 — 1순위가 아닌 6건의 내역은 `engine/docs/rules_rationale.md` 14-2절 끝).
      새 규칙의 대부분은 새 칸이 있는 기록에서만 걸린다 — 옛 기록의 답은 4건(전부 좋아진 쪽)만 바뀐다. 참여자판은 한 줄도 바뀌지 않았다. 새 소스와 자동 표시는 스위치로 끌 수 있다(`--no-hung-windows` · `--no-browser-crash-reports` · `--no-crash-exit-codes`).
      시험: 수집기 227 · 엔진 319 · 실행기 48 · AI 라이브러리 42개 통과.
    - **빼는 쪽의 근거**: ① 고정을 계획한 날의 변경이다 ② 눈금 · 사전 가중치가 잠정값이고, 규칙을 **이 사례들을 보며** 만들었다(개발용 숫자는 발표 숫자가 아니다) ③ 실제 PC 에서 돌려 본 것은 스파이크뿐이다 —
      새 소스가 든 수집기를 이 PC 에 설치해 하루 써 본 적이 없다 ④ 자동 표시가 둘 늘었다(브라우저) — 실사용에서 얼마나 자주 뜨는지는 모른다.
    - **시험용 66건과의 관계**: 시험용은 11월의 수집기로 만든 기록이라 새 칸이 없다. 그 기록에도 걸리는 것은 `app_busy`(⑫) · E4 의 (가) · 멈춘 프로그램 자신 · 방금 켜진 프로세스 넷이다.
      **넣든 빼든 정한 뒤에 동결하고 한 번에 돌린다**(2번).
    - **되돌리는 법**(제품 묶음에 들어가는 폴더 — 수집기 · 엔진 · AI 라이브러리): 저장소에서 `git apply -R F:\pca-build\patches\work-20261204-morning.patch`. 고친 파일은 12/4 02시 전의 글로 돌아가고 새 파일은 지워진다(12/4 새벽의 모듈 목록 수정은 그 전의 것이라 남는다 — 14번). 무엇이 들어 있는지는 같은 폴더의 `work-20261204-morning.files.txt`. `--check` 로 걸리는 것이 없음을 봤다(적용하지는 않았다).
    - **빌드용 작업 트리(`F:\pca-build\product`)는 건드리지 않았다** — 이 PC 의 설치본(.5)과 같은 상태다(12/4 02시 전까지 저장소의 수집기 · 엔진 · AI 라이브러리와 글자까지 같았다). 넣기로 정하면
      그 폴더에서 `git apply F:\pca-build\patches\work-20261204-morning.patch`(같은 패치의 정방향 — `--check` 통과). 그 뒤 묶음을 만들면 들어간다. 실행기(`executor/`)는 묶음 스크립트에 아직 없다 — 넣으려면 `tools/package-demo.ps1` 에 한 단계를 더해야 한다(16번).
16. **(새로) 실행기를 실험실 밖에서 돌릴지, 화면에 붙일지** — `ce-exec` 는 지금까지 **실험실 게스트 안에서만** 실행했다(이 PC 에서 실행한 적 없다). 아는 동작은 하나(프로세스 끝내기 — 수준 1)이고 수준 2 는 판정만, 수준 3 은 실행하지 않는다.
    정할 것: ① 시연 노트북에서 실제로 돌릴지, 게스트에서 찍어 둔 전 · 후 화면과 로그를 보여 줄지(`docs/final-presentation-plan.md` 9.8) ② 화면에 "조치 수준 고르기 · 엔진이 더 읽자고 한 것 · 실행 결과"를 붙일지 —
    UI 는 송민석의 브랜치다. 지금은 명령 한 줄(`ce-exec loop …`)과 결과 파일(`loop.json`)이다 ③ 수준 2 의 동작(백신 예외 등록 등)을 실제로 구현할지 — 설정을 바꾸는 일이라 원복 지점의 모양부터 정해야 한다.
17. **(새로) AI 입력을 묶음 b4 로 올릴지 — 그리고 엔진의 진단을 AI 입력에 넣을지** — 8번의 연장이다. 12/4 에 생긴 칸(종류 · 대기 사슬 · 창 스레드 상태 · 맨 앞 프로그램 · 기다리던 상대 · 보고의 유형 · 재보고 표시)은 지금 제품의 AI 입력(b3)에서 **빠져 있다**.
    - **잰 것**(개발용, `docs/evaluation-design-v3.md` 12/4 02시~아침 ③ · ⑧ · ⑨): 기다리다 멈춘 사례 5건 b3 30번 중 0 → b4 30번 중 30. 확장 사례 Haiku 3번 중 1 → 5번 중 5.
      **b3 인 채로 두면 생기는 일**: 엔진이 맞힌 기록(8건 모두 상대가 1순위)에서 AI 설명은 다른 프로그램을 가리킨다 — 화면의 두 답이 어긋난다. 엔진의 진단을 같이 줘도(A4) 근거 칸이 없으면 Haiku 는 21번 중 2번만 따랐고, 근거 칸을 같이 주면(A4 · b4) 세 모델 40번 전부 상대를 짚었다.
      보고서만 있는 기록 1건은 b4 만으로는 Haiku 가 못 맞히고(3번 중 0) 엔진의 진단을 같이 줘야 맞혔다(3번 중 3). 그 뒤 보고의 유형 이름을 이벤트 행에 넣자(수집기 9번) 같은 종류의 새 기록에서 **b4 만으로 Haiku 10번 중 10번**이 됐다 — 같은 기록에서 그 칸만 지우면 10번 중 4번이다(⑨).
    - **만든 것**: 제품 쪽 b4 — `ui/wpf/CrashAnalyzer.Ai/EvidenceBundle.cs` 의 `Build(snapshot, EvidenceBundle.VersionB4)`. 같은 스냅샷에서 평가 도구의 b4 와 글자까지 같다는 시험이 있다(`golden-b4`, 기준 묶음은 `eval\export_prompt.py --golden-b4` 가 쓴다).
      **제품이 부르는 `Build(snapshot)` 은 b3 그대로다** — 설치본도 화면도 바뀌지 않았다.
    - **남은 결정**: ① b4 로 올릴지 — 올리는 일은 화면의 한 줄(`AiWindow.xaml.cs` 의 `EvidenceBundle.Build(…)` 에 판을 넘김 — 송민석의 브랜치)과 `versions.json` 이다. 올리면 11/19 의 결과와 나란히 놓을 수 없고 개발용을 b4 로 다시 재야 한다(어림 2~4달러)
      ② 지시문 p5 → p6 도 같이 올릴지(11/19 부터 미정 — 12/4 의 모델 실행은 전부 p6 다) ③ 엔진의 진단을 AI 입력에 넣을지(A4) — 11월에는 차이가 보이지 않아 넣지 않았다. 위 8건은 넣는 쪽의 자료이고, 엔진이 틀린 기록에서 모델이 따라 틀리는지는 이번에 재지 않았다.
18. **(새로) 참여자판에 무엇을 넣을지** — 참여자판(PcBlackBox 0.9.1)은 손대지 않았다. 갈래가 둘이다:
    ① **다시 빌드만 하면 들어가는 것**(새로 수집하는 항목이 없다 — 이미 받던 이벤트 기록 · 프로세스 목록에서 읽는 칸): 이벤트의 `waiting_on` · `stale_report` · `wer_event_type`, 스냅샷의 `foreground`(프로세스 이름과 횟수뿐, 창 제목은 읽지 않는다), 프로세스의 `role`(명령줄에서 정해진 낱말만).
    `foreground` 는 "표시한 순간 무엇을 쓰고 있었나"라서 동의서의 문장과 맞는지 한 번 본다 ② **스위치를 켜야 하는 것**(수집 항목이 늘어난다): `hung-windows`(응답 없는 창을 2초마다 훑음) · `browser-crash-reports`(폴더 목록) · `crash-exit-code`(자동 표시가 늘어난다 — 참여자판의 화면은 등급 `hidden` 을 알리지 않으므로 아침의 유의성 수정이 같이 들어가야 한다).
    4 · 5번(0.9.2 를 낼지)과 같이 정한다.
19. **(새로) 자동 표시와 사용자의 표시가 같은 사건에 둘 다 올 때** — 게스트에서 본 것: 탭이 죽자 수집기가 스스로 표시했고 7초 뒤 사용자의 표시가 왔다 → **덤프 둘**(`…-crash-browser-report` · `…-manual`, 둘 다 `chrome.exe` · `app_crash`).
    수집기는 사용자의 표시를 자동 표시에 합치지 않는다(사용자가 고른 증상 · 프로그램이 실리는 기록이라 묻히면 안 된다). 정할 것: 화면이 두 기록을 한 사건으로 묶어 보여 줄지, 수집기가 사용자의 표시를 직전 자동 표시의 덤프에 "사용자도 표시함"으로 적을지.
20. **(새로) 실험실 GPU 게스트의 저장 지점에 든 11/12 덤프 파일** — design1 · video1 의 복제본은 부팅 때마다 그 파일을 다시 보고한다(`lab/README.md` ⑰). 수집기를 고쳐 이제 자동 표시는 되지 않는다(게스트 2대에서 확인 — `kernel-live` 덤프 없음, 멈춤 보고가 제 덤프를 가졌다).
    파일을 지우고 저장 지점을 다시 만들지는 정하지 않았다 — 지우면 11월의 GPU 게스트 기록과 조건이 달라진다.

## 8. 지켜야 할 것 (요약 — 원문은 `CLAUDE.md` 와 각 문서)

- 수집기는 읽기 전용, 분석 금지, 기록 전에는 디스크에 쓰지 않는다. 실패는 `unavailable` 로 적는다. 모르는 Windows API 는 추측하지 않는다.
- 조치는 사용자가 고른 수준까지만. API 키는 제품에 넣지 않는다.
- 실행기(`ce-exec`)는 실험실 밖에서도 돈다(7절 16번 결정). 이 PC 에서 실행한 대상은 **우리 시험 프로그램뿐**이다(`executor/README.md` "이 PC 에서"). 실제 프로그램에 대해 수준 1 이상을 처음 쓸 때는 [먼저 살펴보기](수준 0)로 할 일을 본 뒤에. 실행기의 코드는 `collector/` 밖(`executor/`)에 둔다(수집기는 읽기 전용).
- 새 소스(`hung-windows` · `browser-crash-reports`)와 자동 표시 `crash-exit-code` 는 콘솔판과 **참여자판 0.9.2**(배포 전)에서 켠다. 참여 중인 PC 의 0.9.1 은 건드리지 않는다. 0.9.2 는 동의문 2판이라 업데이트한 PC 도 다시 동의를 받는다.
- 브라우저 확장 목록은 **사용자의 허락이 있을 때만** 읽는다(7절 13번) — 실행기의 `--allow-observe browser_extensions`. 이 PC 의 실제 프로필은 읽지 않았다(실험실 게스트에서만).
- 제품의 AI 입력은 `versions.json` 이 정한다 — 지금 p6 · b4 · A4(7절 17번). `eval\export_prompt.py` 를 옵션 없이 돌리면 그 파일들을 다시 쓴다(판을 바꿀 때만 — 바꾸면 `PRODUCT_BUNDLE` · `PRODUCT_INPUT` · `prompts.PROMPT_VERSION` 을 같이 보고 개발용을 다시 잰다). 기준 묶음만 새로 쓸 때는 `--golden` · `--golden-b4`.
- 엔진을 고친 뒤 실험실을 돌리려면 정적 엔진(`engine\build-static`)을 먼저 빌드한다 — `payload.ps1` 은 다시 빌드하지 않는다. 평가의 A4 실행이 도는 동안 `engine\build\Release` 를 다시 빌드하지 않는다(요청마다 그 실행 파일을 부른다).
- 유료 호출은 `eval/ledger.py` 를 거친다(단계 한도, 80% 에서 멈춤). 시험용 폴더(`F:\pca-vm\cases-test`)는 12/4 15시에 동결하고 한 번 쓴다 — **그 결과를 보고 지시문 · 규칙 · 채점표 · 묶음을 고치지 않는다**. 고치면 그 뒤의 숫자는 시험용 숫자가 아니다.
- 호스트에서 수집기·크래시·가상 머신 작업을 하기 전에 게임·안티치트 프로세스가 없는지 따로 확인한다. 호스트의 프로그램(게임)에 자동 입력을 보내지 않는다.
- 가상 머신이 두 대 이상 돌 때 잰 시간은 어디에도 쓰지 않는다(`clone.ps1` 의 규칙). 12/3 새벽의 세션들은 두세 대가 함께 돌았다(밤 ~ 12/4 새벽의 것은 전부 한 번에 한 대).
- 게스트에서 브라우저의 "크래시 보고서 보내기"를 켜는 실험은 **게스트의 네트워크 어댑터를 먼저 끈다**(실험실 덤프가 제조사로 전송되지 않게). 끝나면 복제본을 저장 지점으로 되돌린다(`lab/README.md` ⑪).
- 모델 답 1회짜리 결과를 "맞혔다"로 적지 않는다 — 사용자의 표시가 답을 이미 적은 사례인지 먼저 가르고, 답을 알려 주지 않는 사례는 여러 번 묻는다(12/4 새벽: 1회 "1순위" → 5회 중 3회).
- 참여자 자료와 그 분석은 저장소 밖에 둔다. 실험실 게스트 암호는 출력·커밋하지 않는다.
- `*.dmp`, `*.etl`, `logs/`, `dumps/` 는 커밋하지 않는다. 커밋 메시지는 `collector: <무엇을>`.

## 9. 자주 쓰는 명령 (12/3 에 실제로 돌린 것)

```powershell
# 엔진: 빌드와 시험 (engine 폴더에서 시험 실행)
& "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe" --build engine\build --config Release
cd engine; .\build\Release\ce_tests.exe data; cd ..
# 수집기 시험 (.NET 8 런타임이 없는 PC)
$env:DOTNET_ROLL_FORWARD='LatestMajor'; & "C:\Program Files\dotnet\dotnet.exe" test collector\BlackBox.Tests
# 옛 기록을 지금 수집기의 요약 규칙으로 다시 계산 → 엔진만 돌려 순위 표 → 고치기 전 결과와 비교
eval\.venv\Scripts\python.exe eval\replay.py F:\pca-vm\cases
eval\.venv\Scripts\python.exe eval\engine_rank.py F:\pca-vm\cases --json after.json
eval\.venv\Scripts\python.exe eval\engine_rank.py --compare before.json after.json
# 제품의 AI 설명(A3: 수집기 요약 + 모델, 엔진 판단 없음) — 유료. 먼저 --dry-run
eval\.venv\Scripts\python.exe eval\run_single.py --cases F:\pca-vm\cases --condition A3 --model claude-haiku-5-5 --phase supp --set eval\sets\dev-1203.txt --dry-run
# 실험실: 페이로드(수집기) 다시 만들기 → 사례 하나 → 세션
powershell -ExecutionPolicy Bypass -File lab\vm\payload.ps1 -Force
powershell -ExecutionPolicy Bypass -File lab\vm\case.ps1 -Name office1 -From bundle-office -Scenario web-chrome-tab-oom
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\web-2.json -Hours 2.5 -OnlyPlanVms
# (12/4) 사례 하나만 여러 번 묻기 — 유료. 먼저 --dry-run
eval\.venv\Scripts\python.exe eval\run_single.py --cases F:\pca-vm\cases --condition A3 --model claude-haiku-5-5 --phase supp --set eval\sets\dev-1203c.txt --only web-edge-ext-cpu/ --reps 4 --dry-run
# (12/4) 웹 페이지 꾸러미(실험용 확장 포함) 다시 만들기
powershell -ExecutionPolicy Bypass -File lab\vm\packages.ps1 -Only web-pages -Force
# (12/4 02시~아침) 실행기 시험 · AI 라이브러리 시험 · 게스트용 정적 엔진 · 페이로드 (엔진을 고쳤으면 정적 엔진을 먼저 — payload.ps1 은 다시 빌드하지 않는다)
$env:DOTNET_ROLL_FORWARD='LatestMajor'; & "C:\Program Files\dotnet\dotnet.exe" test executor\CeExec.Tests\CeExec.Tests.csproj
$env:DOTNET_ROLL_FORWARD='LatestMajor'; & "C:\Program Files\dotnet\dotnet.exe" test ui\wpf\CrashAnalyzer.Ai.Tests\CrashAnalyzer.Ai.Tests.csproj
& "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe" --build engine\build-static --config Release --target crash_engine
powershell -ExecutionPolicy Bypass -File lab\vm\payload.ps1 -Force
# (12/4) 한 바퀴 — 실험실 게스트 안에서만 돌렸다. 이 PC 에서 실행하지 않는다(7절 16번)
#   ce-exec loop --snapshot <덤프>\engine-snapshot.json --engine crash_engine.exe --collector BlackBox.exe --level 1 --out <폴더>
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\wait-3.json -Hours 2 -OnlyPlanVms
# (12/4) 실험용 묶음 b4 로 묻기 · 엔진의 진단을 같이 주기(A4) · 관찰 도구 하나를 준 모델(P2) — 유료. 먼저 --dry-run
eval\.venv\Scripts\python.exe eval\run_single.py --cases F:\pca-vm\cases --condition A3 --model claude-haiku-5-5 --phase supp --bundle b4 --only hang-wait --reps 3 --dry-run
eval\.venv\Scripts\python.exe eval\run_single.py --cases F:\pca-vm\cases --condition A4 --model claude-haiku-5-5 --phase supp --bundle b4 --only hang-wait --reps 3 --dry-run
eval\.venv\Scripts\python.exe eval\agent_observe.py --cases F:\pca-vm\cases --only loop-observe-wait --model claude-haiku-5-5 --phase supp --reps 3 --dry-run
# (12/4) 실험용 묶음 b4 의 기준 묶음만 다시 쓰기(제품의 지시문 · b3 기준 묶음은 건드리지 않는다). 옵션 없이 돌리지 않는다
eval\.venv\Scripts\python.exe eval\export_prompt.py --golden-b4
# (12/4 낮) 저장소의 제품 폴더(수집기 · 엔진 · AI 라이브러리 · 실행기 · 시험 프로그램)를 빌드용 작업 트리에 맞추기 — 앞서 넣은 것을 빼고 새로 만든 패치를 넣는다
git -C F:\pca-build\product apply -R F:\pca-build\patches\applied-to-build-tree-20261204.patch
eval\.venv\Scripts\python.exe tools\mk-build-patch.py     # F:\pca-build\patches\work-20261204.patch (+ .files.txt): 빌드용 작업 트리 → 저장소. 화면 패치는 tools\mk-ui-patch.py
git -C F:\pca-build\product apply F:\pca-build\patches\work-20261204.patch
copy F:\pca-build\patches\work-20261204.patch F:\pca-build\patches\applied-to-build-tree-20261204.patch
git apply -R --check F:\pca-build\patches\work-20261204.patch          # 저장소에서: 12/4 02시 전으로 되돌릴 수 있는지만 본다
# (12/4 낮) 묶음 만들기 — 빌드용 작업 트리에서. 실행기 · 보조 프로그램(PrintQueueHelper) 포함, 자체 확인에 실행기 수준 0
cd F:\pca-build\product; powershell -ExecutionPolicy Bypass -File tools\package-demo.ps1 -Version 2026.12.04.1 -DemoKit
# 이 PC 에 설치(기록 · 키는 남는다). 되돌리려면 앞 판 폴더의 Install.bat
powershell -ExecutionPolicy Bypass -File F:\pca-build\product\dist\PcCrashAnalyzer-2026.12.04.1-win-x64\Install.ps1
# (12/4 낮) 제품의 AI 입력 파일(p6 · b4 · A4)과 기준 묶음 다시 쓰기 → AI 라이브러리 시험
eval\.venv\Scripts\python.exe eval\export_prompt.py
eval\.venv\Scripts\python.exe eval\export_prompt.py --golden-b4
# (12/4 낮) 실험실: 같은 사건의 표시 둘 · 확장 목록 허락 있음 / 없음
powershell -ExecutionPolicy Bypass -File lab\vm\session.ps1 -Plan lab\vm\plans\wait-6.json -Hours 1 -OnlyPlanVms
# (12/4 낮) 실행기 — 허락이 필요한 관찰
#   ce-exec loop --snapshot <s> --engine crash_engine.exe --collector BlackBox.exe --level 0 --out <폴더> --allow-observe browser_extensions
#   BlackBox.exe --list-browser-extensions edge --json      (읽기 전용, 파일을 쓰지 않는다 — 실행기가 허락을 받은 뒤에 부른다)
```

12/3 에 쓴 일회용 스크립트와 중간 결과(순위 표, 비교 스크립트)는 저장소 밖 세션 스크래치패드에 있었고 **남지 않는다** — 필요한 것은 위 명령으로 다시 만들 수 있다.
