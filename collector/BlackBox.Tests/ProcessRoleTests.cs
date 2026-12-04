using System.Text.Json;
using BlackBox.Core;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// 명령줄에서 프로세스의 종류 표시만 꺼내는 규칙(ProcessRole)과, 그것을 자원 요약의 프로세스 행에 붙이는 규칙(RecentResources).
/// 명령줄 보기는 12/4 실험실 덤프(office1-web-edge-ext-cpu)와 이 PC 에서 본 꼴을 줄인 것이다 — 값은 지어낸 것.
/// </summary>
public class ProcessRoleTests
{
    private const string Edge = "\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe\"";

    [Theory]
    [InlineData("msedge.exe", " --type=renderer --extension-process --renderer-sub-type=extension --js-flags=--ms-user-locale=ko_KR --lang=ko", "renderer+extension")]
    [InlineData("msedge.exe", " --type=renderer --js-flags=--ms-user-locale=ko_KR --lang=ko --device-scale-factor=1", "renderer")]
    [InlineData("msedge.exe", " --type=gpu-process --gpu-preferences=WAAAAAAAAABgAAAC --gpu-recent-crash-count=0", "gpu-process")]
    [InlineData("chrome.exe", " --type=utility --utility-sub-type=network.mojom.NetworkService --lang=ko --service-sandbox-type=none", "utility/network.mojom.NetworkService")]
    [InlineData("Code.exe", " --type=utility --utility-sub-type=node.mojom.NodeService --lang=en-US", "utility/node.mojom.NodeService")]
    [InlineData("msedge.exe", " --type=crashpad-handler \"--user-data-dir=C:\\Users\\someone\\AppData\\Local\\Microsoft\\Edge\\User Data\" /prefetch:4", "crashpad-handler")]
    public void Chromium_child_processes_say_what_they_are(string image, string args, string expected)
    {
        Assert.Equal(expected, ProcessRole.FromCommandLine(image, Edge + args));
    }

    [Fact]
    public void Main_process_has_no_role()
    {
        // 본체 프로세스는 --type 이 없다. 주소·확장 경로 같은 인자는 종류가 아니다 — 아무것도 꺼내지 않는다.
        Assert.Null(ProcessRole.FromCommandLine("msedge.exe", Edge + " --no-first-run --new-window --load-extension=C:\\Work\\tools\\pagehelper file:///C:/Work/web/tab.html?n=1"));
        Assert.Null(ProcessRole.FromCommandLine("notepad.exe", "\"C:\\Windows\\notepad.exe\" C:\\Users\\someone\\Documents\\diary.txt"));
        Assert.Null(ProcessRole.FromCommandLine("x.exe", ""));
        Assert.Null(ProcessRole.FromCommandLine(null, null));
    }

    [Fact]
    public void Nothing_but_the_kind_words_is_kept()
    {
        // 종류 표시 옆에 있는 값(프로필 경로·주소·토큰)은 결과에 들어가지 않는다
        var role = ProcessRole.FromCommandLine("chrome.exe",
            "\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\" --type=renderer --user-data-dir=C:\\Users\\someone\\secret --app=https://bank.example/login?token=abc123 --extension-process");
        Assert.Equal("renderer+extension", role);
        Assert.DoesNotContain("someone", role);
        Assert.DoesNotContain("bank", role);
    }

    [Fact]
    public void A_type_value_with_other_characters_is_not_taken()
    {
        // 정해진 글자(영문·숫자·'-')로만 된 값만 받는다: 경로나 따옴표가 붙은 값은 종류 표시가 아니다
        Assert.Null(ProcessRole.FromCommandLine("tool.exe", "tool.exe --type=C:\\Users\\someone\\file.txt"));
        Assert.Null(ProcessRole.FromCommandLine("tool.exe", "tool.exe --my--type=renderer"));
    }

