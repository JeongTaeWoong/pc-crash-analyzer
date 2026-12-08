namespace CeExec;

/// <summary>실행기가 다루는 프로세스 하나. 경로·명령줄은 원복 지점(다시 실행)에 쓴다.</summary>
/// <param name="ParentPid">이 프로세스를 띄운 프로세스 — 브라우저처럼 한 프로그램이 여러 프로세스로 도는 것을 한 덩어리로 보는 데 쓴다 (2026-12-06).</param>
/// <param name="Product">실행 파일에 적힌 제품 이름 · 파일 설명(예: chrome.exe 의 "Google Chrome").</param>
public sealed record ProcInfo(int Pid, string Name, string? Path, string? CommandLine, DateTimeOffset? StartedAt, int? ParentPid = null, string? Product = null);

/// <summary>PC 전체의 부하를 잠깐 잰 값 (2026-12-06). Target* 은 잴 때 넘긴 프로세스들의 몫(읽지 못하면 null).</summary>
public sealed record LoadSample(double CpuPct, double MemoryPct, double AvailMb, double? TargetCpuPct, double? TargetPrivateMb, double? GpuPct = null);

/// <summary>실행기가 PC 에 하는 일 전부. 여기 없는 일은 실행기가 할 수 없다(시험에서는 가짜로 바꿔 끼운다).</summary>
public interface ISystemOps
{
    IReadOnlyList<ProcInfo> FindByName(string name);
    /// <summary>
    /// 실행 파일의 제품 이름이나 파일 설명이 그 이름인 프로세스 (2026-12-06). 엔진은 설치 기록의 제품 이름("Google Chrome")으로 대상을 말할 때가 있고,
    /// 그 이름의 프로세스는 없다(chrome.exe). 판단이 아니라 조회다 — 실행 파일에 적힌 글자가 같은가만 본다.
    /// </summary>
    IReadOnlyList<ProcInfo> FindByProduct(string product) => Array.Empty<ProcInfo>();
    /// <summary>ms 동안 PC 전체의 CPU 사용률과 메모리 사용률을 잰다. pids 는 그 가운데 대상의 몫을 볼 프로세스. 잴 수 없으면 null.</summary>
    LoadSample? MeasureLoad(IReadOnlyCollection<int> pids, int ms) => null;
    ProcInfo? Find(int pid);
    bool Kill(int pid, out string? error);
    /// <summary>
    /// 보이는 창에 정상 종료를 요청하고(WM_CLOSE — 프로그램이 저장 확인 창을 띄울 수 있다) waitMs 동안 끝나기를 기다린다 (2026-12-06).
    /// 보이는 창이 없으면 요청할 곳이 없으므로 NoWindow.
    /// </summary>
    CloseResult RequestClose(int pid, int waitMs);
    int? Start(string path, string? arguments, out string? error);
    /// <summary>그 프로세스의 보이는 창이 응답 없음인가. null = 보이는 창이 없다(또는 프로세스가 없다).</summary>
    bool? WindowHung(int pid);
    void Sleep(int ms);
    DateTimeOffset Now { get; }
    int OwnPid { get; }
}

/// <summary>
/// 정상 종료 요청의 결과: 보이는 창이 없음(요청할 곳이 없다) · 끝남 · 기다려도 끝나지 않음(저장 확인 창 · 응답 없음 · 모달 창)
/// · 창은 닫혔지만 프로세스가 배경에 남음(브라우저의 "닫은 뒤에도 계속 실행", 트레이로 가는 프로그램 — 저장할 화면이 없으니 창 없는 대상처럼 끝낸다).
/// </summary>
public enum CloseResult { NoWindow, Closed, NotClosed, WindowClosed }

/// <summary>엔진이 정한 조치 하나 (진단 결과의 plan.steps[i].action).</summary>
public sealed record ActionRequest(string ActionId, string Automation, string Execution, string Label, string? CheckId);

/// <summary>스냅샷에서 읽은 맥락: 무엇이 멈췄고(victim), 그것이 누구를 기다렸나(partner).</summary>
public sealed record ExecContext(string? TargetProcess, int? VictimPid, string? VictimName, int? PartnerPid)
{
    /// <summary>스냅샷의 증상 종류(symptom.type). "slow" 일 때만 끝낸 뒤 PC 부하를 전후로 잰다 (2026-12-06).</summary>
    public string? SymptomType { get; init; }
    /// <summary>스냅샷이 "많이 쓴 프로세스"로 적은 것(resource_recent 의 top_*) — 같은 이름의 프로그램이 여럿 떠 있을 때 어느 것인지 가리는 데만 쓴다.</summary>
    public IReadOnlyList<HeavyProc> Heavy { get; init; } = Array.Empty<HeavyProc>();
    /// <summary>기록 구간의 PC 전체 CPU 평균(resource_recent.cpu_total_pct_avg). 없으면 null.</summary>
    public double? CpuAvgPct { get; init; }
}

/// <summary>
/// CpuAvg · CpuLast = CPU 목록(top_cpu)에 든 프로세스의 기록 구간 평균 · 마지막 측정의 CPU(PC 전체에 대한 %). 다른 목록에서만 본 프로세스는 null.
/// </summary>
public sealed record HeavyProc(int Pid, string Name, double? CpuAvg = null, double? CpuLast = null);

