# 소개 영상(30초~1분) 모션그래픽 제작 프롬프트

작성 2026-12-06(정태웅 요청: "30초~1분 정도 되는 소개 영상 모션그래픽용 프롬프트 생성. 프로젝트 내용정리 포함").
발표 첫머리나 부스 · 시연 대기 화면에 거는 **소개 영상 한 편**이다. 발표 중간의 장면들(링버퍼 · 구조 · 누명 쓴 안티치트 등)은 [`motion-graphics-prompt.md`](motion-graphics-prompt.md)(12/4)에 따로 있다.
색과 글꼴은 발표용 웹 페이지(12/6, "PC Crash Analyzer — 프로젝트 정리")와 같다. 숫자는 [`project-summary.md`](project-summary.md) 2절의 "발표에 쓸 수 있는 숫자"만 쓴다.

## 1. 쓰는 법

| 방식 | 어디에 붙이나 | 결과물 | 언제 |
|---|---|---|---|
| **A. 코드로 한 편 (권장)** | 코드를 써 주는 AI(Claude 등)에 3절 블록 전체 | HTML 파일 하나(50초 타임라인) → 화면 녹화로 MP4 | 글자 · 숫자가 들어가는 영상 전부 |
| B. 영상 생성 AI | Veo · Sora · Runway · Kling 등에 4절의 장면 블록 하나씩 | 장면마다 5~8초 영상(글자 없음) | A 의 장면 사이에 넣을 분위기 컷만 |

영상 생성 AI 는 한글과 숫자를 정확히 그리지 못한다. **글자 · 숫자가 들어가는 장면은 A 로만 만든다.**

**A 의 순서**
1. 3절의 블록을 그대로 붙여 넣는다.
2. 받은 HTML 을 Chrome 에서 열고 F11(전체 화면)을 누른다. `?t=초` 를 주소 끝에 붙이면 그 시각의 정지 화면이 나와야 한다(대본 확인용).
3. 5절의 확인표대로 글자 · 숫자를 하나씩 맞춰 본다. 다르면 그 장면만 다시 청한다.
4. 녹화: PowerPoint [삽입 → 화면 녹화] 또는 OBS, 1920×1080 · 30fps. 앞뒤 1초는 잘라 낸다.
5. 소리: 6절의 해설문을 녹음해 얹거나, 자막만 두고 배경음 하나를 깐다.

## 2. 영상이 전할 내용 (프로젝트 정리)

한 문장: **꺼진 순간을 기억하는 PC 블랙박스 — 증거로 원인을 찾고, 사용자가 고른 만큼만 고친다.**

| 순서 | 전할 것 | 근거 숫자 (그대로 쓴다) |
|---|---|---|
| 문제 | PC 의 프로그램이 꺼져도 사용자는 왜인지 모른다. AI 에 증상만 말해서는 알 수 없고, 사고가 지나간 뒤에는 흔적이 없는 일이 많다 | 증상만 들은 AI 0/385(시험용) — 12/6 저녁 정태웅: 소규모 설문 숫자는 발표에서 쓰지 않는다 |
| 기록 | 수집기가 늘 메모리에만 기록하다가, 꺼지는 순간 그 앞뒤만 파일로 남긴다 | 메모리에 약 6분 · 앞 5분 + 뒤 30초 · 상시 CPU 1% 아래(10월 판 0.13%) · 시험 크래시 자동 감지 9/9 |
| 흐름 | 네 부분: 블랙박스 수집기 → 규칙 엔진(인터넷 없이) → AI 설명 → 실행기 | — |
| 정확도 | 증거를 정리해 건네면 AI 가 맞힌다 | 동결한 시험용의 같은 사고 49건: 증상만 들은 AI 0% · 원본을 통째로 준 AI 73%(36/49) · **엔진 + AI 96%**(47/49 — 55건에서는 세 모델 모두 53/55) · 요금 약 1/90 |
| 조치 | Lv0~Lv4. 사용자가 고른 수준까지만, 위로 갈수록 더 묻는다. 나빠지면 스스로 되돌린다 | 실험실: 드라이버 업그레이드 → 앱 꺼짐 → 이전 판으로 원복, **27초** |
| 신뢰 | 사람 채점에서도 해로운 조치가 없었다 | 팀원 3명 · 답 30개: 첫 조치 30/30 일치 · 해로운 조치 **0** |
| 맺음 | 꺼진 순간을 기억하고, 증거로 말하고, 고른 만큼만 고친다 | — |

