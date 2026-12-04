using System.Text.Json;
using BlackBox.Core;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// 브라우저 확장 목록 읽기 (2026-12-04, docs/handoff.md 7절 13번 — 허락을 받고 읽는 관찰). 이 PC 의 실제 프로필은 읽지 않는다:
/// Chromium 이 Preferences 에 적는 모양(extensions.settings 의 location · install_time · state/disable_reasons · path · manifest)을 흉내 낸 파일로만 본다.
/// </summary>
public class BrowserExtensionsTests
{
    private static readonly DateTimeOffset Mark = new(2026, 12, 4, 10, 0, 0, TimeSpan.FromHours(9));

    private static string Micros(DateTimeOffset t) => (t.UtcDateTime.ToFileTimeUtc() / 10).ToString();

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>User Data 폴더 하나: Default(확장 넷 + 내장 하나) · Profile 2(하나) · System Profile(읽지 않음).</summary>
    private static string MakeUserData()
    {
        string ud = Directory.CreateTempSubdirectory("userdata").FullName;
        string unpacked = Directory.CreateTempSubdirectory("unpacked-ext").FullName;
        Write(Path.Combine(unpacked, "manifest.json"), """{"name":"CPU Hog Lab","version":"0.1","manifest_version":3}""");

        string def = Path.Combine(ud, "Default");
        Write(Path.Combine(def, "Preferences"), JsonSerializer.Serialize(new
        {
            extensions = new
            {
                settings = new Dictionary<string, object>
                {
                    ["aaaa"] = new { location = 1, from_webstore = true, install_time = Micros(Mark.AddDays(-3)) },
                    ["bbbb"] = new { location = 5, install_time = Micros(Mark.AddDays(-400)) },                     // 브라우저 내장
                    ["cccc"] = new { location = 8, path = unpacked, install_time = Micros(Mark.AddHours(-5)), disable_reasons = 0 },
                    ["dddd"] = new { location = 1, from_webstore = true, install_time = Micros(Mark.AddDays(-50)) },   // 폴더가 지워짐 — 이름 없음
                    ["eeee"] = new { location = 4, path = @"Z:\no\such\dir", install_time = Micros(Mark.AddDays(-30)),
                                     manifest = new { name = "Old Unpacked", version = "2.0" } },
                },
            },
            browser = new { history_location = "읽으면 안 되는 값" },
        }));
        // 같은 확장의 다른 값은 Secure Preferences 에 있다(판에 따라)
        Write(Path.Combine(def, "Secure Preferences"), """{"extensions":{"settings":{"aaaa":{"state":0}}}}""");
        string aaaaDir = Path.Combine(def, "Extensions", "aaaa", "1.2.0_0");
        Write(Path.Combine(aaaaDir, "manifest.json"), """{"name":"__MSG_appName__","version":"1.2.0","default_locale":"en"}""");
        Write(Path.Combine(aaaaDir, "_locales", "en", "messages.json"), """{"APPNAME":{"message":"Tab Saver"}}""");

        Write(Path.Combine(ud, "Profile 2", "Preferences"), JsonSerializer.Serialize(new
        {
            extensions = new { settings = new Dictionary<string, object> { ["ffff"] = new { location = 1, from_webstore = true, state = 1, install_time = Micros(Mark.AddDays(-1)), manifest = new { name = "Dark Mode", version = "5" } } } },
        }));
        Write(Path.Combine(ud, "System Profile", "Preferences"), """{"extensions":{"settings":{"zzzz":{"location":1,"manifest":{"name":"Should not appear"}}}}}""");
        return ud;
    }

