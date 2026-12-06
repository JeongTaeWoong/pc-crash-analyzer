using BlackBox.Core;
using BlackBox.Marking;
using Xunit;

namespace BlackBox.Tests;

// 콘솔 출력을 가로채 세는 시험끼리는 나란히 돌리지 않는다(12/4: CrashExitCodesTests 가 같은 방법을 써서 서로의 줄이 섞였다)
[Collection("console-capture")]
public class AutoMarkRateTests
{
    [Fact]
    public void SameTarget_CappedPerHour()
    {
        // 10/29 검토: 크래시 반복(10초마다)이 하루 수천 덤프를 만들던 것 → 같은 대상 1시간 6건
        var dir = Directory.CreateTempSubdirectory("rate").FullName;
        var buffer = new RingBuffer(TimeSpan.FromMinutes(1));
        var ms = new MarkService(buffer, new StateSnapshotter(new BlackBox.Sources.SensorSource()), new DumpWriter(dir),
            TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(10), new List<SourceStatus>(), new BlackBoxConfig());
        var original = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        try
        {
            for (int i = 0; i < 10; i++)
            {
                var t = new EventLogTrigger(DateTimeOffset.Now, "Application", 1000, "Application Error", null, "test", "loop.exe", 100 + i,
                    null, "crash-1000", null, "c0000005", null, null, TriggerClassifier.Classify("Application", 1000, "Application Error", null));
                // 쿨다운(10초) 병합을 피하려고 대상 이름은 같게, 병합 여부와 무관하게 상한만 본다
                ms.OnAutoTrigger(t);
            }
        }
        finally { Console.SetOut(original); }
        var log = sw.ToString();
        Assert.Contains("1시간 6건 초과", log);
        Assert.Equal(4, log.Split('\n').Count(l => l.Contains("1시간 6건 초과")));
        ms.Drain(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void RepeatOk_LiftsTheCapForThatTargetOnly()
    {
        // 12/6: 반복 시연의 스테이션은 같은 프로그램을 일부러 되풀이해 꺼뜨린다 — "repeat-ok" 로 빼 둔 대상만 6건에서 끊지 않는다
        var dir = Directory.CreateTempSubdirectory("rate").FullName;
        var buffer = new RingBuffer(TimeSpan.FromMinutes(1));
        var ms = new MarkService(buffer, new StateSnapshotter(new BlackBox.Sources.SensorSource()), new DumpWriter(dir),
            TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(10), new List<SourceStatus>(), new BlackBoxConfig());
        var original = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        try
        {
            Assert.True(ms.AllowRepeats("station"));        // .exe 를 붙여 준다
            Assert.False(ms.AllowRepeats("Station.exe"));   // 이미 빼 둔 것(대소문자 무시)
            Assert.False(ms.AllowRepeats("  "));
            for (int i = 0; i < 10; i++)
                foreach (var name in new[] { "station.exe", "other.exe" })
                    ms.OnAutoTrigger(new EventLogTrigger(DateTimeOffset.Now, "Application", 1000, "Application Error", null, "test", name, 100 + i,
                        null, "crash-1000", null, "c0000005", null, null, TriggerClassifier.Classify("Application", 1000, "Application Error", null)));
        }
        finally { Console.SetOut(original); }
        var lines = sw.ToString().Split('\n');
        Assert.Single(lines, l => l.StartsWith("[config]") && l.Contains("repeatOk"));
        Assert.Equal(4, lines.Count(l => l.Contains("1시간 6건 초과") && l.Contains("other.exe")));
        Assert.DoesNotContain(lines, l => l.Contains("1시간 6건 초과") && l.Contains("station.exe"));
        ms.Drain(TimeSpan.FromSeconds(30));
    }
}
