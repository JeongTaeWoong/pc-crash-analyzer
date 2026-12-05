using System.Text.Json;

namespace CeExec;

/// <summary>진단 하나의 요약 (loop.json 에 적는다 — 전체는 diagnosis*.json 에 있다).</summary>
public sealed class LoopDiagnosis
{
    public string File { get; set; } = "";
    public string? Candidate { get; set; }      // candidates[0].label
    public string? Category { get; set; }
    public double? Probability { get; set; }
    public bool WeakEvidence { get; set; }
    public string? Check { get; set; }          // plan.steps[0].check_id
    public string? Automation { get; set; }
    public string? Execution { get; set; }
    /// <summary>약한 진단일 때 엔진이 적은 "이번 기록에서 확인한 것"(follow_up.checked).</summary>
    public List<string> Checked { get; set; } = new();
    /// <summary>엔진이 청한 추가 관찰(follow_up.observe 의 automation).</summary>
    public List<string> Asked { get; set; } = new();
}

public sealed class LoopResult
{
    public string Outcome { get; set; } = "";   // done | engine_failed | failed
    public string Reason { get; set; } = "";
    public int Level { get; set; }
    public LoopDiagnosis? First { get; set; }
    public ObserveResult? Observe { get; set; }
    public LoopDiagnosis? Second { get; set; }
    public ExecResult? Executor { get; set; }
    public double Seconds { get; set; }
}

/// <summary>
/// 한 바퀴 (2026-12-04): 기록 → 엔진의 진단 → (진단이 청하면) 추가 관찰 → 다시 진단 → 사용자가 고른 수준 안의 조치 → 확인.
///
/// 판단은 여기 없다. 무엇이 원인인지 · 무엇을 더 읽을지 · 무엇을 할지는 엔진의 진단에 적혀 있고, 여기서는 순서를 지켜 부른다:
///   1. 읽기가 먼저다 — 진단이 관찰을 청했으면 조치보다 앞서 관찰한다(관찰은 읽기 전용, 수준 0).
///   2. 관찰이 스냅샷에 더한 것이 있을 때만 다시 진단한다. 더한 것이 없으면 첫 진단 그대로다.
///   3. 조치는 마지막 진단의 첫 단계 하나뿐이고, Executor 의 규칙(수준 · 허용 목록 · 약한 진단 · 원복 지점 · 확인 · 원복)을 그대로 지난다.
///   4. 엔진이 진단을 내지 못하면 아무것도 하지 않는다.
/// 그 전에는 이 순서가 실험실의 게스트 스크립트(lab/vm/guest-case.ps1)에만 있었다.
/// </summary>
public sealed class Loop
{
    private readonly Func<string, string, string?> _diagnose;
    private readonly Observer _observer;
    private readonly Executor _executor;
    private readonly Action<string, object?> _log;
    private readonly JsonSerializerOptions _json;
    private readonly Func<DateTimeOffset> _now;

    /// <summary>수준 2 · 3 의 실행 선택(원복 지점 폴더 · 지켜보는 시간). 승인은 여기 없다 — 한 바퀴 안에서 만든 진단에는 미리 승인할 수 없다.</summary>
    public ExecOptions Options { get; init; } = new();

    /// <param name="diagnose">(스냅샷 경로, 진단을 쓸 경로) → 실패하면 까닭, 성공하면 null. 엔진(crash_engine diagnose --mode auto --json)을 부른다.</param>
    public Loop(Func<string, string, string?> diagnose, Observer observer, Executor executor, Action<string, object?> log, JsonSerializerOptions json, Func<DateTimeOffset>? now = null)
    {
        _diagnose = diagnose; _observer = observer; _executor = executor; _log = log; _json = json;
        _now = now ?? (() => DateTimeOffset.Now);
    }

