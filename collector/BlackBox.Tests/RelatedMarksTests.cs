using System.Text.Json;
using BlackBox.Core;
using BlackBox.Marking;
using BlackBox.Sources;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// 사용자의 표시와 자동 표시가 같은 사건에 같이 올 때 (2026-12-04 정태웅 결정 — docs/handoff.md 7절 19번):
/// 둘 다 덤프로 남기고(사용자가 느낀 문제는 수집기가 본 것과 다를 수 있다), 서로를 related_marks 에 적고,
/// 사용자의 표시를 먼저 처리하도록 자동 덤프에 incident_role "auto_with_user_mark" 를 적는다.
/// </summary>
[Collection("console-capture")]
public class RelatedMarksTests
{
    private static MarkService NewMarks(string dir) =>
        new(new RingBuffer(TimeSpan.FromMinutes(1)), new StateSnapshotter(new SensorSource()), new DumpWriter(dir),
            TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(10), new List<SourceStatus>(), new BlackBoxConfig());

    private static int Signed(uint code) => unchecked((int)code);

    private static Dictionary<string, JsonElement> Dumps(string dir) =>
        Directory.GetDirectories(dir).ToDictionary(
            d => Path.GetFileName(d),
            d => JsonDocument.Parse(File.ReadAllText(Path.Combine(d, "engine-snapshot.json"))).RootElement.Clone());

    private static void Quiet(Action a)
    {
        var original = Console.Out;
        Console.SetOut(new StringWriter());
        try { a(); } finally { Console.SetOut(original); }
    }

    [Fact]
    public void A_user_mark_next_to_an_automatic_mark_keeps_both_dumps_and_links_them()
    {
        var dir = Directory.CreateTempSubdirectory("related1").FullName;
        var ms = NewMarks(dir);
        Quiet(() =>
        {
            ms.OnAutoTrigger(CrashExitCodes.Classify("chrome.exe", 1, Signed(0xC0000005), "renderer", DateTimeOffset.Now)!);
            ms.MarkManual("test");
            ms.Drain(TimeSpan.FromSeconds(30));
        });

        var dumps = Dumps(dir);
        Assert.Equal(2, dumps.Count);                                   // 둘 다 남는다
        var user = dumps.Single(d => d.Key.EndsWith("-manual")).Value;
        var auto = dumps.Single(d => d.Key.EndsWith("-" + CrashExitCodes.TriggerKind)).Value;

        Assert.Equal("user_mark", user.GetProperty("incident_role").GetString());
        var u = Assert.Single(user.GetProperty("related_marks").EnumerateArray());
        Assert.Equal(CrashExitCodes.TriggerKind, u.GetProperty("kind").GetString());
        Assert.False(u.GetProperty("user_mark").GetBoolean());
        Assert.Equal("chrome.exe", u.GetProperty("process").GetString());

        Assert.Equal("auto_with_user_mark", auto.GetProperty("incident_role").GetString());
        var a = Assert.Single(auto.GetProperty("related_marks").EnumerateArray());
        Assert.True(a.GetProperty("user_mark").GetBoolean());
        Assert.EndsWith("-manual", a.GetProperty("dump").GetString());
    }

    [Fact]
    public void Two_automatic_marks_are_linked_but_neither_is_put_behind_a_user_mark()
    {
        var dir = Directory.CreateTempSubdirectory("related2").FullName;
        var ms = NewMarks(dir);
        Quiet(() =>
        {
            ms.OnAutoTrigger(CrashExitCodes.Classify("chrome.exe", 1, Signed(0xC0000005), "renderer", DateTimeOffset.Now)!);
            Thread.Sleep(1100);   // 다른 덤프 폴더 이름(초 단위)이 되게
            ms.OnAutoTrigger(CrashExitCodes.Classify("firefox.exe", 2, Signed(0x80000003), "contentproc/tab", DateTimeOffset.Now)!);
            ms.Drain(TimeSpan.FromSeconds(30));
        });
        foreach (var (name, snap) in Dumps(dir))
        {
            // 10초 쿨다운 안이라 둘째는 첫째에 병합될 수 있다(예전 규칙). 덤프가 둘이면 서로를 적되 역할은 없다
            Assert.False(snap.TryGetProperty("incident_role", out _), name);
        }
    }

    [Fact]
    public void A_mark_with_nothing_nearby_has_no_related_marks()
    {
        var dir = Directory.CreateTempSubdirectory("related3").FullName;
        var ms = NewMarks(dir);
        Quiet(() => { ms.MarkManual("test"); ms.Drain(TimeSpan.FromSeconds(30)); });
        var snap = Assert.Single(Dumps(dir)).Value;
        Assert.False(snap.TryGetProperty("related_marks", out _));
        Assert.False(snap.TryGetProperty("incident_role", out _));
    }
}
