using System.Text.Json;
using BlackBox.Core;
using BlackBox.Marking;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// 대상 프로세스의 모듈 목록 찾기 (MarkService.FindLastModules, 2026-12-04).
/// 재료 둘(주기 스냅샷 · ETW ImageLoad 누적)을 어떻게 고르고 합치는지를 본다. 이벤트 모양은 실험실 기록
/// (office1-hang/20261204-002635 의 events.json)에서 본 그대로다:
///   processes  {"modules":[{"pid":9180,"name":"FaultLab","mods":[...]}]}
///   etw-kernel {"ev":"processStart","pid":9180,"name":"FaultLab.exe"} · {"ev":"imageLoad","pid":9180,"proc":"FaultLab","path":"..."}
/// </summary>
public class LastModulesTests
{
    private static readonly DateTimeOffset Mark = new(2026, 12, 4, 0, 29, 44, TimeSpan.FromHours(9));

    private static SignalEvent Start(double secBeforeMark, int pid, string image) =>
        new(Mark.AddSeconds(-secBeforeMark), "etw-kernel", Json.Serialize(new { ev = "processStart", pid, ppid = 1, name = image, cmd = image }));

    private static SignalEvent Load(double secBeforeMark, int pid, string proc, string path) =>
        new(Mark.AddSeconds(-secBeforeMark), "etw-kernel", Json.Serialize(new { ev = "imageLoad", pid, proc, path }));

    private static SignalEvent Snapshot(double secBeforeMark, int pid, string name, params string[] mods) =>
        new(Mark.AddSeconds(-secBeforeMark), "processes", Json.Serialize(new { count = 1, modules = new[] { new { pid, name, mods } } }));

    private static string[] Dlls(int from, int to) =>
        Enumerable.Range(from, to - from + 1).Select(i => $@"C:\lab\faultlab\m{i:00}.dll").ToArray();

    private static JsonElement Dump(object dump) => JsonDocument.Parse(Json.Serialize(dump)).RootElement;

    [Fact]
    public void PidKnown_StartedInWindow_UsesEtwOnly_AsBefore()
    {
        var events = new List<SignalEvent> { Start(8, 100, "FaultLab.exe") };
        events.AddRange(Dlls(1, 25).Select(p => Load(7.9, 100, "FaultLab", p)));
        events.Add(Snapshot(5, 100, "FaultLab", Dlls(1, 6)));       // 스냅샷이 있어도 ETW 가 처음부터의 전체다

        var (dump, paths) = MarkService.FindLastModules(events, Mark, 100, "FaultLab.exe");

        Assert.Equal(Dlls(1, 25), paths);
        Assert.Equal("etw-pid", Dump(dump).GetProperty("matchedBy").GetString());
        Assert.Equal("etw-imageload-accumulated", Dump(dump).GetProperty("source").GetString());
    }

    [Fact]
    public void NameOnly_YoungProcess_SnapshotCaughtItLoading_EtwCompletesTheList()
    {
        // 12/4 실험실: 멈춘 프로그램이 10초만 살았고, 그것을 본 틱은 시작 0.45초 뒤 하나뿐 — 30개 중 6개만 올라와 있었다.
        var events = new List<SignalEvent> { Start(10.9, 9180, "FaultLab.exe") };
        events.AddRange(Dlls(1, 6).Select(p => Load(10.9, 9180, "FaultLab", p)));
        events.Add(Snapshot(10.4, 9180, "FaultLab", Dlls(1, 6)));
        events.AddRange(Dlls(7, 30).Select(p => Load(8.9, 9180, "FaultLab", p)));

        var (dump, paths) = MarkService.FindLastModules(events, Mark, null, "FaultLab.exe");

        Assert.Equal(Dlls(1, 30), paths);
        var d = Dump(dump);
        Assert.Equal("name", d.GetProperty("matchedBy").GetString());
        Assert.Equal("snapshot+etw-imageload", d.GetProperty("source").GetString());
        Assert.Equal(6, d.GetProperty("snapshotModules").GetInt32());
        Assert.Equal(24, d.GetProperty("etwAdded").GetInt32());
    }

    [Fact]
    public void NameOnly_StartEventArrivesAfterTheSnapshot_StillMerged()
    {
        // ETW 이벤트의 시각은 받은 시각이라 1~3초 늦다. 스냅샷이 먼저 보고 시작 이벤트가 나중에 도착한 경우도 같은 프로세스다.
        var events = new List<SignalEvent> { Snapshot(10.4, 9180, "FaultLab", Dlls(1, 6)), Start(9.0, 9180, "FaultLab.exe") };
        events.AddRange(Dlls(1, 30).Select(p => Load(9.0, 9180, "FaultLab", p)));

        var (_, paths) = MarkService.FindLastModules(events, Mark, null, "FaultLab.exe");

        Assert.Equal(Dlls(1, 30), paths);
    }

