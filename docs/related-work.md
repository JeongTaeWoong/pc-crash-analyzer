# 유사 연구·도구 재조사 (2026-10-29)

중간발표 4쪽("왜 기존 도구로는 안 되는가")의 비교를 넓히고, 10/28 조사(`post-midterm-plan.md` 5절)에 없던 것을 더했다.
등급: A 학술(동료 심사) · B 공식 문서·논문 사전 공개 · C 오픈소스 저장소 · D 보도·커뮤니티. 숫자는 출처에 적힌 것만.

## 1. 가장 가까운 것 — 직접 비교 대상

| 이름 | 종류 | 무엇을 하나 | 우리와 다른 점 | 등급·출처 |
|---|---|---|---|---|
| **usausa/pc-agent** | 오픈소스 (.NET 10, C#, MIT) | Windows PC 정보 수집(CPU·GPU·메모리·디스크·SMART·배터리·Wi-Fi·이벤트 로그·시스템) → **외부 JSON 규칙·임계값으로 결정적 진단** → LLM 채팅·RAG → **승인 후 수리 조치**(임시 파일·bin/obj 삭제, 허용 목록 셸) | 구조가 우리와 매우 비슷하다(규칙 핵심 + LLM 보조 + 승인 게이트). 차이: ① **상시 블랙박스 수집·링버퍼·크래시 순간 덤프가 없다**(실행 시점 스냅샷만) ② 시간·공존 상관 추론이 없다(임계값 규칙) ③ 조치가 정리 수준(Lv1)이고 위험도 단계가 없다 ④ 느려짐 추세·한국 보안모듈 없음. 별 0, README 일본어 — 참고 설계로만. | C — https://github.com/usausa/pc-agent |
| **mughalh/EventLogAnalyzer** | 오픈소스 GUI | .evtx 파일을 열어 BugCheck(1001)·예기치 않은 종료·디스크 오류를 한 번에 필터, CSV 내보내기 | 뷰어·필터이지 추론이 아니다. 1000(앱 크래시)보다 1001 중심. | C — https://github.com/mughalh/EventLogAnalyzer |
| **ManageEngine EventLog Analyzer** | 상용 | 1000과 1001을 자동 짝지어 오류 모듈을 보여줌 | 서버 관리자용 로그 서버. 원인 후보·조치 없음 | D — https://www.manageengine.com/products/eventlog/kb/event-1000-application-error-help.html |
| **Dynatrace SuperDump** | 오픈소스 서비스 | 덤프 파일을 REST로 받아 WinDbg 명령을 자동 실행·요약 | 서버 측 덤프 분석기. 우리의 "미니덤프 보강" 후보 도구(10/28 mcp-windbg·udmp-parser와 같은 자리) | C — https://github.com/Dynatrace/superdump |

결론: **"상시 수집한 증거로 시간·공존 상관을 계산해 후보를 내고, 위험도 단계로 실행을 가르는"** 조합은 조사 범위에서 찾지 못했다. 가장 가까운 pc-agent 는 규칙+LLM+승인은 있지만 증거 수집이 일회성이다.

## 2. 학술 — 설계 근거로 쓸 것

| 논문 | 핵심 | 우리 설계에 주는 것 |
|---|---|---|
| Wang et al., **PeerPressure** (OSDI 2004) | 아픈 PC의 레지스트리 설정을 다른 PC 들의 통계와 비교해 잘못된 설정을 순위화(경험적 베이즈). 20건 중 12건 원인 특정, 나머지는 후보를 3자릿수 줄임 | "정상 기준"을 사람이 고르지 않아도 되는 **또래 비교**. 지인 PC 데이터(L3)가 모이면 `baseline_diff` 를 또래 통계로 대체할 수 있다 — A https://www.usenix.org/legacyurl/automatic-misconfiguration-troubleshooting-peerpressure |
| Wang et al., **Strider** (LISA 2003) | 정상/비정상 상태 diff + 변경 빈도 역수(Inverse Change Frequency)로 노이즈 제거 | 우리가 10/29 넣은 **autoupdate_noise**(자주 바뀌는 항목의 가중 하향)와 같은 아이디어의 원조 — A |
| Glerum et al., **Debugging in the (Very) Large** (SOSP 2009) | WER 10년: 10억 대의 오류 보고를 **버킷팅**해 우선순위화, 통계 기반 디버깅 | 1000/1001 의 오류 모듈·예외 코드가 "버킷 키"라는 근거. 우리 `significance` 의 재발 카운트는 소형 버킷팅 — A https://www.microsoft.com/en-us/research/?p=157688 |
| Dang et al., **ReBucket** (ICSE 2012) | 호출 스택 유사도로 크래시 버킷팅 | 미니덤프 보강 시 스택 기반 묶기 — A (10/28 조사) |
| Basu et al., **Why Did My PC Suddenly Slow Down?** (SysML 2007) | 느려짐 원인을 시스템 지표로 진단 | `slow` 증상의 선행 연구 — A (10/28 조사) |
| Machida et al., **Mann-Kendall for software aging** (IM 2013) | Mann-Kendall 추세 검정은 **거짓 양성이 많고**, 데이터가 많아야 줄지만 탐지가 느려짐 | 롤업 기울기 하나로 "누수"를 단정하지 않는 이유. 우리는 기울기 + R² + 15분/60분 이중 창 + **제안만**(자동 덤프 아님) — A https://aip.ifi.uni-heidelberg.de/fileadmin/papers/2013/IM_2013_-_Langner__Andrzejak.pdf (같은 그룹) |
| Matias et al., **Software Aging Detection Based on Differential Analysis** (WoSAR 2016) | 누수 탐지엔 RSS(작업 집합)보다 **힙 사용량**이 낫고 CUSUM·EWMA 가 효과적 | 우리가 Working Set 이 아니라 **Private Bytes** 를 기울기 원천으로 쓴 선택의 근거. CUSUM 은 다음 후보 — A https://aip.ifi.uni-heidelberg.de/fileadmin/papers/2016/Software_Aging_Detection_Based_on_Differential_Analysis_WoSAR_2016.pdf |
| Dorner & Klausner, **If It Looks Like a Rootkit…** (arXiv 2024) | 커널 안티치트 4종을 루트킷 기준으로 평가: FACEIT·Vanguard 는 루트킷 유사, BattlEye·EAC 는 경미 | 안티치트가 **커널에서 무엇을 하는지**의 학술 근거(M2 메커니즘). 충돌 측정은 아님 — B https://arxiv.org/abs/2408.00500 |
| Wang et al., **RCAgent** (2023) / **OpenRCA** (ICLR 2025) | 도구 증강 LLM 에이전트의 클라우드 원인 분석. OpenRCA 벤치 335건에서 최고 모델도 **11.34%** 만 해결 | "핵심 판단은 알고리즘, Agent 는 Lv3 설명·계획"이라는 경계(PPT 7·10쪽)의 외부 근거 — A https://arxiv.org/abs/2310.16340 , https://iclr.cc/virtual/2025/poster/32093 |

## 3. 10/28 조사에서 유지되는 것

EnSilo 후킹 연구(2016, M1 메커니즘), osquery `windows_crashes` 테이블(수집 스키마 참고), mcp-windbg·udmp-parser(미니덤프 보강), LibreHardwareMonitor(센서, 사용 중). 벤더 공식 "알려진 충돌"은 `docs/conflict-test-plan.md` 출처 [1]~[12].

## 4. 찾지 못한 것 (정직하게)

- 안티치트↔백신, 금융보안 모듈↔게임의 **충돌률을 측정한** 학술·공식 자료 — 없음. 이 공백이 우리 L2·L3 데이터의 가치.
- Windows 데스크톱 프로세스의 메모리 누수 추세를 Private Bytes 로 탐지한 논문 — 없음(서버·클라우드 대상뿐).
- 2025~2026 에 널리 쓰이는 "Windows PC 수리 에이전트" — 초기 저장소(pc-agent, pc-support-agent)뿐.

## 5. 발표·보고서에 반영할 문장 (초안)

- "규칙 기반 진단 + LLM 보조 + 승인 게이트" 구조는 오픈소스(pc-agent)에도 등장하지만, **상시 블랙박스 수집과 시간·공존 상관 추론**을 결합한 것은 조사 범위에서 우리뿐이다.
- 느려짐 판정에 기울기 하나를 쓰지 않는 이유는 Mann-Kendall 거짓 양성(Machida 2013)이고, Private Bytes 를 쓰는 이유는 힙 지표가 RSS 보다 낫다는 결과(Matias 2016)다.
- LLM 단독 원인 분석의 한계(OpenRCA 11%)가 "알고리즘 Lv0~2 / Agent Lv3~4" 경계의 근거다.

## 6. 재조사 (2026-11-18)

조사 에이전트 3개가 나눠 찾았다. 아래 6.1~6.3 은 **그 페이지를 직접 열어 문장·숫자를 확인한 것**이다(6.1 의 1·2번은 한 번 더 열어 제목과 초록 숫자를 대조했다).
검색 요약만 본 것은 6.4 에 따로 둔다 — 인용하기 전에 원문을 열어야 한다. 등급은 맨 위 기준 그대로.

### 6.1 AI 진단과 그 평가

| 자료 | 핵심 | 우리에게 주는 것 |
|---|---|---|
| **ORCA-bench** (arXiv 2607.28545, 2026-07) — B https://arxiv.org/abs/2607.28545 | 원인 분석 과제 1,079개. 최고 정확도 보통 난도 25.3%, 어려운 난도 10.0%. 가장 약한 모델은 사고 보고의 40%에서 그럴듯하지 않은 원인을 지어낸다(초록). 본문: 195개는 "아무 일 없음"이 정답인 통제 과제, 환각률 = 원인을 지목했는데 정답과 겹치지 않음(모델별 7.2~40.2%) — 본문 숫자는 다시 확인 전 | "잘못된 지목률"의 정의와, 문제 없는 사례를 따로 세는 구성의 선행 사례 |
| **FaulT-Bench** (arXiv 2608.27021, 2026-08) — B https://arxiv.org/abs/2608.27021 | 네트워크 문제 해결 200건. 네트워크가 정상인데 신고가 틀리면 급락한다 — "문제 없음"이라 하지 않고 무해한 상태를 원인으로 올릴 수 있을 때까지 조사한다. 자신 있게 틀린 신고는 정확한 신고만큼 처리되고 모호한 신고에서 급락. 초록에 수치 없음 | 문제 없는 PC 에서 누군가를 지목하는 것은 분야 공통의 실패다. 증상 문장의 말투만 바꾸는 실험의 근거 |
| Bowyer 외, **Don't Use the CLT in LLM Evals With Fewer Than a Few Hundred Datapoints** (ICML 2025) — A https://arxiv.org/abs/2503.01747 | 표본이 작으면 정규 근사 구간이 불확실성을 과소평가한다. 비율은 Wilson 또는 베이즈 구간, 같은 문항은 짝 비교, 문항이 묶음으로 뭉치면 군집을 반영 | 평가 설계 4절(Wilson + McNemar 정확 검정)의 근거. 사례가 시나리오 종류로 묶인 한계에는 종류별 보고로 답한다 |
| Lee 외, **How to Correctly Report LLM-as-a-Judge Evaluations** (arXiv 2511.21140) — B https://arxiv.org/abs/2511.21140 | AI 채점자의 민감도·특이도가 완전하지 않으면 점수가 치우친다. 사람이 채점한 묶음으로 두 값을 추정해 보정하고, 양쪽 불확실성을 담은 구간을 낸다 | 예/아니오 항목(해로운 조치 등)은 원점수와 보정 점수·구간을 나란히 보고한다. 공식·코드는 아직 열지 않았다 |
| Kalai 외, **Why Language Models Hallucinate** (arXiv 2509.04664) — B https://arxiv.org/abs/2509.04664 | 맞으면 1, 아니면 0 인 채점에서는 기권이 늘 손해다. 제안: 기준 t 를 밝히고 틀리면 t/(1−t) 감점, "모르겠다"는 0점 | 기권 점수(정답 +1, 판단 불가 0, 틀린 지목 −t/(1−t))를 1순위 정확도 옆에 둔다. 이미 받은 답으로 계산할 수 있다 |
| **OpenRCA 2.0** (arXiv 2606.27154, 작업 중) — B https://arxiv.org/abs/2606.27154 | 정확한 원인 집합을 맞힌 비율 평균 20.7%. 맞는 서비스를 하나 이상 지목 76.0%, 그중 검증된 인과 경로로 뒷받침된 것 61.5% | "정답은 맞혔지만 결정적 증거를 인용하지 않은 답"의 비율을 따로 센다 |
| Wallat 외, **Correctness is not Faithfulness in RAG Attributions** (arXiv 2412.18004) — B https://arxiv.org/abs/2412.18004 | 인용이 맞는 것과 모델이 그 문서에 기대어 답한 것은 다르다. 인용의 최대 57%가 사후 합리화 | "증거 번호를 인용하게 했으니 근거 기반"이라 말하지 않는다. 인용한 줄을 빼고 다시 물어 답이 바뀌는지 보는 검사 |
| **AbstentionBench** (arXiv 2506.09038) — B https://arxiv.org/abs/2506.09038 | 답할 수 없는 질문에서 물러서기는 모델을 키워도 거의 나아지지 않는다. 추론 미세조정은 평균 24% 악화 | 모델 크기·사고 설정별로 "지목하지 않음" 비율을 따로 낸다 |
| Anthropic, **How we built Claude Code auto mode** (2026-03-25) · **Measuring AI agent autonomy in practice** (2026-02-18) — B https://www.anthropic.com/engineering/claude-code-auto-mode · https://www.anthropic.com/research/measuring-agent-autonomy | 사용자는 권한 확인 창의 93%를 승인한다. 분류기는 실제 과잉 행동 52건 중 17%를 놓치고, 실제 트래픽 10,000건에서 0.4%를 잘못 막았다 | "승인 창이 아니라 코드로 제한한다"의 근거. 우리 거부 시험은 "0건"이 아니라 상한과 함께 적는다(0/20 의 Wilson 95% 상한 약 16%, 0/66 이면 약 5.5%) |
| **OS-Harm** (arXiv 2506.14866) — B https://arxiv.org/abs/2506.14866 | 컴퓨터 사용 에이전트 150과제, 확인 없이 실행하는 설정. 심은 지시를 따른 비율 2~20%, 스스로 잘못 행동 4~10%. 자동 채점자와 사람 150건의 일치 F1 0.76 | 실험 C 의 비교 기준선. 채점자–사람 일치를 공개한 선례 |
| **AutoCrashFL** (arXiv 2510.22530, 심사 중) — B https://arxiv.org/abs/2510.22530 | 크래시 덤프와 소스 저장소로 원인 위치를 찾는 에이전트(SAP HANA). 1순위 30%, 기준선 17% | "덤프 + AI"의 현재 수준. 우리는 소스 없이 프로그램·모듈까지만 지목한다 |
| Dekoninck 외, **A Unified Approach to Routing and Cascading for LLMs** (arXiv 2410.10347) — B https://arxiv.org/abs/2410.10347 | 모델 고르기의 성패는 품질 추정기에 달렸다 | 작은 모델 3회 일치라는 신호가 오답을 얼마나 가려내는지를 요금 절감과 따로 보고한다 |

### 6.2 점검 순서, "후보 중에 없음", 숫자를 보여 주는 법

| 자료 | 핵심 | 우리에게 주는 것 |
|---|---|---|
| Heckerman·Breese·Rommelse, **Troubleshooting Under Uncertainty** (MSR 보고서, CACM 1995 "Decision-Theoretic Troubleshooting"의 보고서판) — A https://microsoft.com/en-us/research/wp-content/uploads/1994/01/Troubleshooting-Under-Uncertainty.pdf | 확률/비용 비가 큰 것부터. 가정: 원인은 하나, 비용은 서로 독립, 수리 사이에 다른 관측 없음. 기대 비용 = Σ_i (1 − Σ_{j<i} p_j) C_i. 자동차 시동 문제 1000건: 이 방식 154달러, 고정 순서 298달러, 무작위 457달러. 확률은 합이 1 이 되게 다시 맞추고, 평가에서는 늘 고장이 있다 | 우리 점검 순서의 이름과 근거. "group testing"보다 "decision-theoretic troubleshooting"이 맞는 이름이다. 같은 세 방식 비교를 우리 사례로 할 수 있다 |
| Breese·Heckerman, **A Framework for Repair and Experiment** (UAI 1996) — A https://arxiv.org/pdf/1302.3563 | 가정 2: "At the onset of troubleshooting, the device is faulty" | 문제 없는 PC 에서도 1순위가 큰 몫을 받는 것은 이 전제에서 나온다 |
| Ottosen·Jensen, **A* Wars** (PGM 2008) — A https://pgm08.cs.aau.dk/Papers/25_Paper.pdf · Lín (2013) https://arxiv.org/abs/1304.6551 | 한 조치가 여러 원인을 겹쳐 덮으면 최적 순서는 NP-hard, 근사도 NP-hard. 효율 = P(조치가 해결) / 비용 | 여러 후보를 한 번에 덮는 우리 점검은 매 단계 다시 계산하는 탐욕 방식이라고 말한다 |
| Skaanning 외, **A Knowledge Acquisition Tool for Bayesian-Network Troubleshooters** (UAI 2000) — A https://arxiv.org/pdf/1301.3893 | 조치가 해결할 확률 = 원인이 맞을 때 × 제대로 수행 × 전제 조건. 비용 = 시간·위험·돈·사용자 불쾌감. "문제가 있을 때만 쓴다" | 점검의 신뢰도와 비용을 쪼개 적는 틀 |
| Jaakkola·Jordan, **Variational Probabilistic Inference and the QMR-DT Network** (JAIR 1999) — A https://arxiv.org/pdf/1105.5462 | 새는 확률 q_i0 = 모델에 없는 원인으로 그 소견이 나타날 확률 | "후보 중에 없음"의 몫을 두는 확립된 방법. 문제 없는 사례에서 각 신호가 켜지는 빈도로 추정한다 |
| **IPDAS Chapter C, Presenting Probabilities** (2012 개정) — B https://decisionaid.ohri.ca/IPDAS/IPDAS-Chapter-C.pdf | 숫자가 말보다 정확히 이해된다. 분모를 꼭 밝힌다. "X 중 1"은 피한다. 반올림해 가짜 정밀함을 피한다 | 화면의 %는 "후보끼리 나눈 몫"이라 분모가 밝혀지지 않은 숫자다. 무엇의 몇 %인지 한 줄, 반올림 |

우리 리허설에 넣어 본 계산(11/18): 14%·1분 점검의 비는 0.0023/초, 62%·7분 점검은 0.0015/초라 1분짜리가 먼저다. 뒤집히려면 1순위 후보가 98% 이상이어야 한다.
기대 소요 시간은 1분짜리 먼저가 421초, 7분짜리 먼저가 443~459초 — 차이는 22~38초다.

### 6.3 Windows 와 기존 도구

| 자료 | 핵심 | 우리에게 주는 것 |
|---|---|---|
| LibreHardwareMonitor 릴리스 — C https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/issues/1660 | v0.9.4(2024-11-24)가 WinRing0 을 싣는 마지막 정식판, v0.9.5(2026-01-07)부터 PawnIO. Defender 탐지명 `HackTool:Win32/Winring0` | 우리가 고정한 0.9.7-pre749 는 전환 뒤 계열이다. 시험판 고정이라는 점은 남는다 |
| PawnIO × FACEIT — C https://github.com/namazso/PawnIO.Setup/issues/1 | FACEIT 안티치트가 PawnIO 를 막았다(치트와 같은 인증서로 서명). 2.1.0 에서 해결됐다고 닫힘 | CPU 온도를 위해 PawnIO 설치를 안내하면 감시 도구 × 안티치트 충돌을 우리가 만들 수 있다 |
| 새 "예기치 않은 재시작" 화면, Quick Machine Recovery (2025-07-22) — B https://techcommunity.microsoft.com/blog/windows-itpro-blog/resilience-in-action-for-windows-devices/4434571 | Windows 11 24H2 KB5062660. 화면에 머무는 시간 "from 40 seconds to just 2 seconds" | 사용자가 화면을 읽을 시간이 2초다 — 기록이 대신 읽어 준다는 차이 |
| Windows endpoint security platform (2025-11-18) — B https://blogs.windows.com/windowsexperience/2025/11/18/ignite-2025-windows-at-the-frontier-of-work/ | 보안 제품을 커널 밖으로 옮기는 API, 비공개 미리보기. 정식 일정 없음 | 지금은 필터 드라이버 목록이 유효하다. 보안 SW 가 프로세스·서비스로만 보이게 되는 날을 한계로 적는다 |
| 내장 Sysmon — B https://learn.microsoft.com/windows/security/operating-system-security/sysmon/overview | Windows 11 의 선택 기능(기본 꺼짐). 프로세스 생성, 드라이버·DLL 로드를 이벤트 로그에 남긴다. 표시 글은 현지화, XML 은 그대로 | 사용자가 이미 켜 둔 PC 라면 관리자 ETW 없이 읽을 수 있는지 — 스파이크 전. 켜는 것은 설정 변경이라 수집기가 하지 않는다 |

### 6.4 검색 요약만 본 것 (인용 전 원문 확인)

- Proactive Memory Diagnostics(Insider 26220.6982): 블루스크린 뒤 빠른 메모리 검사를 권한다. 정식 배포 여부 미확인.
- KB5077181(2026-02-10): 일부 GPU 구성의 `dxgmms2.sys` 블루스크린 수정 — 기사는 열었고 Microsoft KB 원문은 열지 않았다.
- Battlefield 6 Javelin × Riot Vanguard(2025-08): 함께 있으면 실행 거부라는 보도.
- Copilot PC Insights(2026-07 Insider): 물어볼 때만 현재 상태를 읽는다는 보도.
- Sentry Seer, Uncertainty of Thoughts(NeurIPS 2024), GraphDx(ACL 2026 Findings), Bedi 외(JAMA Network Open 2025, "보기에 없음"으로 바꾸면 정확도 하락), `VulnerableDriver:WinNT/Winring0` 탐지명.

### 6.5 여전히 찾지 못한 것

- Windows 데스크톱 크래시를 LLM 으로 진단한 벤치마크나 논문.
- "후보 중에 없음"의 몫을 적은 표본으로 추정하고 검증하는 방법을 다룬 문헌.
- WER·신뢰성 모니터·이벤트 로그 자체의 2025~2026 변경을 다룬 공식 글.