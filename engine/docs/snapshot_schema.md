# 스냅샷 입력 스키마 v1.2

수집기(블랙박스)가 마킹 시점에 덤프하는 JSON 규격이다. 추론 엔진은 이 파일 하나만 읽는다.
제안서 5.2 「수집 신호」 표와 1:1로 대응하며, **없는 필드는 '확인 불가'로 처리**하고 신뢰도를 낮춘다.
즉 수집기는 구현된 항목부터 순서대로 채워 넣으면 되고, 전부 갖출 때까지 기다릴 필요가 없다.

> v1.1 변경(멘토링 1차 반영): `processes`, `modules[].version`, `drivers[].version`,
> `security.detections`, `observed_from`, `trigger.kind = "verify"`(사후 검증 스냅샷)를 추가했다.
> 모두 선택 항목이라 v1.0 스냅샷도 그대로 읽힌다.
>
> v1.2 변경(2차 드라이버·3차 하드웨어 범위): `minidumps[].kind`·`minidumps[].bugcheck`(블루스크린 커널 덤프),
> `events[].component`(WHEA 오류 부품), `storage.disks`(SMART)를 추가했다. 역시 모두 선택 항목이다.

## 수집기 MVP 최소 구성 (10/9 목표)

멘토링 1차에서 "수집기 MVP로 실제 PC에서 잡히는 신호를 먼저 목록화"하기로 했으므로,
엔진은 아래 네 가지만 있어도 동작하도록 만들었다(`data/samples/s6_mvp_av_hook_crash.json`).

| 신호 | 필드 | 없으면 |
|---|---|---|
| 앱 크래시 이벤트 1000/1001 | `events[]` | 오류 모듈 근거를 못 씀 |
| 키보드·마우스 UpperFilters | `device_filters` | 입력 누락 진단 정확도 하락 |
| 대상 프로세스에 로드된 DLL | `modules[]` | 오버레이·백신 훅 후보를 못 만듦 |
| 센서 가용 여부 | `sensors` (없으면 생략) | 하드웨어 판정 신뢰도를 낮춰 표시 |

`symptom.type`, `symptom.scope`, `symptom.target_process` 는 UI가 사용자에게 받아서 함께 넣는다.

## 최상위 구조

| 필드 | 타입 | 필수 | 설명 |
|---|---|---|---|
| `schema_version` | string | ○ | `"1.2"` (1.0·1.1 도 그대로 읽는다) |
| `snapshot_id` | string | ○ | 스냅샷 식별자(파일명과 같게 두면 편함) |
| `marked_at` | ISO-8601 | ○ | 마킹 시각. **시간대 오프셋 포함**(예: `2026-10-16T14:32:10+09:00`) |
| `trigger` | object | ○ | `{"kind":"hotkey\|auto_app_crash\|auto_frametime\|auto_system","event_id":1000}` |
| `host` | object | | `{"os":"Windows 11 23H2","sensor_support":true}` |
| `observed_from` | ISO-8601 | | 사후 검증 스냅샷에서 '관찰을 시작한 시각' |
| `processes` | array | | 실행 중인 프로세스 이름 (문자열 또는 `{"name":...}`) |
| `symptom` | object | ○ | 아래 참조 |
| `modules` | array | | 로드된 모듈 |
| `drivers` | array | | 커널 드라이버·필터 |
| `device_filters` | object | | 키보드/마우스 UpperFilters, NDIS 필터 |
| `security` | object | | 실시간 백신, 방화벽 차단 기록, 탐지·격리 기록 |
| `change_history` | array | | 설치·업데이트·설정 변경 이력 |
| `events` | array | | Windows 이벤트 로그 |
| `sensors` | object | | `{"samples":[...]}` 온도·클럭·스로틀링 |
| `frametime` | object | | `{"samples":[{"time":...,"ms":8.3}]}` PresentMon |
| `minidumps` | array | | WER LocalDumps(앱) / 커널 덤프(블루스크린) 분석 결과 |
| `storage` | object | | `{"disks":[...]}` 저장장치 SMART 상태 (v1.2) |
| `baseline_diff` | object | | 베이스라인 스냅샷 대비 `added/removed/changed` |
| `ground_truth` | object | | **실험 시나리오 전용**. 실측 스냅샷에는 넣지 않는다 |

## symptom