    [Fact]
    public void PidKnown_ProcessOlderThanWindow_LateLoadsAreAddedToTheSnapshotList()
    {
        // 창보다 먼저 시작된 프로세스: ETW 에는 최근에 올라온 것만 있다. 예전에는 그 둘이 목록 전체가 됐다.
        var events = new List<SignalEvent>
        {
            Snapshot(40, 500, "game", Dlls(1, 10)),
            Load(20, 500, "game", @"C:\lab\faultlab\m03.dll"),          // 이미 목록에 있는 것(다시 올라왔거나, 대소문자만 다르게 왔거나)
            Load(20, 500, "game", @"C:\LAB\faultlab\M04.DLL"),
            Load(15, 500, "game", @"C:\Program Files\Overlay\hook64.dll"),
        };

        var (dump, paths) = MarkService.FindLastModules(events, Mark, 500, "game.exe");

        Assert.Equal(Dlls(1, 10).Append(@"C:\Program Files\Overlay\hook64.dll"), paths);
        var d = Dump(dump);
        Assert.Equal("pid", d.GetProperty("matchedBy").GetString());
        Assert.Equal(10, d.GetProperty("snapshotModules").GetInt32());
        Assert.Equal(1, d.GetProperty("etwAdded").GetInt32());
    }

    [Fact]
    public void LoadsFromBeforeTheSnapshot_AreNotAdded_ButAReloadAfterItIs()
    {
        // 스냅샷 시점의 목록은 스냅샷이 정확하다. 그 전에 올라왔다 내려간 모듈을 다시 끌어오지 않는다(Edge 의 HEVC 디코더가 그랬다).
        // 같은 모듈이 스냅샷 뒤에 다시 올라왔다면 그때는 넣는다.
        var events = new List<SignalEvent>
        {
            Load(120, 700, "msedge", @"C:\codec\transient.dll"),
            Load(120, 700, "msedge", @"C:\codec\comes-back.dll"),
            Snapshot(40, 700, "msedge", Dlls(1, 10)),
            Load(12, 700, "msedge", @"C:\codec\comes-back.dll"),
        };

        var (_, paths) = MarkService.FindLastModules(events, Mark, null, "msedge.exe");

        Assert.Equal(Dlls(1, 10).Append(@"C:\codec\comes-back.dll"), paths);
    }

    [Fact]
    public void SameFileUnderAnotherPath_IsNotListedTwice()
    {
        // Edge 와 WebView2 는 하드링크다 — Toolhelp 는 …\Edge\Application\…, ETW 는 …\EdgeWebView\Application\… 로 같은 파일을 적는다
        // (office1-web-edge-tab-oom/20261203-135045 의 pid 5108). 갓 켜진 Edge 에서 둘이 겹쳐도 이름이 같은 것은 한 번만 적는다.
        var snapshot = new[]
        {
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files (x86)\Microsoft\Edge\Application\157.0.4341.46\msedge.dll",
        };
        var events = new List<SignalEvent>
        {
            Start(3, 5108, "msedge.exe"),
            Load(3, 5108, "msedge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"),
            Load(3, 5108, "msedge", @"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\157.0.4341.46\msedge.dll"),
            Snapshot(2, 5108, "msedge", snapshot),
            Load(1, 5108, "msedge", @"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\157.0.4341.46\ffmpeg.dll"),
        };

        var (_, paths) = MarkService.FindLastModules(events, Mark, null, "msedge.exe");

        Assert.Equal(snapshot.Append(@"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\157.0.4341.46\ffmpeg.dll"), paths);
    }

    [Fact]
    public void PidKnown_ProcessOlderThanWindow_NoSnapshot_EtwOnly_AsBefore()
    {
        var events = new List<SignalEvent> { Load(15, 500, "game", @"C:\Program Files\Overlay\hook64.dll") };

        var (dump, paths) = MarkService.FindLastModules(events, Mark, 500, "game.exe");

        Assert.Equal(new[] { @"C:\Program Files\Overlay\hook64.dll" }, paths);
        Assert.Equal("etw-pid", Dump(dump).GetProperty("matchedBy").GetString());
    }

    [Fact]
    public void NameOnly_NoEtw_SnapshotOnly_SameOutputAsBefore()
    {
        var events = new List<SignalEvent> { Snapshot(40, 700, "chrome", Dlls(1, 5)), Snapshot(8, 700, "chrome", Dlls(1, 5)) };

        var (dump, paths) = MarkService.FindLastModules(events, Mark, null, "chrome.exe");

        Assert.Equal(Dlls(1, 5), paths);
        var d = Dump(dump);
        Assert.Equal("name", d.GetProperty("matchedBy").GetString());
        Assert.False(d.TryGetProperty("source", out _));               // 덧붙인 것이 없으면 예전 모양 그대로
        Assert.Equal(Mark.AddSeconds(-8), d.GetProperty("snapshotAt").GetDateTimeOffset());
    }

