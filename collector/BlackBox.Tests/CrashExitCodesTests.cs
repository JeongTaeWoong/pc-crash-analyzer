using BlackBox.Core;
using BlackBox.Marking;
using BlackBox.Sources;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// 브라우저 프로세스의 크래시 종료 코드를 자동 표시 조건으로 (12/4 06시). 값은 실험실 기록에서 본 것이다
/// (collector/NOTES.md "12/4 02시~아침" 8번): 탭 크래시 0xC0000005(Chrome · Edge · 웨일) · 0x80000003(Firefox), 메모리 부족 0xE0000008.
/// </summary>
[Collection("console-capture")]
public class CrashExitCodesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 6, 30, 0, TimeSpan.FromHours(9));
    private static int Signed(uint code) => unchecked((int)code);

    [Theory]
    [InlineData("chrome.exe", 0xC0000005u)]
    [InlineData("msedge.exe", 0xC0000005u)]
    [InlineData("whale.exe", 0xC0000005u)]
    [InlineData("firefox.exe", 0x80000003u)]
    [InlineData("chrome.exe", 0x80000003u)]
    [InlineData("msedge.exe", 0xE0000008u)]
    [InlineData("whale.exe", 0xE0000008u)]
    public void A_browser_process_that_ended_with_a_seen_crash_code_asks_for_a_mark(string name, uint code)
    {
        var t = CrashExitCodes.Classify(name, 4242, Signed(code), "renderer", Now);
        Assert.NotNull(t);
        Assert.Equal(CrashExitCodes.TriggerKind, t!.Kind);
        Assert.Equal(name, t.ProcessName);
        Assert.Equal("app_crash", t.Class.SymptomType);
        Assert.Equal("single_app", t.Class.Scope);
        Assert.Equal($"{code:x8}", t.ExceptionCode);
        Assert.Contains($"0x{code:X8}", t.Message);
        Assert.Contains("renderer", t.Message);
        Assert.Contains("4242", t.Message);
    }

    [Fact]
    public void The_target_is_the_browser_not_the_child_process()
    {
        // 끝난 것은 창이 없는 자식 프로세스다. 트리거의 PID 를 그것으로 두면 유의성 점수가 "배경 프로세스"로 세고 모듈 목록도 그 자식의 것이 된다.
        var t = CrashExitCodes.Classify("whale.exe", 9001, Signed(0xC0000005), "renderer", Now)!;
        Assert.Null(t.Pid);
        Assert.Equal("whale.exe", t.ProcessName);
    }

    [Theory]
    [InlineData(0u)]            // 평소의 종료
    [InlineData(1u)]            // 작업 관리자 · 브라우저가 스스로 끝낸 탭
    [InlineData(2u)]            // Firefox 가 평소에도 남기는 코드(12/3 낮)
    [InlineData(0xFFFFFFFFu)]   // 다른 프로그램이 끝냄(실험실이 프로그램을 닫을 때)
    [InlineData(0xC000013Au)]   // Ctrl+C · 콘솔 닫기 — 크래시 등급이 아니다
    [InlineData(0xC000022Du)]   // Edge 의 identity_helper 가 평소에 남긴다(실험실 기록 26건) — 받지 않는다
    public void Other_exit_codes_do_not_ask_for_a_mark(uint code)
    {
        Assert.Null(CrashExitCodes.Classify("chrome.exe", 100, Signed(code), "renderer", Now));
    }

    [Theory]
    [InlineData("git.exe")]         // 실험실 기록: 다른 사례에서 0xC0000005 로 끝난 적이 있다
    [InlineData("notepad.exe")]     // 보통 프로그램의 크래시는 Windows 이벤트(1000)로 온다
    [InlineData("code.exe")]        // Electron 이지만 본체 프로세스(종류 표시 없음)는 Windows 이벤트로 온다
    [InlineData("")]
    [InlineData(null)]
    public void Programs_without_a_browser_structure_do_not_ask_for_a_mark(string? name)
    {
        Assert.Null(CrashExitCodes.Classify(name, 100, Signed(0xC0000005), null, Now));
    }

    [Theory]
    [InlineData("svchost.exe", "service/WSearch")]
    [InlineData("dllhost.exe", "com-surrogate/{AB8902B4-09CA-4BB6-B78D-A8F59079A8D5}")]
    [InlineData("chrome.exe", "crashpad-handler")]
    public void Services_com_surrogates_and_the_crash_handler_are_not_browser_children(string name, string role)
    {
        Assert.False(CrashExitCodes.IsBrowserStyleChild(role));
        if (name != "chrome.exe") Assert.Null(CrashExitCodes.Classify(name, 100, Signed(0xC0000005), role, Now));
    }

    // ---- 12/4 10시 넓힘 (docs/handoff.md 7절 12번) ----
    [Theory]
    [InlineData("code.exe", "renderer")]                 // Electron 프로그램의 탭(창) 프로세스
    [InlineData("msedgewebview2.exe", "renderer")]       // WebView2 를 쓰는 프로그램
    [InlineData("discord.exe", "gpu-process")]
    [InlineData("thunderbird.exe", "contentproc/tab")]   // Firefox 구조
    [InlineData("brave.exe", null)]                      // Chromium 브라우저 — 이름으로
    [InlineData("vivaldi.exe", null)]
    [InlineData("opera.exe", null)]
    public void Browser_structured_programs_ask_for_a_mark_at_the_lower_score(string name, string? role)
    {
        var t = CrashExitCodes.Classify(name, 7, Signed(0xC0000005), role, Now);
        Assert.NotNull(t);
        Assert.Equal(20, t!.Class.BaseScore);                // 재 본 적이 없다 — 화면이 숨기는 등급
        Assert.Equal(name, t.ProcessName);
    }

    [Theory]
    [InlineData(0xC0000409u)]
    [InlineData(0xC000001Du)]
    [InlineData(0xC0000374u)]
    [InlineData(0xC00000FDu)]
    [InlineData(0xC0000094u)]
    [InlineData(0xC000041Du)]
    public void Wider_crash_codes_ask_for_a_mark_at_the_lower_score(uint code)
    {
        var t = CrashExitCodes.Classify("chrome.exe", 7, Signed(code), "renderer", Now);
        Assert.NotNull(t);
        Assert.Equal(20, t!.Class.BaseScore);
    }

    [Fact]
    public void The_measured_combinations_keep_their_score()
    {
        Assert.Equal(30, CrashExitCodes.Classify("firefox.exe", 7, Signed(0x80000003), "contentproc/tab", Now)!.Class.BaseScore);
        Assert.Equal(30, CrashExitCodes.Classify("whale.exe", 7, Signed(0xE0000008), "renderer", Now)!.Class.BaseScore);
    }

    [Fact]
    public void A_name_without_the_extension_and_an_unknown_role_are_accepted()
    {
        // 수집기가 켜지기 전에 시작된 프로세스는 시작 기록이 없어 종류를 모른다 — 그래도 끝난 사실과 코드는 같다
        var t = CrashExitCodes.Classify("MSEDGE", 77, Signed(0xE0000008), null, Now);
        Assert.NotNull(t);
        Assert.Equal("MSEDGE.exe", t!.ProcessName);
        Assert.DoesNotContain("종류", t.Message);
    }

    private static MarkService NewMarks(string dir) =>
        new(new RingBuffer(TimeSpan.FromMinutes(1)), new StateSnapshotter(new SensorSource()), new DumpWriter(dir),
            TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(10), new List<SourceStatus>(), new BlackBoxConfig());

    private static EventLogTrigger Report(string browser, string process) =>
        BrowserCrashReportSource.ToTrigger(
            new BrowserCrashReportSource.NewReports(new BrowserCrashReportSource.Folder(browser, process, @"C:\fake"), 1, 400_000, DateTime.UtcNow),
            DateTimeOffset.Now, DateTimeOffset.Now);

    [Fact]
    public void The_exit_code_and_the_report_file_of_one_crash_make_one_dump_and_count_once()
    {
        // 순서: 종료 코드(바로) → 보고서 파일(조금 뒤). 둘째는 같은 사건의 다른 표지다: 덤프를 또 만들지 않고 1시간 상한에도 세지 않는다.
        // 그 뒤 같은 종류의 표지 다섯 번은 예전 규칙대로 센다(2~6번째) → 일곱째 하나만 상한에 걸린다. 보고서가 세어졌다면 둘이 걸린다.
        var dir = Directory.CreateTempSubdirectory("exitcode").FullName;
        var ms = NewMarks(dir);
        var original = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        try
        {
            ms.OnAutoTrigger(CrashExitCodes.Classify("chrome.exe", 1, Signed(0xC0000005), "renderer", DateTimeOffset.Now)!);
            ms.OnAutoTrigger(Report("chrome", "chrome.exe"));
            for (int i = 0; i < 6; i++)
                ms.OnAutoTrigger(CrashExitCodes.Classify("chrome.exe", 10 + i, Signed(0xC0000005), "renderer", DateTimeOffset.Now)!);
        }
        finally { Console.SetOut(original); }
        var lines = sw.ToString().Split('\n');
        Assert.Single(lines, l => l.Contains("같은 사건 — 직전 마킹에 병합"));
        Assert.Single(lines, l => l.Contains("1시간 6건 초과") && l.Contains("chrome.exe"));
        Assert.Single(lines, l => l.Contains("[mark]") && l.Contains("kind=" + CrashExitCodes.TriggerKind));
        ms.Drain(TimeSpan.FromSeconds(30));
        Assert.Single(Directory.GetDirectories(dir));
    }

    [Theory]
    [InlineData("firefox.exe", "firefox", 0x80000003u, true)]    // 게스트 12/4 07:12 의 순서: 종료 코드가 먼저 — 고치기 전에는 20점 hidden 이었다
    [InlineData("firefox.exe", "firefox", 0x80000003u, false)]   // 보고서 파일이 먼저
    [InlineData("chrome.exe", "chrome", 0xC0000005u, true)]
    [InlineData("chrome.exe", "chrome", 0xC0000005u, false)]     // 게스트 12/4 07:03 의 순서
    [InlineData("msedge.exe", "edge", 0xE0000008u, true)]
    public void The_same_crash_gets_the_same_significance_whichever_sign_comes_first(string process, string browser, uint code, bool exitCodeFirst)
    {
        // 유의성 등급은 화면이 기록을 숨길지 정하는 힌트다(참여자판은 hidden 을 알리지 않는다). 같은 사건이 표지의 순서나 종료 코드로 갈리면 안 된다.
        var dir = Directory.CreateTempSubdirectory("exitcode3").FullName;
        var ms = NewMarks(dir);
        var records = new List<DumpRecord>();
        ms.DumpWritten += r => { lock (records) records.Add(r); };
        var original = Console.Out;
        Console.SetOut(new StringWriter());
        try
        {
            var exit = CrashExitCodes.Classify(process, 1, Signed(code), "renderer", DateTimeOffset.Now)!;
            var report = Report(browser, process);
            ms.OnAutoTrigger(exitCodeFirst ? exit : report);
            ms.OnAutoTrigger(exitCodeFirst ? report : exit);
            ms.Drain(TimeSpan.FromSeconds(30));
        }
        finally { Console.SetOut(original); }
        var one = Assert.Single(records);
        Assert.Equal(30, one.Score);
        Assert.Equal("minor", one.Tier);
    }

    [Fact]
    public void Two_signs_from_different_programs_are_not_the_same_incident()
    {
        var dir = Directory.CreateTempSubdirectory("exitcode2").FullName;
        var ms = NewMarks(dir);
        var original = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        try
        {
            ms.OnAutoTrigger(CrashExitCodes.Classify("chrome.exe", 1, Signed(0xC0000005), "renderer", DateTimeOffset.Now)!);
            ms.OnAutoTrigger(Report("edge", "msedge.exe"));   // 다른 브라우저의 보고서: 같은 사건이 아니다(10초 안이라 예전 규칙대로 병합될 뿐)
        }
        finally { Console.SetOut(original); }
        var log = sw.ToString();
        Assert.DoesNotContain("같은 사건", log);
        Assert.Contains("쿨다운 내", log);
        ms.Drain(TimeSpan.FromSeconds(30));
    }
}
