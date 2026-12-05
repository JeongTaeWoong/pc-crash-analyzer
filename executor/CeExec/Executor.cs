namespace CeExec;

/// <summary>실행기가 다루는 프로세스 하나. 경로·명령줄은 원복 지점(다시 실행)에 쓴다.</summary>
public sealed record ProcInfo(int Pid, string Name, string? Path, string? CommandLine, DateTimeOffset? StartedAt);

/// <summary>실행기가 PC 에 하는 일 전부. 여기 없는 일은 실행기가 할 수 없다(시험에서는 가짜로 바꿔 끼운다).</summary>
public interface ISystemOps
{
    IReadOnlyList<ProcInfo> FindByName(string name);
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

/// <summary>정상 종료 요청의 결과: 보이는 창이 없음(요청할 곳이 없다) · 끝남 · 기다려도 끝나지 않음(저장 확인 창 · 응답 없음 · 모달 창).</summary>
public enum CloseResult { NoWindow, Closed, NotClosed }

/// <summary>엔진이 정한 조치 하나 (진단 결과의 plan.steps[i].action).</summary>
public sealed record ActionRequest(string ActionId, string Automation, string Execution, string Label, string? CheckId);

/// <summary>스냅샷에서 읽은 맥락: 무엇이 멈췄고(victim), 그것이 누구를 기다렸나(partner).</summary>
public sealed record ExecContext(string? TargetProcess, int? VictimPid, string? VictimName, int? PartnerPid);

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
    public string? Verification { get; set; }          // recovered | still_hung | victim_gone | ok | worse | needs_reboot | not_verified
    public List<string> VerifyDetails { get; set; } = new();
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

        // 대상: 스냅샷이 짚은 PID 가 아직 같은 이름으로 살아 있으면 그것 하나, 아니면 그 이름의 프로세스 전부
        var targets = new List<ProcInfo>();
        if (ctx.PartnerPid is { } pp && _ops.Find(pp) is { } one && string.Equals(StripExe(one.Name), name, StringComparison.OrdinalIgnoreCase))
            targets.Add(one);
        else
            targets.AddRange(_ops.FindByName(name));
        targets.RemoveAll(p => p.Pid == _ops.OwnPid);
        if (targets.Count == 0) return end("target_not_found", $"{name} 프로세스가 없습니다(이미 끝났을 수 있습니다).");
        if (targets.Count > MaxTargets) return end("refused", $"{name} 프로세스가 {targets.Count}개입니다 — 한 프로그램을 겨눈 조치가 아닙니다.");

        // 원복 지점: 다시 실행할 경로와 인자. 경로를 모르면 되돌릴 수 없으므로 실행하지 않는다.
        if (targets.Any(p => string.IsNullOrEmpty(p.Path)))
            return end("refused", "대상의 실행 파일 경로를 읽지 못해 원복 지점을 만들 수 없습니다 — 실행하지 않습니다.");
        r.RestorePoint = targets.Select(p => new RestoreEntry(p.Pid, p.Name, p.Path, ArgumentsOf(p), p.StartedAt)).ToList();
        if (!_saveRestore(r.RestorePoint)) return end("refused", "원복 지점을 기록하지 못했습니다 — 실행하지 않습니다.");
        _log("restore_point", r.RestorePoint);

        int waitSec = Math.Max(1, opt.CloseWaitMs / 1000);
        if (opt.PlanOnly)
            r.Changes.Add($"{name} 끝내기 — 창이 있으면 먼저 정상 종료를 요청합니다(저장 확인 창이 뜨면 거기서 저장). {waitSec}초 안에 끝나지 않으면 강제로 끝낼지 다시 묻습니다");

        bool? before = ctx.VictimPid is { } vp0 ? _ops.WindowHung(vp0) : null;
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
        _log("verified", new { r.Verification, r.VerifiedAfterSec, victim_pid = ctx.VictimPid, hung_before = before });

        // 나아지지 않았으면 되돌린다 (확인할 수 없었던 경우는 그대로 두고 사람에게 묻는다)
        if (r.Verification is "still_hung" or "victim_gone") Restore(r.RestorePoint, r);

        r.EngineResult = r.Verification switch { "recovered" => "solved", "still_hung" => "not_solved", _ => "skipped" };
        return end("executed", r.Verification switch
        {
            "recovered" => $"상대를 끝내자 멈췄던 프로그램이 {r.VerifiedAfterSec}초 안에 다시 응답했습니다.",
            "still_hung" => "상대를 끝내도 멈춘 프로그램이 돌아오지 않아, 끝낸 프로그램을 다시 실행했습니다.",
            "victim_gone" => "확인하는 동안 멈춘 프로그램이 사라졌습니다 — 효과를 확인하지 못해 끝낸 프로그램을 다시 실행했습니다.",
            _ => "실행했지만 효과를 확인할 창이 없었습니다 — 사람이 확인해야 합니다.",
        });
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
