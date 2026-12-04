using System.Text.Json;
using BlackBox.Core;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// 응답 없는 창의 기록(hung-windows)을 엔진 스냅샷의 hang_waits 로 간추리는 규칙.
/// 사슬의 꼴은 12/4 스파이크(collector/experiments/WaitChainSpike)에서 본 것 — PID·이름은 지어낸 값.
/// </summary>
public class HangWaitsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 3, 0, 0, TimeSpan.FromHours(9));

    private static object Thread(string status, int pid, string process, int? tid = null)
    {
        var d = new Dictionary<string, object?> { ["kind"] = "thread", ["status"] = status, ["pid"] = pid, ["process"] = process };
        if (tid is { } t) d["tid"] = t;
        return d;
    }

    private static object Lock(string kind, string status, string? name = null)
    {
        var d = new Dictionary<string, object?> { ["kind"] = kind, ["status"] = status };
        if (name != null) d["object"] = name;
        return d;
    }

    private static SignalEvent Hung(double sec, int pid, string name, int tid, int hungSec, object[]? chain = null, bool cycle = false, string? chainStatus = null)
    {
        var p = new Dictionary<string, object?> { ["ev"] = "hung", ["pid"] = pid, ["name"] = name, ["tid"] = tid, ["hungSec"] = hungSec };
        if (chain != null) { p["chain"] = chain; p["cycle"] = cycle; }
        if (chainStatus != null) p["chainStatus"] = chainStatus;
        return new SignalEvent(T0.AddSeconds(sec), "hung-windows", Json.Serialize(p));
    }

    private static SignalEvent HungThread(double sec, int pid, string name, int tid, int hungSec, string state, string? wait)
    {
        var p = new Dictionary<string, object?>
        {
            ["ev"] = "hung", ["pid"] = pid, ["name"] = name, ["tid"] = tid, ["hungSec"] = hungSec,
            ["chain"] = new[] { Thread(state == "Wait" ? "blocked" : "running", pid, name, tid) }, ["cycle"] = false, ["threadState"] = state,
        };
        if (wait != null) p["waitReason"] = wait;
        return new SignalEvent(T0.AddSeconds(sec), "hung-windows", Json.Serialize(p));
    }

    [Fact]
    public void The_thread_state_is_counted_per_state_and_wait_reason()
    {
        // 창 스레드가 스스로 잠든 멈춤(12/4 이 PC 의 시험 프로그램: Wait / ExecutionDelay) — 읽을 때마다의 상태를 센다
        var r = Run(new[]
        {
            HungThread(0, 4242, "Viewer", 7, 0, "Wait", "ExecutionDelay"),
            HungThread(10, 4242, "Viewer", 7, 10, "Wait", "ExecutionDelay"),
            HungThread(20, 4242, "Viewer", 7, 20, "Running", null),
            HungThread(30, 4242, "Viewer", 7, 30, "Wait", "ExecutionDelay"),
        }, 32);
        var seen = r.GetProperty("windows")[0].GetProperty("thread_seen");
        Assert.Equal(2, seen.GetArrayLength());
        Assert.Equal("Wait", seen[0].GetProperty("state").GetString());
        Assert.Equal("ExecutionDelay", seen[0].GetProperty("wait_reason").GetString());
        Assert.Equal(3, seen[0].GetProperty("count").GetInt32());
        Assert.Equal("Running", seen[1].GetProperty("state").GetString());
        Assert.False(seen[1].TryGetProperty("wait_reason", out _));
        Assert.Equal(1, seen[1].GetProperty("count").GetInt32());
    }

    [Fact]
    public void Records_without_the_thread_state_have_no_thread_seen()
    {
        var r = Run(new[] { Hung(0, 4242, "Viewer", 7, 0, new[] { Thread("blocked", 4242, "Viewer", 7) }) }, 5);
        Assert.False(r.GetProperty("windows")[0].TryGetProperty("thread_seen", out _));
    }

    private static SignalEvent End(double sec, string ev, int pid, string name, int tid, int hungSec) =>
        new(T0.AddSeconds(sec), "hung-windows", Json.Serialize(new { ev, pid, name, tid, hungSec }));

    private static JsonElement Run(IReadOnlyList<SignalEvent> events, double markSec) =>
        JsonDocument.Parse(Json.Serialize(HangWaits.Summarize(events, T0.AddSeconds(markSec)))).RootElement;

    [Fact]
    public void No_hung_window_means_no_field()
    {
        var events = new[] { new SignalEvent(T0, "resources", "{\"cpu\":{\"totalPct\":3}}") };
        Assert.Null(HangWaits.Summarize(events, T0.AddSeconds(30)));
    }

    [Fact]
    public void A_wait_on_another_process_is_carried_as_read()
    {
        // 창의 스레드 → 프로세스 종료 대기 → 다른 프로세스(스레드 번호 없이 PID 만)
        var chain = new[] { Thread("blocked", 4242, "Editor", 100), Lock("process-wait", "owned"), Thread("pid-only", 5151, "helper") };
        var events = new[]
        {
            Hung(10, 4242, "Editor", 100, 0, chain),
            Hung(20, 4242, "Editor", 100, 10, chain),
            Hung(30, 4242, "Editor", 100, 20, chain),
        };
        var w = Run(events, 32).GetProperty("windows")[0];
        Assert.Equal("Editor", w.GetProperty("process").GetString());
        Assert.Equal(22, w.GetProperty("first_seen_sec_before_mark").GetInt32());
        Assert.Equal(2, w.GetProperty("last_seen_sec_before_mark").GetInt32());
        Assert.Equal(20, w.GetProperty("hung_sec").GetInt32());
        Assert.Equal(3, w.GetProperty("observations").GetInt32());
        Assert.Equal("hung", w.GetProperty("state").GetString());
        Assert.False(w.GetProperty("cycle").GetBoolean());
        var c = w.GetProperty("chain");
        Assert.Equal(3, c.GetArrayLength());
        Assert.Equal("process-wait", c[1].GetProperty("kind").GetString());
        Assert.Equal("helper", c[2].GetProperty("process").GetString());
        Assert.Equal(5151, c[2].GetProperty("pid").GetInt32());
        Assert.False(c[2].TryGetProperty("tid", out _));
        Assert.False(w.TryGetProperty("chains_seen", out _));   // 사슬이 한 가지였다
    }

    [Fact]
    public void The_last_chain_is_kept_and_a_change_is_counted()
    {
        var one = new[] { Thread("blocked", 4242, "Editor", 100) };
        var two = new[] { Thread("blocked", 4242, "Editor", 100), Lock("mutex", "owned", "\\Sessions\\1\\BaseNamedObjects\\EditorLock"), Thread("blocked", 4242, "Editor", 104) };
        var w = Run(new[] { Hung(10, 4242, "Editor", 100, 0, one), Hung(12, 4242, "Editor", 100, 2, two) }, 15).GetProperty("windows")[0];
        Assert.Equal(3, w.GetProperty("chain").GetArrayLength());
        Assert.Equal("\\Sessions\\1\\BaseNamedObjects\\EditorLock", w.GetProperty("chain")[1].GetProperty("object").GetString());
        Assert.Equal(2, w.GetProperty("chains_seen").GetInt32());
    }

    [Fact]
    public void Recovered_and_gone_are_told_apart()
    {
        var chain = new[] { Thread("running", 4242, "Editor", 100) };
        var events = new[]
        {
            Hung(10, 4242, "Editor", 100, 0, chain), End(26, "recovered", 4242, "Editor", 100, 16),
            Hung(12, 7000, "Viewer", 300, 0, chain), End(40, "gone", 7000, "Viewer", 300, 28),
        };
        var rows = Run(events, 60).GetProperty("windows").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        // 마킹(60초)에 가까운 쪽이 먼저: Viewer 는 40초에, Editor 는 26초에 끝났다
        Assert.Equal("Viewer", rows[0].GetProperty("process").GetString());
        Assert.Equal("gone", rows[0].GetProperty("state").GetString());
        Assert.Equal(28, rows[0].GetProperty("hung_sec").GetInt32());
        Assert.Equal("recovered", rows[1].GetProperty("state").GetString());
        Assert.Equal(16, rows[1].GetProperty("hung_sec").GetInt32());
    }

    [Fact]
    public void A_window_still_hung_at_the_mark_comes_first()
    {
        var chain = new[] { Thread("blocked", 1, "A", 1) };
        var events = new[]
        {
            Hung(5, 9000, "Old", 900, 0, chain), End(9, "recovered", 9000, "Old", 900, 4),
            Hung(50, 4242, "Editor", 100, 0, chain), Hung(60, 4242, "Editor", 100, 10, chain), Hung(70, 4242, "Editor", 100, 20, chain),
        };
        var rows = Run(events, 62).GetProperty("windows");
        Assert.Equal("Editor", rows[0].GetProperty("process").GetString());
        Assert.Equal(-8, rows[0].GetProperty("last_seen_sec_before_mark").GetInt32());   // 마킹 뒤에도 멈춰 있었다
    }

    [Fact]
    public void A_chain_that_could_not_be_read_is_recorded_as_such()
    {
        var w = Run(new[] { Hung(10, 4242, "Setup", 100, 0, chainStatus: "unavailable: 오류 5") }, 12).GetProperty("windows")[0];
        Assert.False(w.TryGetProperty("chain", out _));
        Assert.Equal("unavailable: 오류 5", w.GetProperty("chain_status").GetString());
    }

    [Fact]
    public void An_end_whose_start_is_outside_the_window_still_makes_a_row()
    {
        // 멈춤이 창보다 앞에서 시작됐다 — 풀린 기록만 창에 있다
        var w = Run(new[] { End(100, "recovered", 4242, "Editor", 100, 400) }, 110).GetProperty("windows")[0];
        Assert.Equal(410, w.GetProperty("first_seen_sec_before_mark").GetInt32());
        Assert.Equal(400, w.GetProperty("hung_sec").GetInt32());
        Assert.Equal(0, w.GetProperty("observations").GetInt32());
        Assert.Equal("recovered", w.GetProperty("state").GetString());
    }

    [Fact]
    public void A_second_hang_of_the_same_window_is_a_new_episode()
    {
        var chain = new[] { Thread("blocked", 4242, "Editor", 100) };
        var events = new[]
        {
            Hung(10, 4242, "Editor", 100, 0, chain), End(40, "recovered", 4242, "Editor", 100, 30),
            Hung(80, 4242, "Editor", 100, 0, chain), Hung(90, 4242, "Editor", 100, 10, chain),
        };
        var w = Run(events, 92).GetProperty("windows")[0];
        Assert.Equal(2, w.GetProperty("episodes").GetInt32());
        Assert.Equal(12, w.GetProperty("first_seen_sec_before_mark").GetInt32());
        Assert.Equal(10, w.GetProperty("hung_sec").GetInt32());
        Assert.Equal("hung", w.GetProperty("state").GetString());
    }

    [Fact]
    public void Source_failures_are_listed_and_broken_events_do_not_stop_the_summary()
    {
        var events = new[]
        {
            new SignalEvent(T0.AddSeconds(1), "hung-windows", "{\"status\":\"unavailable\",\"reason\":\"Win32Exception: 액세스가 거부되었습니다\"}"),
            new SignalEvent(T0.AddSeconds(2), "hung-windows", "not json"),
            Hung(10, 4242, "Editor", 100, 0, new[] { Thread("blocked", 4242, "Editor", 100) }),
        };
        var r = Run(events, 12);
        Assert.Equal(1, r.GetProperty("windows").GetArrayLength());
        Assert.Equal("Win32Exception: 액세스가 거부되었습니다", r.GetProperty("unavailable")[0].GetString());
    }

    [Fact]
    public void Wait_chain_words_are_a_fixed_vocabulary()
    {
        Assert.Equal("process-wait", WaitChainReader.KindName(7));
        Assert.Equal("send-message", WaitChainReader.KindName(2));
        Assert.Equal("thread", WaitChainReader.KindName(8));
        Assert.Equal("type-99", WaitChainReader.KindName(99));
        Assert.Equal("blocked", WaitChainReader.StatusName(3));
        Assert.Equal("pid-only", WaitChainReader.StatusName(4));
        Assert.Equal("status-42", WaitChainReader.StatusName(42));
    }
}
