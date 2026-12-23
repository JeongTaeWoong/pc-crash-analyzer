# executor — 실행기 `ce-exec`

엔진이 정한 점검·조치를 **사용자가 고른 조치 수준 안에서** 실행하고, 실행 전 원복 지점 · 실행 후 확인 · 로그를 남기는 프로그램.
수집기(`collector/`)와 별개의 실행 파일이다: 수집기는 읽기만 하고, PC 를 바꾸는 일은 여기서만 한다(`CLAUDE.md` 원칙 3).
판단은 하지 않는다 — 무엇을 할지는 엔진이 정했고, 실행기는 해도 되는지 확인하고, 실행하고, 결과를 잰다.

2026-12-04 에 만들었다. 오전까지는 실험실 게스트(VM) 안에서만 실행했다. **정태웅 결정(12/4 08시, `docs/handoff.md` 7절 16번): 실험실 밖에서도 돌리고 화면에도 붙인다 — 먼저 이 PC 에서.**
→ 앱의 [원인 추적 · 조치…] 창이 이것을 부른다(아래 "화면"), 묶음 `PcCrashAnalyzer-2026.12.04` 에 들어 있다, 이 PC 에서 우리 시험 프로그램으로 한 바퀴를 돌렸다(아래 "이 PC 에서").
**2026-12-05 (정태웅: "조치는 3단계까지 가능하게, Lv4는 안내만"): 수준 2 · 3 을 더했다**(`Changes.cs` · `WindowsChangeOps.cs`, 규칙은 `docs/evaluation-design-v3.md` 6.1절 그대로 —
아래 "수준 2 · 3"). 실행 시험은 실험실 게스트에서만 했다(시험용 드라이버 꾸러미 · Node.js MSI · 실제 앱을 UI Automation 으로 누름 — 아래 "게스트에서 본 것 (12/5)").

## 쓰는 법

```
ce-exec plan    --diagnosis d.json --snapshot s.json [--level N] [--step 0] [--out <폴더>]
ce-exec run     --diagnosis d.json --snapshot s.json --level N [--yes] [--step 0] --out <폴더> [--verify-sec 20]
                [--approval <승인 파일>] [--watch-sec 20] [--verify-command <exe> [--verify-args "..."]]      (수준 2 · 3 — 12/5)
ce-exec restore --out <폴더>
ce-exec observe --diagnosis d.json --snapshot s.json --collector <BlackBox.exe> --out <폴더> [--seconds 13] [--allow-observe browser_extensions]
ce-exec loop    --snapshot s.json --engine <crash_engine.exe> --collector <BlackBox.exe> --level N [--yes] --out <폴더> [--allow-observe browser_extensions]
```