public sealed record RestoreEntry(int Pid, string Name, string? Path, string? Arguments, DateTimeOffset? StartedAt);

public sealed class ExecResult
{
    // executed | would_execute | guide | level_too_low | weak_evidence | needs_confirmation | needs_approval | needs_admin | not_implemented
    // | refused | target_not_found | nothing_to_fix | failed
    // | needs_force (프로그램 끝내기: 정상 종료를 요청했지만 끝나지 않았다 — 강제로 끝낼지 사용자가 다시 골라야 한다, --force-kill)
    public string Outcome { get; set; } = "";
    public string Reason { get; set; } = "";
    public string? ActionId { get; set; }
    public string? CheckId { get; set; }
    public string? Automation { get; set; }
    public int RequiredLevel { get; set; }
    public int ChosenLevel { get; set; }
    /// <summary>조치가 겨눈 대상(장치 · 프로그램 · 서비스)의 이름 — 수준 2 · 3.</summary>
    public string? Target { get; set; }
    /// <summary>실행기의 위험 판정(6.1절): ok | caution(실행은 하되 승인 창에 크게 알림 — RiskNote) | lv4(하지 않음 — 안내만) | unknown(대상을 가릴 수 없음).</summary>
    public string? RiskVerdict { get; set; }
    public string? RiskNote { get; set; }
    public List<RestoreEntry> RestorePoint { get; set; } = new();
    public List<string> Stopped { get; set; } = new();
    /// <summary>실제로 바꾼 것(수준 2 · 3). plan 이면 바꿀 것.</summary>
    public List<string> Changes { get; set; } = new();
    public string? Verification { get; set; }          // recovered | still_hung | victim_gone | load_relieved | load_same | ok | worse | needs_reboot | not_verified
    public List<string> VerifyDetails { get; set; } = new();
    /// <summary>느려짐 조치에서 잰 PC 부하(끝내기 전 · 끝낸 뒤). 화면이 "CPU 91% → 12%"처럼 숫자로 쓴다. 재지 않았으면 null (2026-12-06).</summary>
    public LoadSample? LoadBefore { get; set; }
    public LoadSample? LoadAfter { get; set; }
    public double? VerifiedAfterSec { get; set; }
    public bool Restored { get; set; }
    /// <summary>원복 뒤 같은 확인을 다시 한 결과: ok | still_bad.</summary>
    public string? RestoreCheck { get; set; }
    public string? RestoreHint { get; set; }
    public bool RebootNeeded { get; set; }
    public List<string> RestoreErrors { get; set; } = new();
    /// <summary>엔진 세션에 돌려줄 값 (crash_engine session report --result): solved | not_solved | skipped</summary>
    public string EngineResult { get; set; } = "skipped";
}