```json
"symptom": {
  "type": "app_crash",          // app_crash|freeze|fps_drop|flicker|input_loss|launch_fail|network_fail|unexpected_reboot|slow(점점 느려짐, 1.2)
  "target_process": "game.exe", // 없으면 빈 문자열
  "scope": "single_app",        // single_app|multiple_apps|system_wide|unknown  ← 층 판정의 1차 단서
  "started_at": "2026-10-14T20:30:00+09:00",  // 사용자가 기억하는 증상 시작 시점(시간 상관의 기준)
  "faulting_modules": ["ntdll.dll"]           // 여러 번의 크래시에서 모인 오류 모듈
}
```

`scope`와 `started_at`은 UI에서 사용자에게 한 번 물어보는 값이다. 두 값이 비면 시간 상관 근거를
쓸 수 없어 정확도가 크게 떨어지므로, UI 흐름에서 반드시 받는다.

## resource_trends (1.2, 선택 — 수집기 v0.6)

수집기가 24시간 분 단위 롤업(메모리)에서 뽑은 **최근 60분 요약**. `slow`(점점 느려짐) 증상의 핵심 입력이며,
다른 증상에서도 있으면 참고 근거(기여도 절반)로 쓴다. 필드 정의와 엔진 규칙은 `docs/schema-extension-proposal.md` D.

```json
"resource_trends": {
  "window_minutes": 60, "samples": 58,
  "commit_slope_pct_per_hour": 6.2, "commit_pct_now": 86.5, "avail_mb_slope_per_min": -41.0,
  "gpu_dedicated_mb_slope_per_min": 0.3, "gpu_temp_max": 63.0, "gpu_clock_min": 1950.0, "gpu_clock_max": 2010.0,
  "focus_process": {"pid": 4242, "name": "Unity", "samples": 58, "privMBNow": 11240.0, "privMBStart": 3990.0,
                    "privSlopeMBPerMin": 12.4, "privR2": 0.97, "handleSlopePerMin": 4.9, "cpuAvg": 9.1},
  "top_memory_growers": [ {"...": "..."} ],
  "top_cpu_60": [ {"pid": 1234, "name": "SignKoreaWD", "samples": 58, "cpuAvg": 13.9} ]
}
```

엔진 규칙(`candidates.cpp addFromResourceTrends`): 초점 프로세스 `privSlopeMBPerMin ≥ 5 && privR2 ≥ 0.7` → 그 프로그램 "메모리 증가" 후보 ·
`gpu_temp_max ≥ 83 && gpu_clock_min < 0.75×gpu_clock_max` → thermal · 초점이 아닌 프로세스 `cpuAvg ≥ 10` → 상주 과부하 후보(hints 로 분류) ·
이벤트 37(Kernel-Processor-Power) → power 근거.

## resource_recent (선택 — 수집기 2026-11-12)

수집기가 **덤프 창(마킹 전 5분 ~ 후 30초)의 원시 표본**에서 뽑은 요약. `resource_trends` 는 프로세스가 1분 표본 10개 이상
있어야 행이 생기므로, 방금 켠 프로그램이 몇 분 동안 만든 느려짐은 여기에만 남는다(11/12 가상 머신 사례 13개에서 `top_cpu_60`·
`top_memory_growers` 가 전부 빈 배열이었고, `commit_pct_now` 는 최대 1분 늦었다 — 실제 96.4%, 요약 33.6%).
값이 없는 항목은 필드를 생략한다. `disks` 는 디스크 신호가 추가된 수집기부터 있다.

```json
"resource_recent": {
  "window_seconds": 190, "samples": 20, "cpu_measurements": 6,
  "cpu_total_pct_avg": 48.8, "cpu_total_pct_max": 100.0,
  "commit_pct_last": 51.7, "commit_pct_min": 46.1, "commit_pct_max": 63.1, "commit_limit_mb": 5503,
  "avail_mb_last": 1179, "avail_mb_min": 455, "pages_per_sec_avg": 14777.9, "pages_per_sec_max": 115546.6,
  "top_cpu":    [ {"pid": 3280, "name": "faultlab", "cpu_avg": 31.8, "cpu_max": 99.1, "measurements": 2, "priv_mb_last": 7.5} ],
  "top_io":     [ {"pid": 5304, "name": "faultlab", "io_mbps_avg": 354.08, "io_mbps_max": 1121.13, "measurements": 2} ],
  "top_memory": [ {"pid": 9888, "name": "FaultLab", "priv_mb_last": 7104.1, "priv_mb_first": 5435.2, "priv_mb_delta": 1668.9,
                   "seconds": 80, "samples": 9, "started_in_window": true} ],
  "top_memory_growth": [ {"...": "top_memory 와 같은 형식, 창 안에서 50MB 이상 늘어난 것만"} ],
  "disks":      [ {"name": "1 C:", "samples": 30, "busy_pct_avg": 97.5, "busy_pct_max": 100.0, "queue_avg": 4.2, "queue_max": 9.0,
                   "latency_ms_avg": 85.0, "latency_ms_max": 310.0, "iops_avg": 480.0, "mbps_avg": 30.1} ]
}
```

