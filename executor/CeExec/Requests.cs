using System.Text.Json;

namespace CeExec;

/// <summary>엔진의 진단 결과와 수집기의 스냅샷에서 실행기가 쓸 것만 읽는다.</summary>
public static class Requests
{
    /// <summary>진단 결과의 plan.steps[step].action → ActionRequest.</summary>
    public static bool TryRead(JsonElement diagnosis, int step, out ActionRequest? request, out string why)
    {
        request = null;
        if (!diagnosis.TryGetProperty("plan", out var plan) || !plan.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array
            || step < 0 || step >= steps.GetArrayLength())
        {
            why = "진단 결과에 그 번호의 점검 단계가 없습니다.";
            return false;
        }
        var st = steps[step];
        if (!st.TryGetProperty("action", out var a) || a.ValueKind != JsonValueKind.Object)
        {
            why = "그 단계에는 실행할 조치가 없습니다(안내만).";
            return false;
        }
        request = new ActionRequest(Str(a, "action_id") ?? "", Str(a, "automation") ?? "", Str(a, "execution") ?? "guide", Str(a, "label") ?? "", Str(st, "check_id"));
        why = "";
        return true;
    }

    /// <summary>
    /// 스냅샷의 hang_waits 에서: 대상 프로세스를 기다리던 창(victim)과 그 사슬에 적힌 대상의 PID(partner).
    /// 조치의 대상 이름이 사슬에 없으면 PID 는 비워 둔다 — 실행기는 그때 이름으로 찾는다.
    /// </summary>
    public static ExecContext ContextFor(JsonElement snapshot, ActionRequest request)
    {
        string? target = snapshot.TryGetProperty("symptom", out var sym) ? Str(sym, "target_process") : null;
        var parts = request.Automation.Split(':');
        string partner = parts.Length > 1 ? Executor.StripExe(parts[1]) : "";
        int? victimPid = null, partnerPid = null; string? victimName = null;
        if (partner.Length > 0 && snapshot.TryGetProperty("hang_waits", out var hw) && hw.TryGetProperty("windows", out var rows) && rows.ValueKind == JsonValueKind.Array)
        {
            foreach (var w in rows.EnumerateArray())
            {
                if (!w.TryGetProperty("chain", out var chain) || chain.ValueKind != JsonValueKind.Array) continue;
                foreach (var n in chain.EnumerateArray())
                {
                    if (Str(n, "kind") != "thread" || !string.Equals(Str(n, "process"), partner, StringComparison.OrdinalIgnoreCase)) continue;
                    victimPid = Int(w, "pid"); victimName = Str(w, "process"); partnerPid = Int(n, "pid");
                    break;
                }
                if (victimPid != null) break;
            }
        }
        // 2026-12-06: 증상 종류와, 스냅샷이 "많이 쓴 프로세스"로 적은 것(같은 이름의 프로그램이 여럿일 때 어느 것인지 가리는 데만 쓴다)
        string? symptomType = snapshot.TryGetProperty("symptom", out var sym2) ? Str(sym2, "type") : null;
        var heavy = new List<HeavyProc>();
        if (snapshot.TryGetProperty("resource_recent", out var rr) && rr.ValueKind == JsonValueKind.Object)
            foreach (string list in new[] { "top_cpu", "top_memory", "top_memory_growth", "top_io" })
                if (rr.TryGetProperty(list, out var rowsEl) && rowsEl.ValueKind == JsonValueKind.Array)
                    foreach (var row in rowsEl.EnumerateArray())
                        if (row.ValueKind == JsonValueKind.Object && Int(row, "pid") is { } hp && Str(row, "name") is { Length: > 0 } hn && !heavy.Any(h => h.Pid == hp))
                            heavy.Add(list == "top_cpu" ? new HeavyProc(hp, hn, Dbl(row, "cpu_avg"), Dbl(row, "cpu_last")) : new HeavyProc(hp, hn));   // top_cpu 를 먼저 읽으므로 CPU 값이 남는다
        double? cpuAvg = snapshot.TryGetProperty("resource_recent", out var rr2) && rr2.ValueKind == JsonValueKind.Object ? Dbl(rr2, "cpu_total_pct_avg") : null;
        return new ExecContext(target, victimPid, victimName, partnerPid) { SymptomType = symptomType, Heavy = heavy, CpuAvgPct = cpuAvg };
    }

    private static string? Str(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static int? Int(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : null;
    private static double? Dbl(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? d : null;
}
