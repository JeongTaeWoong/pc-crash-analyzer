using System.Text.Json;
using CrashAnalyzer.Ai;
using Xunit;

namespace CrashAnalyzer.Ai.Tests;

/// <summary>알려진 해결책 찾기(2026-12-06): 보내는 글이 평가 도구(eval/web_fix.py W2)가 잰 글과 같은 구성인지, 답을 어떻게 받는지. 실제 호출은 하지 않는다.</summary>
public class KnownFixTests
{
    private static JsonElement Snap(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void The_settings_come_from_the_harness_export()
    {
        Assert.StartsWith("w3-", KnownFixLookup.Version);   // 2026-12-09: 웹 페이지 읽기(web_fetch)를 더한 판
        Assert.Equal(4, KnownFixLookup.MaxUses);
        Assert.Equal(3, KnownFixLookup.FetchMaxUses);
        Assert.Contains("web_fetch", KnownFixLookup.System);
        Assert.StartsWith("당신은 Windows PC 진단 도구의 '알려진 해결책 찾기' 단계입니다", KnownFixLookup.System);
        Assert.Contains("판 번호를 지어내지 않습니다", KnownFixLookup.System);
        Assert.Contains("검색어에는 프로그램 이름, 판, 모듈 이름, 예외 코드, 오류 문구만 넣습니다", KnownFixLookup.System);
        Assert.DoesNotContain("\r", KnownFixLookup.System);
        // 사용자의 한 줄은 진단에 보낼 때와 같은 글귀다
        Assert.Equal(EvidenceBundle.UserNoteSection("x"), KnownFixLookup.NoteHead + "x");
    }

    [Fact]
    public void The_text_sent_is_the_diagnosis_text_plus_file_information_the_users_line_and_the_request()
    {
        // 평가의 W2 가 Node.js 사례에 보낸 끝부분과 글자까지 같아야 한다(eval/web_fix.py w2_section + ASK)
        var snap = Snap("""{"process_exits":{"rows":[{"name":"conhost.exe","exit_code":1},{"name":"node.exe","exit_code":3221225477,"is_target":true,"product":"Node.js","version":"23.3.0"}]}}""");
        string text = KnownFixLookup.UserText("BASE", snap, "node 로 사이트 빌드 스크립트(오래된 파일을 지우고 목록을 만드는 것)를 돌리자 시작하자마자 꺼졌어요");
        Assert.Equal("BASE\n\n## 끝난 프로그램의 파일 정보 (수집기가 실행 파일에서 읽은 제품 이름 · 판)\nnode.exe: 제품 Node.js, 판 23.3.0"
                     + "\n\n## 사용자가 직접 적은 말\n무엇을 하던 중이었는지: node 로 사이트 빌드 스크립트(오래된 파일을 지우고 목록을 만드는 것)를 돌리자 시작하자마자 꺼졌어요"
                     + "\n\n위 자료에서 문제를 일으킨 프로그램의 알려진 버그와 고친 판을 찾아 submit_lookup 으로 제출해 주세요.", text);
    }

    [Fact]
    public void A_record_without_versions_and_without_a_note_adds_only_the_request()
    {
        var old = Snap("""{"process_exits":{"rows":[{"name":"blender.exe","exit_code":11,"is_target":true}]}}""");
        Assert.Equal("", KnownFixLookup.FileInfoSection(old));
        Assert.Equal("BASE" + KnownFixLookup.Ask, KnownFixLookup.UserText("BASE", old, "  "));
        Assert.Equal("", KnownFixLookup.FileInfoSection(Snap("{}")));
    }

    [Fact]
    public void The_program_the_user_named_comes_first_and_at_most_three_are_listed()
    {
        var snap = Snap("""
            {"process_exits":{"rows":[
            {"name":"a.exe","exit_code":1,"version":"1.0"},{"name":"b.exe","exit_code":1,"product":"B"},{"name":"c.exe","exit_code":1,"product":"C","version":"3"},
            {"name":"d.exe","exit_code":5,"is_target":true,"product":"D","version":"4"},{"name":"a.exe","exit_code":2,"version":"1.0"}]}}
            """);
        string s = KnownFixLookup.FileInfoSection(snap);
        Assert.Equal(KnownFixLookup.FileInfoHead + "\nd.exe: 제품 D, 판 4\na.exe: 판 1.0\nb.exe: 제품 B", s);
    }

    [Fact]
    public void An_answer_is_read_and_only_web_addresses_are_kept_as_sources()
    {
        var r = KnownFixLookup.Parse("""
            {"program":"Python","installed_version":"3.13.5","known_issue_found":true,"fixed_in":"3.13.6",
            "sources":["https://docs.python.org/release/3.13.6/whatsnew/changelog.html","javascript:alert(1)","file:///C:/x","not a url"],
            "how_to_fix_for_user":"python.org 에서 3.13.6 을 받아 설치합니다.","confidence":"medium"}
            """, ["python 3.13.5 crash"], 1, "claude-haiku-5-5", 100, 50, 0.01);
        Assert.Equal("ok", r.Status);
        Assert.True(r.Found);
        Assert.Equal("3.13.6", r.FixedIn);
        Assert.Equal(new[] { "https://docs.python.org/release/3.13.6/whatsnew/changelog.html" }, r.Sources);
        Assert.Equal(1, r.Searches);
    }

    [Fact]
    public void Found_without_a_fixed_version_is_not_counted_as_found_and_bad_json_is_unparseable()
    {
        var r = KnownFixLookup.Parse("""{"program":"Blender","installed_version":"","known_issue_found":true,"fixed_in":" ","sources":[],"how_to_fix_for_user":"…","confidence":"low"}""", [], 0, "m", 0, 0, 0);
        Assert.False(r.Found);
        Assert.Null(r.FixedIn);
        Assert.Null(r.InstalledVersion);
        Assert.Equal("unparseable", KnownFixLookup.Parse("{", [], 0, "m", 0, 0, 0).Status);
    }

    [Fact]
    public void Without_a_key_nothing_is_sent()
    {
        var r = KnownFixLookup.LookupAsync(null, "claude-haiku-5-5", "x").GetAwaiter().GetResult();
        Assert.Equal("no_key", r.Status);
        Assert.Equal(0, r.CostUsd);
    }
}