**말하면 안 되는 것**
- "실제 PC 에서 96%": 실험실 가상 머신의 사례다. 화면에는 "시험용 66건"이라고 쓴다.
- "AI 가 알아서 고친다": 사용자가 고른 수준까지만이다.
- "모든 크래시를 잡는다": 기록 없이 조용히 끝난 프로그램은 자동 감지하지 못한다.
- 참여자 PC 의 프로그램 이름 · 화면: 쓰지 않는다.

## 3. [A] 코드로 만드는 블록 — 이것 전체를 붙여 넣는다

````text
1920×1080 화면에서 50초 동안 도는 소개 모션그래픽을 HTML 파일 하나로 만들어 주세요.

[기술 조건]
- 파일 하나(index.html). 인라인 SVG + CSS + 순수 JavaScript. 외부 파일 · CDN · 이미지 · 웹 글꼴을 쓰지 않는다(발표장에 인터넷이 없을 수 있다).
- 시간은 하나의 타임라인 함수 render(t)(t = 0~50초)로 그린다. requestAnimationFrame 으로 재생하고, 주소에 ?t=12.5 가 있으면 그 시각에서 멈춘 화면을 그린다. 스페이스 키 = 일시 정지, R = 처음부터.
- 화면은 1920×1080 고정 크기 무대를 창 크기에 맞춰 비율을 지키며 가운데에 놓는다(남는 곳은 무대 바탕색).
- 움직임은 ease-out(cubic-bezier(.2,.7,.2,1)) 위주로 차분하게. 깜빡임은 1초에 3번을 넘지 않는다. 화면 흔들림 · 카메라 줌 없음.
- 글자는 모두 화면 글자(HTML 텍스트)로 쓰고, 아래 [장면]에 적힌 문구를 한 글자도 바꾸지 않는다. 숫자는 font-variant-numeric: tabular-nums.

[색 — CSS 변수로 한곳에]
바탕 #FBFCFA, 판 #EEF3F0, 선 #D3DCD7, 글자 #182233, 둘째 글자 #46524C, 흐린 글자 #5E6A64,
강조 초록 #0B7A55(옅은 #E3F2EA), 짙은 남색 바탕 #182233, 남색 위 글자 #EEF2F0, 남색 위 둘째 글자 #AFC0D2, 남색 위 초록 #5CCB97,
경고 빨강 #C0392B(남색 위에서는 #F08B7E), 주의 주황 #B8651B.

[글꼴]
한글: "Noto Sans KR", "Malgun Gothic", "맑은 고딕", sans-serif. 숫자 · 영문 제목: "Space Grotesk", "Segoe UI", sans-serif.
글자 크기는 다섯 가지만: 120 / 64 / 44 / 32 / 24 px.

