using System.Text.Json;
using BlackBox.Core;

namespace BlackBox.Marking;

/// <summary>
/// 덤프 창에서 화면 맨 앞에 있던 프로그램을 엔진 스냅샷용으로 간추린다 (확장 필드 foreground, 2026-12-04).
///
/// 왜: 사용자가 프로그램을 지목하지 않고 표시하면(단축키만 누르면) 엔진은 "무엇을 쓰다가 표시했는지"를 모른다.
/// 그런데 프로세스 목록 소스는 10초마다 맨 앞 창의 PID(fgPid)를 이미 버퍼에 적고 있었다 — 스냅샷으로 넘어가지 않았을 뿐이다.
/// 12/4 실험실 기록을 다시 읽어 보니 값이 뜻이 있었다: 브라우저 사례 10건은 표시 직전 50초 이상 그 브라우저(msedge · firefox)가 앞에 있었고,
/// 멈춤 사례 3건은 멈춘 프로그램이 한 번 잡힌 뒤 dwm 으로 바뀌었다(응답 없는 창은 Windows 가 dwm 의 대역 창으로 바꿔 보여 준다).
///
/// 적는 것은 프로세스 이름과 측정 횟수뿐이다. 창 제목은 읽지 않는다 — 문서 이름·주소가 들어 있을 수 있다(CLAUDE.md 6).
/// 판단하지 않는다: 앞에 있던 프로그램이 문제의 프로그램인지는 엔진의 몫이다. 측정이 10초 간격이라 시간은 ±10초다.
/// </summary>
public static class ForegroundSeen
{
    public const int MaxRows = 8;

    /// <returns>창 안에 맨 앞 창 기록이 하나도 없으면 null (프로세스 목록 소스가 없던 덤프 — 필드를 뺀다).</returns>
    public static object? Summarize(IReadOnlyList<SignalEvent> events, DateTimeOffset markTime)
    {
        var samples = new List<(DateTimeOffset At, string? Name, int Pid)>();
        foreach (var e in events)
        {
            if (e.Source != "processes") continue;
            try
            {
                using var doc = JsonDocument.Parse(e.PayloadJson);
                var root = doc.RootElement;
                if (!root.TryGetProperty("fgPid", out var fp) || fp.ValueKind != JsonValueKind.Number) continue;
                int fg = fp.GetInt32();
                string? name = null;
                if (fg > 0 && root.TryGetProperty("processes", out var ps) && ps.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in ps.EnumerateArray())
                    {
                        if (p.TryGetProperty("pid", out var pp) && pp.ValueKind == JsonValueKind.Number && pp.GetInt32() == fg)
                        {
                            name = p.TryGetProperty("name", out var nm) ? nm.GetString() : null;
                            break;
                        }
                    }
                }
                samples.Add((e.Timestamp, name, fg));
            }
            catch { /* 형식이 다른 이벤트는 건너뛴다 */ }
        }
        if (samples.Count == 0) return null;
        samples.Sort((a, b) => a.At.CompareTo(b.At));

        // 표시 시각까지의 측정만 센다(표시 뒤 30초는 사용자가 다른 창으로 옮겨 갔을 수 있다). 기록 도착이 조금 늦을 수 있어 1초 여유.
        int last = samples.FindLastIndex(s => s.At <= markTime.AddSeconds(1));
        if (last < 0) return null;

        object? atMark = null;
        if (samples[last].Name is { Length: > 0 } front)
        {
            int first = last;
            while (first > 0 && string.Equals(samples[first - 1].Name, front, StringComparison.OrdinalIgnoreCase)) first--;
            atMark = new
            {
                process = front,
                pid = samples[last].Pid,
                read_sec_before_mark = (int)Math.Max(0, Math.Round((markTime - samples[last].At).TotalSeconds)),
                in_front_sec = (int)Math.Max(0, Math.Round((markTime - samples[first].At).TotalSeconds)),
                samples = last - first + 1,
            };
        }

        var seen = samples.Take(last + 1)
            .GroupBy(s => s.Name is { Length: > 0 } n ? n : "(없음)", StringComparer.OrdinalIgnoreCase)
            .Select(g => new { process = g.Key, samples = g.Count(), last_sec_before_mark = (int)Math.Max(0, Math.Round((markTime - g.Max(x => x.At)).TotalSeconds)) })
            .OrderBy(r => r.last_sec_before_mark).ThenByDescending(r => r.samples)
            .Take(MaxRows).ToList();

        return new { samples = last + 1, at_mark = atMark, seen };
    }
}