- CPU 는 30초마다 잰다. `cpu_avg` 는 창 안 측정 전체의 평균이고 상위 목록에 없던 측정은 0 으로 센다. `measurements` 는 상위 목록에 든 횟수.
- `top_cpu`·`top_io` 의 `name` 은 성능 카운터 인스턴스 이름(소문자, 확장자 없음), `top_memory` 의 `name` 은 프로세스 이름이다.
- `disks[].busy_pct` = 100 − 쉬는 시간 비율(PhysicalDisk `% Idle Time`). 바쁜 순으로 정렬.

엔진 규칙(`candidates.cpp addFromResourceRecent`, 기준값은 잠정 — `rules_rationale.md` 9절):
`cpu_max ≥ 50 && measurements ≥ 2 && cpu_avg ≥ 15` → 그 프로세스(대상 프로그램 자신은 제외) ·
`commit_pct_last ≥ 85` 이고 `top_memory[0].priv_mb_last ≥ 0.3 × commit_limit_mb` → 그 프로그램(app_memory) ·
`disks[0].busy_pct_avg ≥ 80 && samples ≥ 6` 이고 `top_io[0].io_mbps_avg ≥ 1` → 그 프로세스, 그리고 디스크가 바빴다는 안내.
2026-12-06 부터 엔진이 읽는 선택 필드(수집기는 11/12 · 11/14 부터 적어 왔다 — 없으면 -1): `top_io[].io_mbps_avg_active`(목록에 잡힌 측정만의 평균) · `disks[].mbps_avg` · `disks[].mbps_recent`(창의 마지막 약 1분 평균). 규칙 D2 (다): 위 조건이 아닌데 `top_io[0]` 이 2회 이상 잡혔고 `io_mbps_avg_active ≥ 300`(없으면 `io_mbps_avg × cpu_measurements / measurements`) 이며 `max(mbps_avg, mbps_recent) ≥ 300` → 그 프로세스(약한 근거, "디스크는 포화되지 않았습니다"를 함께 적는다).

## 2026-12-04 에 더한 선택 필드 — 프로세스의 종류 · 응답 없는 창 · 맨 앞 프로그램 · 응답 없음 보고서가 적은 상대

전부 "기록에 빠져 있던 것"을 수집기가 더 적기 시작한 칸이다(`collector/NOTES.md` "12/4 02시~아침"). 없는 기록에서는 필드가 없고, 엔진은 없으면 쓰지 않는다
— 그래서 옛 기록의 진단은 바뀌지 않는다. 규칙과 눈금의 근거는 `rules_rationale.md` 14절.

```json
"resource_recent": { "top_cpu": [ {"pid": 5064, "name": "msedge", "cpu_last": 42.5, "cpu_prev": 45, "measurements": 4,
                                   "role": "renderer+extension", "parent": "msedge", "started_sec_before_mark": 97} ],
                     "process_detail": {"processes": 12, "from_start_events": 5, "from_live_lookup": 7, "live_lookup": "ok"} },

"hang_waits": {
  "windows": [ {"process": "InvoiceExport", "pid": 2472, "tid": 9824,
                "first_seen_sec_before_mark": 28, "last_seen_sec_before_mark": 0, "hung_sec": 28, "observations": 3,
                "state": "hung|recovered|gone",
                "chain": [ {"kind": "thread", "status": "blocked", "pid": 2472, "process": "InvoiceExport", "tid": 9824},
                           {"kind": "mutex", "status": "owned", "object": "\\Sessions\\1\\BaseNamedObjects\\FontPreviewHost.SingleInstance"},
                           {"kind": "thread", "status": "blocked", "pid": 6592, "process": "FontPreviewHost", "tid": 4696} ],
                "cycle": false,
                "thread_seen": [ {"state": "Wait", "wait_reason": "UserRequest", "count": 2} ] } ],
  "observed_after_mark": {"at": "2026-12-04T05:15:30+09:00", "seconds": 13, "rows": 1}
},

"foreground": { "samples": 28,
                "at_mark": {"process": "msedge", "pid": 2656, "read_sec_before_mark": 1, "in_front_sec": 91, "samples": 10},
                "seen": [ {"process": "msedge", "samples": 10, "last_sec_before_mark": 1},
                          {"process": "powershell", "samples": 18, "last_sec_before_mark": 101} ] },

"events": [ {"time": "...", "provider": "Windows Error Reporting", "id": 1001, "subject": "ChartRenderHost.exe",
             "waiting_on": "CloudNoteSync.exe"},
            {"time": "...", "provider": "Windows Error Reporting", "id": 1001, "subject": "LiveKernelEvent 0x193",
             "stale_report": true} ]
```