    [Theory]
    [InlineData("C:\\Windows\\System32\\svchost.exe -k netsvcs -p -s Schedule", "service/Schedule")]
    [InlineData("C:\\Windows\\system32\\svchost.exe -k LocalServiceNetworkRestricted -p -s WinHttpAutoProxySvc", "service/WinHttpAutoProxySvc")]
    [InlineData("C:\\Windows\\system32\\svchost.exe -k DcomLaunch -p", "service-group/DcomLaunch")]
    public void Svchost_says_which_service(string cmd, string expected)
    {
        Assert.Equal(expected, ProcessRole.FromCommandLine("svchost.exe", cmd));
    }

    [Fact]
    public void Dllhost_says_which_com_class()
    {
        Assert.Equal("com-surrogate/{AB8902B4-09CA-4BB6-B78D-A8F59079A8D5}",
            ProcessRole.FromCommandLine("dllhost.exe", "C:\\Windows\\system32\\DllHost.exe /Processid:{ab8902b4-09ca-4bb6-b78d-a8f59079a8d5}"));
        Assert.Null(ProcessRole.FromCommandLine("dllhost.exe", "C:\\Windows\\system32\\DllHost.exe"));
    }

    [Fact]
    public void Firefox_child_kind_is_the_last_word_when_it_is_a_known_one()
    {
        const string ff = "\"C:\\Program Files\\Mozilla Firefox\\firefox.exe\" -contentproc --channel=1234.5 -childID 3 -isForBrowser -prefsLen 100 ";
        Assert.Equal("contentproc/tab", ProcessRole.FromCommandLine("firefox.exe", ff + "tab"));
        Assert.Equal("contentproc/gpu", ProcessRole.FromCommandLine("firefox.exe", ff + "gpu"));
        // 모르는 낱말은 남기지 않는다
        Assert.Equal("contentproc", ProcessRole.FromCommandLine("firefox.exe", ff + "C:\\Users\\someone\\x"));
    }

