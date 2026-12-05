using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CrashAnalyzer.Ai;

/// <summary>
/// 엔진 스냅샷(engine-snapshot.json)을 번호 붙은 증거 항목의 글로 편다 — AI 에 보내는 것은 이 글뿐이다.
/// 평가 실험의 묶음(eval/cases.py build_bundle)을 그대로 옮긴 것이다. 평가에서 잰 방식과 제품이 보내는 입력이 같아야 평가 숫자가
/// 제품에 대한 숫자가 된다. 같은 스냅샷(과 같은 엔진 진단)에서 Python 과 글자까지 같은지는 시험(CrashAnalyzer.Ai.Tests — golden ·
/// golden-b4)이 본다. 여기서는 판단하지 않는다 — 고르고 줄 세우는 것뿐이다.
/// 2026-12-04 08시(정태웅 결정, docs/handoff.md 7절 17번): 제품은 묶음 b4 + 지시문 p6 + 엔진의 진단(방법 A4)을 보낸다.
/// 어느 판 · 어느 방법인지는 내보낸 versions.json 이 정한다(<see cref="AiPrompt.BundleVersion"/> · <see cref="AiPrompt.Input"/>).
/// </summary>
public static class EvidenceBundle
{
    public const string Version = "b3-2026-11-15";

    /// <summary>
    /// 실험용 묶음(eval/cases.py 의 b4-2026-12-04): 2026-12-03~04 에 수집기가 새로 적기 시작한 칸을 모델에게도 준다 — 프로세스의 종류
    /// (role) · 논리 코어 수 · 응답 없는 창의 대기 사슬(hang_waits) · 응답 없음 보고서가 적은 '기다리던 상대'(waiting_on) ·
    /// 표시한 순간 맨 앞에 있던 프로그램(foreground) · 보고의 유형 이름(wer_event_type). 12/4 08시부터 제품이 보내는 판이다.
    /// </summary>
    public const string VersionB4 = "b4-2026-12-04";

    // 모델 입력을 잰 뒤에 수집기가 새로 적기 시작한 필드. 엔진이 쓰는 값이다. 스냅샷의 행을 통째로 옮겨 적기 때문에, 이 목록이
    // 없으면 수집기에 필드를 하나 더할 때마다 AI 가 읽는 글이 말없이 바뀐다(평가에서 재지 않은 입력을 제품이 보내게 된다).
    // 넣기로 정하고 다시 잴 때까지 뺀다. eval/cases.py 의 HELD_BACK 과 같아야 한다.
    //   host.logical_cpus · logical_cpus_from (2026-12-03) · modules[].signer (2026-12-03) · top_cpu[].cpu_prev (2026-12-03)
    private static readonly string[] HeldBackHost = { "logical_cpus", "logical_cpus_from" };
    private static readonly string[] HeldBackModule = { "signer" };
    //   프로세스 행의 role · parent · started_sec_before_mark, resource_recent.process_detail (2026-12-04, 수집기 ProcessRole)
    //   hang_waits (2026-12-04, 응답 없는 창의 대기 사슬)는 최상위 필드라 아래에서 옮겨 적지 않는다 — 넣으려면 묶음 판을 올려야 한다.
    private static readonly string[] HeldBackProc = { "role", "parent", "started_sec_before_mark" };
    private static readonly string[] HeldBackTopCpu = { "cpu_prev", "role", "parent", "started_sec_before_mark" };
    private static readonly string[] HeldBackRes = { "process_detail" };
    //   events[].waiting_on · stale_report, merged_triggers[].waiting_on (2026-12-04 밤): 응답 없음 보고서가 적은 '기다리던 상대',
    //   예전 덤프 파일을 다시 보고한 기록이라는 표시. foreground(표시한 순간 맨 앞에 있던 프로그램)는 최상위 필드라 옮겨 적지 않는다.
    //   events[].wer_event_type (2026-12-04 06:45): Windows 오류 보고의 유형 이름. 병합된 트리거 행에는 전부터 있었고 이벤트 행에는 새로 생겼다.
    //   events[].component (2026-12-05 저녁, 수집기 HardwareSignals): WHEA 오류가 말하는 부품(memory · cpu · pcie). b3 · b4 모두 뺀다 — 재지 않았다.
    //   같은 날 더한 '행'(WHEA · 저장장치 오류 이벤트, change_history 의 driver_update)은 예전 칸 그대로라 빼지 않는다. 새 최상위 칸(storage · hardware ·
    //   events_capped)과 sensors 는 이 묶음이 옮겨 적지 않는다 — collector/NOTES.md "12/5 저녁 — 하드웨어 신호 넣기".
    private static readonly string[] HeldBackEvent = { "waiting_on", "stale_report", "wer_event_type", "component" };
    private static readonly string[] HeldBackEventB4 = { "component" };
    //   process_exits.rows[].product · version (2026-12-06, 수집기 ProcessExits): 끝난 프로그램 파일의 제품 이름 · 판. 알려진 해결책 찾기(eval/web_fix.py)에 쓴다 —
    //   진단 묶음(b3 · b4)에는 재기 전까지 넣지 않는다.
    private static readonly string[] HeldBackExit = { "product", "version" };
    private static readonly string[] HeldBackMerged = { "waiting_on" };
    // b4 가 빼는 것은 근거가 아닌 것뿐이다: 다시 만든 스냅샷에 남는 메모(logical_cpus_from), 서명자 이름(위 HeldBackModule), 스레드 번호
    private static readonly string[] HeldBackHostB4 = { "logical_cpus_from" };
    private static readonly string[] HeldBackChainNode = { "tid" };

