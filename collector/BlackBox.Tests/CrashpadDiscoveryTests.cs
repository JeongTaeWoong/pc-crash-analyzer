using BlackBox.Sources;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// 12/4 10시: Crashpad 를 쓰는 다른 프로그램의 보고서 폴더도 찾아서 본다(docs/handoff.md 7절 12번 "넓히는 방향").
/// 이 PC 의 스파이크에서 본 모양 그대로: AppData\Roaming\Code\Crashpad\reports · Local\Microsoft\Copilot\User Data\Crashpad\reports.
/// </summary>
public class CrashpadDiscoveryTests
{
    private static string Make(string root, string rel)
    {
        string p = Path.Combine(root, rel);
        Directory.CreateDirectory(p);
        return p;
    }

    [Fact]
    public void Report_folders_two_levels_down_are_found_and_temp_is_left_out()
    {
        string local = Directory.CreateTempSubdirectory("local").FullName;
        string roaming = Directory.CreateTempSubdirectory("roaming").FullName;
        Make(roaming, @"Code\Crashpad\reports");
        Make(local, @"Microsoft\Copilot\User Data\Crashpad\reports");
        Make(local, @"rmmz-game\User Data\Crashpad\reports");
        Make(local, @"Temp\lab_profile\Crashpad\reports");          // 시험용 프로필 — 빼야 한다
        Make(local, @"Some\Deep\Inside\Crashpad\reports");           // 세 단계 아래 — 찾지 않는다

        var found = BrowserCrashReportSource.Discover(local, roaming);

        Assert.Equal(new[] { "Code", "Copilot", "rmmz-game" }, found.Select(f => f.Browser).OrderBy(x => x, StringComparer.Ordinal));
        Assert.All(found, f => { Assert.False(f.Measured); Assert.Null(f.ProcessName); });
    }

    [Fact]
    public void A_new_report_in_a_found_folder_asks_for_a_mark_at_the_lower_score_and_old_files_are_not_events()
    {
        string roaming = Directory.CreateTempSubdirectory("roaming2").FullName;
        string reports = Make(roaming, @"Code\Crashpad\reports");
        File.WriteAllText(Path.Combine(reports, "old.dmp"), "x");   // 시작 전에 있던 보고서

        var src = new BrowserCrashReportSource(Array.Empty<BrowserCrashReportSource.Folder>(), path =>
            Directory.Exists(path) ? Directory.GetFiles(path, "*.dmp").Select(f => new BrowserCrashReportSource.FileInfoLite(Path.GetFileName(f), new FileInfo(f).Length, File.GetCreationTimeUtc(f))).ToList() : null,
            () => BrowserCrashReportSource.Discover(roaming));
        var triggers = new List<BlackBox.Core.EventLogTrigger>();
        src.OnTrigger += triggers.Add;
        var status = src.Start();
        try
        {
            Assert.Contains("찾은 Crashpad 폴더 1곳", status.Reason);
            Assert.DoesNotContain("Code", status.Reason);                 // 설치된 프로그램 이름은 상태 줄에 적지 않는다
            Assert.Empty(src.Poll(DateTimeOffset.Now));                   // 있던 파일은 사건이 아니다

            File.WriteAllText(Path.Combine(reports, "new.dmp"), "yy");
            var found = Assert.Single(src.Poll(DateTimeOffset.Now));
            Assert.Equal("Code", found.Folder.Browser);
            var t = Assert.Single(triggers);
            Assert.Equal(20, t.Class.BaseScore);
            Assert.Null(t.ProcessName);
            Assert.Contains("Code", t.Message);
        }
        finally { src.Stop(); }
    }
}
