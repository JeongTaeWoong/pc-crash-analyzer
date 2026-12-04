using System.Text.Json;
using BlackBox.Core;
using BlackBox.Marking;
using Xunit;

namespace BlackBox.Tests;

/// <summary>덤프 창에서 화면 맨 앞에 있던 프로그램 (엔진 스냅샷 foreground, 2026-12-04). 값의 꼴은 12/4 실험실 기록의 processes 이벤트 그대로다.</summary>
public class ForegroundSeenTests
{
    private static readonly DateTimeOffset Mark = new(2026, 12, 4, 3, 34, 17, TimeSpan.FromHours(9));

    private static SignalEvent Sample(int secBeforeMark, int fgPid, params (int Pid, string Name)[] procs) =>
        new(Mark.AddSeconds(-secBeforeMark), "processes", Json.Serialize(new
        {
            count = procs.Length, fgPid,
            processes = procs.Select(p => new { pid = p.Pid, name = p.Name, wsMB = 10.0, privMB = 5.0, handles = 100, win = true }).ToList(),
        }));

    private static readonly (int, string)[] Pc = { (4000, "powershell"), (5100, "msedge"), (5200, "msedge"), (900, "explorer") };

    private static JsonElement Summarize(params SignalEvent[] events) =>
        JsonDocument.Parse(Json.Serialize(ForegroundSeen.Summarize(events, Mark)!)).RootElement;

    [Fact]
    public void The_program_in_front_at_the_mark_and_for_how_long()
    {
        // 03:32 부터 powershell, 표시 130초 전부터 msedge (실험실 video1 의 확장 프로그램 사례와 같은 모양)
        var root = Summarize(
            Sample(160, 4000, Pc), Sample(150, 4000, Pc), Sample(140, 4000, Pc),
            Sample(130, 5100, Pc), Sample(70, 5100, Pc), Sample(10, 5100, Pc), Sample(2, 5100, Pc));

        var at = root.GetProperty("at_mark");
        Assert.Equal("msedge", at.GetProperty("process").GetString());
        Assert.Equal(5100, at.GetProperty("pid").GetInt32());
        Assert.Equal(2, at.GetProperty("read_sec_before_mark").GetInt32());
        Assert.Equal(130, at.GetProperty("in_front_sec").GetInt32());
        Assert.Equal(4, at.GetProperty("samples").GetInt32());
        Assert.Equal(7, root.GetProperty("samples").GetInt32());

        var seen = root.GetProperty("seen");
        Assert.Equal("msedge", seen[0].GetProperty("process").GetString());       // 표시에 가까운 순
        Assert.Equal(4, seen[0].GetProperty("samples").GetInt32());
        Assert.Equal("powershell", seen[1].GetProperty("process").GetString());
        Assert.Equal(140, seen[1].GetProperty("last_sec_before_mark").GetInt32());
    }

    [Fact]
    public void Another_process_of_the_same_program_in_front_is_still_that_program()
    {
        // 맨 앞 창의 PID 가 같은 이름의 다른 프로세스로 바뀌어도 '앞에 있던 시간'은 이어진다
        var root = Summarize(Sample(40, 5100, Pc), Sample(30, 5200, Pc), Sample(5, 5100, Pc));
        Assert.Equal(40, root.GetProperty("at_mark").GetProperty("in_front_sec").GetInt32());
    }

    [Fact]
    public void Samples_after_the_mark_do_not_count()
    {
        // 표시 뒤 30초 구간의 측정: 사용자가 이미 다른 창으로 옮겨 갔을 수 있다
        var root = Summarize(Sample(25, 5100, Pc), Sample(5, 5100, Pc), Sample(-10, 4000, Pc), Sample(-20, 4000, Pc));
        Assert.Equal("msedge", root.GetProperty("at_mark").GetProperty("process").GetString());
        Assert.Equal(2, root.GetProperty("samples").GetInt32());
        Assert.Equal(1, root.GetProperty("seen").GetArrayLength());
    }

    [Fact]
    public void An_unknown_front_window_is_written_as_unknown_not_guessed()
    {
        // 맨 앞 창이 없거나(-1) 그 PID 가 목록에 없으면: at_mark 는 비우고 본 횟수만 남긴다
        var root = Summarize(Sample(20, 5100, Pc), Sample(10, -1, Pc), Sample(1, 7777, Pc));
        Assert.Equal(JsonValueKind.Null, root.GetProperty("at_mark").ValueKind);
        Assert.Contains(root.GetProperty("seen").EnumerateArray(), r => r.GetProperty("process").GetString() == "(없음)" && r.GetProperty("samples").GetInt32() == 2);
    }

    [Fact]
    public void Without_process_list_records_there_is_no_field()
    {
        Assert.Null(ForegroundSeen.Summarize(Array.Empty<SignalEvent>(), Mark));
        Assert.Null(ForegroundSeen.Summarize(new[] { new SignalEvent(Mark.AddSeconds(-5), "sensors", "{}") }, Mark));
        // 표시 뒤의 측정뿐이면 표시 순간에 무엇이 앞에 있었는지 모른다
        Assert.Null(ForegroundSeen.Summarize(new[] { Sample(-5, 5100, Pc) }, Mark));

        var snapshot = EngineSnapshotBuilder.Build(Mark, "manual", null, new List<SignalEvent>(), new EngineFacts(), null, null, null, new ManualMark("slow", null));
        Assert.False(JsonDocument.Parse(Json.Serialize(snapshot)).RootElement.TryGetProperty("foreground", out _));
    }

    [Fact]
    public void The_engine_snapshot_carries_the_program_in_front_and_no_window_title()
    {
        var events = new List<SignalEvent> { Sample(30, 5100, Pc), Sample(20, 5100, Pc), Sample(3, 5100, Pc) };
        var snapshot = EngineSnapshotBuilder.Build(Mark, "manual", null, events, new EngineFacts(), null, null, null, new ManualMark("slow", null));
        string json = Json.Serialize(snapshot);
        var front = JsonDocument.Parse(json).RootElement.GetProperty("foreground");
        Assert.Equal("msedge", front.GetProperty("at_mark").GetProperty("process").GetString());
        Assert.DoesNotContain("title", front.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }
}