    public sealed record Result(string Text, IReadOnlySet<string> Ids);

    public static string UserMessage(string bundleText) => "이 PC에서 수집해 정리한 자료입니다. 원인을 찾아 주세요.\n\n" + bundleText;

    /// <summary>
    /// 사용자가 증상 창 · AI 창에 직접 적은 한 줄 — "무엇을 하던 중이었나요" (2026-12-06, 정태웅: "나. 다시 재기").
    /// 기록에는 프로그램이 무엇을 하다 꺼졌는지가 없어서, 같은 예외 코드의 많은 버그 가운데 하나를 고를 근거가 없었다(eval/web_fix.py).
    /// 적은 것이 없으면 빈 글 — 보내는 글이 예전과 같다. 적었으면 묶음 뒤에 한 절로 붙인다(번호 없음 — 수집한 증거가 아니다).
    /// </summary>
    public static string UserNoteSection(string? note)
    {
        string n = (note ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (n.Length == 0) return "";
        if (n.Length > 300) n = n[..300];
        return "\n\n## 사용자가 직접 적은 말\n무엇을 하던 중이었는지: " + n;
    }

    /// <summary>제품이 보내는 묶음: 내보낸 versions.json 의 판, 엔진의 진단은 없이(방법 A3). 엔진 진단을 같이 보내려면 <see cref="ForProduct"/>.</summary>
    public static Result Build(JsonElement s) => Build(s, AiPrompt.BundleVersion);

    /// <summary>
    /// 제품이 보내는 묶음: versions.json 의 판, 그리고 versions.json 의 방법이 A4 이고 엔진의 진단이 있으면 그 진단을 끝에 붙인다.
    /// <paramref name="engineDiagnosis"/> = crash_engine.exe diagnose &lt;스냅샷&gt; --json 의 출력(평가 도구와 같은 명령). 없으면 A3 와 같은 글이다.
    /// </summary>
    public static Result ForProduct(JsonElement s, JsonElement? engineDiagnosis) =>
        Build(s, AiPrompt.BundleVersion, AiPrompt.Input == "A4" ? engineDiagnosis : null);

    public static Result Build(JsonElement s, string version) => Build(s, version, null);

    /// <param name="engine">엔진의 진단(방법 A4). null 이면 방법 A3 의 글.</param>
    public static Result Build(JsonElement s, string version, JsonElement? engine)
    {
        if (version != Version && version != VersionB4) throw new ArgumentException($"모르는 묶음 판: {version}", nameof(version));
        bool b4 = version == VersionB4;
        var lines = new List<string>();
        var ids = new HashSet<string>();
        void Head(string title) => lines.Add("\n## " + title);
        void Add(string id, string text) { ids.Add(id); lines.Add($"[{id}] {text}"); }

        var sym = Obj(s, "symptom");
        Head("사건");
        Add("sym", Compact(w =>
        {
            w.WriteStartObject();
            WriteProp(w, "marked_at", Get(s, "marked_at"));
            WriteProp(w, "trigger", Get(s, "trigger"));
            WriteProp(w, "symptom", Get(sym, "type"));
            WriteProp(w, "scope", Get(sym, "scope"));
            var target = Get(sym, "target_process");
            WriteProp(w, "target_process", Truthy(target) ? target : null);
            var fm = Get(sym, "faulting_modules");
            w.WritePropertyName("faulting_modules");
            if (Truthy(fm)) fm!.Value.WriteTo(w); else { w.WriteStartArray(); w.WriteEndArray(); }
            w.WriteEndObject();
        }));
        Add("host", Compact(w =>
        {
            if (Get(s, "host") is not { } h) { w.WriteStartObject(); w.WriteEndObject(); }
            else if (h.ValueKind == JsonValueKind.Object) { w.WriteStartObject(); CopyProps(w, h, b4 ? HeldBackHostB4 : HeldBackHost); w.WriteEndObject(); }
            else h.WriteTo(w);
        }));

        // 같은 덤프에 병합된 다른 자동 트리거 (수집기 필드 merged_triggers). 위의 증상은 첫 트리거의 것이다.
        int n = 0;
        foreach (var m in Arr(s, "merged_triggers"))
            Add($"mrg{++n}", Compact(w => { w.WriteStartObject(); w.WriteBoolean("merged_into_this_dump", true); CopyProps(w, m, b4 ? null : HeldBackMerged); w.WriteEndObject(); }));
        if (Get(s, "earlier_event_in_dump") is { } prev && Truthy(prev))
            Add("prev", Compact(w => { w.WriteStartObject(); w.WriteBoolean("earlier_event_in_this_dump", true); CopyProps(w, prev); w.WriteEndObject(); }));

        // b4: 표시한 순간 맨 앞에 있던 프로그램 (수집기 필드 foreground, 2026-12-04). 이름과 횟수뿐이다 — 창 제목은 없다
        if (b4 && Get(s, "foreground") is { } fg && Truthy(fg))
        {
            Head("표시한 순간 화면 맨 앞에 있던 프로그램 (10초마다 읽은 맨 앞 창의 프로세스 이름)");
            lines.Add("읽는 법: at_mark = 표시 직전 마지막으로 읽었을 때 맨 앞에 있던 프로그램(in_front_sec = 그 프로그램이 그때까지 계속 앞에 있던 시간, ±10초). "
                      + "seen = 구간에서 맨 앞에 있던 프로그램별 횟수(표시에 가까운 순). 사용자가 프로그램을 지목하지 않았을 때 '무엇을 쓰다가 표시했는지'의 단서다 — "
                      + "앞에 있었다는 것이 그 프로그램이 원인이라는 뜻은 아니다. dwm 이 앞에 있으면 응답 없는 창이 화면에 떠 있었다는 뜻이다(Windows 가 멈춘 창을 대역 창으로 바꿔 보여 준다).");
            Add("front", Raw(fg));
        }

        if (Arr(s, "events").Any())
        {
            Head("이벤트 로그 (Windows 이벤트, 덤프 창 안)");
            if (b4 && Arr(s, "events").Any(e => e.ValueKind == JsonValueKind.Object && (Truthy(Get(e, "waiting_on")) || Truthy(Get(e, "stale_report")))))
                lines.Add("읽는 법: waiting_on = Windows 가 응답 없음 보고서에 적은 '그 프로그램이 기다리던 다른 프로그램'(다른 프로세스를 기다리다 멈춘 경우에만 있다). "
                          + "stale_report = 예전 덤프 파일을 Windows 가 다시 보고한 기록이다 — 지금 일어난 일이 아니다.");
            if (b4 && Arr(s, "events").Any(e => e.ValueKind == JsonValueKind.Object && Truthy(Get(e, "wer_event_type"))))
                lines.Add("읽는 법: wer_event_type = Windows 오류 보고(1001)의 유형 이름이다. APPCRASH = 프로그램이 오류로 꺼짐, AppHangB1 = 프로그램이 응답 없음, AppHangXProcB1 = 프로그램이 다른 프로세스를 기다리다 응답 없음(Windows 가 그 창의 스레드가 다른 프로세스를 기다리고 있었다고 판정한 보고 — 상대는 waiting_on). 기다리게 한 쪽은 CPU·디스크·메모리를 쓰지 않고 가만히 있어도 상대를 세워 둔다. LiveKernelEvent = Windows 가 꺼지지 않은 채 남긴 커널 쪽(드라이버·하드웨어) 보고.");
            n = 0;
            foreach (var e in Arr(s, "events"))
                Add($"ev{++n}", e.ValueKind == JsonValueKind.Object ? Compact(w => { w.WriteStartObject(); CopyProps(w, e, b4 ? HeldBackEventB4 : HeldBackEvent); w.WriteEndObject(); }) : Raw(e));
        }

        if (Get(s, "process_exits") is { } px && Truthy(px))
        {
            Head("덤프 구간에서 끝난 프로세스 (종료 코드가 0 이 아닌 것, 이름·코드별 묶음)");
            lines.Add("읽는 법: window_stops = 구간에서 끝난 프로세스 전체 수, nonzero_stops = 그중 종료 코드가 0 이 아닌 수. "
                      + "행 하나 = 같은 이름·같은 코드의 종료 묶음(count = 횟수, last_at = 마지막 종료가 기록된 시각, "
                      + "sec_before_mark = 마킹 몇 초 전인지 — 기록이 1초쯤 늦게 도착하므로 0 근처 음수는 마킹 직전을 뜻한다, "
                      + "lived_sec = 마지막으로 끝난 것이 켜져 있던 시간, 없으면 구간 이전에 켜졌다). is_target = 사용자가 마킹할 때 지목한 프로그램. "
                      + "0 이 아닌 코드가 곧 오류는 아니다: 평소에도 0 이 아닌 코드로 끝나는 프로그램이 있다.");
            Add("exits", Compact(w => WriteNonLists(w, px)));
            n = 0;
            foreach (var row in Arr(px, "rows"))
                Add($"exit{++n}", row.ValueKind == JsonValueKind.Object && HeldBackExit.Any(k => row.TryGetProperty(k, out _))
                    ? Compact(w => { w.WriteStartObject(); CopyProps(w, row, HeldBackExit); w.WriteEndObject(); })
                    : Raw(row));
        }

        // b4: 응답이 없던 창과 그 창의 스레드가 기다리던 것 (수집기 필드 hang_waits, 2026-12-04). 스레드 번호(tid)는 옮기지 않는다
        if (b4 && Get(s, "hang_waits") is { } hw && Truthy(hw) && Arr(hw, "windows").Any())
        {
            Head("응답이 없던 창과 그 창의 스레드가 기다리던 것 (Windows 의 대기 사슬)");
            lines.Add("읽는 법: 행 하나 = 응답이 없던 창 하나(마킹에 가까운 순). first_seen_sec_before_mark = 응답 없음을 처음 본 때(실제 멈춤은 그보다 5~7초 앞), "
                      + "hung_sec = 응답이 없던 시간, state = hung(구간 끝까지 멈춤)·recovered(풀림)·gone(프로세스가 끝남). "
                      + "chain = 그 창의 스레드에서 시작한 대기 사슬: 첫 칸이 창의 스레드이고, 그 뒤로 '기다리는 대상(잠금·메시지의 답·프로세스 종료)'과 '그것을 쥔 스레드'가 번갈아 온다. "
                      + "사슬에 다른 프로세스의 스레드가 있으면 멈춘 프로그램은 그 프로세스를 기다리고 있었다. "
                      + "칸이 하나뿐이면 무엇을 기다렸는지 Windows 가 알려 주지 못한 것이다(.NET 대기, 파일·네트워크 응답 등). 그 칸의 status 가 running 이면 기다린 것이 아니라 계산 중이었다. "
                      + "thread_seen = 그 창의 스레드를 읽을 때마다의 상태와 횟수: state Running/Ready 는 실행 중, Wait 는 서 있음이고 wait_reason 이 ExecutionDelay 이면 "
                      + "스스로 잠든 것(Sleep 호출), UserRequest 이면 어떤 대상을 기다린 것이다(무엇인지는 chain 이 말해 준다 — chain 에 없으면 알 수 없다).");
            n = 0;
            foreach (var row in Arr(hw, "windows"))
                Add($"hang{++n}", Compact(w =>
                {
                    w.WriteStartObject();
                    foreach (var p in row.EnumerateObject())
                    {
                        if (p.Name == "tid") continue;
                        if (p.Name == "chain" && p.Value.ValueKind == JsonValueKind.Array)
                        {
                            w.WritePropertyName("chain");
                            w.WriteStartArray();
                            foreach (var node in p.Value.EnumerateArray()) { w.WriteStartObject(); CopyProps(w, node, HeldBackChainNode); w.WriteEndObject(); }
                            w.WriteEndArray();
                        }
                        else p.WriteTo(w);
                    }
                    w.WriteEndObject();
                }));
        }

        if (Get(s, "resource_recent") is { } rr && Truthy(rr))
        {
            Head("마킹 직전 구간의 자원 사용 (10초 표본, CPU 는 30초마다 측정)");
            lines.Add("읽는 법: measurements = 그 프로세스가 상위 목록에 잡힌 측정 횟수(전체 측정 횟수는 cpu_measurements). "
                      + "cpu_avg·io_mbps_avg = 구간 전체 평균(잡히지 않은 측정은 0 으로 셈 — 구간 끝에 켜진 프로그램은 낮게 나온다). "
                      + "cpu_avg_active·io_mbps_avg_active = 잡힌 측정만의 평균. cpu_last·io_mbps_last = 마지막 측정(마킹 무렵)의 값, null 이면 그때 상위 목록에 없었다. "
                      + "busy_ge90_samples = 디스크가 90% 이상 바빴던 표본 수(표본 1개 = 10초). busy_pct_recent·latency_ms_recent·mbps_recent = 마지막 표본 6개(약 1분, 마킹 무렵)의 평균.");
            if (b4)
            {
                // b4: b3 가 빼는 칸은 한 문장씩의 뜻이 있어야 한다 — 없으면 눈금 없는 숫자다
                string cores = ". ";
                if (Get(Get(s, "host"), "logical_cpus") is { ValueKind: JsonValueKind.Number } lc && lc.TryGetDecimal(out var cpus) && cpus != 0)
                    cores = $": 이 PC 는 논리 코어가 {lc.GetRawText()}개([host] logical_cpus)라 {OneDecimal(100m / cpus)}% 가 코어 하나를 다 쓴 것이다. ";
                lines.Add("프로세스의 CPU % 는 PC 전체(모든 코어)에 대한 몫이다" + cores
                          + "cpu_prev = 마지막 측정 바로 앞 측정의 값(연달아 잡혔을 때만). "
                          + "role = 그 프로세스가 프로그램 안에서 맡은 일(명령줄의 종류 표시: renderer = 브라우저의 탭 하나, renderer+extension = 브라우저 확장 프로그램, "
                          + "gpu-process = 그래픽 처리, utility/… = 보조 프로세스, service/… = 그 서비스를 담은 svchost). 없으면 프로그램의 본체이거나 알 수 없다. "
                          + "parent = 그 프로세스를 띄운 프로세스. started_sec_before_mark = 마킹 몇 초 전에 켜졌는지.");
            }
            Add("res", Compact(w => WriteNonLists(w, rr, b4 ? null : HeldBackRes)));
            foreach (var (key, prefix) in new[] { ("top_cpu", "cpu"), ("top_io", "io"), ("top_memory", "mem"), ("top_memory_growth", "grow"), ("disks", "disk") })
            {
                n = 0;
                foreach (var row in Arr(rr, key))
                    Add($"{prefix}{++n}", Compact(w => { w.WriteStartObject(); w.WriteString("list", key); CopyProps(w, row, b4 || key == "disks" ? null : key == "top_cpu" ? HeldBackTopCpu : HeldBackProc); w.WriteEndObject(); }));
            }
        }

        if (Get(s, "resource_trends") is { } rt && Truthy(rt))
        {
            Head("최근 60분 추세 (1분 표본, 프로세스가 10분 이상 있어야 행이 생긴다)");
            Add("trend", Compact(w =>
            {
                w.WriteStartObject();
                foreach (var p in rt.EnumerateObject())
                {
                    // Python: v not in (None, [], {})
                    bool empty = p.Value.ValueKind == JsonValueKind.Null
                                 || (p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() == 0)
                                 || (p.Value.ValueKind == JsonValueKind.Object && !p.Value.EnumerateObject().Any());
                    if (!empty) p.WriteTo(w);
                }
                w.WriteEndObject();
            }));
        }

        if (Arr(s, "modules").Any())
        {
            Head("대상 프로세스에 올라와 있던 비시스템 모듈");
            n = 0;
            foreach (var m in Arr(s, "modules").Take(60))
                Add($"mod{++n}", m.ValueKind == JsonValueKind.Object ? Compact(w => { w.WriteStartObject(); CopyProps(w, m, HeldBackModule); w.WriteEndObject(); }) : Raw(m));
        }

        if (Arr(s, "drivers").Any())
        {
            Head("표준 경로 밖 커널 드라이버·파일 시스템 필터");
            n = 0;
            foreach (var d in Arr(s, "drivers")) Add($"drv{++n}", Raw(d));
        }
        if (Get(s, "device_filters") is { } df && Truthy(df)) Add("filt", Raw(df));
        if (Get(s, "security") is { } sec && Truthy(sec))
        {
            Head("보안 제품");
            Add("sec", Raw(sec));
        }

        if (Arr(s, "change_history").Any())
        {
            Head("최근 설치·변경 (날짜만 알 수 있다)");
            n = 0;
            foreach (var ch in Arr(s, "change_history")) Add($"chg{++n}", Raw(ch));
        }

        if (Arr(s, "processes").Any())
        {
            Head("마킹 시점에 실행 중이던 프로세스 (이름×개수)");
            var order = new List<string>();
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var p in Arr(s, "processes"))
            {
                string name = p.GetString() ?? "";
                if (!counts.ContainsKey(name)) { counts[name] = 0; order.Add(name); }
                counts[name]++;
            }
            // Python: sorted(counts.items(), key=lambda x: x[0].lower()) - 같은 키는 처음 나온 순서 그대로
            var sorted = order.OrderBy(x => x.ToLowerInvariant(), StringComparer.Ordinal);
            Add("proc", string.Join(", ", sorted.Select(name => counts[name] > 1 ? $"{name}×{counts[name]}" : name)));
        }

        // 방법 A4: 규칙 엔진의 판단 (eval/cases.py build_bundle 의 끝 — 숫자는 Python 이 다시 쓴 모양으로)
        if (engine is { ValueKind: JsonValueKind.Object } eng)
        {
            Head("규칙 엔진의 판단 (참고 자료 — 틀릴 수 있다)");
            Add("englayer", Get(eng, "layer") is { } layer ? Compact(w => WritePy(w, layer)) : "{}");
            n = 0;
            foreach (var c in Arr(eng, "candidates").Take(8))
                Add($"eng{++n}", Compact(w =>
                {
                    w.WriteStartObject();
                    WriteProp(w, "candidate", Get(c, "label"));
                    WriteProp(w, "category", Get(c, "category"));
                    w.WritePropertyName("probability");
                    double p = Get(c, "probability") is { ValueKind: JsonValueKind.Number } pv ? pv.GetDouble() : 0;
                    w.WriteRawValue(PyRepr(PyRound3(p)));
                    w.WritePropertyName("evidence");
                    w.WriteStartArray();
                    foreach (var e in Arr(c, "evidence"))
                    {
                        string? kind = Get(e, "kind") is { ValueKind: JsonValueKind.String } k ? k.GetString() : null;
                        if (kind is "prior" or "layer") continue;
                        if (Get(e, "detail") is { } d) WritePy(w, d); else w.WriteNullValue();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }));
            n = 0;
            foreach (var x in Arr(eng, "warnings")) Add($"engwarn{++n}", x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : Compact(w => WritePy(w, x)));
            n = 0;
            foreach (var x in Arr(eng, "notes")) Add($"engnote{++n}", x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : Compact(w => WritePy(w, x)));
        }

        return new Result(string.Join("\n", lines).Trim(), ids);
    }

    // ---- 엔진 진단의 숫자를 Python 의 json.loads → json.dumps 를 거친 모양으로 ----
    // 스냅샷은 수집기가 이미 그 모양으로 쓰지만(golden 시험), 엔진은 C++ 의 %g 꼴로 쓴다. 대부분 같지만 같다고 가정하지 않는다.

    /// <summary>값을 그대로 옮기되 숫자만 Python 의 표기로(정수는 정수, 실수는 repr).</summary>
    private static void WritePy(Utf8JsonWriter w, JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                w.WriteStartObject();
                foreach (var p in e.EnumerateObject()) { w.WritePropertyName(p.Name); WritePy(w, p.Value); }
                w.WriteEndObject();
                break;
            case JsonValueKind.Array:
                w.WriteStartArray();
                foreach (var x in e.EnumerateArray()) WritePy(w, x);
                w.WriteEndArray();
                break;
            case JsonValueKind.Number:
                string raw = e.GetRawText();
                if (raw.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 && System.Numerics.BigInteger.TryParse(raw, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var big))
                    w.WriteRawValue(big.ToString(System.Globalization.CultureInfo.InvariantCulture));   // "-0" → 0 (Python 의 int)
                else
                    w.WriteRawValue(PyRepr(e.GetDouble()));
                break;
            default:
                e.WriteTo(w);
                break;
        }
    }