[장면 — 시각은 초]
S1 0~6 · 남색 바탕. 가운데에 단순한 모니터 선 그림(선 굵기 4px, #AFC0D2). 화면 안의 앱 창(사각형 두세 개)이
   2초에 소리 없이 줄어들어 사라진다. 3초에 글자 "프로그램이 꺼졌다. 왜?"(64px, #EEF2F0)가 아래에서 떠오른다.
S2 6~14 · 같은 남색. 모니터가 왼쪽으로 물러나고, 오른쪽에 48칸짜리 고리(링버퍼)가 나타난다.
   기록 표시(초록 #5CCB97)가 고리를 시계 방향으로 일정하게 돌며 칸을 채우고, 지나간 칸은 옅어진다.
   9초에 표시가 닿은 칸이 빨강(#F08B7E)으로 바뀌고 멈춘다. 그 앞 10칸과 뒤 1칸이 초록으로 굳으며 고리에서 떨어져
   한 줄로 펴진 뒤 오른쪽 아래 저장 아이콘으로 들어간다.
   글자: 위 "평소엔 메모리에만" → 9초부터 "꺼지면, 그 앞 5분과 뒤 30초만 남긴다"(44px). 아래 작은 글자 "상시 CPU 1% 아래"(24px, #AFC0D2).
S3 14~22 · 바탕이 #FBFCFA 로 밝아진다. 가로로 네 상자(둥근 모서리 24px, 판 #EEF3F0)가 차례로 나타나고 사이에 초록 화살표:
   "블랙박스 수집기" → "규칙 엔진" → "AI 설명" → "실행기". 상자 아래 작은 글자(24px):
   "늘 기록" / "인터넷 없이 원인 순위" / "쉬운 말로 설명" / "고른 만큼만 조치".
   불빛(초록 테두리)이 왼쪽에서 오른쪽으로 한 번 지나간다.
S4 22~31 · 밝은 바탕. 제목 "범인을 1순위로 맞힌 비율 — 시험용 66건"(44px). 가로 막대 셋이 0에서 자란다:
   "증상만 들은 AI" 0% (회색 막대, 거의 없음) / "원본을 통째로 준 AI" 73% (회색) / "증거를 정리해 건넨 AI" 96% (초록). 막대 아래 작은 글자 "같은 사고 49건 · 시험용".
   막대 끝에 숫자(64px)가 세어 올라간다(정수로). 29초에 오른쪽에 "요금 약 1/90"(64px, 초록)이 나타난다.
S5 31~40 · 밝은 바탕. 왼쪽에서 오른쪽으로 높아지는 계단 다섯 칸: "Lv0 관찰", "Lv1 일시 조치", "Lv2 설정 변경",
   "Lv3 시스템 변경", "Lv4 안내만". 칸 색은 옅은 초록 → 짙은 초록, Lv4 는 남색. 손가락 모양 없이, Lv3 칸이 테두리로 선택되고
   그 위에 작은 창 "승인"이 뜨며 초록 체크. 35초에 아래 띠: "업그레이드 → 앱 꺼짐 → 스스로 이전 판으로 · 27초"(32px)가
   왼쪽부터 차례로 켜진다(셋째 칸 "앱 꺼짐"만 빨강).
S6 40~45 · 밝은 바탕. 큰 숫자 둘이 나란히 떠오른다: "30/30"(120px, 초록) 아래 "첫 조치 — 사람 채점과 AI 채점 일치"(24px),
   "0"(120px, 초록) 아래 "사람 셋이 짚은 해로운 조치"(24px). 위에 작은 글자 "사람 채점 · 팀원 3명 · 답 30개"(24px).
S7 45~50 · 남색 바탕. 세 줄이 0.6초 간격으로 떠오른다(64px): "꺼진 순간을 기억하고," / "증거로 말하고," /
   "고른 만큼만 고친다."(이 줄만 #5CCB97). 48초에 아래 "PC Crash Analyzer"(Space Grotesk 44px, #AFC0D2). 마지막 1초는 정지.

[확인용]
- 화면 오른쪽 아래 구석에 개발 중에만 보이는 시각 표시(예: "t=12.5")를 두고, ?debug=0 이면 숨긴다.
- 각 장면이 바뀔 때 0.4초 크로스페이드.
````

## 4. [B] 영상 생성 AI 블록 — 글자 없는 분위기 컷 (선택)

A 의 장면 사이에 넣을 수 있는 컷이다. 한 번에 하나씩 붙여 넣는다. 글자가 나오면 버리고 다시 만든다.

**B1 · 여는 컷(5초) — S1 앞**
```text
Flat 2D vector motion graphic on a deep navy background (#182233), thin light grey-blue line art (#AFC0D2) and one soft green accent (#5CCB97). A simple outlined desktop computer monitor sits centered. Inside its screen, two plain rectangular application windows are open. After two seconds, one window shrinks smoothly to nothing and disappears. A tiny green dot in the corner of the monitor frame keeps pulsing slowly and calmly. No text, no letters, no numbers, no logos. Locked-off camera, no zoom, no camera shake. Calm, deliberate timing with gentle ease-out. 16:9, 5 seconds, hold on the last frame.
```

**B2 · 기록 고리(6초) — S2 의 배경 대신**
```text
Flat 2D vector motion graphic on a deep navy background (#182233). A large ring made of forty-eight small rounded segments in muted slate (#2A3A57). A soft green marker (#5CCB97) travels clockwise around the ring at a steady speed, brightening each segment it passes, while older segments slowly fade back. Halfway through, the segment under the marker turns coral red (#F08B7E) and the marker stops. A short arc of green segments just behind it detaches, straightens into a horizontal strip and glides into a simple outlined storage-drive icon on the right. No text, no letters, no numbers. Locked-off camera, no zoom. Smooth ease-in-out. 16:9, 6 seconds.
```

**B3 · 맺음 직전(5초) — S7 앞**
```text
Flat 2D vector motion graphic on a deep navy background (#182233). Four simple rounded rectangular blocks in a horizontal row, outlined in light grey-blue (#AFC0D2), connected by thin arrows. A soft green glow (#5CCB97) travels once from the first block to the last, lighting each block's outline as it passes, then all four blocks settle with a faint green outline. No text, no letters, no numbers, no icons with letters. Locked-off camera, no zoom. Calm pacing. 16:9, 5 seconds, hold on the last frame.
```

## 5. 확인표 — 녹화 전에 화면 글자와 숫자를 맞춘다

| 장면 | 화면 글자 · 숫자 | 맞는 값 | 근거 |
|---|---|---|---|
| S2 | 앞 5분 · 뒤 30초 · CPU 1% 아래 | 10월 판 0.13% · 11월 판 0.26~0.31% | `scope-and-progress.md` 1.1 · 1.2 |
| S4 | 0% · 73% · 96% · 약 1/90 · "같은 사고 49건 · 시험용" | 같은 49건에서 증상만 0 · 원본 36/49 · 엔진 + AI 47/49(Haiku) · 0.002 대 0.184달러. 55건 전체로는 엔진 + AI 53/55(세 모델) | `evaluation-design-v3.md` 12/4 15~16시 |
| S5 | Lv0~Lv4 이름 · 27초 | 실행부터 원복 확인까지 27초(실험실) | `handoff.md` 0절 (56) |
| S6 | 30/30 · 0 · 팀원 3명 · 답 30개 | 사람 다수결 = AI 30/30 · 해로운 조치 사람 0/30 | `evaluation-design-v3.md` 12/6 |

S4 의 "원본을 통째로 준 AI 73%" 는 보낸 49건 기준이다(6건은 너무 커서 보내지도 못함 — 12/9 까지는 그 6건을 틀린 것으로 센 65% 를 썼다. 다른 막대와 분모를 맞추려고 고쳤다). 영상에는 이 단서를 넣지 않지만, 질문이 오면 이렇게 답한다.

## 6. 해설문 (자막 또는 목소리 — 약 45초 분량)

| 장면 | 해설 |
|---|---|
| S1 | 게임 중에, 작업 중에, 프로그램이 갑자기 꺼집니다. 그런데 왜 꺼졌는지는 아무도 알려 주지 않습니다. |
| S2 | PC Crash Analyzer 의 블랙박스는 평소에는 메모리에만 기록하다가, 꺼지는 순간 그 앞 5분과 뒤 30초만 남깁니다. |
| S3 | 그 기록을 규칙 엔진이 인터넷 없이 정리하고, AI 가 쉬운 말로 설명하고, 실행기가 사용자가 고른 만큼만 조치합니다. |
| S4 | 동결한 시험용 66건에서, 증거를 정리해 건넨 AI 는 원인을 96% 맞혔습니다. 원본을 통째로 줄 때보다 더 맞히고, 90분의 1 값입니다. |
| S5 | 조치는 다섯 단계. 위로 갈수록 더 묻고, 나빠지면 스스로 되돌립니다. |
| S6 | 사람이 다시 채점해도, 해로운 조치는 하나도 없었습니다. |
| S7 | 꺼진 순간을 기억하고, 증거로 말하고, 고른 만큼만 고칩니다. PC Crash Analyzer. |