    // ---- 자원 요약에 붙이기 ------------------------------------------------------------------------------------------

    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 0, 10, 0, TimeSpan.FromHours(9));

    private static SignalEvent Res(int sec, string cpuAt, params object[] top) =>
        new(T0.AddSeconds(sec), "resources", Json.Serialize(new
        {
            memory = new { committedMB = 1000, commitLimitMB = 5500, committedPct = 50.0, availMB = 900.0, pagesPerSec = 1.0 },
            cpuTotalPct = 50.0, cpuAt, topCpu = top,
        }));

    private static object Top(int pid, string name, double cpu) => new { Pid = pid, Name = name, Cpu = cpu, PrivMB = 20.0, Handles = 10, io = 0.0 };

    private static SignalEvent Procs(int sec, params (int Pid, string Name)[] rows) =>
        new(T0.AddSeconds(sec), "processes", Json.Serialize(new { processes = rows.Select(r => new { pid = r.Pid, name = r.Name, wsMB = 1.0, privMB = 20.0 }).ToArray() }));

    private static SignalEvent Start(int sec, int pid, int ppid, string name, string? cmd = null, string? role = null)
    {
        var p = new Dictionary<string, object?> { ["ev"] = "processStart", ["pid"] = pid, ["ppid"] = ppid, ["name"] = name, ["cmd"] = cmd ?? name };
        if (role != null) p["role"] = role;
        return new SignalEvent(T0.AddSeconds(sec), "etw-kernel", Json.Serialize(p));
    }

    private static JsonElement Run(DateTimeOffset? mark, ProcessDetailLookup? live, params SignalEvent[] events) =>
        JsonDocument.Parse(Json.Serialize(RecentResources.Summarize(events, mark, live))).RootElement;

    private static JsonElement CpuRow(JsonElement r, int pid) =>
        r.GetProperty("top_cpu").EnumerateArray().First(x => x.GetProperty("pid").GetInt32() == pid);

    [Fact]
    public void A_process_started_in_the_window_gets_role_parent_and_age_from_its_start_record()
    {
        var mark = T0.AddSeconds(300);
        var r = Run(mark, null,
            Procs(0, (2960, "msedge")),
            Start(200, 10364, 2960, "msedge.exe", role: "renderer+extension"),
            Procs(210, (2960, "msedge"), (10364, "msedge")),
            Res(240, "a", Top(10364, "msedge", 44.1), Top(4, "system", 1.0)),
            Res(270, "b", Top(10364, "msedge", 47.9), Top(4, "system", 1.0)),
            Procs(280, (2960, "msedge"), (10364, "msedge")));

        var row = CpuRow(r, 10364);
        Assert.Equal("renderer+extension", row.GetProperty("role").GetString());
        Assert.Equal("msedge", row.GetProperty("parent").GetString());
        Assert.Equal(100, row.GetProperty("started_sec_before_mark").GetInt32());
        // 시작 기록이 없는 프로세스(창보다 먼저 켜졌다)는 칸이 없다 — 묻지 않았다고 적는다
        Assert.False(CpuRow(r, 4).TryGetProperty("role", out _));
        var d = r.GetProperty("process_detail");
        Assert.Equal(1, d.GetProperty("from_start_events").GetInt32());
        Assert.Equal(0, d.GetProperty("from_live_lookup").GetInt32());
        Assert.Equal("not_asked", d.GetProperty("live_lookup").GetString());
    }

    [Fact]
    public void An_old_dump_without_the_role_field_is_read_from_the_stored_command_line()
    {
        // 12/4 이전 덤프: 시작 기록에 role 칸이 없고 명령줄 앞 200자가 남아 있다
        var r = Run(T0.AddSeconds(300), null,
            Start(200, 10364, 2960, "msedge.exe", cmd: "\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe\" --type=renderer --extension-process --renderer-sub-type=extension --js-flags=..."),
            Res(240, "a", Top(10364, "msedge", 44.1)),
            Res(270, "b", Top(10364, "msedge", 47.9)));
        Assert.Equal("renderer+extension", CpuRow(r, 10364).GetProperty("role").GetString());
    }

    [Fact]
    public void A_process_older_than_the_window_is_asked_live()
    {
        var asked = new List<int>();
        ProcessDetailLookup live = pids =>
        {
            asked.AddRange(pids);
            return new Dictionary<int, ProcessDetail>
            {
                [777] = new("chrome.exe", "renderer", 700, "chrome.exe", T0.AddSeconds(-7200)),
                [4] = new("System", null, 0, null, T0.AddSeconds(-90000)),
            };
        };
        var r = Run(T0.AddSeconds(300), live,
            Start(200, 10364, 2960, "msedge.exe", role: "gpu-process"),
            Res(240, "a", Top(777, "chrome", 30.0), Top(10364, "msedge", 3.0), Top(4, "system", 1.0)),
            Res(270, "b", Top(777, "chrome", 31.0), Top(10364, "msedge", 3.0), Top(4, "system", 1.0)));

        Assert.Equal(new[] { 4, 777 }, asked.OrderBy(x => x).ToArray());            // 시작 기록이 있는 10364 는 묻지 않는다
        var row = CpuRow(r, 777);
        Assert.Equal("renderer", row.GetProperty("role").GetString());
        Assert.Equal("chrome", row.GetProperty("parent").GetString());
        Assert.Equal(7500, row.GetProperty("started_sec_before_mark").GetInt32());
        Assert.False(CpuRow(r, 4).TryGetProperty("role", out _));                   // 종류 표시가 없으면 칸을 뺀다
        Assert.Equal(90300, CpuRow(r, 4).GetProperty("started_sec_before_mark").GetInt32());
        var d = r.GetProperty("process_detail");
        Assert.Equal(1, d.GetProperty("from_start_events").GetInt32());
        Assert.Equal(2, d.GetProperty("from_live_lookup").GetInt32());
        Assert.Equal("ok", d.GetProperty("live_lookup").GetString());
    }

    [Fact]
    public void A_reused_pid_is_not_mistaken_for_the_recorded_process()
    {
        // 측정 뒤 그 프로세스가 끝나고 같은 pid 를 다른 프로그램이 받았다: 이름이 다르면 붙이지 않는다
        ProcessDetailLookup live = _ => new Dictionary<int, ProcessDetail> { [777] = new("notepad.exe", null, 1, "explorer.exe", T0.AddSeconds(290)) };
        var r = Run(T0.AddSeconds(300), live,
            Res(240, "a", Top(777, "chrome", 30.0)),
            Res(270, "b", Top(777, "chrome", 31.0)));
        var row = CpuRow(r, 777);
        Assert.False(row.TryGetProperty("parent", out _));
        Assert.False(row.TryGetProperty("started_sec_before_mark", out _));
        Assert.Equal(0, r.GetProperty("process_detail").GetProperty("from_live_lookup").GetInt32());

        // 시작 기록 쪽도 같다: 같은 pid 의 시작 기록이 다른 이름이면 쓰지 않는다
        var r2 = Run(T0.AddSeconds(300), null,
            Start(100, 777, 1, "setup.exe", role: "renderer"),
            Res(240, "a", Top(777, "chrome", 30.0)),
            Res(270, "b", Top(777, "chrome", 31.0)));
        Assert.False(CpuRow(r2, 777).TryGetProperty("role", out _));
    }

    [Fact]
    public void A_failing_lookup_is_recorded_and_does_not_lose_the_summary()
    {
        ProcessDetailLookup live = _ => throw new InvalidOperationException("WMI 를 쓸 수 없음");
        var r = Run(T0.AddSeconds(300), live,
            Res(240, "a", Top(777, "chrome", 30.0)),
            Res(270, "b", Top(777, "chrome", 31.0)));
        Assert.Equal(30.5, CpuRow(r, 777).GetProperty("cpu_avg").GetDouble());
        Assert.StartsWith("unavailable: InvalidOperationException", r.GetProperty("process_detail").GetProperty("live_lookup").GetString());
    }

    [Fact]
    public void A_parent_that_appeared_after_the_child_is_not_named()
    {
        // 부모 pid 가 이미 끝나고 다른 프로세스가 그 번호를 받았다: 자식보다 늦게 나타난 프로세스는 부모가 아니다
        var r = Run(T0.AddSeconds(300), null,
            Procs(0, (1, "idle")),
            Start(100, 500, 900, "worker.exe", role: "utility"),
            Procs(110, (1, "idle"), (500, "worker")),
            Procs(200, (1, "idle"), (500, "worker"), (900, "latecomer")),
            Res(240, "a", Top(500, "worker", 30.0)),
            Res(270, "b", Top(500, "worker", 31.0)),
            Procs(280, (1, "idle"), (500, "worker"), (900, "latecomer")));
        var row = CpuRow(r, 500);
        Assert.Equal("utility", row.GetProperty("role").GetString());
        Assert.False(row.TryGetProperty("parent", out _));
    }

    [Fact]
    public void Memory_rows_get_the_same_columns()
    {
        var r = Run(T0.AddSeconds(300), null,
            Procs(0, (1, "idle")),
            Start(100, 500, 1, "msedge.exe", role: "renderer"),
            Procs(110, (1, "idle"), (500, "msedge")),
            Res(240, "a", Top(1, "idle", 2.0)),
            Procs(280, (1, "idle"), (500, "msedge")));
        var row = r.GetProperty("top_memory").EnumerateArray().First(x => x.GetProperty("pid").GetInt32() == 500);
        Assert.Equal("renderer", row.GetProperty("role").GetString());
        Assert.Equal("idle", row.GetProperty("parent").GetString());
        Assert.Equal(200, row.GetProperty("started_sec_before_mark").GetInt32());
    }
}
