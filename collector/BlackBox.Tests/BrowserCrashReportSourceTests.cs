using BlackBox.Core;
using BlackBox.Sources;
using Xunit;

namespace BlackBox.Tests;

/// <summary>브라우저의 크래시 보고서 폴더 소스 (12/4). 디스크를 보지 않는다 — 폴더 목록을 가짜로 바꿔 끼운다.</summary>
public class BrowserCrashReportSourceTests
{
    private static readonly BrowserCrashReportSource.Folder Chrome = new("chrome", "chrome.exe", @"C:\fake\chrome\reports");
    private static readonly BrowserCrashReportSource.Folder Firefox = new("firefox", "firefox.exe", @"C:\fake\firefox\pending");
    private static readonly DateTime T0 = new(2026, 12, 4, 3, 0, 0, DateTimeKind.Utc);

    private sealed class Disk
    {
        public readonly Dictionary<string, List<BrowserCrashReportSource.FileInfoLite>?> Folders = new();
        public bool Throw;
        public IReadOnlyList<BrowserCrashReportSource.FileInfoLite>? List(string path)
        {
            if (Throw) throw new UnauthorizedAccessException("denied");
            return Folders.TryGetValue(path, out var l) ? l : null;
        }
    }

    private static (BrowserCrashReportSource Src, Disk Disk, List<SignalEvent> Events, List<EventLogTrigger> Triggers) Make()
    {
        var disk = new Disk();
        var src = new BrowserCrashReportSource(new[] { Chrome, Firefox }, disk.List);
        var events = new List<SignalEvent>();
        var triggers = new List<EventLogTrigger>();
        src.OnSignal += events.Add;
        src.OnTrigger += triggers.Add;
        return (src, disk, events, triggers);
    }

    [Fact]
    public void Files_that_were_there_at_start_are_not_an_incident()
    {
        var (src, disk, events, triggers) = Make();
        disk.Folders[Chrome.Path] = new() { new("old.dmp", 400_000, T0.AddDays(-3)) };
        var status = src.Start();
        src.Stop();
        Assert.Equal("ok", status.Status);
        Assert.Empty(src.Poll(DateTimeOffset.Now));
        Assert.Empty(events);
        Assert.Empty(triggers);
    }

    [Fact]
    public void A_new_report_is_written_once_and_asks_for_an_automatic_mark()
    {
        var (src, disk, events, triggers) = Make();
        disk.Folders[Chrome.Path] = new() { new("old.dmp", 400_000, T0.AddDays(-3)) };
        src.Start(); src.Stop();
        disk.Folders[Chrome.Path]!.Add(new("9f0c.dmp", 420_000, T0));
        var found = src.Poll(DateTimeOffset.Now);
        Assert.Single(found);
        Assert.Equal(1, found[0].Count);
        Assert.Single(events);
        Assert.Contains("\"browser\":\"chrome\"", events[0].PayloadJson);
        Assert.DoesNotContain("9f0c", events[0].PayloadJson);            // 파일 이름은 적지 않는다
        Assert.Single(triggers);
        Assert.Equal("chrome.exe", triggers[0].ProcessName);
        Assert.Equal(BrowserCrashReportSource.TriggerKind, triggers[0].Kind);
        Assert.Equal("app_crash", triggers[0].Class.SymptomType);
        Assert.DoesNotContain("9f0c", triggers[0].Message);
        Assert.Empty(src.Poll(DateTimeOffset.Now));                       // 같은 파일을 두 번 세지 않는다
        Assert.Single(triggers);
    }

    [Fact]
    public void A_folder_that_appears_later_counts()
    {
        // 크래시가 한 번도 없던 PC 에는 폴더 자체가 없다(12/3 스파이크: Chrome 의 reports · Firefox 의 pending)
        var (src, disk, events, triggers) = Make();
        src.Start(); src.Stop();
        disk.Folders[Firefox.Path] = new() { new("a.dmp", 241_000, T0), new("b.dmp", 1_080_000, T0.AddSeconds(1)) };
        var found = src.Poll(DateTimeOffset.Now);
        Assert.Single(found);
        Assert.Equal(2, found[0].Count);
        Assert.Equal(1_080_000, found[0].LargestBytes);
        Assert.Single(triggers);                                          // 브라우저 하나에 한 번
        Assert.Equal("firefox.exe", triggers[0].ProcessName);
        Assert.Contains("\"count\":2", events[0].PayloadJson);
    }

    [Fact]
    public void A_folder_that_cannot_be_read_is_skipped_not_thrown()
    {
        var (src, disk, events, triggers) = Make();
        src.Start(); src.Stop();
        disk.Throw = true;
        Assert.Empty(src.Poll(DateTimeOffset.Now));
        disk.Throw = false;
        disk.Folders[Chrome.Path] = new() { new("x.dmp", 1, T0) };
        Assert.Single(src.Poll(DateTimeOffset.Now));                      // 다음 차례에 다시 본다
        Assert.Single(triggers);
        Assert.Single(events);
    }

    [Fact]
    public void The_default_folders_are_under_the_user_profile()
    {
        var folders = BrowserCrashReportSource.DefaultFolders();
        Assert.Equal(new[] { "chrome", "edge", "firefox", "brave", "vivaldi" }, folders.Select(f => f.Browser).ToArray());   // 12/4 10시: Chromium 브라우저 둘을 더함
        Assert.Equal(new[] { true, true, true, false, false }, folders.Select(f => f.Measured).ToArray());
        Assert.All(folders, f => Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), f.Path, StringComparison.OrdinalIgnoreCase));
    }
}