- `role` · `parent` · `started_sec_before_mark` (자원 요약의 프로세스 줄): 그 프로세스가 프로그램 안에서 맡은 일. 명령줄에서 **정해진 낱말만** 옮긴 것이다
  (`renderer` = 브라우저의 탭, `renderer+extension` = 확장 프로그램, `gpu-process`, `utility/<종류>`, `service/<이름>`, Firefox 는 `contentproc/tab` 등).
  엔진: 규칙 E4 · 범주 `app_busy`.
- `hang_waits.windows[]`: 덤프 창에서 응답이 없던 창 하나가 한 행(표시에 가까운 순, 많아야 8행). `chain` = 그 창의 스레드에서 시작한 Windows 의 대기 사슬:
  첫 칸이 창의 스레드, 그 뒤로 "기다리는 대상"과 "그것을 쥔 스레드"가 번갈아 온다. 다른 프로세스의 스레드가 있으면 멈춘 프로그램은 그 프로세스를 기다리고 있었다.
  사슬을 읽지 못했으면 `chain` 대신 `chain_status: "unavailable: <이유>"`. `thread_seen` = 그 스레드의 상태를 읽은 횟수(`Wait`/`ExecutionDelay` = 스스로 잠듦).
  `observed_after_mark` 는 수집기가 아니라 실행기(`ce-exec observe`)가 표시 뒤에 읽어 더했을 때만 있다 — 그 행의 `*_sec_before_mark` 는 음수다.
  엔진: 규칙 H1(상대 = 범주 `wait_other`) · H2(칸 하나 + 스레드 상태).
- `foreground`: 덤프 창에서 화면 맨 앞에 있던 프로그램. 10초마다 읽은 맨 앞 창의 프로세스 이름과 횟수뿐이다(창 제목은 읽지 않는다).
  `at_mark` = 표시 직전 마지막 측정의 프로그램, `in_front_sec` = 그때까지 계속 앞에 있던 시간(±10초). 맨 앞 창을 알 수 없었으면 `at_mark` 는 null.
  엔진: 규칙 F1 — 지목이 없는 표시에서, 다른 규칙이 관측으로 올린 후보가 이 프로그램이면 정황을 하나 더한다. 스스로 후보를 만들지는 않는다.
- `events[].waiting_on`: Windows 의 응답 없음 보고서(WER 1001, 유형 `AppHangXProc…`)가 적은 "그 프로그램이 기다리던 다른 프로그램"의 실행 파일 이름.
  혼자 멈춘 프로그램의 보고서(`AppHangB1`)에는 없다. 엔진: 규칙 H3 — `hang_waits` 가 없어도 상대가 후보에 오른다. `merged_triggers[]` 에도 같은 이름의 칸이 온다.
- `events[].wer_event_type`(12/4 06:45): Windows 오류 보고(1001)의 유형 이름(`APPCRASH` · `AppHangB1` · `AppHangXProcB1` · `LiveKernelEvent` …). 수집기의 이벤트 기록에
  처음부터 있던 값이고 `merged_triggers[]` 에는 같은 이름으로 실려 왔다. 엔진은 읽지 않는다(증상 분류는 수집기의 트리거가 이미 했다) — AI 입력(묶음 b4)이 읽는다.
- `events[].stale_report: true`: 예전 덤프 파일을 Windows 가 다시 보고한 기록(붙은 파일 이름의 날짜가 사건 기록보다 하루 넘게 앞선다). 수집기는 이런 기록으로
  자동 표시를 하지 않고, 엔진은 이 행을 세지 않는다(`Snapshot::stale_reports` 에 수만 남는다).