    public LoopResult Run(string snapshotPath, string outDir, int level, bool confirmed)
    {
        var t0 = _now();
        var r = new LoopResult { Level = level };
        LoopResult End(string outcome, string reason)
        {
            r.Outcome = outcome; r.Reason = reason; r.Seconds = Math.Round((_now() - t0).TotalSeconds, 1);
            _log("loop_" + outcome, new { reason, r.Seconds });
            try { File.WriteAllText(Path.Combine(outDir, "loop.json"), JsonSerializer.Serialize(r, _json)); } catch { }
            return r;
        }
        _log("loop_started", new { snapshot = snapshotPath, level, confirmed });

        // ① 기록 → 진단
        string diagPath = Path.Combine(outDir, "diagnosis.json");
        if (!TryDiagnose(snapshotPath, diagPath, out var diag, out string why)) return End("engine_failed", why);
        r.First = Summarize(diag!.RootElement, diagPath);
        _log("diagnosis", r.First);
        string snapPath = snapshotPath;
        try
        {
            // ② 진단이 청한 관찰 (읽기 전용) → ③ 더한 것이 있으면 다시 진단
            if (r.First.Asked.Count > 0)
            {
                var obs = _observer.Run(diag.RootElement, File.ReadAllText(snapshotPath), out string? merged);
                r.Observe = obs;
                if (merged != null)
                {
                    obs.Snapshot = Path.Combine(outDir, "snapshot-observed.json");
                    File.WriteAllText(obs.Snapshot, merged);
                }
                File.WriteAllText(Path.Combine(outDir, "observe.json"), JsonSerializer.Serialize(obs, _json));
                if (obs.Snapshot != null)
                {
                    string diag2Path = Path.Combine(outDir, "diagnosis-2.json");
                    if (!TryDiagnose(obs.Snapshot, diag2Path, out var diag2, out why)) return End("engine_failed", "관찰 뒤의 진단: " + why);
                    diag.Dispose();
                    diag = diag2!; snapPath = obs.Snapshot;
                    r.Second = Summarize(diag.RootElement, diag2Path);
                    _log("diagnosis_2", r.Second);
                }
            }

            // ④ 마지막 진단의 첫 단계 — Executor 의 규칙을 그대로 지난다
            if (!Requests.TryRead(diag.RootElement, 0, out var request, out string noAction))
            {
                r.Executor = new ExecResult { Outcome = "guide", Reason = noAction, ChosenLevel = level };
                _log("guide", new { step = 0, why = noAction });
            }
            else
            {
                using var snap = JsonDocument.Parse(File.ReadAllText(snapPath));
                var ctx = Requests.ContextFor(snap.RootElement, request!);
                bool weak = diag.RootElement.TryGetProperty("weak_evidence", out var we) && we.ValueKind == JsonValueKind.True;
                _log("requested", new { request, level, yes = confirmed, weak_evidence = weak, context = ctx });
                var opt = new ExecOptions { OutDir = outDir, WatchSeconds = Options.WatchSeconds, VerifyCommand = Options.VerifyCommand, VerifyArgs = Options.VerifyArgs };
                r.Executor = _executor.Run(request!, ctx, level, confirmed, weak, opt);
            }
            File.WriteAllText(Path.Combine(outDir, "result.json"), JsonSerializer.Serialize(r.Executor, _json));
            return End("done", "");
        }
        catch (Exception e) { return End("failed", e.GetType().Name + ": " + e.Message); }
        finally { diag?.Dispose(); }
    }

    private bool TryDiagnose(string snapshotPath, string diagPath, out JsonDocument? diag, out string why)
    {
        diag = null;
        try { if (File.Exists(diagPath)) File.Delete(diagPath); } catch { }
        string? error = _diagnose(snapshotPath, diagPath);
        if (error != null) { why = error; return false; }
        try { diag = JsonDocument.Parse(File.ReadAllText(diagPath)); why = ""; return true; }
        catch (Exception e) { why = "엔진의 진단을 읽지 못했습니다: " + e.Message; return false; }
    }

    /// <summary>진단에서 1순위 후보 · 첫 단계 · 약한 진단 여부 · 청한 관찰만 뽑는다.</summary>
    public static LoopDiagnosis Summarize(JsonElement d, string file)
    {
        var s = new LoopDiagnosis { File = Path.GetFileName(file) };
        if (d.ValueKind != JsonValueKind.Object) return s;
        s.WeakEvidence = d.TryGetProperty("weak_evidence", out var we) && we.ValueKind == JsonValueKind.True;
        if (d.TryGetProperty("candidates", out var cs) && cs.ValueKind == JsonValueKind.Array && cs.GetArrayLength() > 0)
        {
            var c = cs[0];
            s.Candidate = Str(c, "label"); s.Category = Str(c, "category");
            if (c.TryGetProperty("probability", out var p) && p.ValueKind == JsonValueKind.Number) s.Probability = Math.Round(p.GetDouble(), 4);
        }
        if (d.TryGetProperty("plan", out var plan) && plan.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array && steps.GetArrayLength() > 0)
        {
            var st = steps[0];
            s.Check = Str(st, "check_id");
            if (st.TryGetProperty("action", out var a) && a.ValueKind == JsonValueKind.Object) { s.Automation = Str(a, "automation"); s.Execution = Str(a, "execution"); }
        }
        if (d.TryGetProperty("follow_up", out var fu) && fu.ValueKind == JsonValueKind.Object && fu.TryGetProperty("checked", out var ch) && ch.ValueKind == JsonValueKind.Array)
            foreach (var x in ch.EnumerateArray()) if (x.ValueKind == JsonValueKind.String) s.Checked.Add(x.GetString()!);
        foreach (var (_, automation, _) in Observer.Requested(d)) if (automation.Length > 0) s.Asked.Add(automation);
        return s;
    }

    private static string? Str(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