    /// <summary>Python 의 repr(float): 가장 짧게 되돌아오는 숫자, 1e-4 ≤ |x| &lt; 1e16 이면 소수점 꼴(정수면 ".0"), 아니면 "1e-05" 꼴.</summary>
    public static string PyRepr(double x)
    {
        if (double.IsNaN(x)) return "NaN";
        if (double.IsInfinity(x)) return x > 0 ? "Infinity" : "-Infinity";
        if (x == 0) return double.IsNegative(x) ? "-0.0" : "0.0";
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string r = Math.Abs(x).ToString("R", inv);                 // 가장 짧게 되돌아오는 글: "0.0757746", "1E-05", "1.5E+20"
        int exp = 0;
        int ei = r.IndexOf('E');
        if (ei >= 0) { exp = int.Parse(r[(ei + 1)..], inv); r = r[..ei]; }
        int dot = r.IndexOf('.');
        string ip = dot >= 0 ? r[..dot] : r;
        string all = ip + (dot >= 0 ? r[(dot + 1)..] : "");
        int first = all.IndexOfAny("123456789".ToCharArray());
        string digits = all[first..].TrimEnd('0');
        int sci = ip.Length - 1 - first + exp;                        // 첫 유효 숫자의 자리
        string body;
        if (sci >= -4 && sci < 16)
            body = sci >= 0
                ? (digits.Length > sci + 1 ? digits[..(sci + 1)] + "." + digits[(sci + 1)..] : digits.PadRight(sci + 1, '0') + ".0")
                : "0." + new string('0', -sci - 1) + digits;
        else
            body = (digits.Length > 1 ? digits[..1] + "." + digits[1..] : digits) + "e" + (sci < 0 ? "-" : "+") + Math.Abs(sci).ToString("00", inv);
        return (x < 0 ? "-" : "") + body;
    }