    [Fact]
    public void NameOnly_EtwAddsNothingNew_SameOutputAsBefore()
    {
        var events = new List<SignalEvent> { Snapshot(8, 700, "chrome", Dlls(1, 5)), Load(20, 700, "chrome", Dlls(1, 5)[2]) };

        var (dump, paths) = MarkService.FindLastModules(events, Mark, null, "chrome.exe");

        Assert.Equal(Dlls(1, 5), paths);
        Assert.False(Dump(dump).TryGetProperty("source", out _));
    }

    [Fact]
    public void PidKnown_SnapshotIsAnotherProcessOfTheSameName_NotMerged()
    {
        // 브라우저처럼 같은 이름의 프로세스가 여럿일 때: 스냅샷이 이름만 맞은 다른 PID 라면 그 목록에 이 PID 의 로드를 섞지 않는다.
        var events = new List<SignalEvent>
        {
            Snapshot(8, 701, "chrome", Dlls(1, 5)),
            Load(20, 700, "chrome", @"C:\x\late.dll"),
        };

        var (dump, paths) = MarkService.FindLastModules(events, Mark, 700, "chrome.exe");

        Assert.Equal(new[] { @"C:\x\late.dll" }, paths);
        Assert.Equal("etw-pid", Dump(dump).GetProperty("matchedBy").GetString());
    }

    [Fact]
    public void NameOnly_PidReusedByAnotherProgramAfterTheSnapshot_NotMerged()
    {
        var events = new List<SignalEvent>
        {
            Snapshot(60, 800, "FaultLab", Dlls(1, 6)),
            Start(20, 800, "notepad.exe"),
            Load(20, 800, "notepad", @"C:\x\npp.dll"),
        };

        var (dump, paths) = MarkService.FindLastModules(events, Mark, null, "FaultLab.exe");

        Assert.Equal(Dlls(1, 6), paths);
        Assert.False(Dump(dump).TryGetProperty("source", out _));
    }

    [Fact]
    public void NameOnly_SamePidUnderAnotherNameRightAfterTheSnapshot_NotMerged()
    {
        // 시각만으로는 갓 켜진 같은 프로세스처럼 보이는 경우(스냅샷 2초 뒤 시작) — 이름이 다르면 다른 프로세스다.
        var events = new List<SignalEvent>
        {
            Snapshot(60, 800, "FaultLab", Dlls(1, 6)),
            Start(58, 800, "notepad.exe"),
            Load(58, 800, "notepad", @"C:\x\npp.dll"),
        };

        var (_, paths) = MarkService.FindLastModules(events, Mark, null, "FaultLab.exe");

        Assert.Equal(Dlls(1, 6), paths);
    }

    [Fact]
    public void NameOnly_SamePidStartedLongAfterTheSnapshot_NotMerged()
    {
        var events = new List<SignalEvent> { Snapshot(60, 800, "FaultLab", Dlls(1, 6)), Start(20, 800, "FaultLab.exe") };
        events.AddRange(Dlls(1, 30).Select(p => Load(20, 800, "FaultLab", p)));

        var (_, paths) = MarkService.FindLastModules(events, Mark, null, "FaultLab.exe");

        Assert.Equal(Dlls(1, 6), paths);
    }

    [Fact]
    public void SnapshotsAfterTheMark_AndLoadsAfterTheGrace_AreIgnored()
    {
        var events = new List<SignalEvent>
        {
            Snapshot(8, 900, "app", Dlls(1, 3)),
            Load(-4, 900, "app", @"C:\x\within-grace.dll"),              // 표시 4초 뒤 도착 — 받아들인다(5초 유예)
            Load(-6, 900, "app", @"C:\x\too-late.dll"),
            Snapshot(-3, 900, "app", Dlls(1, 9)),                        // 표시 뒤의 스냅샷은 쓰지 않는다
        };

        var (_, paths) = MarkService.FindLastModules(events, Mark, null, "app.exe");

        Assert.Equal(Dlls(1, 3).Append(@"C:\x\within-grace.dll"), paths);
    }

    [Fact]
    public void MergedListIsCappedAt60()
    {
        var events = new List<SignalEvent> { Snapshot(8, 900, "app", Dlls(1, 40)) };
        events.AddRange(Dlls(41, 90).Select(p => Load(5, 900, "app", p)));

        var (dump, paths) = MarkService.FindLastModules(events, Mark, null, "app.exe");

        Assert.Equal(Dlls(1, 60), paths);
        Assert.Equal(20, Dump(dump).GetProperty("etwAdded").GetInt32());
    }

    [Fact]
    public void NothingFound_IsRecordedAsUnavailable()
    {
        var events = new List<SignalEvent> { Snapshot(8, 1, "other", Dlls(1, 3)) };

        var (dump, paths) = MarkService.FindLastModules(events, Mark, null, "gone.exe");

        Assert.Null(paths);
        Assert.Equal("unavailable", Dump(dump).GetProperty("status").GetString());
        Assert.Equal("gone.exe", Dump(dump).GetProperty("processName").GetString());
    }
}
