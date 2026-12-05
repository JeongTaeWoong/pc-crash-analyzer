using System.Text.Json;
using CrashAnalyzer.Ai;
using Xunit;

namespace CrashAnalyzer.Ai.Tests;

/// <summary>
/// AI 가 원본을 골라 읽는 도구(2026-12-05, 방법 P3). 기준은 평가 도구가 썼다(eval/export_raw_golden.py → golden-raw/*/agent-calls.json):
/// 같은 덤프에 같은 순서로 도구를 부르면 결과의 글이 글자까지 같아야 한다 — 그래야 개발용에서 잰 P3 의 성능이 제품의 것이다.
/// </summary>
public class RawToolsTests
{
    private static string Dir => Path.Combine(AppContext.BaseDirectory, "golden-raw");

    public static IEnumerable<object[]> Cases() =>
        Directory.GetDirectories(Dir).Where(d => File.Exists(Path.Combine(d, "agent-calls.json"))).Select(d => new object[] { Path.GetFileName(d) });

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_tool_result_is_the_text_the_harness_gives(string name)
    {
        string d = Path.Combine(Dir, name);
        var raw = new RawTools(File.ReadAllText(Path.Combine(d, "events.json")), File.ReadAllText(Path.Combine(d, "snapshot.json")));
        using var calls = JsonDocument.Parse(File.ReadAllText(Path.Combine(d, "agent-calls.json")));
        int n = 0;
        foreach (var c in calls.RootElement.EnumerateArray())
        {
            n++;
            string tool = c.GetProperty("tool").GetString()!;
            string input = c.GetProperty("input").GetRawText();
            string expected = c.GetProperty("output").GetString()!;
            string ours = raw.Run(tool, input);
            if (ours != expected)
            {
                int i = 0;
                while (i < Math.Min(ours.Length, expected.Length) && ours[i] == expected[i]) i++;
                string Around(string s) => s.Substring(Math.Max(0, i - 80), Math.Min(160, s.Length - Math.Max(0, i - 80)));
                Assert.Fail($"call {n} {tool} {input} differs at {i} (ours {ours.Length}, harness {expected.Length}):\nours    …{Around(ours)}…\nharness …{Around(expected)}…");
            }
        }
        Assert.True(n >= 20);
    }

    [Theory]
    [InlineData(-1.25, "-1.2")]      // a midpoint goes to the even digit (Python)
    [InlineData(0.75, "0.8")]
    [InlineData(0.15, "0.1")]        // 0.15 is a little below 0.15 in binary
    [InlineData(-0.04, "-0.0")]
    [InlineData(-298.9, "-298.9")]
    [InlineData(29.7, "29.7")]
    public void Fixed_point_is_written_like_python(double x, string expected) => Assert.Equal(expected, PyFormat.Fixed(x, 1));

    [Theory]
    [InlineData(-60.0, "-60")]
    [InlineData(2.25, "2.25")]
    [InlineData(-120.5, "-120.5")]
    [InlineData(1e-05, "1e-05")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(100000.0, "100000")]
    [InlineData(1e6, "1e+06")]
    [InlineData(1234567.0, "1.23457e+06")]
    [InlineData(0.0, "0")]
    public void General_format_is_written_like_python(double x, string expected) => Assert.Equal(expected, PyFormat.G(x));

    [Fact]
    public void Close_names_are_the_ones_difflib_gives()
    {
        // python: difflib.get_close_matches("appel", ["ape", "apple", "peach", "puppy"]) -> ['apple', 'ape']
        Assert.Equal(["apple", "ape"], PyDifflib.GetCloseMatches("appel", ["ape", "apple", "peach", "puppy"]));
        // python: difflib.get_close_matches("docsyncrendr", sorted({...}), n=5, cutoff=0.5) -> ['docsyncrender', 'docsyncagent', 'onedrive']
        // ('onedrive' scores exactly 0.5 - the cutoff the tools use; Python's own default cutoff is 0.6)
        Assert.Equal(["docsyncrender", "docsyncagent", "onedrive"], PyDifflib.GetCloseMatches("docsyncrendr", new[] { "docsyncagent", "docsyncrender", "explorer", "onedrive" }));
    }

    [Fact]
    public void The_tools_and_limits_are_the_ones_the_harness_measured()
    {
        Assert.Equal("r2-2026-12-05", AiPrompt.AgentVersion);
        Assert.Equal(new AiPrompt.AgentLimitSet(8, 12, 14_000, 90_000, 6000), AiPrompt.AgentLimits);
        using var doc = JsonDocument.Parse(AiPrompt.AgentToolsJson);
        Assert.Equal(new[] { "raw_index", "raw_events", "raw_process", "raw_snapshot", "submit_answer" }, doc.RootElement.EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToArray());
        Assert.Contains("원본을 읽는 도구는 모두 8번까지", AiPrompt.AgentNote);
    }

    [Fact]
    public void An_old_live_dump_report_is_marked_with_the_collectors_rule()
    {
        // r2 (2026-12-05): records made before 12/4 have no reportFileAt / staleReport; the collector's rule adds them
        // (the attached dump file is more than 24 h older than the event). Rows the collector already marked are left as written.
        const string ev = """
            {"markTime":"2026-11-15T03:55:53.5+09:00","events":[
             {"t":"2026-11-15T03:54:54.5+09:00","source":"eventlog","payload":{"id":1001,"werEventType":"LiveKernelEvent","recordId":423,"eventTime":"2026-11-15T03:54:53.5+09:00","message":"C:\\WINDOWS\\LiveKernelReports\\WATCHDOG\\WATCHDOG-20261112-0356.dmp"}},
             {"t":"2026-11-15T03:55:00+09:00","source":"eventlog","payload":{"id":1001,"werEventType":"LiveKernelEvent","recordId":424,"eventTime":"2026-11-15T03:55:00+09:00","message":"LiveKernelReports\\WATCHDOG-20261115-0300.dmp"}},
             {"t":"2026-11-15T03:55:10+09:00","source":"eventlog","payload":{"id":1001,"werEventType":"AppHangB1","recordId":425}}]}
            """;
        var raw = new RawTools(ev, "{}");
        Assert.Equal(2, raw.ReportsMarked);
        string rows = raw.Run("raw_events", "{\"source\":\"eventlog\"}");
        Assert.Contains("staleReport", rows);
        Assert.Contains("2026-11-12T03:56:00", rows);
        Assert.Null(new RawTools(ev, "{}", markReports: false).ReportsMarked);
        Assert.DoesNotContain("staleReport", new RawTools(ev, "{}", markReports: false).Run("raw_events", "{}"));
        Assert.Contains("staleReport = true 는 예전 덤프 파일을 Windows 가 다시 보고한 기록", AiPrompt.AgentNote);
    }

    [Fact]
    public void A_dump_without_raw_files_gives_no_tools() => Assert.Null(RawTools.FromDumpFolder(Path.Combine(Dir, "no-such-dump")));

    [Fact]
    public void Unknown_tools_are_refused_without_reading()
    {
        string d = Directory.GetDirectories(Dir).First(x => x.EndsWith("synthetic-agent"));
        var raw = RawTools.FromDumpFolder(d)!;
        Assert.Equal("알 수 없는 도구: run_command", raw.Run("run_command", "{\"cmd\":\"del *\"}"));
        Assert.Equal(0, raw.Served);
    }
}