    /// <summary>Python 의 round(x, 3): 이진수 값 그대로를 십진 셋째 자리에서 반올림(딱 중간이면 짝수 쪽).</summary>
    public static double PyRound3(double x)
    {
        if (double.IsNaN(x) || double.IsInfinity(x) || x == 0) return x;
        // .NET Core 3.0 부터 "F" 의 자릿수 지정은 이진수 값의 정확한 십진 전개를 낸다
        string exact = Math.Abs(x).ToString("F60", System.Globalization.CultureInfo.InvariantCulture);
        int dot = exact.IndexOf('.');
        var keep = System.Numerics.BigInteger.Parse(exact[..dot] + exact.Substring(dot + 1, 3), System.Globalization.CultureInfo.InvariantCulture);
        string rest = exact[(dot + 4)..].TrimEnd('0');
        int cmp = rest.Length == 0 ? -1 : rest[0] > '5' ? 1 : rest[0] < '5' ? -1 : rest.Length > 1 ? 1 : 0;
        if (cmp > 0 || (cmp == 0 && !keep.IsEven)) keep += 1;
        double v = double.Parse(keep.ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture) / 1000.0;
        return x < 0 ? -v : v;
    }

    // ---- JSON 을 Python 의 json.dumps(ensure_ascii=False, separators=(",", ":")) 와 같은 모양으로 ----
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Compact(Action<Utf8JsonWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, WriterOptions)) write(w);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string Raw(JsonElement e) => Compact(e.WriteTo);

    /// <summary>Python 의 f"{x:.1f}" 와 같은 글: 소수 한 자리, 딱 중간이면 짝수 쪽(6.25 → 6.2). 코어 16개인 PC 에서 갈린다.</summary>
    private static string OneDecimal(decimal x) => Math.Round(x, 1, MidpointRounding.ToEven).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);

    private static JsonElement? Get(JsonElement? obj, string name) =>
        obj is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) ? v : null;

    private static JsonElement? Obj(JsonElement s, string name) => Get(s, name) is { ValueKind: JsonValueKind.Object } o ? o : null;

    private static IEnumerable<JsonElement> Arr(JsonElement? obj, string name) =>
        Get(obj, name) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : Enumerable.Empty<JsonElement>();

    /// <summary>Python 의 참·거짓: 없음, null, 빈 문자열·배열·객체, 0, false 는 거짓.</summary>
    private static bool Truthy(JsonElement? e) => e is { } v && v.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False => false,
        JsonValueKind.String => v.GetString() is { Length: > 0 },
        JsonValueKind.Array => v.GetArrayLength() > 0,
        JsonValueKind.Object => v.EnumerateObject().Any(),
        JsonValueKind.Number => v.TryGetDouble(out var d) && d != 0,
        _ => true,
    };

    private static void WriteProp(Utf8JsonWriter w, string name, JsonElement? value)
    {
        w.WritePropertyName(name);
        if (value is { } v) v.WriteTo(w); else w.WriteNullValue();
    }

    private static void CopyProps(Utf8JsonWriter w, JsonElement obj, string[]? heldBack = null)
    {
        if (obj.ValueKind != JsonValueKind.Object) return;
        foreach (var p in obj.EnumerateObject())
            if (heldBack == null || Array.IndexOf(heldBack, p.Name) < 0) p.WriteTo(w);
    }

    /// <summary>Python: {k: v for k, v in d.items() if not isinstance(v, list)}</summary>
    private static void WriteNonLists(Utf8JsonWriter w, JsonElement obj, string[]? heldBack = null)
    {
        w.WriteStartObject();
        foreach (var p in obj.EnumerateObject())
            if (p.Value.ValueKind != JsonValueKind.Array && (heldBack == null || Array.IndexOf(heldBack, p.Name) < 0)) p.WriteTo(w);
        w.WriteEndObject();
    }
}
