using System.Text.Json;

namespace BlackBox.Core;

/// <summary>
/// 덤프 창에 든 hung-windows 이벤트(응답 없는 창과 그 대기 사슬)를 엔진 입력용으로 간추린다 (engine-snapshot 의 hang_waits, 2026-12-04).
///
/// 창(스레드)마다 한 줄: 언제부터 응답이 없었나, 창 끝에서 어떤 상태였나(아직 멈춤 / 풀림 / 프로세스가 사라짐),
/// 마지막으로 읽은 대기 사슬. 사슬은 읽은 그대로 옮긴다 — 어느 칸이 원인인지는 적지 않는다(추론은 엔진의 몫).
/// 시각은 처음 "발견한" 때다: Windows 가 창을 응답 없음으로 치기까지 약 5초, 훑는 간격 2초가 그 앞에 있다.
/// 순수 함수: 버퍼 이벤트만 입력으로 받는다. 값이 없는 항목은 필드를 생략한다.
/// </summary>
public static class HangWaits
{
    public const int MaxWindows = 8;

    private sealed class Win
    {
        public int Pid, Tid; public string Name = "";
        public DateTimeOffset FirstSeen, LastSeen;
        public int HungSec; public int Observations;
        public string State = "hung"; public int Episodes = 1;
        public string? ChainJson; public bool Cycle; public string? ChainStatus;
        /// <summary>창 스레드의 (상태, 대기 이유)별 읽은 횟수 — 처음 본 순서대로.</summary>
        public List<(string State, string? Wait, int Count)> Thread = new();
        public readonly HashSet<string> Chains = new(StringComparer.Ordinal);
    }

    /// <returns>창 안에 hung-windows 이벤트가 하나도 없으면 null (멈춘 창이 없었거나 소스가 없던 덤프 — 필드를 뺀다).</returns>
    public static object? Summarize(IReadOnlyList<SignalEvent> events, DateTimeOffset markTime)
    {
        var wins = new Dictionary<(int, int), Win>();
        var errors = new List<string>();

        foreach (var e in events.OrderBy(x => x.Timestamp))
        {
            if (e.Source != "hung-windows") continue;
            try
            {
                using var doc = JsonDocument.Parse(e.PayloadJson);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                if (!root.TryGetProperty("ev", out var evp))
                {
                    if (root.TryGetProperty("status", out var st) && st.GetString() == "unavailable"
                        && root.TryGetProperty("reason", out var rs) && rs.GetString() is { } reason && !errors.Contains(reason) && errors.Count < 3)
                        errors.Add(reason);
                    continue;
                }
                string? ev = evp.GetString();
                if (Int(root, "pid") is not { } pid || Int(root, "tid") is not { } tid) continue;
                int hungSec = Int(root, "hungSec") ?? 0;

                if (!wins.TryGetValue((pid, tid), out var w))
                {
                    // 풀림·사라짐만 창에 들어온 경우(멈춤의 시작이 창보다 앞): 그 사실만으로도 한 줄을 만든다
                    wins[(pid, tid)] = w = new Win
                    {
                        Pid = pid, Tid = tid, Name = root.TryGetProperty("name", out var nm) ? nm.GetString() ?? "?" : "?",
                        FirstSeen = e.Timestamp - TimeSpan.FromSeconds(hungSec),
                    };
                }
                if (ev == "hung" && w.State != "hung")
                {
                    // 풀렸던 창이 다시 멈췄다 — 새 구간으로 센다(시작 시각·길이는 마지막 구간의 것)
                    w.Episodes++;
                    w.FirstSeen = e.Timestamp - TimeSpan.FromSeconds(hungSec);
                    w.HungSec = 0;
                }
                w.LastSeen = e.Timestamp;
                if (hungSec > w.HungSec) w.HungSec = hungSec;

                if (ev == "hung")
                {
                    w.Observations++;
                    w.State = "hung";
                    if (root.TryGetProperty("chain", out var ch) && ch.ValueKind == JsonValueKind.Array)
                    {
                        w.ChainJson = ch.GetRawText();
                        w.Cycle = root.TryGetProperty("cycle", out var cy) && cy.ValueKind == JsonValueKind.True;
                        w.ChainStatus = null;
                        w.Chains.Add(w.ChainJson);
                    }
                    else if (w.ChainJson == null && root.TryGetProperty("chainStatus", out var cs))
                    {
                        w.ChainStatus = cs.GetString();
                    }
                    if (root.TryGetProperty("threadState", out var ts) && ts.ValueKind == JsonValueKind.String && ts.GetString() is { Length: > 0 } tstate)
                    {
                        string? twait = root.TryGetProperty("waitReason", out var wr) && wr.ValueKind == JsonValueKind.String ? wr.GetString() : null;
                        int at = w.Thread.FindIndex(x => x.State == tstate && x.Wait == twait);
                        if (at >= 0) w.Thread[at] = (tstate, twait, w.Thread[at].Count + 1);
                        else w.Thread.Add((tstate, twait, 1));
                    }
                }
                else if (ev is "recovered" or "gone")
                {
                    w.State = ev;
                }
            }
            catch { /* 한 이벤트가 깨져도 나머지는 요약한다 */ }
        }

        if (wins.Count == 0 && errors.Count == 0) return null;

        var rows = new List<Dictionary<string, object?>>();
        // 마킹에 가까운 멈춤부터: 마킹 시각에 멈춰 있던 창이 맨 위에 온다
        foreach (var w in wins.Values
                     .OrderBy(w => Distance(w, markTime))
                     .ThenByDescending(w => w.HungSec)
                     .Take(MaxWindows))
        {
            var row = new Dictionary<string, object?>
            {
                ["process"] = w.Name,
                ["pid"] = w.Pid,
                ["tid"] = w.Tid,
                ["first_seen_sec_before_mark"] = (int)Math.Round((markTime - w.FirstSeen).TotalSeconds),
                ["last_seen_sec_before_mark"] = (int)Math.Round((markTime - w.LastSeen).TotalSeconds),
                ["hung_sec"] = w.HungSec,
                ["observations"] = w.Observations,
                ["state"] = w.State,
            };
            if (w.Episodes > 1) row["episodes"] = w.Episodes;
            if (w.ChainJson != null)
            {
                row["chain"] = JsonSerializer.Deserialize<JsonElement>(w.ChainJson);
                row["cycle"] = w.Cycle;
                if (w.Chains.Count > 1) row["chains_seen"] = w.Chains.Count;
            }
            else if (w.ChainStatus != null)
            {
                row["chain_status"] = w.ChainStatus;
            }
            if (w.Thread.Count > 0)
            {
                row["thread_seen"] = w.Thread.Select(x =>
                {
                    var d = new Dictionary<string, object?> { ["state"] = x.State };
                    if (x.Wait != null) d["wait_reason"] = x.Wait;
                    d["count"] = x.Count;
                    return d;
                }).ToList();
            }
            rows.Add(row);
        }

        var result = new Dictionary<string, object?> { ["windows"] = rows };
        if (wins.Count > MaxWindows) result["windows_total"] = wins.Count;
        if (errors.Count > 0) result["unavailable"] = errors;
        return result;
    }

    /// <summary>마킹 시각이 멈춘 구간 [처음 발견, 마지막 관측] 안이면 0, 아니면 가까운 끝까지의 초.</summary>
    private static double Distance(Win w, DateTimeOffset mark)
    {
        if (mark < w.FirstSeen) return (w.FirstSeen - mark).TotalSeconds;
        if (mark > w.LastSeen) return (mark - w.LastSeen).TotalSeconds;
        return 0;
    }

    private static int? Int(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : null;
}