- `browser_extensions` (선택, 2026-12-04 — **수집기의 덤프에는 없다.** 사용자가 허락했을 때 실행기 ce-exec 가 스냅샷 사본에 더한다): `{"browsers":[{"browser","status":"ok|unavailable","reason","profiles":[{"profile","skipped_builtin","extensions":[{"id","name","version","enabled":true|false|null,"location":"store|unpacked|command_line|policy|external|other","installed_at","days_before_mark"}]}]}],"observed_after_mark":{"at","browser","allowed_by_user":true}}`. 엔진은 `status: ok` 인 브라우저의 확장만 읽는다.
- `related_marks` (선택, 2026-12-04 낮): 이 표시 앞뒤 60초 안의 다른 표시 — `[{"kind","user_mark":true|false,"process","symptom","sec_from_this_mark","dump"}]`. `incident_role`: 사용자의 표시면 `"user_mark"`, 사용자의 표시 곁의 자동 표시면 `"auto_with_user_mark"`. 엔진은 읽지 않는다(화면이 어느 기록을 먼저 열지에 쓴다).

## 배열 원소 형식

```json
"modules":  [{"process":"game.exe","name":"overlay64.dll","path":"C:\\...","company":"Discord Inc.",
              "signer":"Discord Inc.","version":"1.0.9","microsoft_signed":false,"loaded_at":"..."}],
"drivers":  [{"name":"vgk.sys","display":"Riot Vanguard","type":"kernel_filter|display|network",
              "company":"Riot Games","started_at":"..."}],
"device_filters": {"keyboard_upper":["kbfiltr.sys"],"mouse_upper":[],"ndis_filters":[]},
"security": {"realtime_av":["AhnLab V3"],
             "firewall_blocks":[{"time":"...","process":"game.exe","direction":"outbound","product":"V3"}],
             "detections":[{"time":"...","product":"AhnLab V3","target":"game.exe",
                            "action":"quarantine|block|kill|detect","threat":"탐지명"}]},
"change_history":[{"time":"...","kind":"install|update|driver_update|setting|os_update",
                   "subject":"Riot Vanguard","version":"1.16"}],
"events":  [{"time":"...","provider":"Application Error","id":1000,"subject":"game.exe",
             "faulting_module":"ntdll.dll"}],
"sensors": {"samples":[{"time":"...","cpu_temp":98,"gpu_temp":84,"cpu_clock":3400,"gpu_clock":1500,
                        "throttling":true,"gpu_power_limit_reason":"thermal"}]},
"minidumps":[{"time":"...","kind":"app","process":"game.exe","faulting_module":"ntdll.dll",
              "stack_third_party":["vgk.sys"]},
             {"time":"...","kind":"kernel","process":"System","faulting_module":"nvlddmkm.sys",
              "bugcheck":"0x116 VIDEO_TDR_FAILURE"}],
"storage": {"disks":[{"name":"Samsung SSD 860 EVO 500GB","health":"good|warning|bad",
                      "reallocated_sectors":12,"pending_sectors":24,"uncorrectable":3,"media_errors":0}]}
```

### 2차·3차 범위에서 쓰는 신호 (v1.2)

| 신호 | 넣는 곳 | 엔진이 보는 것 |
|---|---|---|
| 블루스크린 커널 덤프 | `minidumps[]` 에 `kind:"kernel"`, `bugcheck`, `faulting_module`(원인 드라이버) | 0x124·WHEA 계열이면 HW, 서드파티 `.sys` 가 원인이면 DRIVER |
| 블루스크린 기록 이벤트 | `events[]` provider `...WER-SystemErrorReporting` 또는 `BugCheck`, id 1001 | 덤프가 없어도 블루스크린이 있었음을 안다 |
| 예고 없는 종료 | `events[]` provider `Kernel-Power`, id 41, subject `"BugcheckCode 0"` | 코드가 0이고 앞뒤 10분 안에 블루스크린이 없을 때만 **전원 문제**로 센다 |
| WHEA 하드웨어 오류 | `events[]` provider `WHEA-Logger`, `component`: `memory\|cpu\|pcie\|cache` | 부품별로 메모리·연결(PCIe) 후보에 근거를 붙인다 |
| 디스플레이 드라이버 복구 | `events[]` id 4101 | GPU 드라이버 근거 + 해결 후 검증 신호 |
| 랜카드 링크 끊김 | `events[]` provider = 랜카드 드라이버 이름(예: `rt640x64`), subject `"Network link is disconnected."` | 2번 이상이면 DRIVER 근거, 랜카드 드라이버 후보에 근거 |
| 디스크 오류 | `events[]` provider `disk`/`Ntfs`, id 7·11·51·153 | 저장장치 후보 근거 + 해결 후 검증 신호 |
| SMART | `storage.disks[]` | `health` 가 warning/bad 이거나 재할당·대기·수정 불가 섹터가 있으면 경고 |

