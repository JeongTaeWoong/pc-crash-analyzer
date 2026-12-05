using System.Text.Json;
using BlackBox.Core;
using BlackBox.Marking;
using Xunit;

namespace BlackBox.Tests;

public class ProcessExitsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 15, 6, 47, 0, TimeSpan.FromHours(9));
    private static readonly DateTimeOffset Mark = T0.AddSeconds(60);

    private static SignalEvent Start(double sec, int pid, string name) =>
        new(T0.AddSeconds(sec), "etw-kernel", Json.Serialize(new { ev = "processStart", pid, ppid = 4, name, cmd = name }));

    private static SignalEvent Stop(double sec, int pid, string name, int exit) =>
        new(T0.AddSeconds(sec), "etw-kernel", Json.Serialize(new { ev = "processStop", pid, name, exit }));

    private static JsonElement Run(IReadOnlyList<SignalEvent> events, string? target = null) =>
        JsonDocument.Parse(Json.Serialize(ProcessExits.Summarize(events, Mark, target))).RootElement;

    private static SignalEvent Load(double sec, int pid, string proc, string path) =>
        new(T0.AddSeconds(sec), "etw-kernel", Json.Serialize(new { ev = "imageLoad", pid, proc, path }));

    private static JsonElement Run2(IReadOnlyList<SignalEvent> events, Func<string, ProcessExits.ExeVersion?> versionOf, string? target = null) =>
        JsonDocument.Parse(Json.Serialize(ProcessExits.Summarize(events, Mark, target, versionOf))).RootElement;

    // ---- 12/6: 실행 파일의 제품 이름 · 판 (알려진 버그의 고친 판을 찾으려면 설치된 판이 있어야 한다) ----

    [Fact]
    public void The_version_of_a_program_that_ended_without_a_crash_event_is_read_from_its_file()
    {
        // 실험실 dev1-real-node-rmsync: 포터블 Node.js 23.3.0 이 Windows 크래시 기록 없이 0xC0000005 로 끝났다 — 기록에는 경로뿐이었다
        var seen = new List<string>();
        var root = Run2(new[]
        {
            Start(40, 5044, "node.exe"), Load(40.1, 5044, "node", @"C:\Tools\Node23\node.exe"), Load(40.2, 5044, "node", @"C:\WINDOWS\SYSTEM32\ntdll.dll"),
            Stop(41, 5044, "node.exe", -1073741819),
        }, path => { seen.Add(path); return new ProcessExits.ExeVersion("Node.js", "23.3.0"); }, "node.exe");
        var row = root.GetProperty("rows")[0];
        Assert.Equal("Node.js", row.GetProperty("product").GetString());
        Assert.Equal("23.3.0", row.GetProperty("version").GetString());
        Assert.Equal(new[] { @"C:\Tools\Node23\node.exe" }, seen);         // 판을 읽은 것은 그 프로세스 자신의 실행 파일 하나
        Assert.False(row.TryGetProperty("path", out _));                     // 경로는 적지 않는다
    }

    [Fact]
    public void Without_an_image_load_record_or_version_information_nothing_is_added()
    {
        var calls = 0;
        var noLoad = Run2(new[] { Start(40, 7, "blender.exe"), Stop(45, 7, "blender.exe", 11) }, _ => { calls++; return null; });
        Assert.False(noLoad.GetProperty("rows")[0].TryGetProperty("version", out _));
        Assert.Equal(0, calls);
        var noInfo = Run2(new[] { Start(40, 7, "blender.exe"), Load(40.1, 7, "blender", @"C:\Tools\Blender51\blender.exe"), Stop(45, 7, "blender.exe", 11) }, _ => null);
        Assert.False(noInfo.GetProperty("rows")[0].TryGetProperty("product", out _));
    }

    [Fact]
    public void A_first_exe_load_that_is_not_the_process_itself_is_not_used()
    {
        var root = Run2(new[] { Start(40, 9, "python.exe"), Load(40.1, 9, "python", @"C:\Tools\other.exe"), Stop(42, 9, "python.exe", -1073740791) },
                        _ => new ProcessExits.ExeVersion("Other", "1.0"));
        Assert.False(root.GetProperty("rows")[0].TryGetProperty("version", out _));
    }

    [Fact]
    public void The_real_reader_reads_a_real_file_and_gives_null_for_a_missing_one()
    {
        // 5초 스파이크(12/6)와 같은 읽기 — 이 PC 의 Windows 파일로
        var v = ProcessExits.ReadVersion(Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        Assert.NotNull(v);
        Assert.False(string.IsNullOrEmpty(v!.Version));
        Assert.Null(ProcessExits.ReadVersion(@"C:\no\such\file.exe"));
    }

    [Fact]
    public void A_program_that_ended_with_an_error_code_and_no_crash_event_is_listed()
    {
        // 11/15 실험실 office1: blender.exe 가 켜진 지 5초 만에 종료 코드 11 로 끝났다. Windows 크래시 이벤트는 없었다.
        var root = Run(new[] { Start(38, 5924, "blender.exe"), Stop(43, 5924, "blender.exe", 11), Stop(50, 700, "conhost.exe", 0) }, "blender.exe");

        Assert.Equal(2, root.GetProperty("window_stops").GetInt32());
        Assert.Equal(1, root.GetProperty("nonzero_stops").GetInt32());
        var rows = root.GetProperty("rows");
        Assert.Equal(1, rows.GetArrayLength());
        Assert.Equal("blender.exe", rows[0].GetProperty("name").GetString());
        Assert.Equal(11u, rows[0].GetProperty("exit_code").GetUInt32());
        Assert.Equal("0x0000000B", rows[0].GetProperty("exit_hex").GetString());
        Assert.Equal(5.0, rows[0].GetProperty("lived_sec").GetDouble());
        Assert.Equal(17.0, rows[0].GetProperty("sec_before_mark").GetDouble());
        Assert.True(rows[0].GetProperty("is_target").GetBoolean());
    }

    [Fact]
    public void Exits_are_grouped_by_name_and_code_and_ordinary_zero_exits_are_only_counted()
    {
        var root = Run(new[]
        {
            Stop(1, 10, "backgroundTaskHost.exe", 1), Stop(12, 11, "backgroundTaskHost.exe", 1), Stop(30, 12, "backgroundTaskHost.exe", 1),
            Stop(20, 13, "cmd.exe", 0), Stop(21, 14, "cmd.exe", 2),
        });

        Assert.Equal(5, root.GetProperty("window_stops").GetInt32());
        Assert.Equal(4, root.GetProperty("nonzero_stops").GetInt32());
        var rows = root.GetProperty("rows");
        Assert.Equal(2, rows.GetArrayLength());
        Assert.Equal("backgroundTaskHost.exe", rows[0].GetProperty("name").GetString());   // 마킹에 가장 가까운 것이 먼저
        Assert.Equal(3, rows[0].GetProperty("count").GetInt32());
        Assert.Equal("cmd.exe", rows[1].GetProperty("name").GetString());
        Assert.Equal(2u, rows[1].GetProperty("exit_code").GetUInt32());
        Assert.False(rows[0].TryGetProperty("is_target", out _));
        Assert.False(rows[0].TryGetProperty("lived_sec", out _));                          // 시작이 창 안에 없으면 필드를 뺀다
    }

    [Fact]
    public void A_Windows_exception_code_is_written_as_unsigned_hex()
    {
        // ExitStatus 는 부호 있는 32비트로 기록된다: 0xC0000005(접근 위반) = -1073741819
        var rows = Run(new[] { Stop(10, 20, "FaultLab.exe", -1073741819) }).GetProperty("rows");

        Assert.Equal("0xC0000005", rows[0].GetProperty("exit_hex").GetString());
        Assert.Equal(3221225477u, rows[0].GetProperty("exit_code").GetUInt32());
    }

    [Fact]
    public void The_marked_program_is_listed_even_when_it_ended_with_zero()
    {
        // 사용자가 "blender 가 꺼졌다"고 마킹했는데 0 으로 끝났다는 것도 사실이다. 대상 이름은 .exe 가 있든 없든 맞춘다.
        var rows = Run(new[] { Stop(10, 30, "Blender.exe", 0), Stop(11, 31, "cmd.exe", 0) }, "blender").GetProperty("rows");

        Assert.Equal(1, rows.GetArrayLength());
        Assert.Equal("Blender.exe", rows[0].GetProperty("name").GetString());
        Assert.Equal(0u, rows[0].GetProperty("exit_code").GetUInt32());
        Assert.True(rows[0].GetProperty("is_target").GetBoolean());
    }

    [Fact]
    public void A_reused_pid_takes_the_start_of_its_own_process()
    {
        var rows = Run(new[] { Start(0, 100, "a.exe"), Stop(5, 100, "a.exe", 0), Start(20, 100, "b.exe"), Stop(23, 100, "b.exe", 3) }).GetProperty("rows");

        Assert.Equal("b.exe", rows[0].GetProperty("name").GetString());
        Assert.Equal(3.0, rows[0].GetProperty("lived_sec").GetDouble());
    }

    [Fact]
    public void More_groups_than_the_limit_are_cut_and_the_cut_is_recorded()
    {
        var events = Enumerable.Range(0, ProcessExits.MaxRows + 5).Select(i => Stop(i, 1000 + i, $"tool{i}.exe", 1)).ToList();

        var root = Run(events);

        Assert.Equal(ProcessExits.MaxRows, root.GetProperty("rows").GetArrayLength());
        Assert.Equal(5, root.GetProperty("rows_omitted").GetInt32());
    }

    [Fact]
    public void Without_any_process_stop_record_there_is_no_summary()
    {
        Assert.Null(ProcessExits.Summarize(new[] { Start(1, 5, "a.exe"), new SignalEvent(T0, "sensors", "{}") }, Mark));
        Assert.Null(ProcessExits.Summarize(Array.Empty<SignalEvent>(), Mark));
    }

    [Fact]
    public void The_engine_snapshot_carries_the_exits_of_the_dump_window()
    {
        var events = new List<SignalEvent> { Start(38, 5924, "blender.exe"), Stop(43, 5924, "blender.exe", 11) };
        var snapshot = EngineSnapshotBuilder.Build(Mark, "manual", null, events, new EngineFacts(), null, null, null,
            new ManualMark("app_crash", "blender.exe"));
        var root = JsonDocument.Parse(Json.Serialize(snapshot)).RootElement;

        var rows = root.GetProperty("process_exits").GetProperty("rows");
        Assert.Equal("blender.exe", rows[0].GetProperty("name").GetString());
        Assert.True(rows[0].GetProperty("is_target").GetBoolean());

        // 종료 기록이 없는 덤프에는 필드가 없다
        var empty = EngineSnapshotBuilder.Build(Mark, "manual", null, new List<SignalEvent>(), new EngineFacts(), null, null);
        Assert.False(JsonDocument.Parse(Json.Serialize(empty)).RootElement.TryGetProperty("process_exits", out _));
    }
}
