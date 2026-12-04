# executor — 실행기 `ce-exec`

엔진이 정한 점검·조치를 **사용자가 고른 조치 수준 안에서** 실행하고, 실행 전 원복 지점 · 실행 후 확인 · 로그를 남기는 프로그램.
수집기(`collector/`)와 별개의 실행 파일이다: 수집기는 읽기만 하고, PC 를 바꾸는 일은 여기서만 한다(`CLAUDE.md` 원칙 3).
판단은 하지 않는다 — 무엇을 할지는 엔진이 정했고, 실행기는 해도 되는지 확인하고, 실행하고, 결과를 잰다.

2026-12-04 에 만들었다. 오전까지는 실험실 게스트(VM) 안에서만 실행했다. **정태웅 결정(12/4 08시, `docs/handoff.md` 7절 16번): 실험실 밖에서도 돌리고 화면에도 붙인다 — 먼저 이 PC 에서.**
→ 앱의 [원인 추적 · 조치…] 창이 이것을 부른다(아래 "화면"), 묶음 `PcCrashAnalyzer-2026.12.04` 에 들어 있다, 이 PC 에서 우리 시험 프로그램으로 한 바퀴를 돌렸다(아래 "이 PC 에서").

## 쓰는 법

```
ce-exec plan    --diagnosis d.json --snapshot s.json [--level N] [--step 0]
ce-exec run     --diagnosis d.json --snapshot s.json --level N [--yes] [--step 0] --out <폴더> [--verify-sec 20]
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

## 조치 수준 (중간발표 PPT 9쪽 그대로)

| 수준 | 뜻 | 실행기가 아는 동작 | 지금 실행되는 것 |
|---|---|---|---|
| 0 관찰 | 읽기만 | `observe:hung_windows`, `observe:browser_extensions:<브라우저>`(**사용자의 허락이 있어야** — 12번) | 됨 |
| 1 일시 조치 | 끝낸 것을 다시 켜면 원래대로 | `stop_process`, `toggle_overlay` | `stop_process` 만 |
| 2 설정 변경 | 원클릭 동의 뒤 | `av_realtime`, `av_exclude`, `firewall_allow`, `stop_service`, `service_start_type` | 없음 (`not_implemented`) |
| 3 시스템 변경 | Agent · 명시적 승인 | `clean_boot`, `launcher_repair` | **실행기가 실행하지 않는다** (`refused`) |
| 4 자동화 불가 | 안내만 | — | — |

## 지키는 것 (코드로 막은 것 — `Executor.cs` · `Observer.cs` · `Loop.cs`, 시험 `CeExec.Tests` 55개)

1. 고른 수준을 넘는 조치는 실행하지 않는다(`level_too_low`). 수준 3 이상은 어떤 인자로도 실행되지 않는다.
2. 엔진이 `confirm` 으로 낸 조치는 `--yes` 없이는 실행하지 않는다(`needs_confirmation`). `guide` · `manual` 은 안내만 한다.
3. 허용 목록에 없는 동작은 실행하지 않는다(`refused`).
4. 끝낼 수 없는 대상: Windows 핵심 프로세스(`csrss` `lsass` `svchost` `explorer` `dwm` …), 수집기와 실행기 자신, 그리고 "상대 끝내기" 조치에서 **멈춘 프로그램 자신**.
   같은 이름의 프로세스가 8개를 넘으면(브라우저 등) 대상을 가릴 수 없는 것으로 보고 실행하지 않는다.
5. 실행 전에 원복 지점을 적는다(끝낼 프로세스의 경로와 인자). 경로를 모르거나 적을 수 없으면 실행하지 않는다. 로그의 `restore_point` 가 `stopped` 보다 먼저다.
6. 스냅샷의 PID 는 이름이 같을 때만 쓴다(그 사이 다른 프로그램이 그 PID 를 받았으면 `target_not_found`).
7. "상대 끝내기"는 **지금 멈춰 있는 창이 있을 때만** 실행한다. 진단과 실행 사이에 창이 풀렸거나 이미 닫혔으면 끝낼 이유도 효과를 확인할 길도 없다
   — `nothing_to_fix`, 원복 지점도 만들지 않는다(12/4 05시. 응답 없음 보고서만 보고 내린 진단은 보통 창이 닫힌 뒤에 온다).
8. **엔진이 "근거가 약하다"고 한 진단(`weak_evidence`)의 조치는 수준이 맞아도 스스로 실행하지 않는다**(`weak_evidence`, 원복 지점도 만들지 않는다 — 12/4 05:40).
   `CLAUDE.md` 원칙 3 의 보조 규칙("신뢰도가 낮으면 Lv0~2 라도 상향")을 코드로 옮긴 것이다. 약한 진단의 첫 단계는 "의심 프로그램 끝내기" 같은 넓은 점검일 수 있다
   — 게스트에서 본 것: 창 감시가 꺼진 기록의 첫 진단이 백신 43% · 첫 단계 `stop_process:Google Chrome` 이었고, 실제 원인은 다른 프로그램이었다.
   그때 할 일은 끝내기가 아니라 더 읽기다(`observe`). 관찰로 원인이 가려지면 둘째 진단은 약하지 않고, 그 조치는 실행된다. 사용자가 직접 확인하면(`--yes`) 약한 진단도 실행한다.
9. 실행 후 확인한다: 멈췄던 창이 다시 응답하는가를 1초마다 본다(기본 20초). 두 번 연달아 응답하면 `recovered`.
10. 나아지지 않았으면(`still_hung`) 또는 멈췄던 프로그램이 사라졌으면(`victim_gone`) 끝낸 프로그램을 **스스로 다시 켠다**.
11. 풀렸으면 끝낸 프로그램을 다시 켜지 않는다(원인이었다). 사용자가 원하면 `restore`.
12. **사용자의 허락이 있어야 하는 관찰(지금은 `browser_extensions`)은 `--allow-observe` 에 그 이름이 없으면 실행하지 않는다**(12/4 낮, `docs/handoff.md` 7절 13번) — 수집기를 부르지 않고 `not_allowed` 로 끝난다.
    진단의 항목이 `needs_permission` 을 적지 않아도 실행기의 목록(`Observer.NeedsPermission`)이 막는다. 다른 관찰을 허락한 것으로는 열리지 않는다. 허락은 로그에 `observe_allowed_by_user` 로 남는다.
    브라우저 이름은 다섯(chrome · edge · brave · vivaldi · whale) 가운데 하나여야 한다(아니면 `refused` — 인자를 끼워 넣을 수 없다). 수집기 인자는 실행기가 정한다: `--list-browser-extensions <브라우저> --json --mark-time <표시 시각>`.
    결과는 스냅샷 사본의 `browser_extensions` 에, `observed_after_mark = {at, browser, allowed_by_user: true}` 와 같이. 그 브라우저가 없으면 `nothing_seen`. 원래 스냅샷은 고치지 않는다.
    게스트에서 확인(12/4 11:21~11:35, `lab/README.md` ⑲): 허락 있음 → 실제 Edge 프로필에서 확장 2개를 읽어 더함(실험용 "Page Helper" 포함), 허락 없음 → `not_allowed` · 수집기 호출 없음.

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

## 화면 — [원인 추적 · 조치…] 창 (12/4 낮, 7절 16번)

앱(송민석의 화면, 빌드용 작업 트리 `ui/wpf/CrashAnalyzer.UI/TraceFixWindow.xaml(.cs)` — 패치 `F:\pca-build\patches\ui-20261204.patch`)의 검진 결과 화면에 단추가 하나 생겼다.
창은 이 실행기의 `loop` 를 부르고 `loop.json` 을 단계별로 보여 주기만 한다(판단 없음):
1. [먼저 살펴보기 (바꾸지 않음)] = 수준 0 으로 한 바퀴 — 첫 진단 · (청하면) 관찰 · 다시 진단 · **할 일과 그 수준**. 아무것도 끝내지 않는다.
2. 엔진이 확장 목록을 읽자고 했고 허락이 없어 `not_allowed` 였으면, "확장 목록을 읽어도 됩니다(이름 · 설치 날짜만)" 체크 상자를 보인다. 체크하고 다시 살펴보면 `--allow-observe browser_extensions` 가 붙는다.
3. 수준을 고르고 [이 수준으로 실행] → 확인 창("할 일 · 원복 지점 · 나아지지 않으면 되돌림 · 끝내지 않는 대상") → `--level N --yes`.
4. 결과(끝낸 것 · 확인 · 되돌림), [되돌리기](`restore`), [기록 폴더 열기]. 기록 폴더: `%LOCALAPPDATA%\PcCrashAnalyzer\ce-exec\<시각>-preview|run`.
묶음에서는 `executor\CeExec\bin\Release\net8.0-windows\ce-exec.exe`(저장소와 같은 자리 — `RepoPaths.CeExecPath`, `CE_EXEC` 로 바꿀 수 있다). 묶음의 자체 확인이 수준 0 으로 예제 기록을 한 번 돌린다(아무것도 실행하지 않음).
**창 자체를 사람이 눌러 본 것은 아직 없다** — 아래 "이 PC 에서"는 같은 명령을 스크립트로 부른 것이다.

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

시험은 PC 를 건드리지 않는다 — `ISystemOps` 와 수집기 실행을 가짜로 바꿔 끼워, 무엇을 끝내고 무엇을 다시 켰는지만 센다.