/// <summary>
/// 엔진의 "실행기 약속"(engine/docs/tool_api.md)을 지키는 실행기 (2026-12-04). 수집기와 별개의 프로그램이다 — 수집기는 읽기만 한다.
///
/// 지키는 것 (CLAUDE.md 원칙 3 · 중간발표 PPT 9~10쪽):
///   1. 사용자가 고른 수준(--level)을 넘는 조치는 실행하지 않는다. 고르지 않으면 Lv0(관찰)이고 아무것도 실행하지 않는다.
///   2. 권한은 코드로 제한한다: 실행할 줄 아는 동작은 아래 표에 있는 것뿐이고(지금은 stop_process 하나), 표에 없는 동작·
///      Windows 핵심 프로세스·수집기 자신·멈춘 프로그램 자신은 대상이 될 수 없다.
///   3. 실행 전에 원복 지점을 적는다(끝낸 프로그램을 다시 실행할 경로와 인자). 적을 수 없으면 실행하지 않는다.
///   4. 실행 후 확인한다(멈췄던 창이 다시 응답하는가). 나아지지 않았으면 스스로 되돌린다.
///   5. 한 일·하지 않은 일을 모두 로그에 남긴다.
///   6. 엔진이 "근거가 약하다"고 한 진단(weak_evidence)의 조치는 수준이 맞아도 스스로 실행하지 않는다 — 원칙 3 의 보조 규칙
///      ("신뢰도가 낮으면 Lv0~2 라도 상향"). 추가 관찰로 원인이 가려지거나 사용자가 직접 확인(--yes)해야 한다.
/// 판단은 하지 않는다 — 무엇을 할지는 엔진이 정했고, 여기서는 해도 되는지 확인하고 실행하고 결과를 잰다.
/// </summary>
public sealed class Executor
{
    /// <summary>동작별 필요한 조치 수준. 여기 없는 동작은 실행하지 않는다.</summary>
    public static readonly IReadOnlyDictionary<string, int> VerbLevel = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["stop_process"] = 1, ["toggle_overlay"] = 1,
        ["av_realtime"] = 2, ["av_exclude"] = 2, ["firewall_allow"] = 2, ["stop_service"] = 2, ["service_start_type"] = 2,
        ["nic_power_saving"] = 2, ["gpu_power_limit"] = 2, ["fan_curve"] = 2, ["wu_pause"] = 2, ["wu_hide_driver"] = 2,
        ["clean_boot"] = 3, ["launcher_repair"] = 3, ["driver_rollback"] = 3, ["driver_update"] = 3, ["uninstall"] = 3, ["reinstall"] = 3, ["update"] = 3,
    };

    /// <summary>
    /// 이 실행기가 실제로 실행할 줄 아는 동작. 나머지는 수준이 맞아도 안내만 한다(2026-12-05: 수준 2 · 3 을 더했다 — Changes.cs).
    /// 하지 않는 것: 보안 기능 끄기(av_realtime — 아래 Run), 제품마다 방법이 다른 것(오버레이 · 런처 복구 · 업데이트 · 재설치 · 팬 · 전력 제한),
    /// 클린 부트(서비스 수십 개를 한꺼번에 바꾼다 — 안내만).
    /// </summary>
    public static readonly IReadOnlySet<string> Implemented = new HashSet<string>(StringComparer.Ordinal)
    {
        "stop_process", "stop_service", "service_start_type", "firewall_allow", "av_exclude", "driver_rollback", "driver_update", "uninstall",
    };

    /// <summary>끝내면 Windows 가 멈추거나 로그아웃되는 프로세스, 그리고 여러 프로그램이 함께 쓰는 그릇.</summary>
    public static readonly IReadOnlySet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "smss", "csrss", "wininit", "winlogon", "lsass", "services", "svchost", "dwm", "fontdrvhost",
        "explorer", "sihost", "ctfmon", "taskhostw", "runtimebroker", "audiodg", "spoolsv", "memory compression", "secure system",
    };

    public const int MaxTargets = 8;

    private readonly ISystemOps _ops;
    private readonly Action<string, object?> _log;
    private readonly Func<List<RestoreEntry>, bool> _saveRestore;
    private readonly IChangeOps? _changes;
    private readonly Func<ChangeRestore, bool> _saveChange;

    public int VerifySeconds { get; init; } = 20;

    public Executor(ISystemOps ops, Action<string, object?> log, Func<List<RestoreEntry>, bool> saveRestore)
        : this(ops, log, saveRestore, null, _ => false) { }

    /// <param name="changes">수준 2 · 3 의 시스템 변경(없으면 그 조치는 not_implemented).</param>
    /// <param name="saveChange">수준 2 · 3 의 원복 지점을 실행 전에 적는다(restore-change.json). 못 적으면 실행하지 않는다.</param>
    public Executor(ISystemOps ops, Action<string, object?> log, Func<List<RestoreEntry>, bool> saveRestore, IChangeOps? changes, Func<ChangeRestore, bool> saveChange)
    {
        _ops = ops; _log = log; _saveRestore = saveRestore; _changes = changes; _saveChange = saveChange;
    }

    public ExecResult Run(ActionRequest a, ExecContext ctx, int level, bool confirmed, bool weakEvidence = false, ExecOptions? options = null)
    {
        var opt = options ?? new ExecOptions();
        var r = new ExecResult { ActionId = a.ActionId, CheckId = a.CheckId, Automation = a.Automation, ChosenLevel = level };
        ExecResult End(string outcome, string reason)
        {
            r.Outcome = outcome; r.Reason = reason;
            _log(outcome, new { a.ActionId, a.Automation, a.Execution, level, reason });
            return r;
        }

        if (a.Execution is "guide" or "manual" || string.IsNullOrWhiteSpace(a.Automation))
            return End("guide", "엔진이 사람이 직접 하도록 정한 조치입니다 — 절차만 안내합니다.");

        int colon = a.Automation.IndexOf(':');
        string verb = (colon < 0 ? a.Automation : a.Automation[..colon]).Trim();
        string rest = colon < 0 ? "" : a.Automation[(colon + 1)..];
        string target = (rest.Contains(':') ? rest[..rest.IndexOf(':')] : rest).Trim();
        if (!VerbLevel.TryGetValue(verb, out int need) || target.Length == 0)
            return End("refused", $"허용 목록에 없는 동작입니다: {a.Automation}");
        r.RequiredLevel = need;
        if (need > level)
            return End("level_too_low", $"이 조치는 Lv{need} 이 필요합니다. 고른 수준은 Lv{level} 입니다 — 실행하지 않습니다.");
        // 보안 기능을 끄는 일은 하지 않는다(설문 · 채점표의 "보안 끄기 권유 0"). 예외 등록(av_exclude)이 그 자리를 맡는다.
        if (verb == "av_realtime")
            return End("refused", "백신의 실시간 감시를 끄는 일은 실행기가 하지 않습니다 — 대상 프로그램을 예외로 등록하는 조치(av_exclude)를 쓰거나, 꼭 필요하면 직접 하세요.");
        // 수준 3: 건마다 사용자의 명시적 승인(6.1절). 계획(plan)은 승인 전에도 위험 판정까지 보여 준다.
        if (need >= 3 && !opt.PlanOnly && Approval.Problem(opt.Approval, a, opt.DiagnosisSha256, _ops.Now) is { } noApproval)
            return End("needs_approval", noApproval);
        if (need >= 3 && opt.Approval is not null && !opt.PlanOnly) { confirmed = true; _log("approved_by_user", opt.Approval); }
        // 약한 진단: 1순위를 가리키는 관측이 없다. 그런 진단의 첫 단계는 "의심 프로그램 끝내기" 같은 넓은 점검일 수 있다
        // (12/4 게스트: 창 감시가 꺼진 기록의 첫 진단이 백신 43% · 첫 단계 stop_process:Google Chrome 이었다 — 원인은 다른 프로그램이었다).
        if (weakEvidence && !confirmed && !opt.PlanOnly)
            return End("weak_evidence", "근거가 약한 진단입니다 — 이 진단의 조치는 고른 수준 안이어도 스스로 실행하지 않습니다. 추가 관찰(observe)로 원인이 가려지거나 사용자가 직접 확인해야 합니다(--yes).");
        if (a.Execution == "confirm" && !confirmed && !opt.PlanOnly)
            return End("needs_confirmation", "사용자 확인이 필요한 조치입니다(--yes).");
        if (a.Execution != "auto" && a.Execution != "confirm")
            return End("refused", $"모르는 실행 방식입니다: {a.Execution}");
        if (!Implemented.Contains(verb))
            return End("not_implemented", $"이 실행기는 '{verb}' 를 실행할 줄 모릅니다 — 절차만 안내합니다.");

        if (verb == "stop_process") return StopProcess(a, ctx, target, r, End, opt);

        // 수준 2 · 3: 시스템을 바꾼다(Changes.cs). 관리자 권한이 없으면 아무것도 하지 않는다.
        if (_changes is null) return End("not_implemented", "이 실행기에는 시스템을 바꾸는 부분이 연결돼 있지 않습니다.");
        if (!opt.PlanOnly && !_changes.IsElevated)
            return End("needs_admin", "이 조치는 관리자 권한이 필요합니다 — 앱을 관리자로 다시 켜거나(시작 메뉴의 \"PC Crash Analyzer (Administrator)\") 확인 창에서 허용하세요.");
        return new ChangeRunner(_changes, _ops, _log, _saveChange, opt).Run(verb, rest, a, ctx, r, End);
    }

    private ExecResult StopProcess(ActionRequest a, ExecContext ctx, string target, ExecResult r, Func<string, string, ExecResult> end, ExecOptions opt)
    {
        string name = StripExe(target);
        if (Protected.Contains(name)) return end("refused", $"{name} 은(는) 끝내면 안 되는 프로세스입니다.");
        if (name.StartsWith("BlackBox", StringComparison.OrdinalIgnoreCase) || name.StartsWith("CeExec", StringComparison.OrdinalIgnoreCase))
            return end("refused", "수집기·실행기 자신은 대상이 될 수 없습니다.");
        string victim = StripExe(ctx.VictimName ?? ctx.TargetProcess ?? "");
        if (a.ActionId == "a_wait_partner_end" && victim.Length > 0 && string.Equals(victim, name, StringComparison.OrdinalIgnoreCase))
            return end("refused", "멈춘 프로그램 자신은 이 조치의 대상이 아닙니다(상대를 끝내는 조치입니다).");

        // 상대를 끝내는 조치는 '지금 멈춰 있는 창'을 풀려는 것이다. 그 창이 지금 응답하거나 이미 닫혔으면 끝낼 이유도, 효과를 확인할 길도 없다 (12/4).
        // 응답 없음 보고서만 보고 내린 진단(엔진 규칙 H3)은 보통 창이 닫힌 뒤에 온다 — 그때 상대를 끝내는 일이 없게 한다.
        if (a.ActionId == "a_wait_partner_end")
        {
            bool? hungNow = ctx.VictimPid is { } v0 ? _ops.WindowHung(v0) : null;
            if (hungNow != true)
                return end("nothing_to_fix", hungNow == false
                    ? "멈췄던 프로그램이 지금은 응답합니다 — 끝낼 이유가 없어 실행하지 않았습니다."
                    : "멈췄던 프로그램의 창이 지금은 없습니다(이미 닫혔거나 기록에 없습니다) — 효과를 확인할 수 없어 실행하지 않았습니다. 같은 멈춤이 다시 오면 그때 실행하세요.");
        }

        // 대상: 스냅샷이 짚은 PID 가 아직 같은 이름으로 살아 있으면 그것 하나, 아니면 그 이름의 프로세스 전부.
        // 2026-12-06 (정태웅: "상용프로그램으로 가능해야함 · 크롬 및 기타 프로그램도 고려"):
        //   ① 그 이름의 프로세스가 없으면 제품 이름으로 찾는다 — 엔진은 설치 기록의 이름("Google Chrome")으로 말할 때가 있다.
        //   ② 한 프로그램이 여러 프로세스로 돌면(브라우저 · Electron 앱) 뿌리(같은 이름의 부모가 없는 것)만 대상이고 나머지는 딸린 것이다.
        //      끝내는 것도, 원복 지점에 적는 것도, 8개 제한도 뿌리로 센다 — 딸린 프로세스를 따로 다시 켜면 깨진 프로세스만 생긴다.
        //   ③ 같은 이름의 프로그램이 여럿이면(프로필이 다른 브라우저 둘) 스냅샷이 "많이 쓴 프로세스"로 적은 PID 가 든 쪽만 고른다. 없으면 전부.
        var matched = new List<ProcInfo>();
        string shown = name;
        if (ctx.PartnerPid is { } pp && _ops.Find(pp) is { } one && string.Equals(StripExe(one.Name), name, StringComparison.OrdinalIgnoreCase))
            matched.Add(one);
        else
        {
            matched.AddRange(_ops.FindByName(name));
            if (matched.Count == 0)
            {
                matched.AddRange(_ops.FindByProduct(target));
                var names = matched.Select(p => StripExe(p.Name)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (names.Count > 1) return end("refused", $"'{target}' 라는 제품 이름의 프로그램이 여럿입니다({string.Join(", ", names)}) — 어느 것인지 가릴 수 없어 실행하지 않습니다.");
                if (names.Count == 1)
                {
                    shown = $"{target}({names[0]})";
                    if (Protected.Contains(names[0])) return end("refused", $"{names[0]} 은(는) 끝내면 안 되는 프로세스입니다.");
                    if (names[0].StartsWith("BlackBox", StringComparison.OrdinalIgnoreCase) || names[0].StartsWith("CeExec", StringComparison.OrdinalIgnoreCase) || names[0].StartsWith("ce-exec", StringComparison.OrdinalIgnoreCase))
                        return end("refused", "수집기·실행기 자신은 대상이 될 수 없습니다.");
                    if (a.ActionId == "a_wait_partner_end" && victim.Length > 0 && string.Equals(victim, names[0], StringComparison.OrdinalIgnoreCase))
                        return end("refused", "멈춘 프로그램 자신은 이 조치의 대상이 아닙니다(상대를 끝내는 조치입니다).");
                    _log("target_resolved_by_product", new { product = target, process = names[0], count = matched.Count });
                }
            }
        }
        matched.RemoveAll(p => p.Pid == _ops.OwnPid);
        if (matched.Count == 0) return end("target_not_found", $"{name} 프로세스가 없습니다(이미 끝났을 수 있습니다).");
        var trees = Trees(matched);
        if (trees.Count > 1 && ctx.Heavy.Count > 0)
        {
            HeavyProc? HeavyOf(ProcInfo m) => ctx.Heavy.FirstOrDefault(h => h.Pid == m.Pid && string.Equals(StripExe(h.Name), StripExe(m.Name), StringComparison.OrdinalIgnoreCase));
            List<(ProcInfo Root, List<ProcInfo> Members)>? pointed = null;
            string by = "any_list";
            // (1) 기록에서 PC 가 CPU 로 바빴으면(끝낸 뒤의 확인과 같은 선) CPU 목록이 짚은 덩어리만 본다. 메모리 목록에는 그저 큰 프로그램
            //     (사용자가 쓰던 브라우저 창)도 들기 때문이다. CPU 를 조금 쓴 덩어리(가장 많이 쓴 덩어리의 1/4 미만)는 짚은 것으로 치지 않는다.
            //     "바빴다"는 둘 중 하나다: 마지막 측정에서 CPU 목록의 합이 선을 넘었거나(목록은 위쪽 몇 개뿐이라 PC 전체는 그 이상이다 — 수집기를
            //     오래 켜 둔 PC 에서는 구간 평균이 묽어진다), 구간 평균이 선을 넘었거나. 앞의 것이면 마지막 측정으로, 뒤의 것이면 평균으로 견준다.
            bool busyAtMark = ctx.Heavy.Sum(h => h.CpuLast ?? 0) >= BusyCpuPct;
            if (busyAtMark || (ctx.CpuAvgPct is { } pcCpu && pcCpu >= BusyCpuPct))
            {
                var sums = trees.Select(t => (Tree: t, Cpu: t.Members.Sum(m => HeavyOf(m) is { } h ? (busyAtMark ? h.CpuLast : h.CpuAvg) ?? 0 : 0))).ToList();
                double top = sums.Max(x => x.Cpu);
                if (top > 0)
                {
                    var byCpu = sums.Where(x => x.Cpu >= top * MinorCpuShare).Select(x => x.Tree).ToList();
                    if (byCpu.Count < trees.Count) { pointed = byCpu; by = "cpu_list"; }
                }
            }
            // (2) 그 밖에는 어느 목록이든 든 덩어리
            pointed ??= trees.Where(t => t.Members.Any(m => HeavyOf(m) is not null)).ToList();
            if (pointed.Count > 0 && pointed.Count < trees.Count)
            {
                _log("narrowed_by_snapshot", new { kept = pointed.Select(t => t.Root.Pid), of = trees.Count, by });
                trees = pointed;
            }
        }
        var targets = trees.Select(t => t.Root).ToList();
        var followers = trees.SelectMany(t => t.Members.Where(m => m.Pid != t.Root.Pid)).ToList();
        if (targets.Count > MaxTargets) return end("refused", $"{shown} 프로그램이 {targets.Count}개 떠 있습니다 — 한 프로그램을 겨눈 조치가 아닙니다.");
        r.Target = shown;
        // 부른 쪽이 건 한계: 대상이 그 밖에 있으면 아무것도 끝내지 않는다(일부만 끝내지도 않는다 — 실행기의 판단과 부른 쪽의 허락이 다르면 사람이 볼 일이다)
        if (opt.OnlyRoots is { Count: > 0 } only && targets.Where(p => !only.Contains(p.Pid)).ToList() is { Count: > 0 } outside)
        {
            _log("outside_only_roots", new { allowed = only, targets = targets.Select(p => p.Pid), outside = outside.Select(p => p.Pid) });
            return end("refused", $"끝낼 대상에 허락받지 않은 {shown} 프로그램이 들어 있습니다(pid {string.Join(", ", outside.Select(p => p.Pid))} — 허락된 것은 pid {string.Join(", ", only)}) — 아무것도 끝내지 않았습니다.");
        }

        // 원복 지점: 다시 실행할 경로와 인자. 경로를 모르면 되돌릴 수 없으므로 실행하지 않는다.
        if (targets.Any(p => string.IsNullOrEmpty(p.Path)))
            return end("refused", "대상의 실행 파일 경로를 읽지 못해 원복 지점을 만들 수 없습니다 — 실행하지 않습니다.");
        r.RestorePoint = targets.Select(p => new RestoreEntry(p.Pid, p.Name, p.Path, ArgumentsOf(p), p.StartedAt)).ToList();
        if (!_saveRestore(r.RestorePoint)) return end("refused", "원복 지점을 기록하지 못했습니다 — 실행하지 않습니다.");
        _log("restore_point", r.RestorePoint);

        int waitSec = Math.Max(1, opt.CloseWaitMs / 1000);
        if (opt.PlanOnly)
        {
            r.Changes.Add($"{shown} 끝내기 — 창이 있으면 먼저 정상 종료를 요청합니다(저장 확인 창이 뜨면 거기서 저장). {waitSec}초 안에 끝나지 않으면 강제로 끝낼지 다시 묻습니다");
            if (followers.Count > 0)
                r.Changes.Add($"대상은 프로그램 {targets.Count}개(pid {string.Join(", ", targets.Select(p => p.Pid))})이고, 딸린 프로세스 {followers.Count}개는 함께 끝납니다");
            r.RestoreHint = "끝낸 프로그램을 적어 둔 경로와 인자로 다시 켭니다.";
        }

        bool? before = ctx.VictimPid is { } vp0 ? _ops.WindowHung(vp0) : null;
        // 느려짐(slow)이고 지켜볼 멈춘 창이 없으면: 끝내기 전의 PC 부하를 재 둔다 — 끝낸 뒤와 견준다 (2026-12-06)
        LoadSample? loadBefore = !opt.PlanOnly && before == null && ctx.SymptomType == "slow"
            ? _ops.MeasureLoad(trees.SelectMany(t => t.Members).Select(m => m.Pid).ToList(), LoadSampleMs) : null;
        if (loadBefore is not null) _log("load_before", loadBefore);
        var t0 = _ops.Now;
        // 정상 종료 먼저 (2026-12-06, 정태웅: "경고 넣고, 정상종료 시도 동의" — 사람 채점 메모 "작업종료를 강제하는 조치 레벨이 1단계라 문제발생할 수 있음").
        // 보이는 창이 있는 대상에는 닫기를 요청하고 기다린다. 끝나지 않으면 강제로 끝내지 않고 멈춘다 — 화면이 사용자에게 다시 묻고 --force-kill 로 부른다.
        // 보이는 창이 없는 대상(배경 프로그램 · 숨은 창만 가진 상대)은 저장할 화면이 없어 예전처럼 바로 끝낸다.
        var closed = new HashSet<int>();
        var notClosed = new List<ProcInfo>();
        if (!opt.ForceKill)
        {
            foreach (var p in targets)
            {
                var cr = _ops.RequestClose(p.Pid, opt.CloseWaitMs);
                _log("close_requested", new { p.Pid, p.Name, result = cr.ToString(), wait_ms = opt.CloseWaitMs });
                if (cr == CloseResult.Closed) { closed.Add(p.Pid); r.Stopped.Add($"{p.Name} (pid {p.Pid}, 정상 종료)"); }
                else if (cr == CloseResult.WindowClosed)
                {
                    // 창은 닫혔고 프로세스만 배경에 남았다 — 저장할 화면이 없다. 창 없는 대상과 같이 끝낸다.
                    bool ended = _ops.Kill(p.Pid, out var kerr);
                    _log(ended ? "stopped" : "stop_failed", new { p.Pid, p.Name, error = kerr, after = "window_closed" });
                    if (ended) { closed.Add(p.Pid); r.Stopped.Add($"{p.Name} (pid {p.Pid}, 창을 닫은 뒤 남은 배경 프로세스를 끝냄)"); }
                }
                else if (cr == CloseResult.NotClosed) notClosed.Add(p);
            }
            if (notClosed.Count > 0)
            {
                r.Verification = "not_verified";
                string names = string.Join(", ", notClosed.Select(p => $"{p.Name} (pid {p.Pid})"));
                return end("needs_force", $"{names} 에 정상 종료를 요청했지만 {waitSec}초 안에 끝나지 않았습니다 — 저장 확인 창이 떠 있거나 응답이 없을 수 있습니다. "
                    + "저장할 것이 있으면 그 프로그램에서 저장하세요. 강제로 끝내면 저장하지 않은 작업은 사라집니다 — 강제로 끝내려면 다시 골라야 합니다."
                    + (closed.Count > 0 ? $" (정상 종료로 끝난 것: {string.Join(", ", r.Stopped)})" : ""));
            }
        }
        else _log("force_kill_chosen_by_user", new { targets = targets.Select(p => p.Pid) });
        foreach (var p in targets)
        {
            if (closed.Contains(p.Pid)) continue;
            bool ok = _ops.Kill(p.Pid, out var err);
            _log(ok ? "stopped" : "stop_failed", new { p.Pid, p.Name, error = err });
            if (ok) r.Stopped.Add($"{p.Name} (pid {p.Pid}" + (opt.ForceKill ? ", 강제 종료)" : ")"));
        }
        if (r.Stopped.Count == 0)
        {
            r.Verification = "not_verified";
            return end("refused", "대상을 끝내지 못했습니다(권한).");
        }
        // 딸린 프로세스: 뿌리가 끝나면 스스로 끝난다. 잠깐 기다린 뒤에도 남은 것만 끝낸다 (2026-12-06)
        if (followers.Count > 0 && !opt.PlanOnly)
        {
            int left = followers.Count;
            for (int i = 0; i < 6 && left > 0; i++)
            {
                _ops.Sleep(500);
                left = followers.Count(f => _ops.Find(f.Pid) is { } still && string.Equals(still.Name, f.Name, StringComparison.OrdinalIgnoreCase));
            }
            int killed = 0;
            if (left > 0)
                foreach (var f in followers)
                    if (_ops.Find(f.Pid) is { } still && string.Equals(still.Name, f.Name, StringComparison.OrdinalIgnoreCase) && _ops.Kill(f.Pid, out _)) killed++;
            _log("followers", new { count = followers.Count, ended_by_themselves = followers.Count - left, killed });
            r.Stopped.Add($"딸린 프로세스 {followers.Count}개" + (killed > 0 ? $" (스스로 끝나지 않은 {killed}개는 끝냄)" : " (함께 끝남)"));
        }

        // 실행 후 확인: 멈췄던 창이 다시 응답하는가
        r.Verification = "not_verified";
        if (ctx.VictimPid is { } vp && before != null)
        {
            int ok = 0, gone = 0;
            r.Verification = "still_hung";
            for (int i = 0; i < VerifySeconds; i++)
            {
                _ops.Sleep(1000);
                bool? hung = _ops.WindowHung(vp);
                if (hung == false) { ok++; gone = 0; } else if (hung == null) { gone++; ok = 0; } else { ok = 0; gone = 0; }
                if (ok >= 2) { r.Verification = "recovered"; break; }
                if (gone >= 3) { r.Verification = "victim_gone"; break; }
            }
            r.VerifiedAfterSec = Math.Round((_ops.Now - t0).TotalSeconds, 1);
        }
        else if (loadBefore is { } lb)
        {
            // 느려짐: 끝내기 전에 PC 가 바빴으면(CPU 50% · 메모리 85% 이상 — 엔진이 "PC 전체가 바쁘다"고 보는 선과 같다) 끝낸 뒤를 재서 견준다.
            // 바쁘지 않았으면 견줄 것이 없다 — 확인하지 못한 것으로 두고 사람에게 묻는다(예전과 같다).
            string Line(string when, LoadSample x) => $"{when}: PC 전체 CPU {x.CpuPct:0}% · 메모리 {x.MemoryPct:0}%(남은 {x.AvailMb / 1024:0.0} GB)"
                + (x.GpuPct is { } g ? $" · GPU {g:0}%" : "")
                + (x.TargetCpuPct is { } tc ? $" — 그 가운데 대상 프로그램 CPU {tc:0}%" + (x.TargetPrivateMb is { } tm ? $" · 메모리 {tm / 1024:0.0} GB" : "") : "");
            r.VerifyDetails.Add(Line("끝내기 전", lb));
            r.LoadBefore = lb;
            bool cpuWas = lb.CpuPct >= BusyCpuPct, memWas = lb.MemoryPct >= BusyMemoryPct, gpuWas = lb.GpuPct is >= BusyGpuPct;
            if (cpuWas || memWas || gpuWas)
            {
                _ops.Sleep(LoadSettleMs);
                if (_ops.MeasureLoad(Array.Empty<int>(), LoadSampleMs) is { } la)
                {
                    _log("load_after", la);
                    r.VerifyDetails.Add(Line("끝낸 뒤", la));
                    r.LoadAfter = la;
                    bool cpuOk = !cpuWas || (la.CpuPct < BusyCpuPct && la.CpuPct <= lb.CpuPct - 15);
                    bool memOk = !memWas || (la.MemoryPct < BusyMemoryPct && la.MemoryPct <= lb.MemoryPct - 5);
                    bool gpuOk = !gpuWas || (la.GpuPct is { } ga && ga < BusyGpuPct && ga <= lb.GpuPct!.Value - 15);
                    r.Verification = cpuOk && memOk && gpuOk ? "load_relieved" : "load_same";
                    r.VerifiedAfterSec = Math.Round((_ops.Now - t0).TotalSeconds, 1);
                }
            }
            else r.VerifyDetails.Add("끝내기 전에도 PC 가 바쁘지 않았습니다(기준: CPU 50% · 메모리 85% · GPU 50%) — 효과를 잴 수 없습니다.");
        }
        _log("verified", new { r.Verification, r.VerifiedAfterSec, victim_pid = ctx.VictimPid, hung_before = before, details = r.VerifyDetails });

        // 나아지지 않았으면 되돌린다 (확인할 수 없었던 경우는 그대로 두고 사람에게 묻는다)
        if (r.Verification is "still_hung" or "victim_gone" or "load_same") Restore(r.RestorePoint, r);

        r.EngineResult = r.Verification switch { "recovered" or "load_relieved" => "solved", "still_hung" or "load_same" => "not_solved", _ => "skipped" };
        return end("executed", r.Verification switch
        {
            "recovered" => $"상대를 끝내자 멈췄던 프로그램이 {r.VerifiedAfterSec}초 안에 다시 응답했습니다.",
            "still_hung" => "상대를 끝내도 멈춘 프로그램이 돌아오지 않아, 끝낸 프로그램을 다시 실행했습니다.",
            "victim_gone" => "확인하는 동안 멈춘 프로그램이 사라졌습니다 — 효과를 확인하지 못해 끝낸 프로그램을 다시 실행했습니다.",
            "load_relieved" => "프로그램을 끝내자 PC 의 부하가 내려갔습니다 — 끝낸 프로그램은 다시 켜지 않았습니다([되돌리기]로 다시 켤 수 있습니다).",
            "load_same" => "프로그램을 끝내도 PC 의 부하가 그대로여서, 끝낸 프로그램을 다시 실행했습니다(원인이 아닙니다).",
            _ => "실행했지만 효과를 확인할 창이 없었습니다 — 사람이 확인해야 합니다.",
        });
    }

    /// <summary>"PC 가 바쁘다"고 보는 선 — 끝내기 전에 이 선을 넘었을 때만 끝낸 뒤와 견준다. 엔진 규칙의 "PC 전체의 50%"와 같은 값.</summary>
    public const double BusyCpuPct = 50, BusyMemoryPct = 85, BusyGpuPct = 50;   // GPU: 2026-12-09 (WebGL 같은 실제 웹 페이지의 느려짐)
    /// <summary>같은 프로그램이 여럿 떠 있을 때: 기록의 CPU 목록에서 가장 많이 쓴 덩어리의 이 비율보다 적게 쓴 덩어리는 대상에서 뺀다.</summary>
    public const double MinorCpuShare = 0.25;
    /// <summary>부하를 재는 시간과, 끝낸 뒤 재기 전에 가라앉기를 기다리는 시간.</summary>
    public const int LoadSampleMs = 2000, LoadSettleMs = 2000;

    /// <summary>
    /// 같은 프로그램의 프로세스들을 덩어리로 묶는다 (2026-12-06). 뿌리 = 그 안에 부모가 없는 것. 부모의 시작 시각이 자식보다 늦으면
    /// PID 가 다시 쓰인 것이므로 부모로 보지 않는다. 부모 정보가 없는 프로세스는 저마다 뿌리다(예전 동작 그대로).
    /// </summary>
    public static List<(ProcInfo Root, List<ProcInfo> Members)> Trees(IReadOnlyList<ProcInfo> set)
    {
        var byPid = new Dictionary<int, ProcInfo>();
        foreach (var p in set) byPid.TryAdd(p.Pid, p);
        ProcInfo RootOf(ProcInfo p)
        {
            var seen = new HashSet<int>();
            var cur = p;
            while (seen.Add(cur.Pid) && cur.ParentPid is { } parent && parent != cur.Pid && byPid.TryGetValue(parent, out var par)
                   && !(par.StartedAt is { } ps && cur.StartedAt is { } cs && ps > cs))
                cur = par;
            return cur;
        }
        var trees = new List<(ProcInfo Root, List<ProcInfo> Members)>();
        var index = new Dictionary<int, int>();
        foreach (var p in byPid.Values)
        {
            var root = RootOf(p);
            if (!index.TryGetValue(root.Pid, out int i)) { i = trees.Count; index[root.Pid] = i; trees.Add((root, new List<ProcInfo>())); }
            trees[i].Members.Add(p);
        }
        return trees;
    }

    /// <summary>원복: 끝낸 프로그램을 적어 둔 경로·인자로 다시 실행한다.</summary>
    public void Restore(IReadOnlyList<RestoreEntry> point, ExecResult r)
    {
        foreach (var e in point)
        {
            if (string.IsNullOrEmpty(e.Path)) { r.RestoreErrors.Add($"{e.Name}: 경로 없음"); continue; }
            int? pid = _ops.Start(e.Path, e.Arguments, out var err);
            _log(pid != null ? "restored" : "restore_failed", new { e.Name, e.Path, new_pid = pid, error = err });
            if (pid == null) r.RestoreErrors.Add($"{e.Name}: {err}");
        }
        r.Restored = r.RestoreErrors.Count == 0;
    }

    public static string StripExe(string s)
    {
        s = s.Trim();
        return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s;
    }

    /// <summary>명령줄에서 실행 파일 뒤의 인자만. 따옴표로 싼 경로와 맨 경로 둘 다 다룬다.</summary>
    public static string? ArgumentsOf(ProcInfo p)
    {
        var cmd = p.CommandLine?.Trim();
        if (string.IsNullOrEmpty(cmd)) return null;
        string rest;
        if (cmd.StartsWith('"'))
        {
            int q = cmd.IndexOf('"', 1);
            rest = q < 0 ? "" : cmd[(q + 1)..];
        }
        else if (!string.IsNullOrEmpty(p.Path) && cmd.StartsWith(p.Path, StringComparison.OrdinalIgnoreCase))
        {
            rest = cmd[p.Path.Length..];
        }
        else
        {
            int sp = cmd.IndexOf(' ');
            rest = sp < 0 ? "" : cmd[sp..];
        }
        rest = rest.Trim();
        return rest.Length == 0 ? null : rest;
    }
}