    private static JsonElement Read(string ud)
    {
        string json = Json.Serialize(BrowserExtensions.ReadBrowser("edge", ud, Mark));
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    [Fact]
    public void A_profile_lists_user_extensions_with_names_dates_and_where_they_came_from()
    {
        var r = Read(MakeUserData());
        Assert.Equal("ok", r.GetProperty("status").GetString());
        var profiles = r.GetProperty("profiles").EnumerateArray().ToList();
        Assert.Equal(new[] { "Default", "Profile 2" }, profiles.Select(p => p.GetProperty("profile").GetString()));   // System Profile 은 읽지 않는다

        var def = profiles[0].GetProperty("extensions").EnumerateArray().ToDictionary(e => e.GetProperty("id").GetString()!);
        Assert.Equal(new[] { "aaaa", "cccc", "eeee" }, def.Keys.OrderBy(x => x));
        Assert.Equal(2, profiles[0].GetProperty("skipped_builtin").GetInt32());                  // 내장(bbbb) · 이름 없음(dddd)

        Assert.Equal("Tab Saver", def["aaaa"].GetProperty("name").GetString());                  // __MSG_appName__ → 기본 언어의 메시지
        Assert.Equal("store", def["aaaa"].GetProperty("location").GetString());
        Assert.False(def["aaaa"].GetProperty("enabled").GetBoolean());                           // Secure Preferences 의 state 0
        Assert.Equal(3.0, def["aaaa"].GetProperty("days_before_mark").GetDouble());

        Assert.Equal("CPU Hog Lab", def["cccc"].GetProperty("name").GetString());                // 명령줄로 올린 것: 그 폴더의 manifest
        Assert.Equal("command_line", def["cccc"].GetProperty("location").GetString());
        Assert.True(def["cccc"].GetProperty("enabled").GetBoolean());                            // disable_reasons 0
        Assert.Equal(0.2, def["cccc"].GetProperty("days_before_mark").GetDouble());

        Assert.Equal("Old Unpacked", def["eeee"].GetProperty("name").GetString());               // 폴더는 없어도 Preferences 의 manifest
        Assert.Equal("unpacked", def["eeee"].GetProperty("location").GetString());
        Assert.Equal(JsonValueKind.Null, def["eeee"].GetProperty("enabled").ValueKind);          // 켜짐 표시가 없으면 모른다

        var p2 = Assert.Single(profiles[1].GetProperty("extensions").EnumerateArray());
        Assert.Equal("Dark Mode", p2.GetProperty("name").GetString());
        Assert.True(p2.GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public void Paths_and_other_preferences_do_not_reach_the_output()
    {
        string ud = MakeUserData();
        string json = Json.Serialize(BrowserExtensions.ReadBrowser("edge", ud, Mark));
        Assert.DoesNotContain("unpacked-ext", json);
        Assert.DoesNotContain(@"Z:\\no", json);
        Assert.DoesNotContain("history", json);
        Assert.DoesNotContain(ud.Replace("\\", "\\\\"), json);
    }

    [Fact]
    public void A_browser_that_is_not_installed_is_unavailable_not_an_error()
    {
        string local = Directory.CreateTempSubdirectory("local-empty").FullName;
        string json = Json.Serialize(BrowserExtensions.ReadAll("chrome", local, Mark));
        var b = JsonDocument.Parse(json).RootElement.GetProperty("browsers")[0];
        Assert.Equal("unavailable", b.GetProperty("status").GetString());
        Assert.Contains("사용자 데이터 폴더가 없습니다", b.GetProperty("reason").GetString());

        var all = JsonDocument.Parse(Json.Serialize(BrowserExtensions.ReadAll("all", local, Mark))).RootElement.GetProperty("browsers");
        Assert.Equal(new[] { "chrome", "edge", "brave", "vivaldi", "whale" }, all.EnumerateArray().Select(x => x.GetProperty("browser").GetString()));
        var unknown = JsonDocument.Parse(Json.Serialize(BrowserExtensions.ReadAll("netscape", local, Mark))).RootElement.GetProperty("browsers")[0];
        Assert.Equal("unavailable", unknown.GetProperty("status").GetString());
    }

    [Fact]
    public void A_broken_preferences_file_makes_that_browser_unavailable_with_the_reason()
    {
        string ud = Directory.CreateTempSubdirectory("userdata-bad").FullName;
        Write(Path.Combine(ud, "Default", "Preferences"), "{ not json");
        var r = Read(ud);
        Assert.Equal("unavailable", r.GetProperty("status").GetString());
        Assert.Contains("Default", r.GetProperty("reason").GetString());
    }

    [Theory]
    [InlineData(1, true, "store")]
    [InlineData(1, false, "other")]
    [InlineData(2, false, "external")]
    [InlineData(4, false, "unpacked")]
    [InlineData(5, false, "component")]
    [InlineData(7, false, "policy")]
    [InlineData(8, false, "command_line")]
    [InlineData(10, false, "component")]
    [InlineData(-1, false, "other")]
    public void Location_codes_are_named(int code, bool fromStore, string name) => Assert.Equal(name, BrowserExtensions.Location(code, fromStore));

    [Fact]
    public void Install_time_is_microseconds_since_1601()
    {
        var t = new DateTimeOffset(2026, 11, 30, 3, 4, 5, TimeSpan.Zero);
        using var doc = JsonDocument.Parse($"\"{Micros(t)}\"");
        Assert.Equal(t, BrowserExtensions.FileTimeMicros(doc.RootElement));
        using var bad = JsonDocument.Parse("\"abc\"");
        Assert.Null(BrowserExtensions.FileTimeMicros(bad.RootElement));
    }

    [Fact]
    public void The_newer_time_fields_are_read_and_the_latest_install_or_update_counts()
    {
        // 12/4 11:30 게스트의 실제 Edge 프로필에는 install_time 이 없었다. 새 판의 이름(first_install_time · last_update_time)도 읽는다
        string ud = Directory.CreateTempSubdirectory("userdata-times").FullName;
        string unpacked = Directory.CreateTempSubdirectory("unpacked-times").FullName;
        Write(Path.Combine(unpacked, "manifest.json"), """{"name":"Page Helper","version":"1.0.0","manifest_version":3}""");
        Write(Path.Combine(ud, "Default", "Preferences"), JsonSerializer.Serialize(new
        {
            extensions = new
            {
                settings = new Dictionary<string, object>
                {
                    ["gggg"] = new { location = 1, from_webstore = true, first_install_time = Micros(Mark.AddDays(-90)), last_update_time = Micros(Mark.AddDays(-2)),
                                     manifest = new { name = "Updated Lately", version = "2" } },
                    ["hhhh"] = new { location = 8, path = unpacked },                                     // 시각이 하나도 없다(게스트에서 본 모양)
                },
            },
        }));
        var r = Read(ud);
        var ext = r.GetProperty("profiles")[0].GetProperty("extensions").EnumerateArray().ToDictionary(e => e.GetProperty("id").GetString()!);
        Assert.Equal(2.0, ext["gggg"].GetProperty("days_before_mark").GetDouble());            // 갱신이 설치보다 최근 — 갱신으로 센다
        Assert.Equal(JsonValueKind.Null, ext["hhhh"].GetProperty("days_before_mark").ValueKind); // 모르면 비운다(엔진이 따로 적는다)
        Assert.Equal("command_line", ext["hhhh"].GetProperty("location").GetString());
    }
}