`component` 를 못 채우면 엔진이 subject 문자열(memory / pci / cache·processor)로 추정한다.

### 수집기 쪽에서 지켜야 할 약속

1. **시각은 전부 ISO-8601 + 오프셋 문자열**로 넣는다(epoch 정수도 허용하지만 표기가 불편하다).
2. `microsoft_signed`를 채워 주면 가장 정확하다. 없으면 엔진이 `signer`/`company`에 "Microsoft"가
   들어 있는지로 추정한다.
3. 센서를 못 읽는 기기는 `sensors`를 **아예 빼거나 빈 배열**로 둔다. 0이나 -1을 넣지 않는다
   (0℃가 실제 값으로 오해된다).
4. 수집에 실패한 항목은 빈 값으로 채우지 말고 필드 자체를 생략한다. 엔진이 '확인 불가'로 구분한다.
5. `ground_truth`는 실험용 시나리오 파일에만 넣는다. 실제 사용자 스냅샷에 들어가면 지표가 오염된다.

### 실험 시나리오용 정답 라벨

```json
"ground_truth": {"layer":"SW|DRIVER|HW","category":"anticheat","subject":"vgk.sys"}
```

`category`는 `data/rules.json`의 `priors` 키와 같은 값을 쓴다. `subject`는 표기가 달라도
(`vgk.sys` ↔ `Riot Vanguard`) 정규화 비교로 매칭된다.

## 사후 검증 스냅샷 (해결책 적용 후)

세션의 `session_verify` 단계에서 쓰는 스냅샷이다. 형식은 같고, 다음만 다르다.

```json
{
  "snapshot_id": "s1-anticheat-after-fix",
  "trigger": {"kind": "verify"},
  "marked_at": "2026-10-15T23:00:00+09:00",       // 관찰 끝
  "observed_from": "2026-10-15T21:00:00+09:00",   // 관찰 시작 (해결책 적용 이후)
  "symptom": {"type": "app_crash", "target_process": "othergame.exe"},
  "processes": ["othergame.exe", "..."],           // 대상 프로그램을 실제로 썼는지 확인
  "events": [ ... ]                                 // 적용 시각 이후의 1000/1001/1002 를 재발로 센다
}
```

엔진은 (1) 해결책 적용 시각 이후의 재발 신호 수, (2) 대상 프로그램 실행 여부, (3) 관찰 시간
(기본 60분 이상), (4) 원인 대상이 아직 상주하는지를 보고 `resolved / recurred / observing /
need_answer` 중 하나로 판정한다.

재발 신호는 **증상 신호**와 **원인 신호**를 함께 센다.

* 증상 신호: 앱 크래시 1000/1001/1002, 보안 탐지, 방화벽 차단, 4101(깜빡임), Kernel-Power 41·블루스크린(재부팅)
* 원인 신호(2차·3차): 과열 = 스로틀링·고온 샘플, 전원 = 전원 손실 41, 메모리 = 메모리 WHEA,
  저장장치 = 디스크 오류, 연결 = 장치 연결 해제·PCIe WHEA, GPU 등 드라이버 = 4101·블루스크린,
  랜카드 = 링크 끊김

그래서 하드웨어 원인의 사후 스냅샷에는 **센서 샘플이나 이벤트를 관찰 구간 전체에 걸쳐** 넣어 줘야 한다
(예: `s5_thermal_after_fix.json` 은 21:00~22:40 의 센서 샘플). 프레임 저하처럼 증상은 셀 수 없어도
원인 신호를 셀 수 있으면 검증할 수 있다. 둘 다 셀 수 없으면(입력 누락 등) `need_answer` 가 나오며,
이때는 사용자 응답(`recurred`, `observed_minutes`)으로 검증한다.