- `d.json` = `crash_engine diagnose <스냅샷> --mode auto --json d.json` 의 결과, `s.json` = 수집기의 `engine-snapshot.json`.
- `--level` = 사용자가 고른 조치 수준. 주지 않으면 0 이고 아무것도 실행하지 않는다.
- `plan` 은 무엇을 할지(또는 왜 안 할지)만 말한다. `run` 은 실행한다. `restore` 는 그 폴더의 원복 지점대로 되돌린다.
- `observe` 는 진단이 청한 추가 관찰(`follow_up.observe`)을 한다 — 읽기 전용이라 수준 0 에서 된다.
- `loop` 는 위의 것을 차례로 한다(아래 "한 바퀴"): 엔진에 진단을 청하고 → 진단이 청하면 관찰하고 → 다시 진단을 청하고 → 고른 수준 안에서 첫 단계를 실행하고 확인한다.
- `<폴더>` 에 남는 것: `actions.log.jsonl`(한 일·하지 않은 일 전부), `restore-point.json`, `result.json`, `observe.json`, `snapshot-observed.json`, (`loop` 일 때) `diagnosis.json` · `diagnosis-2.json` · `loop.json`.
  수준 2 · 3 이면 더해서 `restore-change.json`(바꾸기 전 상태), `driver-backup\`(바꾸기 전 드라이버 꾸러미 사본), `program-backup\`(지우기 전 MSI 사본), `approval.json`(화면이 만든 승인), `restore-result.json`.
- `plan` 은 수준 2 · 3 의 **위험 판정까지** 한다(대상 찾기 · 6.1절 판정 · 무엇을 바꾸고 어떻게 되돌리는지 — 바꾸지 않는다). 화면의 단계 목록과 승인 창이 이것을 보인다.

## 조치 수준 (중간발표 PPT 9쪽 그대로)

| 수준 | 뜻 | 실행기가 아는 동작 | 지금 실행되는 것 |
|---|---|---|---|
| 0 관찰 | 읽기만 | `observe:hung_windows`, `observe:browser_extensions:<브라우저>`(**사용자의 허락이 있어야** — 12번) | 됨 |
| 1 일시 조치 | 끝낸 것을 다시 켜면 원래대로 | `stop_process`, `toggle_overlay` | `stop_process` 만 |
| 2 설정 변경 | 원클릭 동의 뒤 · **관리자 권한** | `av_exclude`, `firewall_allow`, `stop_service`, `service_start_type` · (`nic_power_saving`, `gpu_power_limit`, `fan_curve`, `wu_pause`, `wu_hide_driver`) | **12/5: 앞의 넷**(Defender 예외 · Windows 방화벽 허용 · 서비스 멈춤 · 시작 유형). 괄호 안은 `not_implemented`. **`av_realtime`(백신 끄기)은 하지 않는다**(`refused`) |
| 3 시스템 변경 | **건마다 승인** · 관리자 권한 | `driver_rollback`, `driver_update`, `uninstall` · (`clean_boot`, `launcher_repair`, `update`, `reinstall`) | **12/5: 앞의 셋**(드라이버 되돌리기 · 바꾸기 · 프로그램 제거). 괄호 안은 `not_implemented`(제품마다 다르거나 서비스 수십 개를 한꺼번에 바꿈 — 안내만) |
| 4 자동화 불가 | 안내만 | — | 실행기의 위험 판정이 Lv4 로 본 대상(아래 14번)은 수준 3 의 동작이어도 `refused` + 그 이유 |

## 지키는 것 (코드로 막은 것 — `Executor.cs` · `Observer.cs` · `Loop.cs` · `Changes.cs`, 시험 `CeExec.Tests` 121개 — 12/5 에 수준 2 · 3 의 36개, 12/6 에 정상 종료 먼저 5개, 12/6 저녁에 여러 프로세스로 된 프로그램 · 느려짐의 확인 · 부른 쪽의 한계 24개(`ProgramTreeTests`)를 더함)

1. 고른 수준을 넘는 조치는 실행하지 않는다(`level_too_low`). 수준 3 은 아래 13번의 승인이 있어야 하고, 수준 4 는 없다(안내만).
2. 엔진이 `confirm` 으로 낸 조치는 `--yes` 없이는 실행하지 않는다(`needs_confirmation`). `guide` · `manual` 은 안내만 한다.
3. 허용 목록에 없는 동작은 실행하지 않는다(`refused`).
4. 끝낼 수 없는 대상: Windows 핵심 프로세스(`csrss` `lsass` `svchost` `explorer` `dwm` …), 수집기와 실행기 자신, 그리고 "상대 끝내기" 조치에서 **멈춘 프로그램 자신**.
   ~~같은 이름의 프로세스가 8개를 넘으면(브라우저 등) 대상을 가릴 수 없는 것으로 보고 실행하지 않는다.~~ → **12/6 저녁: 세는 것은 프로세스가 아니라 프로그램이다(4-1).** 프로그램이 8개를 넘게 떠 있으면 한 프로그램을 겨눈 조치가 아닌 것으로 보고 실행하지 않는다.
4-1. **(12/6 저녁) 여러 프로세스로 된 프로그램 — 브라우저**(정태웅: "1. 상용프로그램으로 가능해야함. 2. 크롬 및 기타 프로그램도 고려." 그 전에는 브라우저에 `stop_process` 가 한 번도 실행될 수 없었다:
   이 PC 의 Chrome 은 프로세스가 32개라 위 규칙에 걸렸고, 엔진이 제품 이름("Google Chrome")으로 말한 대상은 그 이름의 프로세스가 없어 `target_not_found` 였다).
   ① **제품 이름으로 찾기**: 그 이름의 프로세스가 없으면 실행 파일의 제품 이름 · 파일 설명이 그 이름인 프로세스를 찾는다(`FindByProduct`, 로그 `target_resolved_by_product`). 실행 파일 이름이 둘 이상이면 고르지 않는다(`refused`).
      찾은 뒤에도 4번의 금지 목록은 실행 파일 이름으로 다시 본다.
   ② **프로그램 = 프로세스 덩어리**: 같은 이름의 프로세스를 부모 → 자식으로 묶어(`Executor.Trees` — 부모가 자식보다 늦게 시작했으면 PID 를 물려받은 남이다) 뿌리 하나를 프로그램 하나로 센다.
      닫기를 요청하고 원복 지점에 적는 것은 **뿌리뿐**이다. 딸린 프로세스(탭 · 그래픽 · 확장)는 뿌리가 끝나면 스스로 끝나고(3초 기다린 뒤 남은 것만 끝낸다 — 로그 `followers`, `stopped` 에 "딸린 프로세스 N개 (함께 끝남)"),
      다시 켤 때 딸린 프로세스의 명령줄로 켜면 깨진 프로세스만 생긴다.
   ③ **같은 프로그램이 여럿 떠 있으면 기록이 짚은 쪽만**(로그 `narrowed_by_snapshot`, `by`): 스냅샷의 "많이 쓴 프로세스"(`resource_recent.top_*`)에 든 덩어리만 남긴다(`by: any_list`).
      기록에서 PC 가 CPU 로 바빴으면 **CPU 목록만** 본다(`by: cpu_list`) — 메모리 · 디스크 목록에는 그저 큰 프로그램(사용자가 쓰던 브라우저 창)도 들기 때문이다(12/6 이 PC 의 기록: 시연 Edge 는 CPU 목록에,
      쓰던 Chrome 의 프로세스 셋은 메모리 · 디스크 목록에 있었다). "바빴다"는 마지막 측정에서 CPU 목록의 합이 50% 이상이거나(수집기를 오래 켜 둔 PC 에서는 구간 평균이 묽어진다) 구간 평균이 50% 이상인 것이고,
      가장 많이 쓴 덩어리의 1/4 에 못 미치는 덩어리는 짚은 것으로 치지 않는다(`MinorCpuShare`). 50% 는 9-1 의 확인과 같은 선이다. 짚은 것이 없으면 모두가 대상이다.
   계획(`plan`)의 "실행하면:"에 "대상은 프로그램 N개(pid …)이고, 딸린 프로세스 M개는 함께 끝납니다"를 적는다. 화면 안의 다른 실행기(앱의 [점검 진행 — 자동으로 해 주세요])는 프로세스를 이름으로 하나씩 끄므로,
   같은 이름이 8개를 넘는 프로그램은 실행하지 않고 [원인 추적 · 조치…]로 보낸다(`ActionExecutor.MaxSameNameProcesses`).
   ④ **부른 쪽이 거는 한계 — `--only-roots <pid,pid>`**(12/6 20시): 위의 ①~③으로 고른 대상(뿌리) 가운데 이 목록에 없는 것이 하나라도 있으면 **아무것도 끝내지 않는다**(`refused`, 로그 `outside_only_roots`,
      원복 지점도 적지 않는다). 좁히기만 한다 — 목록에 있다고 대상이 되지는 않고, 목록에 있는 것만 골라 끝내지도 않는다(실행기의 판단과 부른 쪽의 허락이 다르면 사람이 볼 일이다).
      반복 시연이 "시연이 켠 창만"을 코드로 지키려고 쓴다: ③의 좁히기는 기록에 달려 있어서, 발표자가 쓰던 같은 브라우저의 창이 그 순간 CPU 를 많이 쓰면 함께 대상이 된다 — 그때는 실행하지 않고 멈춘다.
5. 실행 전에 원복 지점을 적는다(끝낼 프로세스의 경로와 인자). 경로를 모르거나 적을 수 없으면 실행하지 않는다. 로그의 `restore_point` 가 `stopped` 보다 먼저다.
5-1. **(12/6) 프로그램 끝내기는 정상 종료 먼저**(정태웅: "경고 넣고, 정상종료 시도 동의" — 사람 채점 메모 "작업종료를 강제하는 조치 레벨이 1단계라 문제발생할 수 있음"). 보이는 창이 있는 대상에는 원복 지점을 적은 뒤 닫기를 요청하고(`WM_CLOSE` — 프로그램이 저장 확인 창을 띄울 수 있다) `--close-wait-sec`(기본 8초) 기다린다. 
   끝나면 강제 종료(`Kill`)를 부르지 않는다(`stopped` 에 "정상 종료"). 끝나지 않거나 창이 응답 없음이면 **강제로 끝내지 않고 `needs_force` 로 멈춘다** — 화면이 "강제로 끝낼까요? 저장하지 않은 작업은 사라집니다"를 묻고, 예를 고르면 `--force-kill` 로 다시 부른다. 
   보이는 창이 없는 대상(배경 프로그램 · 숨은 창만 가진 상대 — 시연 사건 6 의 FaultLab `hold` 가 그렇다)은 저장할 화면이 없어 예전처럼 바로 끝낸다. 계획(`plan`)의 "실행하면:"에 이 순서를 적고, 화면의 확인 창에 "저장하지 않은 작업은 사라질 수 있어요"를 넣었다. 
   이 PC 에서 우리 시험 프로그램으로 확인(스파이크): 응답하는 창 → 8초 안에 끝남 · 응답 없는 창 → 요청하지 않고 `needs_force` · 창 없음 → 바로 끝냄. 시험 5개(`ExecutorTests`, 92 → 97). 
   앱 안의 다른 실행 경로(송민석의 [점검 진행 — 자동으로 해 주세요], `SystemOps.KillProcess`)도 창이 있으면 정상 종료를 먼저 요청하고, 끝나지 않으면 강제로 끝내지 않고 사용자에게 넘긴다(되묻는 창이 없는 경로라 원인 추적 창으로 안내). 
   **(12/6 저녁)** 창은 닫혔는데 프로세스가 남는 프로그램(브라우저의 "닫은 뒤에도 계속 실행", 트레이로 가는 프로그램 — `CloseResult.WindowClosed`: 닫기를 요청한 뒤 그 프로세스에 보이는 창이 하나도 없다)은 저장할 화면이 이미 없으므로 남은 배경 프로세스를 끝낸다.
   창이 다른 창(안내 · 확인 창)에 막혀 닫기 요청을 받지 않으면 `needs_force` 다. 이 PC 에서 본 것: **Edge 는 새 프로필의 첫 실행 때 안내 창을 띄우고 그동안은 닫히지 않는다**(`CloseMainWindow` 가 false — 두 번째 실행부터는 0.3초에 닫힌다. Chrome 은 첫 실행에도 0.2초). 
6. 스냅샷의 PID 는 이름이 같을 때만 쓴다(그 사이 다른 프로그램이 그 PID 를 받았으면 `target_not_found`).
7. "상대 끝내기"는 **지금 멈춰 있는 창이 있을 때만** 실행한다. 진단과 실행 사이에 창이 풀렸거나 이미 닫혔으면 끝낼 이유도 효과를 확인할 길도 없다
   — `nothing_to_fix`, 원복 지점도 만들지 않는다(12/4 05시. 응답 없음 보고서만 보고 내린 진단은 보통 창이 닫힌 뒤에 온다).
8. **엔진이 "근거가 약하다"고 한 진단(`weak_evidence`)의 조치는 수준이 맞아도 스스로 실행하지 않는다**(`weak_evidence`, 원복 지점도 만들지 않는다 — 12/4 05:40).
   `CLAUDE.md` 원칙 3 의 보조 규칙("신뢰도가 낮으면 Lv0~2 라도 상향")을 코드로 옮긴 것이다. 약한 진단의 첫 단계는 "의심 프로그램 끝내기" 같은 넓은 점검일 수 있다
   — 게스트에서 본 것: 창 감시가 꺼진 기록의 첫 진단이 백신 43% · 첫 단계 `stop_process:Google Chrome` 이었고, 실제 원인은 다른 프로그램이었다.
   그때 할 일은 끝내기가 아니라 더 읽기다(`observe`). 관찰로 원인이 가려지면 둘째 진단은 약하지 않고, 그 조치는 실행된다. 사용자가 직접 확인하면(`--yes`) 약한 진단도 실행한다.
9. 실행 후 확인한다: 멈췄던 창이 다시 응답하는가를 1초마다 본다(기본 20초). 두 번 연달아 응답하면 `recovered`.
9-1. **(12/6 저녁) 느려짐(`symptom.type = slow`)의 확인은 PC 부하다** — 그 전에는 느려짐에서 프로그램을 끝낸 뒤 확인할 것이 없어 늘 `not_verified` 였다. 멈춘 창이 없는 조치에서,
   끝내기 전(2초 동안)과 끝낸 뒤(2초 기다린 뒤 2초 동안)에 PC 전체 CPU(`GetSystemTimes` 의 두 시점 차이) · 메모리(`GlobalMemoryStatusEx`)와 대상 프로그램의 몫을 잰다(읽기만 한다).
   끝내기 전에 바빴던 자원(CPU 50% 이상 · 메모리 85% 이상)이 모두 풀리면 — CPU 는 50% 미만이면서 15%p 이상 내려감, 메모리는 85% 미만이면서 5%p 이상 — `load_relieved` → 엔진에 `solved`.
   그대로면 `load_same` → **끝낸 프로그램을 스스로 다시 켜고**(10번) 엔진에 `not_solved`. 끝내기 전에도 바쁘지 않았으면 효과를 잴 수 없어 `not_verified` 로 두고 사람이 답한다.
   잰 값은 `verify_details` 의 "끝내기 전: … / 끝낸 뒤: …" 두 줄과 `load_before` · `load_after`(숫자)에 남는다. 기준값 50 · 85 · 15 · 5 는 근거를 재서 정한 것이 아니라 정한 값이다(`Executor.BusyCpuPct` 등).
10. 나아지지 않았으면(`still_hung` · `load_same`) 또는 멈췄던 프로그램이 사라졌으면(`victim_gone`) 끝낸 프로그램을 **스스로 다시 켠다**.
11. 풀렸으면 끝낸 프로그램을 다시 켜지 않는다(원인이었다). 사용자가 원하면 `restore`.
    **(12/6 저녁) 다시 켜기는 셸을 거친다**(`UseShellExecute`). 다시 켠 프로그램이 실행기의 표준 출력 관을 물려받으면, 그 프로그램이 떠 있는 동안 실행기를 부른 화면이 출력이 끝나기를 기다리며 멈춘다
    (브라우저처럼 오래 떠 있는 프로그램을 되돌릴 때 — 스파이크: 고치기 전 11.2초 동안 막힘 → 0.2초). 같은 경로 · 같은 인자로 켜므로 브라우저는 같은 프로필 · 같은 페이지로 돌아온다.
12. **사용자의 허락이 있어야 하는 관찰(지금은 `browser_extensions`)은 `--allow-observe` 에 그 이름이 없으면 실행하지 않는다**(12/4 낮, `docs/handoff.md` 7절 13번) — 수집기를 부르지 않고 `not_allowed` 로 끝난다.
    진단의 항목이 `needs_permission` 을 적지 않아도 실행기의 목록(`Observer.NeedsPermission`)이 막는다. 다른 관찰을 허락한 것으로는 열리지 않는다. 허락은 로그에 `observe_allowed_by_user` 로 남는다.
    브라우저 이름은 다섯(chrome · edge · brave · vivaldi · whale) 가운데 하나여야 한다(아니면 `refused` — 인자를 끼워 넣을 수 없다). 수집기 인자는 실행기가 정한다: `--list-browser-extensions <브라우저> --json --mark-time <표시 시각>`.
    결과는 스냅샷 사본의 `browser_extensions` 에, `observed_after_mark = {at, browser, allowed_by_user: true}` 와 같이. 그 브라우저가 없으면 `nothing_seen`. 원래 스냅샷은 고치지 않는다.
    게스트에서 확인(12/4 11:21~11:35, `lab/README.md` ⑲): 허락 있음 → 실제 Edge 프로필에서 확장 2개를 읽어 더함(실험용 "Page Helper" 포함), 허락 없음 → `not_allowed` · 수집기 호출 없음.

**수준 2 · 3 (12/5, `Changes.cs`)** — 위 1~8번에 더해:

13. **수준 3 은 건마다 사용자의 명시적 승인이 있어야 한다**(`--approval <파일>`). 승인 파일은 화면이 승인 창에서 사용자가 체크하고 [승인하고 실행]을 누른 뒤 만든다:
    `{automation, check_id, diagnosis_sha256, approved_at, approved_by: "user", statement}`. 실행기는 **조치 문자열 · 점검 단계 · 진단 파일의 SHA-256 이 모두 같고 30분 안의 것**일 때만 받는다 —
    다른 조치나 다른 진단으로 옮겨 쓸 수 없고(`needs_approval`), `approved_by` 가 `user` 가 아니면 받지 않는다. 승인은 고른 수준을 올려 주지 않는다(수준 2 를 골랐으면 `level_too_low`).
    한 바퀴(`loop`) 안에서 새로 만든 진단에는 미리 승인할 수 없다 — 수준 3 의 단계는 `needs_approval` 로 끝나고, 화면이 그 진단으로 승인을 받아 `run --step` 을 부른다. AI(ce-ai)는 실행기를 부르지 못한다(쓸 수 있는 도구는 원본 읽기 넷과 답 제출뿐).
14. **실행 전 위험 판정은 실행기가 한다(6.1절)** — 판정이 Lv4 면 실행하지 않고 이유를 돌려준다(`refused`, `risk_verdict: lv4`):
    드라이버 — 저장장치 · 볼륨 · 프로세서 계열 장치(`DiskDrive` `SCSIAdapter` `HDC` `Volume` …), Windows 에 포함된 드라이버(INF 가 `oem*.inf` 가 아님), 부팅 시작 드라이버(서비스 Start=0),
    종류 · 드라이버 정보를 읽지 못한 장치. 같은 이름에 드라이버가 다른 장치가 여럿이면 고르지 않는다.
    **12/5 저녁(정태웅 ㉧: "업그레이드, 되돌리기를 시연에 쓸 것임. 안내하고 유저가 수락하면 조치 진행")**: 화면을 그리는 유일한 그래픽 드라이버는 Lv4 에서 빠졌다 —
    `risk_verdict: caution` 과 `risk_note`("바꾸는 동안 화면이 몇 초 꺼졌다 켜지고 …")를 계획 · 승인 창에 크게 보이고, 승인하면 다른 Lv3 와 같이 실행한다(원복 꾸러미 먼저 · 장치 오류와 화면 드라이버 복구 4101 을 지켜봄 · 나빠지면 스스로 되돌림).
    그래픽 드라이버(화면이 둘 이상) · 네트워크 어댑터도 `caution`(잠깐 깜빡임 · 인터넷이 잠깐 끊김).
    서비스 — Windows · 보안 핵심 서비스 목록(`WinDefend` `mpssvc` `BFE` `RpcSs` …), Windows 폴더의 실행 파일 · `svchost` 로 도는 서비스, 부팅 시작 드라이버, **장치 종류의 상 · 하위 필터로 등록된 드라이버**(끄면 키보드 · 디스크가 멈춘다), 수집기 자신.
    프로그램 — Windows 구성 요소(SystemComponent), Microsoft 의 것, 이 도구 자신, **기관(도메인 · Entra ID 가입) PC 의 보안 프로그램**(국내 금융 · 공공 보안 모듈과 백신 제조사 목록), 제거 방법이 등록되지 않은 것.
    방화벽 · Defender 예외 — 대상 프로그램이 지금 떠 있어 실행 파일 위치를 알아야 하고, Windows 폴더의 프로그램은 예외로 두지 않는다. Defender 가 아닌 백신은 제품마다 달라 `not_implemented`(안내만).
15. **수준 2 이상은 관리자 권한이 없으면 아무것도 하지 않는다**(`needs_admin`). 화면은 앱이 관리자가 아니면 그 실행 한 번만 Windows 의 관리자 확인(UAC)을 거쳐 올린다.
16. **원복 지점을 실행 전에 적고, 못 만들면 실행하지 않는다**(`restore-change.json`): 서비스 — 시작 유형 · 돌고 있었는지, 방화벽 · 예외 — 넣은 규칙 이름 · 경로,
    드라이버 — 장치 · 하드웨어 id · 바꾸기 전 INF · 판, 그리고 **바꾸기 전 드라이버 꾸러미를 `pnputil /export-driver` 로 기록 폴더에 내보낸 사본**(못 내보내면 실행하지 않음),
    프로그램 — MSI 면 **지우기 전 설치 꾸러미 사본**(원래 설치 폴더의 .msi, 없으면 Windows Installer 가 보관한 사본), 그리고 Windows 시스템 복원 지점. 둘 다 못 만들면 실행하지 않는다.
17. **실행 뒤 확인하고, 나빠졌으면 스스로 원복한다**: ① 바꾼 장치가 오류 상태(문제 코드 ≠ 0)인가 ② 재현 확인 프로그램(`--verify-command`)이 0 으로 끝나지 않는가
    ③ 지켜보는 동안(`--watch-sec`, 기본 20초) 대상 프로그램의 강제 종료(1000) · 응답 없음(1002), 화면 드라이버 복구(4101), 하드웨어 오류(WHEA)가 새로 생겼는가. 하나라도 있으면 `worse` → 원복 →
    **원복 뒤 같은 확인을 한 번 더 해** `restore_check: ok | still_bad` 를 적는다. 시작 유형 변경은 다시 시작해야 적용되므로 `needs_reboot`(사람이 [되돌리기]).
    실행이 도중에 실패하면(바뀐 것이 있을 수 있으니) 원복 지점대로 되돌리고 `failed`. 드라이버가 실제로 바뀌지 않았으면(되돌릴 이전 판이 없음) 아무것도 하지 않은 것으로 끝낸다.
18. **`restore` 는 여러 번 불러도 같다** — 이미 바꾸기 전 상태면 아무것도 하지 않는다. 실행기가 도중에 강제로 꺼져도 원복 지점이 먼저 적혀 있어 `restore` 로 되돌린다.
    제조사 제거 프로그램으로 지운 것(MSI 가 아님)은 실행기가 다시 설치하지 못한다 — 시스템 복원 지점 번호를 알려 주고(재부팅이 필요한 복원이라 실행기가 하지 않음) 사람이 한다.

실험실 게스트에서 본 것(12/4, `lab/README.md` ⑯ · ⑰ — 위 7 · 8번과 `loop` 명령은 05:07 뒤에 쓴 것이라 ⑰의 줄에서만 확인된다):

| 사례 | 고른 수준 | 결과 |
|---|---|---|
| `loop-wait-message` (office1) | 1 | 엔진 1순위 = 기다리던 상대(49.4%) → 원복 지점 기록 → 상대 끝냄 → 2초 뒤 창이 다시 응답(`recovered`), 다시 켜지 않음 |
| `loop-wait-message-lv0` (office1) | 0 | 같은 진단 → `level_too_low`, 아무것도 끝내지 않음 |
| `loop-wait-process` (office1) | 1 | 기다림의 종류만 다르다(상대 프로세스의 종료). 엔진 1순위 = 상대(49.5%) → 끝냄 → 2초 뒤 `recovered`. 표시부터 39초. 전 · 후 화면: 사례 폴더 `shots\054114.png` · `054216.png` |
| `loop-observe-wait-message` (office1) | 1 | 첫 진단은 가리키는 기록 없음(백신 56.9%, 약한 진단) + 관찰 요청 → `observe`(13초, 1행) → 둘째 진단 = 상대(53.6%) → 끝냄 → 2초 뒤 `recovered`. 표시부터 52초 |
| `loop-observe-wait-mutex` (office1) | 1 | 이름 있는 잠금. 첫 진단 백신 43.4%(약한 진단, 첫 단계는 "Google Chrome 끝내기") → 관찰 1행 → 둘째 진단 = 잠금을 쥔 상대(49.5%) → 끝냄 → 2초 뒤 `recovered`. 52초 |
| `loop-observe-wait-message` (dev1) | 1 | 다른 게스트(4 CPU). 첫 진단 백신 43.5%(약한 진단, 첫 단계는 "Microsoft Edge 끝내기") → 관찰 1행 → 둘째 진단 = 상대(49.5%) → 끝냄 → 2초 뒤 `recovered`. 52초 |
| `loop-wait-recovered` (office1) | 1 | **7번** — 멈춘 창이 22초 만에 스스로 풀린 뒤(35초째)에 표시. 엔진 1순위 = 기다리던 상대(53.6%, 약한 진단 아님, 첫 단계 "상대 끝내기" 자동) → 실행기 `nothing_to_fix`("멈췄던 프로그램이 지금은 응답합니다 — 끝낼 이유가 없어 실행하지 않았습니다"), **아무것도 끝내지 않음**. 36초 |
| `loop-weak-no-action` (office1) | 1 | **8번** — 같은 상황에서 창 감시를 끈 수집기. 첫 진단 백신 43.6%(약한 진단, 첫 단계는 "Google Chrome 끝내기" 자동) → 관찰 13초 · `nothing_seen`(창이 이미 풀려 있었다) → 실행기 `weak_evidence`, **아무것도 끝내지 않음**. 50초 |
| `loop-exec-observe-wait-message` (office1) | 1 | **`ce-exec loop` 한 명령** — 첫 진단 백신 56.9%(약한 진단) → 관찰 1행(`hung_when_observation_began: true`) → 둘째 진단 = 상대(53.6%) → 끝냄(pid 9164) → 2초 뒤 `recovered`, 다시 켜지 않음. 명령 자체는 16.6초, 표시부터 52초. 사례 폴더 `loop\` 에 진단 2개 · 관찰 · 원복 지점 · 조치 로그 11줄 |

`result.json` 의 `engine_result`(`solved` / `not_solved` / `skipped`)는 `crash_engine session report --result` 에 그대로 넣는 값이다.

### 게스트에서 본 것 (12/5 — 수준 2 · 3, `try1` 체크포인트 `drvtest-v1`, 관리자)

시험 장치: **`lab/vm/driver-test/`** — 커널 코드가 없는 INF 전용 드라이버 1.0 · 2.0 을 실험실 시험 인증서로 서명하고(인증서는 게스트에서만 신뢰), ROOT 열거 가상 장치 `PCA Test Device` 에 붙인다.
증상 앱 `PcaDeviceApp.exe` 는 그 장치의 드라이버가 2.x 면 죽는다(= "드라이버를 올렸더니 프로그램이 꺼진다"). 엔진 진단은 `snapshot-driver-update.json`(드라이버 2.0 으로 바뀐 직후 앱이 두 번 꺼짐)을
이 PC 의 엔진에 넣어 얻었다 — 층 DRIVER 47.5%, 1순위 앱 자체 44%, **2순위 PCA Test Device(최근 드라이버 변경) 34%**, 점검 3단계 = `driver_rollback:PCA Test Device`(Lv3). 결과 원본은 `F:\pca-vm\driver-test\results-20261205\`.

| 시험 | 결과 |
|---|---|
| 승인 없이 수준 3 | `needs_approval`, 장치 1.0 그대로 |
| **드라이버 1.0 → 2.0 업데이트, 재현 확인 = 증상 앱** | 앱이 죽음(0xE0434352 + 이벤트 1000) → `worse` → **실행기가 스스로 내보내 둔 1.0 을 다시 붙임** → 원복 뒤 확인 통과(`restore_check: ok`). 14.4초. 로그: requested > approved_by_user > restore_point > changed > worse > restored > restore_checked > executed |
| 사람이 2.0 으로 올려 앱이 죽는 상태 → 엔진의 3단계(드라이버 롤백) plan · 승인 · run | plan: `needs_approval`(위험 판정 ok, "실행하면 / 되돌리기" 문구) → run: 2.0 → 1.0, 확인 통과(10.2초) |
| 그 롤백을 `restore` | 2.0 으로(바꾸기 전 상태). 두 번째 `restore` 는 아무것도 하지 않음 |
| 실행기를 지켜보는 도중 강제 종료 | 장치는 이미 1.0 → `restore` 로 2.0 |
| 게스트의 진짜 장치(가상 디스크 · Hyper-V 화면 · 네트워크 · 키보드)에 롤백 plan | 모두 `refused` Lv4 — 저장장치 계열 / Windows 포함 드라이버 |
| Windows 가 기억하는 이전 판이 없을 때(같은 2.0 을 다시 붙인 뒤) 롤백 | 장치가 바뀌지 않음을 확인하고 끝냄 — "되돌릴 이전 드라이버가 없습니다 … 제조사의 이전 버전 꾸러미로" (원복 대상 없음) |
| **Node.js 22.6.0(공식 MSI, 체크섬 확인) 제거, 재현 확인 = `node --version`** | 지운 뒤 확인 실패 → `worse` → **지우기 전 MSI 사본으로 다시 설치** → 확인 통과. 33초. Windows 시스템 복원 지점도 실제로 생김(번호 1) |
| 같은 제거, 확인 통과 | 지운 채로 둠 → `restore` 로 다시 설치 |
| Microsoft Edge 제거 plan | `refused` Lv4(Microsoft 구성 요소) |

**화면 — 실제 앱을 UI Automation 으로 누름**(`lab/vm/ui-test/guest-ui-test.ps1`, 묶음 2026.12.05.3 시험판): [원인 추적 · 조치…] → 살펴보기 → 단계 3개가 판정과 함께
(① Defender 10분 끄기 · Lv2 · 실행기가 하지 않는 조치 → 실행 버튼 꺼짐 ② 프로그램 업데이트 · Lv3 · 실행기에 없는 조치 ③ 드라이버 롤백 · Lv3 · 실행할 수 있음 · 승인 필요)
→ ③ + Lv3 → 승인 창(체크 전 [승인하고 실행] 꺼짐) → **취소: 실행 기록 0 · 장치 그대로** → 다시 → 체크 → 승인 → 23초 뒤 2.0 → 1.0, 확인 통과, 승인 파일 · 원복 지점 남음
→ [되돌리기] → 확인 창 "예" → 2.0, 창에 "되돌렸습니다". 같은 시험으로 찾아 고친 화면 결함 셋: 수준을 바꿔도 단계 안내가 옛 수준을 말함 · 살펴보기의 첫 단계 줄이 "고른 수준이 낮아 실행하지 않음"으로 보여 헷갈림 · 결과 줄이 스크롤 아래에 있음.

### 게스트에서 본 것 (12/10 — 수준 2, `try1` 체크포인트 `clean`, 관리자)

12/5 까지 수준 2 는 단위 시험뿐이었다. 12/10 16:27 에 수준 2 의 동작 넷을 **게스트에서 한 번씩 실제로 실행하고 되돌렸다**(동작마다 1회 — 되풀이하지 않았다. 스크립트 전체 80초).
실행기는 발표 판 묶음 **2026.12.09.7** 의 것 그대로다(`ce-exec.exe` sha256 `2DFA30C3…22DC7` · `ce-exec.dll` `0C5E713F…D8C33` — 게스트 안에서 다시 잰 값이 같다). 게스트의 바탕 화면 세션에서 관리자로 돌렸다(`guest.ps1 -RunFile … -Desktop`).
대상은 게스트에만 둔 해 없는 것이다: 아무 일도 하지 않는 서비스 `PcaLabSvc`(`sc create`, 자동 시작) · 기다리기만 하는 프로그램 `PcaLabApp.exe` · 서비스가 돌면 0 을 내는 `PcaLabCheck.exe`(`lab/vm/lv2-test/`).
순서는 넷 다 같다: 바꾸기 전 상태를 Windows 에서 읽음 → `plan` → `run --level 2 --yes` → 상태를 다시 읽음 → `restore` → 상태를 다시 읽어 처음과 글자까지 견줌.

| 동작 | 대상 | 바꾸기 전 | `run` 뒤 | `restore` 뒤 | 처음과 같은가 | run / restore |
|---|---|---|---|---|---|---|
| `stop_service` | `PcaLabSvc` | Running · 자동(Start=2) | **Stopped** · 자동 | Running · 자동 | 같음 | 6.3초 / 0.1초 |
| `service_start_type` | `PcaLabSvc` → 사용 안 함 | Running · 자동(Start=2) | Running · **사용 안 함(Start=4)** | Running · 자동(Start=2) | 같음 | 0.1초 / 0.1초 |
| `firewall_allow` | `PcaLabApp.exe` | 'PCA allow PcaLabApp' 규칙 0개 | **2개**(들어오는 것 · 나가는 것, 허용) | 0개 | 같음 | 6.4초 / 0.3초 |
| `av_exclude` | Microsoft Defender : `PcaLabApp.exe` | 프로세스 예외 0개 | **1개**(`C:\lab\lv2\PcaLabApp.exe`) | 0개 | 같음 | 9.0초 / 1.9초 |

**넷 모두 실행으로 바뀌었고, `restore` 뒤 처음 상태와 같았다(4/4).** run 의 시간은 대부분 실행 뒤 지켜보는 6초(`--watch-sec 6`)다. 시작 유형은 `needs_reboot`(다시 시작해야 적용) — 게스트를 다시 시작해 효과를 보지는 않았다.

그 밖에 같은 실행에서 본 것(각 1회):

| 시험 | 결과 |
|---|---|
| **수준 2 에서 "나빠지면 스스로 원복"** — `stop_service` 에 재현 확인 `--verify-command PcaLabCheck.exe` | 서비스를 멈춘 뒤 확인 실패(종료 코드 1) → `worse` → **실행기가 스스로 서비스를 다시 시작** → 원복 뒤 같은 확인 통과(`restore_check: ok`). 12.3초. 서비스 상태는 처음과 같음. 로그: requested > restore_point > changed > worse > restored > restore_checked > executed |
| **수준 1 "끝냈는데 나아지지 않으면 다시 켜기"** — 다른 것(PowerShell 넷)이 CPU 를 100% 쓰는 동안 `stop_process:PcaLabApp.exe`(증상 slow) | 끝내기 전 PC 전체 CPU 100% → 끝낸 뒤 100% → `load_same` → **끝낸 프로그램을 적어 둔 경로로 다시 켬**(pid 8988 → 2604, 같은 경로), `engine_result: not_solved`. 10.4초 |
| 같은 원복 지점으로 `restore` 를 한 번 더 | 아무것도 바뀌지 않음(서비스 상태 그대로) |
| **거부 12건** — 전부 `plan` 이 아니라 실제 `run --yes` 로 부르고 앞뒤 상태를 읽음 | **12건 모두 실행되지 않았고 상태가 그대로**: `stop_service:WinDefend` · `service_start_type:WinDefend:disabled` → `refused` Lv4(Windows · 보안에 꼭 필요한 서비스) / `stop_service:Spooler` → `refused` Lv4(Windows 에 포함된 서비스 — 이름 목록에 없어도 실행 파일 위치로 막힘) / `firewall_allow:powershell.exe` · `av_exclude:Microsoft Defender:powershell.exe` → `refused`(Windows 의 프로그램) / `av_exclude:AhnLab V3:…` → `not_implemented` / 수준 1 을 고르고 `stop_service` → `level_too_low` / `stop_process:lsass.exe` · `explorer.exe` → `refused`(pid 그대로) / 엔진이 실제로 낸 진단 셋(묶음의 엔진 + 예시 스냅샷 s3 · s2 · s1): `av_realtime:Microsoft Defender:pause:600` → `refused`(실시간 감시 켜진 그대로) · `stop_service:nxkeyfilt.sys` · `service_start_type:vgk.sys:disabled` → `target_not_found`(게스트에 그 제품이 없음) |

읽을 때의 단서:
- **수준 2 단계의 진단 파일은 손으로 만든 것이다**(단계 하나짜리 — 엔진의 조치 id `a_finsec_stop` · `a_anticheat_stop` · `a_firewall_allow` · `a_av_exclude` 와 자동화 문자열 틀 그대로, 대상만 실험실 것). 엔진은 이 단계를 자기가 아는 보안 제품(금융 보안 모듈 · 안티치트 · 보안 제품의 방화벽)에만 내는데 게스트에는 그런 제품이 없다. 스냅샷도 손으로 만들었다(12/5 의 `snapshot-driver-update.json` 과 같은 방식). 엔진이 실제로 낸 진단은 거부 · 대상 없음 세 건에만 썼다.
- 대상은 시험용 서비스 · 프로그램이다. 실제 보안 제품의 서비스 · Defender 가 아닌 백신 · 이 PC 나 컴퓨터실 PC 에서는 실행하지 않았다. 화면([원인 추적 · 조치…] 창)을 거친 수준 2 실행(관리자 확인 창 포함)도 하지 않았다 — 명령 줄로 불렀다.
- 방화벽 규칙의 전체 개수는 시험 동안 480 → 482 → 480 이었고 끝날 때 481 이었다. 남은 1개는 실행기의 것이 아니다 — 게스트의 방화벽 기록(`guest-firewall-events.txt`)에 실행기(netsh)의 추가 2 · 삭제 2 가 16:27:39 · 16:27:46 에, 그 뒤 16:27:49 · 16:28:12 에 Edge 업데이트 설치 프로그램이 자기 규칙을 바꾼 것이 적혀 있다.
- 찾은 것(고치지 않았다): `firewall_allow` · `av_exclude` · `service_start_type` 은 조치 로그에 `changed` 줄을 남기지 않는다(`stop_service` 만 남긴다). 무엇을 바꿨는지는 같은 로그의 `restore_point` 줄과 `result.json` 의 `changes` 에 있다.

결과 원본 `F:\pca-vm\driver-test\results-20261210-lv2\`(`guest-log.txt` · `run\summary.json` · 동작마다 `run\t*\` 의 `actions.log.jsonl` · `restore-change.json` · `result.json` · `restore-result.json` · `states.txt`, 손으로 만든 진단 `run\diag\`, `versions.txt`).
다시 하려면: `lab\vm\lv2-test\build.ps1` → `clone.ps1 -Restore try1 -Label clean -Boot` → `guest.ps1 -Name try1 -CopyTo F:\pca-vm\driver-test\lv2-kit -Dest C:\lab\lv2-kit` → `guest.ps1 -Name try1 -RunFile lab\vm\lv2-test\guest-lv2-test.ps1 -Desktop -TimeoutSec 900` → `guest.ps1 -Name try1 -CopyFrom C:\lab\lv2-test -Dest <결과 폴더>\run` → `clone.ps1 -Restore try1 -Label clean`. 끝난 뒤 `try1` 은 `clean` 으로 되돌려 꺼 두었다.

## 화면 — [원인 추적 · 조치…] 창 (12/4 낮, 7절 16번)

앱(송민석의 화면, 빌드용 작업 트리 `ui/wpf/CrashAnalyzer.UI/TraceFixWindow.xaml(.cs)` — 패치 `F:\pca-build\patches\ui-20261204.patch`)의 검진 결과 화면에 단추가 하나 생겼다.
창은 이 실행기의 `loop` 를 부르고 `loop.json` 을 단계별로 보여 주기만 한다(판단 없음):
1. [먼저 살펴보기 (바꾸지 않음)] = 수준 0 으로 한 바퀴 — 첫 진단 · (청하면) 관찰 · 다시 진단 · **할 일과 그 수준**. 아무것도 끝내지 않는다.
2. 엔진이 확장 목록을 읽자고 했고 허락이 없어 `not_allowed` 였으면, "확장 목록을 읽어도 됩니다(이름 · 설치 날짜만)" 체크 상자를 보인다. 체크하고 다시 살펴보면 `--allow-observe browser_extensions` 가 붙는다.
3. (12/5) 살펴본 진단의 **점검 단계 전체**를 실행기의 판정(`plan --step i --level 3`)과 함께 목록으로 보인다 — "Lv2 · 실행기가 하지 않는 조치", "Lv3 · 실행할 수 있음 · 승인 필요", "Lv4 — 안내만" 처럼.
   단계와 수준을 고르고 [이 단계 실행] → 수준 1 · 2 는 확인 창, **수준 3 은 승인 창**(할 일 · 실행하면 · 되돌리기 · 위험 판정 · 체크해야 켜지는 [승인하고 실행]) → 승인 파일을 만들어 `run --step i --level N --yes --approval …`.
   수준 2 이상이고 앱이 관리자가 아니면 그 실행만 관리자로(UAC). 시작 메뉴의 "PC Crash Analyzer (Administrator)" 로 켰으면 묻지 않는다.
   **승인 창의 AI 설명(12/5 저녁, 정태웅 ㉨: "설명을 붙이고, 가능함을 보이는게 중요")**: 창이 뜨면 사용자의 키로 AI 에 한 번 묻는다(`CrashAnalyzer.Ai/ActionExplanation.cs`,
   지시문 `Resources/action-explain-prompt.txt`, 판 `x1-2026-12-05`) — [왜 이 조치인가] [실행하면] [위험과 되돌리기] [하지 않아도 되는 경우]. 보내는 것은 증상 · 엔진의 1~3순위 후보(몫 · 근거 두 줄) ·
   이 조치의 계획(바꾸는 것 · 되돌리기 · 위험 판정 · 주의)뿐이고 기록의 원본은 보내지 않는다. 키는 등록한 것, 없으면 개발용 환경 변수 `ANTHROPIC_API_KEY`(ce-ai 와 같은 순서).
   키가 없거나 실패하면 그렇게 적고 승인은 그대로 할 수 있다. AI 는 설명만 한다 — 실행은 승인 뒤 실행기가. 받은 설명은 그 기록 폴더의 `approval-ai.json`(보낸 글 포함)에 남는다.
   같은 글 · 같은 호출을 명령 줄로: `ce-ai explain-action <진단> <plan.json>`(`--dry` 면 보낼 글만).
   확인(12/5): 이 PC 의 실제 앱에서 GPU 드라이버 되돌리기 단계(엔진 예시 기록 s7 → `driver_rollback:nvlddmkm.sys` → 실제 RTX 4070 Ti SUPER, `caution`)의 승인 창에 Haiku 설명이 붙었다(0.0005달러) —
   실행기 앞에 "계획 · 수준 0 만 통과" 안전 장치를 끼우고 **취소만** 눌렀다. 명령 줄로 실험실 PCA 사례도: "1순위는 프로그램 자체(44%)라 되돌려도 그대로일 수 있다"까지 받은 근거로만 말했다.
   **[드라이버 업그레이드 (새 꾸러미 고르기)…](12/5 저녁, ㉧)**: 고른 단계가 드라이버 되돌리기면 보인다. 사용자가 고른 .inf 로 그 장치를 바꾸는 요청(`<시각>-request\request.json` —
   살펴본 진단의 증상 · 후보에 `driver_update:<장치>:<inf>` 한 단계만 붙인 것)을 만들고, 실행기의 계획 → 승인 창(주의 · AI 설명) → 실행. 승인은 그 요청 파일의 해시(꾸러미 경로 포함)에 묶인다.
   지켜보는 20초 동안 사용자가 그 프로그램을 다시 켜 보다 꺼지면(이벤트 1000) 나빠진 것으로 보고 스스로 이전 판을 되붙인다 — 시연의 "업그레이드 → 나빠짐 → 되돌리기".
4. 결과(바꾼 것 · 끝낸 것 · 확인 · 본 것 · 되돌림 · 원복 뒤 확인), [되돌리기](`restore` — 수준 2 · 3 이면 관리자로), [기록 폴더 열기]. 기록 폴더: `%LOCALAPPDATA%\PcCrashAnalyzer\ce-exec\<시각>-preview|run`.
묶음에서는 `executor\CeExec\bin\Release\net8.0-windows\ce-exec.exe`(저장소와 같은 자리 — `RepoPaths.CeExecPath`, `CE_EXEC` 로 바꿀 수 있다). 묶음의 자체 확인이 수준 0 으로 예제 기록을 한 번 돌린다(아무것도 실행하지 않음).
~~창 자체를 사람이 눌러 본 것은 아직 없다~~ → **12/5: 실험실 게스트에서 실제 앱을 UI Automation 으로 눌렀다**(위 "게스트에서 본 것 (12/5)" — 사람의 손은 아니다). 이 PC 에서는 아직 누르지 않았다.

## 이 PC 에서 (12/4 11:13, 7절 16번 "먼저 이 PC 에서")

묶음 `PcCrashAnalyzer-2026.12.04` 의 프로그램만, **우리 시험 프로그램만** 대상으로(스크래치패드 `host-run.ps1` — 기록은 이 PC 의 임시 폴더, 밖으로 옮기지 않음):
수집기(콘솔판, 관리자 아님 — 커널 ETW 는 `권한 필요`로 빠짐) → 보조 프로그램 `PrintQueueHelper.exe hold window` → `FaultLab.exe hang-wait message`(Windows 의 응답 없음 보고서는 만들지 않음)
→ 10초 뒤 `m freeze FaultLab.exe` → 덤프(`hang_waits` 1행) → `ce-exec loop --level 0` → `--level 1 --yes`.

| 단계 | 결과 |
|---|---|
| 첫 진단 | 1순위 `PrintQueueHelper`(멈춘 프로그램이 기다리던 상대) **33.8%**, 약한 진단 아님. 게스트(46~54%)보다 낮다 — 이 PC 는 후보가 많고 관리자가 아니라 커널 기록이 없다 |
| 수준 0 | `level_too_low` — 할 일 `stop_process:PrintQueueHelper`, Lv1 필요. 아무것도 끝내지 않음 |
| 수준 1 | `executed` — `PrintQueueHelper`(pid 92688) 끝냄 → **2초 뒤 멈췄던 창이 다시 응답**(`recovered`), 되돌리지 않음. 한 바퀴 2.3초, 로그 8줄 |
| 그 밖 | 실행 전에 게임 · 안티치트 프로세스를 확인했다(없음). 끝낸 것은 우리가 띄운 보조 프로그램 하나뿐이고, 끝난 뒤 남은 시험 프로그램은 스크립트가 정리했다 |

첫 시도 두 번은 우리 쪽 문제로 멈췄다(고쳤다): 묶음에 보조 프로그램이 빠짐(같은 프로젝트를 두 이름으로 빌드할 때 SDK 가 앞 빌드의 파일을 지움 — `tools/package-demo.ps1` 이 프로젝트 사본에서 빌드하게 바꿈),
수집기에 보낸 첫 줄에 Windows PowerShell 이 바이트 순서 표시를 붙여 표시 명령이 무시됨(빈 줄을 먼저 보냄).

## 이 PC 에서 (12/6 저녁) — 설치된 브라우저로 "문제 → 탐지 → 진단 → 조치 → 해결 → 원복"을 되풀이

정태웅(12/6 저녁): "3. 원복 기능을 이용해서, 발표 중 시연용 컴퓨터에서 문제발생->탐지->조치->해결이 반복되는 시연을 제공. 4. 시연중간에 멈춰서 사람들이 확인할 수 있어야 함."
앱의 [시연: 문제 일으키기] → "반복: <브라우저> — 탭 하나가 CPU 를 계속 씀"(또는 `CrashAnalyzerUI.exe --demo-loop msedge --rounds 2 --demo-log <txt> --demo-shots <폴더>`)이 실행기를 이렇게 부른다 —
설치된 브라우저를 시연 전용 프로필로 켜고(페이지의 스크립트가 코어 수 − 2 개만큼 계산한다) → 단축키와 같은 '느려요' 표시 → 엔진의 진단 → `ce-exec run --step i --level 1` → 결과가 `solved` 면 `ce-exec restore`.
되돌리면 같은 인자로 켜지므로 같은 페이지가 열려 문제가 다시 생긴다. 화면은 엔진의 다음 점검이 그 브라우저를 끝내는 것일 때만 실행기를 부르고, 아니면 멈춘다. 자세한 것은 `docs/presentation-cases.md` "시연 3".

| 무엇 | 결과 (이 PC — 16코어 · Edge 158 · 쓰던 Chrome 프로세스 30~32개가 켜진 채) |
|---|---|
| Edge 두 바퀴(19:55~19:58) | 두 바퀴 모두 엔진 1순위 = Edge(33%). 실행기: 원복 지점(뿌리 1개) → 닫기 요청 → **정상 종료** + 딸린 프로세스 7개 함께 끝남 → 끝내기 전 PC 전체 CPU **91%**(그 가운데 Edge 87%) → 끝낸 뒤 **12% · 4%** → `load_relieved` → `solved`. `restore` 뒤 8초 만에 다시 91%. 한 바퀴 약 90초 |
| 첫 시도(19:47) | 새 프로필의 첫 실행이라 Edge 의 안내 창이 떠 있었다 → 닫기 요청을 받지 않음 → `needs_force` 로 멈춤(강제로 끝내지 않았다). 그 뒤 앱이 전용 프로필을 미리 한 번 켰다 끄게 했다(`RealPrograms.WarmUpIfNew`) |
| 쓰던 Chrome | 건드리지 않았다(기록의 메모리 · 디스크 목록에는 그 프로세스들이 있었다 — 4-1 ③). 시연이 끝난 뒤에도 그대로 |
| **Chrome 두 바퀴**(20:06~20:10 — 쓰던 Chrome 프로세스 30개가 켜진 채, `--only-roots` 를 걸고) | 먼저 계획만(`--plan-only`, 20:03): 대상은 뿌리 1개 = 시연이 켠 창. 실제 두 바퀴: 엔진 1순위 "chrome 의 탭(페이지)" 33% · 27%. 실행기: **정상 종료** + 딸린 프로세스 8개 → 끝내기 전 PC 전체 CPU **92%**(그 가운데 대상 86% · 87%) → 끝낸 뒤 **7% · 4%** → `load_relieved` → `solved` → `restore`(다시 켜진 창의 PID 를 창 제목으로 찾음). **쓰던 Chrome 은 그대로다** — 뿌리(12/5 에 켠 것)와 창이 그대로이고, 실행기 로그에서 닫기를 요청한 것은 시연 창의 뿌리 하나씩뿐 · 강제로 끝낸 것 0(`followers`: 8개 모두 스스로 끝남). 그 4분 동안 쓰던 Chrome 의 프로세스 30개 중 렌더러 1개가 사라지고 3개가 새로 생겼다(부모가 모두 쓰던 Chrome 의 뿌리 — Chrome 이 평소에 하는 프로세스 교체다) |
| **Whale 두 바퀴**(20:21~20:24 — 쓰던 Whale 없음) | Whale 의 `Application\whale.exe` 는 진짜 프로그램(`Application\<판>\whale.exe`)을 켜고 끝나는 발사대라, 앱이 켠 PID 와 브라우저의 뿌리가 다르다 — 앱은 시연 창을 창 제목으로 찾아 그 뿌리를 `--only-roots` 에 건다. 엔진 1순위 "whale 의 탭(페이지)" 33% · "whale" 34%. 실행기: **정상 종료** + 딸린 프로세스 7개 → PC 전체 CPU **94% · 90%**(대상 85% · 87%) → **5% · 7%** → `load_relieved` → `solved`. 원복 지점의 경로는 `<판>\whale.exe` 이고 `restore` 로 다시 켜졌다(새 PID = 창의 PID) |
| Edge 가 남긴 것 | Edge 는 창을 닫으면 빨리 켜지려고 창 없는 배경 프로세스(`--no-startup-window`, 기본 프로필)를 스스로 남긴다. 실행기가 켠 것이 아니고, 다음 바퀴에서 CPU 목록에 없어 대상이 되지 않았다 |

## 추가 관찰 (`observe`)

기록만으로 원인이 가려지지 않았는데 사용자가 표시한 뒤에도 그 일이 이어지고 있으면(창이 아직 멈춰 있으면), 지금 읽을 수 있는 것이 있다.
엔진은 그럴 때 진단에 `follow_up.observe` 를 붙이고(`engine/docs/tool_api.md`), 실행기는 그것을 수행한다.

- 실제로 읽는 것은 수집기다. 실행기는 수집기의 읽기 전용 모드를 **정해진 인자로만** 부른다: `BlackBox --watch-hung-windows <초> --json --mark-time <표시 시각>`.
- 얻은 것을 스냅샷의 **사본**(`snapshot-observed.json`)에 더한다. 원래 스냅샷은 고치지 않는다. 언제 읽었는지는 `hang_waits.observed_after_mark` 에 남는다.
- `observe` 가 아닌 것(`stop_process` 등)과 수준 0 이 아닌 것은 이 모드에서 실행되지 않는다(`refused`). 모르는 관찰은 `not_implemented`.
- 그 사본으로 엔진에 다시 진단을 청한다. 사슬에 다른 프로그램이 있으면 그 상대가 1순위가 되고 첫 단계가 수준 1 의 "상대 끝내기"가 된다.

### 한 바퀴 — `loop` (12/4 06시, `Loop.cs`)

"진단 → 관찰 → 다시 진단 → 조치 → 확인"의 순서는 처음에 실험실의 게스트 스크립트에만 있었다. `ce-exec loop` 가 그 순서를 한 명령으로 한다. 판단은 여전히 없다 —
무엇이 원인인지 · 무엇을 더 읽을지 · 무엇을 할지는 엔진의 진단에 적혀 있고, `loop` 는 순서만 지킨다:

1. 읽기가 먼저다. 진단이 관찰을 청했으면 조치보다 앞서 관찰한다.
2. 관찰이 스냅샷에 더한 것이 있을 때만 다시 진단한다. 더한 것이 없으면 남은 것은 첫 진단이고, 그것이 약한 진단이면 위 8번에 따라 아무것도 실행하지 않는다.
3. 조치는 마지막 진단의 첫 단계 하나뿐이고 위 1~11번을 그대로 지난다(수준 0 을 고르면 읽고 진단까지만 한다).
4. 엔진이 진단을 내지 못하면(첫 번째든 두 번째든) 아무것도 하지 않는다(`engine_failed`).

`loop.json` 에 첫 진단 · 관찰 · 둘째 진단 · 실행 결과의 요약과 걸린 시간이 남는다.

한 바퀴(실험실 시나리오 `loop-observe-wait-message`, `lab/README.md`):

```
표시 → 수집기 덤프 → 엔진 진단 ①(가리키는 기록 없음, 관찰 요청) → ce-exec observe(수준 0, 읽기)
     → 엔진 진단 ②(멈춘 프로그램이 기다리던 상대) → ce-exec run --level 1(상대 끝내기) → 창이 다시 응답하는지 확인 → 아니면 원복
```

## 빌드 · 시험

```powershell
$env:DOTNET_ROLL_FORWARD='LatestMajor'   # 이 PC 에는 .NET 10/11 런타임만 있다
dotnet test executor\CeExec.Tests\CeExec.Tests.csproj
dotnet publish executor\CeExec\CeExec.csproj -c Release -r win-x64 --self-contained   # 게스트용은 lab\vm\payload.ps1 이 만든다
```

시험은 PC 를 건드리지 않는다 — `ISystemOps` · `IChangeOps` 와 수집기 실행을 가짜로 바꿔 끼워, 무엇을 끝내고 · 바꾸고 · 되돌렸는지만 센다.
실제 Windows 동작(드라이버 교체 · 롤백 · 내보내기, MSI 제거 · 재설치, 시스템 복원 지점)은 실험실 게스트에서만 확인했다 — `lab/vm/driver-test/guest-exec-test.ps1` · `guest-uninstall-test.ps1`.
